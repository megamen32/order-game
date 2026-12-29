//! SDK contract probe only: NOT a production transport or a live listener.
//! Prove private typed identity survives the official stateful SDK path before
//! the seven player tools can be wired. No caller-supplied identity is used.
use crate::{
    legacy::Registry,
    player::{PlayerHub, SessionKey, MAX_SESSIONS},
};
use futures_core::Stream;
use rand::{rngs::OsRng, RngCore};
use rmcp::{
    model::{ClientJsonRpcMessage, GetExtensions, ServerJsonRpcMessage},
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
    time::Instant,
};

#[derive(Clone)]
struct SdkOwnedIdentity(SessionKey);

#[derive(Debug)]
enum ProbeError {
    Sdk,
    Refused,
}
impl std::fmt::Display for ProbeError {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.write_str("synthetic SDK contract refused")
    }
}
impl std::error::Error for ProbeError {}
impl From<LocalSessionManagerError> for ProbeError {
    fn from(_error: LocalSessionManagerError) -> Self {
        Self::Sdk
    }
}

struct ProofManager {
    inner: LocalSessionManager,
    hub: Arc<Mutex<PlayerHub>>,
    gate: tokio::sync::Mutex<()>,
    started: Instant,
}
impl ProofManager {
    fn mono(&self) -> u64 {
        self.started.elapsed().as_millis() as u64
    }

    // Only the SDK manager calls this after generating/admitting its session.
    // The marker is typed in-memory state, never parsed from HTTP/JSON.
    fn marked(
        id: &SessionId,
        mut message: ClientJsonRpcMessage,
    ) -> Result<ClientJsonRpcMessage, ProbeError> {
        let key = SessionKey::from_sdk(id.as_ref()).map_err(|_| ProbeError::Refused)?;
        if let ClientJsonRpcMessage::Request(request) = &mut message {
            request
                .request
                .extensions_mut()
                .insert(SdkOwnedIdentity(key));
        }
        Ok(message)
    }
}
impl SessionManager for ProofManager {
    type Error = ProbeError;
    type Transport = <LocalSessionManager as SessionManager>::Transport;

    async fn create_session(&self) -> Result<(SessionId, Self::Transport), Self::Error> {
        let _guard = self.gate.lock().await;
        if self.inner.sessions.read().await.len() >= MAX_SESSIONS {
            return Err(ProbeError::Refused);
        }
        let (id, transport) = self.inner.create_session().await?;
        let opened = (|| {
            let key = SessionKey::from_sdk(id.as_ref()).map_err(|_| ProbeError::Refused)?;
            let mut entropy = [0; 32];
            OsRng
                .try_fill_bytes(&mut entropy)
                .map_err(|_| ProbeError::Refused)?;
            self.hub
                .lock()
                .map_err(|_| ProbeError::Refused)?
                .open(&key, self.mono(), entropy)
                .map_err(|_| ProbeError::Refused)
        })();
        if opened.is_err() {
            let _ = self.inner.close_session(&id).await;
            return Err(ProbeError::Refused);
        }
        Ok((id, transport))
    }

    async fn initialize_session(
        &self,
        id: &SessionId,
        message: ClientJsonRpcMessage,
    ) -> Result<ServerJsonRpcMessage, Self::Error> {
        Ok(self
            .inner
            .initialize_session(id, Self::marked(id, message)?)
            .await?)
    }
    async fn has_session(&self, id: &SessionId) -> Result<bool, Self::Error> {
        Ok(self.inner.has_session(id).await?)
    }
    async fn close_session(&self, id: &SessionId) -> Result<(), Self::Error> {
        if let Ok(key) = SessionKey::from_sdk(id.as_ref()) {
            self.hub
                .lock()
                .map_err(|_| ProbeError::Refused)?
                .close(&key);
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
        if !self.inner.has_session(id).await? {
            return Err(ProbeError::Refused);
        }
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
        Ok(self.inner.accept_message(id, message).await?)
    }
    async fn create_standalone_stream(
        &self,
        id: &SessionId,
    ) -> Result<impl Stream<Item = ServerSseMessage> + Send + Sync + 'static, Self::Error> {
        Ok(self.inner.create_standalone_stream(id).await?)
    }
    async fn resume(
        &self,
        id: &SessionId,
        last_event_id: String,
    ) -> Result<impl Stream<Item = ServerSseMessage> + Send + Sync + 'static, Self::Error> {
        Ok(self.inner.resume(id, last_event_id).await?)
    }
    // The trait default refuses external restore. The probe never restores
    // sessions, supplies a session store, or exposes a listener.
}

#[derive(Clone)]
struct ProbeHandler(Arc<ProofManager>);
impl ServerHandler for ProbeHandler {
    async fn ping(&self, context: RequestContext<RoleServer>) -> Result<(), ErrorData> {
        let marker = context
            .extensions
            .get::<SdkOwnedIdentity>()
            .ok_or_else(|| ErrorData::invalid_request("SDK identity missing", None))?;
        self.0
            .hub
            .lock()
            .map_err(|_| ErrorData::invalid_request("SDK probe unavailable", None))?
            .get_rules(&marker.0, self.0.mono())
            .map_err(|_| ErrorData::invalid_request("SDK session refused", None))?;
        Ok(())
    }
}

