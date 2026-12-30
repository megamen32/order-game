//! Private protocol-2 SDK adapter. No caller-supplied identity is used.
//! This router is not mounted by the default room service.
use crate::{
    legacy::{Registry, MAX_BODY},
    player::{PlayerError, PlayerHub, SessionKey, MAX_SESSIONS, SESSION_IDLE_MS},
};
use futures_core::Stream;
use rand::{rngs::OsRng, RngCore};
use rmcp::{
    model::{
        CallToolRequestParams, CallToolResponse, CallToolResult, ClientJsonRpcMessage,
        ContentBlock, GetExtensions, Implementation, ListToolsResult, PaginatedRequestParams,
        ServerCapabilities, ServerConfig, ServerJsonRpcMessage, Tool,
    },
    service::RequestContext,
    transport::streamable_http_server::{
        session::{
            local::{LocalSessionManager, LocalSessionManagerError},
            ServerSseMessage, SessionId, SessionManager,
        },
        StreamableHttpServerConfig, StreamableHttpService,
    },
    ErrorData, RoleServer, ServerHandler,
};
use std::{
    sync::{Arc, Mutex},
    time::{Duration, SystemTime, UNIX_EPOCH},
};

#[derive(Clone)]
struct SdkOwnedIdentity(SessionKey);

#[derive(Debug)]
enum SdkError {
    Sdk,
    Refused,
}
impl std::fmt::Display for SdkError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str("private SDK session refused")
    }
}
impl std::error::Error for SdkError {}
impl From<LocalSessionManagerError> for SdkError {
    fn from(_error: LocalSessionManagerError) -> Self {
        Self::Sdk
    }
}

struct SdkSessions {
    inner: LocalSessionManager,
    hub: Arc<Mutex<PlayerHub>>,
    gate: tokio::sync::Mutex<()>,
    started: tokio::time::Instant,
}
impl SdkSessions {
    fn new(registry: Arc<Mutex<Registry>>) -> Self {
        let mut inner = LocalSessionManager::default();
        inner.session_config.keep_alive = Some(Duration::from_millis(SESSION_IDLE_MS));
        Self {
            inner,
            hub: Arc::new(Mutex::new(PlayerHub::new(registry))),
            gate: tokio::sync::Mutex::new(()),
            started: tokio::time::Instant::now(),
        }
    }

    fn live(&self, id: &SessionId) -> Result<bool, SdkError> {
        let key = SessionKey::from_sdk(id.as_ref()).map_err(|_| SdkError::Refused)?;
        Ok(self
            .hub
            .lock()
            .map_err(|_| SdkError::Refused)?
            .session_is_live(&key, self.mono()))
    }

    async fn sweep(&self) -> Result<(), SdkError> {
        let ids: Vec<_> = self.inner.sessions.read().await.keys().cloned().collect();
        for id in ids {
            if !self.live(&id)? {
                self.close_session(&id).await?;
            }
        }
        Ok(())
    }

    async fn require_live(&self, id: &SessionId) -> Result<(), SdkError> {
        if !self.inner.has_session(id).await? {
            return Err(SdkError::Refused);
        }
        if !self.live(id)? {
            self.close_session(id).await?;
            return Err(SdkError::Refused);
        }
        Ok(())
    }

    fn mono(&self) -> u64 {
        self.started.elapsed().as_millis() as u64
    }

    // Only the SDK manager calls this after generating/admitting its session.
    // The marker is typed in-memory state, never parsed from HTTP/JSON.
    fn marked(
        id: &SessionId,
        mut message: ClientJsonRpcMessage,
    ) -> Result<ClientJsonRpcMessage, SdkError> {
        let key = SessionKey::from_sdk(id.as_ref()).map_err(|_| SdkError::Refused)?;
        if let ClientJsonRpcMessage::Request(request) = &mut message {
            request
                .request
                .extensions_mut()
                .insert(SdkOwnedIdentity(key));
        }
        Ok(message)
    }
}
impl SessionManager for SdkSessions {
    type Error = SdkError;
    type Transport = <LocalSessionManager as SessionManager>::Transport;

