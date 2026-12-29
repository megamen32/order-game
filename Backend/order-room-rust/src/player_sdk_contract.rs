//! Synthetic actual SDK transport contract tests (no listener).
use super::*;

#[derive(Clone)]
struct ProbeHandler(Arc<SdkSessions>);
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
    let manager = Arc::new(SdkSessions::new(Arc::new(Mutex::new(Registry::default()))));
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
    let marked = SdkSessions::marked(&id.clone().into(), typed).unwrap();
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

#[tokio::test]
async fn local_sdk_registers_only_seven_player_tools_and_refuses_unseated_operations() {
    use axum::{
        body::{to_bytes, Body},
        http::{Request, StatusCode},
    };
    use tower::ServiceExt;
    let registry = Arc::new(Mutex::new(Registry::default()));
    let router = local_player_router(registry.clone());
    let req = |method: &'static str, session: Option<&str>, body: serde_json::Value| {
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
        builder.body(Body::from(body.to_string())).unwrap()
    };
    let init = json!({"jsonrpc":"2.0","id":1,"method":"initialize","params":{
        "protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"synthetic","version":"1"}}});
    // Local-only authority stays enforced by the SDK, with no socket used.
    let mut origin = req("POST", None, init.clone());
    origin.headers_mut().insert(
        "origin",
        axum::http::HeaderValue::from_static("http://localhost"),
    );
    let refused = router.clone().oneshot(origin).await.unwrap();
    assert!(!refused.status().is_success());
    let first = router
        .clone()
        .oneshot(req("POST", None, init))
        .await
        .unwrap();
    assert_eq!(first.status(), StatusCode::OK);
    let id = first
        .headers()
        .get("Mcp-Session-Id")
        .unwrap()
        .to_str()
        .unwrap()
        .to_owned();
    let _ = to_bytes(first.into_body(), 32_768).await.unwrap();
    let initialized = router
        .clone()
        .oneshot(req(
            "POST",
            Some(&id),
            json!({"jsonrpc":"2.0","method":"notifications/initialized"}),
        ))
        .await
        .unwrap();
    assert_eq!(initialized.status(), StatusCode::ACCEPTED);

    async fn reply(response: axum::response::Response, id: u64) -> Value {
        assert_eq!(response.status(), StatusCode::OK);
        let body = to_bytes(response.into_body(), 64 * 1024).await.unwrap();
        let body = std::str::from_utf8(&body).unwrap().replace("\r\n", "\n");
        let messages: Vec<Value> = body
            .split("\n\n")
            .filter_map(|event| {
                let data = event
                    .lines()
                    .filter_map(|line| line.strip_prefix("data:"))
                    .map(|line| line.strip_prefix(' ').unwrap_or(line))
                    .collect::<Vec<_>>()
                    .join("\n");
                if data.trim().is_empty() {
                    None
                } else {
                    Some(serde_json::from_str(&data).unwrap())
                }
            })
            .collect();
        assert_eq!(messages.len(), 1);
        assert_eq!(messages[0]["id"], id);
        messages.into_iter().next().unwrap()
    }

    let response = router
        .clone()
        .oneshot(req(
            "POST",
            Some(&id),
            json!({"jsonrpc":"2.0","id":2,"method":"tools/list"}),
        ))
        .await
        .unwrap();
    let list = reply(response, 2).await;
    let entries = list["result"]["tools"].as_array().unwrap();
    let names: Vec<_> = entries
        .iter()
        .map(|t| t["name"].as_str().unwrap())
        .collect();
    assert_eq!(
        names,
        [
            "list_rooms",
            "get_rules",
            "get_join_challenge",
            "join_room",
            "get_match",
            "submit_turn",
            "get_result"
        ]
    );
    let join = entries.iter().find(|t| t["name"] == "join_room").unwrap();
    assert_eq!(
        join["inputSchema"]["required"],
        json!([
            "room_code",
            "consent_grant",
            "protocol",
            "engine_version",
            "physics_version"
        ])
    );
    assert_eq!(join["inputSchema"]["additionalProperties"], false);

    async fn call(
        router: axum::Router,
        id: &str,
        rpc_id: u64,
        name: &str,
        arguments: Value,
    ) -> Value {
        let request = Request::builder()
            .method("POST")
            .uri("/mcp")
            .header("Host", "127.0.0.1")
            .header("Accept", "application/json, text/event-stream")
            .header("Content-Type", "application/json")
            .header("Mcp-Session-Id", id)
            .header("Mcp-Protocol-Version", "2025-11-25")
            .body(Body::from(
                json!({"jsonrpc":"2.0","id":rpc_id,"method":"tools/call",
                "params":{"name":name,"arguments":arguments}})
                .to_string(),
            ))
            .unwrap();
        reply(router.oneshot(request).await.unwrap(), rpc_id).await
    }
    let rules = call(router.clone(), &id, 3, "get_rules", json!({})).await;
    assert_eq!(rules["result"]["structuredContent"]["protocol"], 2);
    let challenge = call(router.clone(), &id, 4, "get_join_challenge", json!({})).await;
    assert!(challenge["result"]["structuredContent"]["sessionChallenge"]
        .as_str()
        .is_some());
    assert_eq!(challenge["result"]["structuredContent"]["side"], 1);
    let rooms = call(
        router.clone(),
        &id,
        5,
        "list_rooms",
        json!({"protocol":2,"engine_version":"7.0","physics_version":"7.0"}),
    )
    .await;
    assert!(rooms["result"]["structuredContent"]["rooms"]
        .as_array()
        .unwrap()
        .is_empty());
    let no_seat = call(router.clone(), &id, 6, "get_match", json!({})).await;
    assert_eq!(no_seat["result"]["isError"], true);
    let no_result = call(router.clone(), &id, 7, "get_result", json!({})).await;
    assert_eq!(no_result["result"]["isError"], true);
    let rejected_turn = call(
        router.clone(),
        &id,
        8,
        "submit_turn",
        json!({
            "revision":2,"scenario":"{}"
        }),
    )
    .await;
    assert_eq!(rejected_turn["result"]["isError"], true);

    // All room/owner values below originate from the synthetic shared registry,
    // not from an actual user room. The only SDK seat is joined through the
    // existing host-issued consent grant.
    let now = wall().unwrap();
    let host = registry
        .lock()
        .unwrap()
        .create(
            &json!({
                "protocol":2,"engineVersion":"7.0","physicsVersion":"7.0"
            }),
            now,
        )
        .unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let host_token = host["token"].as_str().unwrap();
    let grant = registry.lock().unwrap().issue_grant(code, host_token, &json!({
        "confirm":true,"side":1,"sessionChallenge":challenge["result"]["structuredContent"]["sessionChallenge"]
    }), now).unwrap();
    let other_init = router.clone().oneshot(req("POST", None, json!({
        "jsonrpc":"2.0","id":20,"method":"initialize","params":{
        "protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"synthetic-other","version":"1"}}
    }))).await.unwrap();
    assert_eq!(other_init.status(), StatusCode::OK);
    let other_id = other_init
        .headers()
        .get("Mcp-Session-Id")
        .unwrap()
        .to_str()
        .unwrap()
        .to_owned();
    assert_ne!(other_id, id);
    let _ = to_bytes(other_init.into_body(), 32_768).await.unwrap();
    let other_ready = router
        .clone()
        .oneshot(req(
            "POST",
            Some(&other_id),
            json!({
                "jsonrpc":"2.0","method":"notifications/initialized"
            }),
        ))
        .await
        .unwrap();
    assert_eq!(other_ready.status(), StatusCode::ACCEPTED);
    let wrong = call(
        router.clone(),
        &other_id,
        21,
        "join_room",
        json!({
            "room_code":code,"consent_grant":grant["grant"],"protocol":2,
            "engine_version":"7.0","physics_version":"7.0"
        }),
    )
    .await;
    assert_eq!(wrong["result"]["isError"], true);
    let other_match = call(router.clone(), &other_id, 22, "get_match", json!({})).await;
    assert_eq!(other_match["result"]["isError"], true);
    let other_close = router
        .clone()
        .oneshot(req("DELETE", Some(&other_id), json!(null)))
        .await
        .unwrap();
    assert!(other_close.status().is_success());

    let joined = call(
        router.clone(),
        &id,
        9,
        "join_room",
        json!({
            "room_code":code,"consent_grant":grant["grant"],"protocol":2,
            "engine_version":"7.0","physics_version":"7.0"
        }),
    )
    .await;
    let seat = &joined["result"]["structuredContent"];
    assert_eq!(seat["side"], 1);
    assert_eq!(seat["state"]["status"], "planning");
    assert!(seat.get("token").is_none());
    let revision = seat["state"]["revision"].as_u64().unwrap();
    let scenario = |side| {
        json!({"version":1,"title":"Online","engineVersion":"7.0",
        "physicsVersion":"7.0","tick":0,"hasLoopRegion":false,
        "rows":[{"identity":[side,0],"cards":[]}]})
        .to_string()
    };
    let turn = call(
        router.clone(),
        &id,
        10,
        "submit_turn",
        json!({
            "revision":revision,"scenario":scenario(1)
        }),
    )
    .await;
    let own = &turn["result"]["structuredContent"]["state"];
    assert_eq!(own["amberReady"], true);
    assert_eq!(own["blue"], "");
    assert_eq!(own["amber"], "");
    assert!(turn["result"]["structuredContent"].get("token").is_none());
    registry
        .lock()
        .unwrap()
        .submit(
            code,
            host_token,
            &json!({
                "revision":revision,"scenario":scenario(-1)
            }),
            wall().unwrap(),
        )
        .unwrap();
    let result = call(router.clone(), &id, 11, "get_result", json!({})).await;
    assert_eq!(result["result"]["structuredContent"]["status"], "finished");
    assert_eq!(
        result["result"]["structuredContent"]["serverAuthoritative"],
        false
    );
    let closed = router
        .oneshot(req("DELETE", Some(&id), json!(null)))
        .await
        .unwrap();
    assert!(closed.status().is_success());
}

#[tokio::test(start_paused = true)]
async fn sdk_capacity_and_player_expiry_release_only_closed_sdk_slots() {
    let manager = SdkSessions::new(Arc::new(Mutex::new(Registry::default())));
    let mut handles = Vec::new();
    for _ in 0..MAX_SESSIONS {
        handles.push(manager.create_session().await.unwrap());
    }
    assert!(manager.create_session().await.is_err());
    let closed_id = handles[0].0.clone();
    manager.close_session(&closed_id).await.unwrap();
    assert!(!manager.has_session(&closed_id).await.unwrap());
    let replacement = manager.create_session().await.unwrap();
    tokio::time::advance(Duration::from_millis(SESSION_IDLE_MS)).await;
    manager.sweep().await.unwrap();
    assert!(!manager.live(&replacement.0).unwrap());
    assert!(!manager.inner.has_session(&replacement.0).await.unwrap());
    assert!(manager.create_session().await.is_ok());
}

#[tokio::test]
async fn local_sdk_refuses_ambiguous_host_and_over_limit_body() {
    use axum::{
        body::Body,
        http::{header, HeaderValue, Request, StatusCode},
    };
    use tower::ServiceExt;
    let router = local_player_router(Arc::new(Mutex::new(Registry::default())));
    let request = |body: Body| {
        Request::builder()
            .method("POST")
            .uri("/mcp")
            .header("Host", "127.0.0.1")
            .header("Accept", "application/json, text/event-stream")
            .header("Content-Type", "application/json")
            .body(body)
            .unwrap()
    };
    // Even two identical allowed host values are ambiguous.
    let mut ambiguous = request(Body::from("{}"));
    ambiguous
        .headers_mut()
        .append(header::HOST, HeaderValue::from_static("127.0.0.1"));
    let refused = router.clone().oneshot(ambiguous).await.unwrap();
    assert_eq!(refused.status(), StatusCode::FORBIDDEN);

    // One byte beyond the existing Python/Rust room body bound, no network.
    let over = request(Body::from(vec![b' '; MAX_BODY + 1]));
    let refused = router.oneshot(over).await.unwrap();
    assert_eq!(refused.status(), StatusCode::PAYLOAD_TOO_LARGE);
}