#[tokio::test]
async fn stateful_sdk_marker_reaches_real_handler_and_close_revokes_player_state() {
    use axum::{
        body::{to_bytes, Body},
        http::{Request, StatusCode},
    };
    let manager = Arc::new(ProofManager {
        inner: LocalSessionManager::default(),
        hub: Arc::new(Mutex::new(PlayerHub::new(Arc::new(Mutex::new(
            Registry::default(),
        ))))),
        gate: tokio::sync::Mutex::new(()),
        started: Instant::now(),
    });
    let handler = manager.clone();
    let service = StreamableHttpService::new(
        move || Ok(ProbeHandler(handler.clone())),
        manager.clone(),
        StreamableHttpServerConfig::default().with_json_response(true),
    );

    // In-memory SDK HTTP service only: no socket, real user or room.
    let request = |method, body: &'static str, session: Option<&str>| {
        let mut builder = Request::builder()
            .method(method)
            .uri("/mcp")
            .header("Host", "127.0.0.1")
            .header("Accept", "application/json, text/event-stream")
            .header("Content-Type", "application/json");
        if let Some(session) = session {
            builder = builder
                .header("Mcp-Session-Id", session)
                .header("Mcp-Protocol-Version", "2025-11-25");
        }
        builder.body(Body::from(body)).unwrap()
    };
    let initialized = service.handle(request("POST",
        r#"{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"synthetic","version":"1"}}}"#,
        None)).await;
    assert_eq!(initialized.status(), StatusCode::OK);
    let id = initialized
        .headers()
        .get("Mcp-Session-Id")
        .unwrap()
        .to_str()
        .unwrap()
        .to_owned();
    // Consume handshake response before following the ordinary SDK lifecycle.
    let _ = to_bytes(Body::new(initialized.into_body()), 32_768)
        .await
        .unwrap();
    let notification = service
        .handle(request(
            "POST",
            r#"{"jsonrpc":"2.0","method":"notifications/initialized"}"#,
            Some(&id),
        ))
        .await;
    assert_eq!(notification.status(), StatusCode::ACCEPTED);

    let ping = service
        .handle(request(
            "POST",
            r#"{"jsonrpc":"2.0","id":2,"method":"ping"}"#,
            Some(&id),
        ))
        .await;
    assert_eq!(ping.status(), StatusCode::OK);
    // Legacy stateful SDK responses use an SSE stream even with the
    // modern stateless JSON option enabled. Require the exact ping response,
    // not merely HTTP 200 or the SDK's empty stream priming event.
    let content_type = ping
        .headers()
        .get("content-type")
        .unwrap()
        .to_str()
        .unwrap();
    assert!(content_type.starts_with("text/event-stream"));
    let ping_body = to_bytes(Body::new(ping.into_body()), 32_768).await.unwrap();
    let text = std::str::from_utf8(&ping_body)
        .unwrap()
        .replace("\r\n", "\n");
    let messages: Vec<serde_json::Value> = text
        .split("\n\n")
        .filter_map(|event| {
            let data = event
                .lines()
                .filter_map(|line| line.strip_prefix("data:"))
                .map(|line| line.strip_prefix(' ').unwrap_or(line))
                .collect::<Vec<_>>()
                .join("\n");
            if data.trim().is_empty() {
                None // SDK priming event or SSE comment, not a JSON-RPC response.
            } else {
                Some(serde_json::from_str(&data).expect("SDK JSON event"))
            }
        })
        .collect();
    assert_eq!(messages.len(), 1);
    let json = &messages[0];
    assert_eq!(json["jsonrpc"], "2.0");
    assert_eq!(json["id"], 2);
    assert!(
        json.get("result").is_some(),
        "actual SDK handler receives typed marker"
    );
    assert!(json.get("error").is_none());

    // The marker is not a wire field. Round-tripping a genuine SDK model
    // through JSON cannot manufacture it, even when a session already exists.
    let typed: ClientJsonRpcMessage =
        serde_json::from_str(r#"{"jsonrpc":"2.0","id":9,"method":"ping"}"#).unwrap();
    let marked = ProofManager::marked(&id.clone().into(), typed).unwrap();
    if let ClientJsonRpcMessage::Request(req) = &marked {
        assert!(req.request.extensions().get::<SdkOwnedIdentity>().is_some());
    } else {
        panic!("SDK request model expected");
    }
    let decoded: ClientJsonRpcMessage =
        serde_json::from_value(serde_json::to_value(marked).unwrap()).unwrap();
    if let ClientJsonRpcMessage::Request(req) = decoded {
        assert!(req.request.extensions().get::<SdkOwnedIdentity>().is_none());
    } else {
        panic!("SDK request model expected");
    }

    let key = SessionKey::from_sdk(&id).unwrap();
    assert!(manager
        .hub
        .lock()
        .unwrap()
        .get_rules(&key, manager.mono())
        .is_ok());
    let closed = service.handle(request("DELETE", "", Some(&id))).await;
    assert!(closed.status().is_success());
    assert!(manager
        .hub
        .lock()
        .unwrap()
        .get_rules(&key, manager.mono())
        .is_err());
    let after = service
        .handle(request(
            "POST",
            r#"{"jsonrpc":"2.0","id":3,"method":"ping"}"#,
            Some(&id),
        ))
        .await;
    assert!(!after.status().is_success());
}