    async fn create_session(&self) -> Result<(SessionId, Self::Transport), Self::Error> {
        let _guard = self.gate.lock().await;
        self.sweep().await?;
        if self.inner.sessions.read().await.len() >= MAX_SESSIONS {
            return Err(SdkError::Refused);
        }
        let (id, transport) = self.inner.create_session().await?;
        let opened = (|| {
            let key = SessionKey::from_sdk(id.as_ref()).map_err(|_| SdkError::Refused)?;
            let mut entropy = [0; 32];
            OsRng
                .try_fill_bytes(&mut entropy)
                .map_err(|_| SdkError::Refused)?;
            self.hub
                .lock()
                .map_err(|_| SdkError::Refused)?
                .open(&key, self.mono(), entropy)
                .map_err(|_| SdkError::Refused)
        })();
        if opened.is_err() {
            let _ = self.inner.close_session(&id).await;
            return Err(SdkError::Refused);
        }
        Ok((id, transport))
    }

    async fn initialize_session(
        &self,
        id: &SessionId,
        message: ClientJsonRpcMessage,
    ) -> Result<ServerJsonRpcMessage, Self::Error> {
        self.require_live(id).await?;
        Ok(self
            .inner
            .initialize_session(id, Self::marked(id, message)?)
            .await?)
    }
    async fn has_session(&self, id: &SessionId) -> Result<bool, Self::Error> {
        if !self.inner.has_session(id).await? {
            return Ok(false);
        }
        if !self.live(id)? {
            self.close_session(id).await?;
            return Ok(false);
        }
        Ok(true)
    }
    async fn close_session(&self, id: &SessionId) -> Result<(), Self::Error> {
        if let Ok(key) = SessionKey::from_sdk(id.as_ref()) {
            self.hub.lock().map_err(|_| SdkError::Refused)?.close(&key);
        }
        Ok(self.inner.close_session(id).await?)
    }
    async fn create_stream(
        &self,
        id: &SessionId,
        message: ClientJsonRpcMessage,
    ) -> Result<impl Stream<Item = ServerSseMessage> + Send + Sync + 'static, Self::Error> {
        // The SDK validates the active session before routing to this wrapper.
        // Confirm its own manager still owns it before adding authority context.
        self.require_live(id).await?;
        Ok(self
            .inner
            .create_stream(id, Self::marked(id, message)?)
            .await?)
    }
    async fn accept_message(
        &self,
        id: &SessionId,
        message: ClientJsonRpcMessage,
    ) -> Result<(), Self::Error> {
        self.require_live(id).await?;
        Ok(self.inner.accept_message(id, message).await?)
    }
    async fn create_standalone_stream(
        &self,
        id: &SessionId,
    ) -> Result<impl Stream<Item = ServerSseMessage> + Send + Sync + 'static, Self::Error> {
        self.require_live(id).await?;
        Ok(self.inner.create_standalone_stream(id).await?)
    }
    async fn resume(
        &self,
        id: &SessionId,
        last_event_id: String,
    ) -> Result<impl Stream<Item = ServerSseMessage> + Send + Sync + 'static, Self::Error> {
        self.require_live(id).await?;
        Ok(self.inner.resume(id, last_event_id).await?)
    }
    // The trait default refuses external restore. The adapter never restores
    // sessions, supplies a session store, or exposes a listener directly.
}

use rmcp::model::ProtocolVersion;
use serde_json::{json, Map, Value};
use std::borrow::Cow;

fn tool(name: &'static str, description: &'static str, fields: &[(&str, &str)]) -> Tool {
    let properties: Map<String, Value> = fields
        .iter()
        .map(|(name, kind)| ((*name).into(), json!({"type":kind})))
        .collect();
    let required: Vec<_> = fields.iter().map(|(name, _)| *name).collect();
    Tool::new(name, description, Arc::new(json!({
        "type":"object", "properties":properties,"required":required,"additionalProperties":false
    }).as_object().expect("static tool schema").clone()))
}

const VERSION_FIELDS: &[(&str, &str)] = &[
    ("protocol", "integer"),
    ("engine_version", "string"),
    ("physics_version", "string"),
];
const JOIN_FIELDS: &[(&str, &str)] = &[
    ("room_code", "string"),
    ("consent_grant", "string"),
    ("protocol", "integer"),
    ("engine_version", "string"),
    ("physics_version", "string"),
];
const TURN_FIELDS: &[(&str, &str)] = &[("revision", "integer"), ("scenario", "string")];

fn tools() -> Vec<Tool> {
    vec![
        tool("list_rooms", "List only public waiting rooms compatible with the specified rules.", VERSION_FIELDS),
        tool("get_rules", "Get server-validated card types, scenario bounds and planning time.", &[]),
        tool("get_join_challenge", "Obtain the session challenge to show the human room host for explicit approval.", &[]),
        tool("join_room", "Join one existing room as the ordinary second player with a trusted owner grant.", JOIN_FIELDS),
        tool("get_match", "Read only the state permitted to your own seat; turns are hidden until both commit.", &[]),
        tool("submit_turn", "Commit a legal scenario using the same revision, deadline and card validator as WebGL.", TURN_FIELDS),
        tool("get_result", "Read transcript hash and peer agreement, not server-authoritative physics.", &[]),
    ]
}

fn args_valid(args: &Map<String, Value>, fields: &[(&str, &str)]) -> bool {
    args.len() == fields.len()
        && fields.iter().all(|(name, kind)| {
            args.get(*name).is_some_and(|v| {
                if *kind == "integer" {
                    v.as_u64().is_some()
                } else {
                    v.as_str().is_some()
                }
            })
        })
}
fn bad_args() -> ErrorData {
    ErrorData::invalid_params("invalid player tool arguments", None)
}
fn wall() -> Result<u64, ErrorData> {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .ok()
        .and_then(|d| u64::try_from(d.as_millis()).ok())
        .ok_or_else(|| ErrorData::internal_error("room clock unavailable", None))
}
fn text(args: &Map<String, Value>, key: &str) -> Result<String, ErrorData> {
    args.get(key)
        .and_then(Value::as_str)
        .map(str::to_owned)
        .ok_or_else(bad_args)
}
fn version(args: &Map<String, Value>) -> Result<(u16, String, String), ErrorData> {
    let protocol = args
        .get("protocol")
        .and_then(Value::as_u64)
        .and_then(|p| u16::try_from(p).ok())
        .ok_or_else(bad_args)?;
    Ok((
        protocol,
        text(args, "engine_version")?,
        text(args, "physics_version")?,
    ))
}

#[derive(Clone)]
struct PlayerSdkServer(Arc<SdkSessions>);
impl PlayerSdkServer {
    fn identity<'a>(
        &self,
        context: &'a RequestContext<RoleServer>,
    ) -> Result<&'a SessionKey, ErrorData> {
        context
            .extensions
            .get::<SdkOwnedIdentity>()
            .map(|marker| &marker.0)
            .ok_or_else(|| ErrorData::invalid_request("SDK session required", None))
    }
}
impl ServerHandler for PlayerSdkServer {
    fn get_info(&self) -> ServerConfig {
        ServerConfig::new(ServerCapabilities::builder().enable_tools().build())
            .with_server_info(Implementation::new("order-player", env!("CARGO_PKG_VERSION")))
            .with_instructions("Play one ordinary room seat with a room-bound owner consent grant. No admin tools.")
    }

    fn supported_protocol_versions(&self) -> Cow<'static, [ProtocolVersion]> {
        // Only the existing stateful Streamable HTTP revisions; the game
        // protocol is still checked independently by the shared PlayerHub.
        Cow::Owned(vec![
            ProtocolVersion::V_2025_11_25,
            ProtocolVersion::V_2025_06_18,
        ])
    }

    async fn list_tools(
        &self,
        _request: Option<PaginatedRequestParams>,
        context: RequestContext<RoleServer>,
    ) -> Result<ListToolsResult, ErrorData> {
        self.identity(&context)?;
        Ok(ListToolsResult {
            tools: tools(),
            ..Default::default()
        })
    }

    async fn call_tool(
        &self,
        request: CallToolRequestParams,
        context: RequestContext<RoleServer>,
    ) -> Result<CallToolResponse, ErrorData> {
        let key = self.identity(&context)?;
        let name = request.name.as_ref();
        let args = request.arguments.unwrap_or_default();
        let fields = match name {
            "list_rooms" => VERSION_FIELDS,
            "join_room" => JOIN_FIELDS,
            "submit_turn" => TURN_FIELDS,
            "get_rules" | "get_join_challenge" | "get_match" | "get_result" => &[],
            _ => return Err(bad_args()),
        };
        if !args_valid(&args, fields) {
            return Err(bad_args());
        }
        let mono = self.0.mono();
        let wall = wall()?;
        let mut hub = self
            .0
            .hub
            .lock()
            .map_err(|_| ErrorData::internal_error("room unavailable", None))?;
        // Never re-read a caller's identity or bypass the core grant/seat,
        // revision, deadline, rate or scenario validators in this adapter.
        let result = match name {
            "list_rooms" => {
                let (p, engine, physics) = version(&args)?;
                hub.list_rooms(key, mono, wall, p, &engine, &physics)
            }
            "get_rules" => hub.get_rules(key, mono),
            "get_join_challenge" => hub.get_join_challenge(key, mono),
            "join_room" => {
                let (p, engine, physics) = version(&args)?;
                hub.join_room(
                    key,
                    mono,
                    wall,
                    &text(&args, "room_code")?,
                    &text(&args, "consent_grant")?,
                    p,
                    &engine,
                    &physics,
                )
            }
            "get_match" => hub.get_match(key, mono, wall),
            "submit_turn" => hub.submit_turn(
                key,
                mono,
                wall,
                args.get("revision")
                    .and_then(Value::as_u64)
                    .ok_or_else(bad_args)?,
                &text(&args, "scenario")?,
            ),
            "get_result" => hub.get_result(key, mono, wall),
            _ => return Err(bad_args()),
        };
        Ok(match result {
            Ok(value) => CallToolResult::structured(value).into(),
            // Do not include arguments, challenges, bearer capabilities, IDs or
            // provider internals in MCP error text.
            Err(error) => {
                let message = match error {
                    PlayerError::RateLimited => "player request rate limited",
                    PlayerError::Expired | PlayerError::InvalidSession => {
                        "SDK session expired or invalid"
                    }
                    PlayerError::AlreadyHasSeat => "session already has a seat",
                    PlayerError::NoSeat => "join with an owner grant first",
                    PlayerError::InvalidJoin => "join refused",
                    _ => "player request refused",
                };
                CallToolResult::error(vec![ContentBlock::text(message)]).into()
            }
        })
    }
}

// SDK host validation remains authoritative for allowed values. Refuse an
// ambiguous raw singleton first, before a framework accessor can collapse it.
async fn reject_ambiguous_host(
    request: axum::extract::Request,
    next: axum::middleware::Next,
) -> axum::response::Response {
    use axum::response::IntoResponse;
    if request
        .headers()
        .get_all(axum::http::header::HOST)
        .iter()
        .count()
        > 1
    {
        return axum::http::StatusCode::FORBIDDEN.into_response();
    }
    next.run(request).await
}

fn local_player_router(registry: Arc<Mutex<Registry>>) -> axum::Router {
    let sessions = Arc::new(SdkSessions::new(registry));
    let handler = sessions.clone();
    let service = StreamableHttpService::new(
        move || Ok(PlayerSdkServer(handler.clone())),
        sessions,
        StreamableHttpServerConfig::default()
            .with_allowed_hosts(["localhost", "127.0.0.1", "::1"])
            .enforce_origin_validation() // local profile accepts no browser Origin
            .with_max_request_body_bytes(MAX_BODY)
            .with_json_response(true),
    );
    axum::Router::new()
        .nest_service("/mcp", service)
        .layer(tower::limit::ConcurrencyLimitLayer::new(64))
        .layer(axum::middleware::from_fn(reject_ambiguous_host))
}

/// Explicit local-only entrypoint. The default room server does not call it.
/// A caller cannot bind the private player transport on a non-loopback socket.
pub async fn serve_local_player(
    listener: tokio::net::TcpListener,
    registry: Arc<Mutex<Registry>>,
) -> std::io::Result<()> {
    serve_local_player_with_shutdown(listener, registry, std::future::pending()).await
}

/// Same local-only transport, sharing the binary's shutdown boundary.
pub async fn serve_local_player_with_shutdown<F>(
    listener: tokio::net::TcpListener,
    registry: Arc<Mutex<Registry>>,
    shutdown: F,
) -> std::io::Result<()>
where
    F: std::future::Future<Output = ()> + Send + 'static,
{
    if !listener.local_addr()?.ip().is_loopback() {
        return Err(std::io::Error::new(
            std::io::ErrorKind::PermissionDenied,
            "private player requires loopback",
        ));
    }
    axum::serve(listener, local_player_router(registry))
        .with_graceful_shutdown(shutdown)
        .await
}

#[cfg(test)]
#[path = "player_sdk_contract.rs"]
mod contract;
