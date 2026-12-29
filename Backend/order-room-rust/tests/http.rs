use axum::{
    body::{to_bytes, Body},
    http::Request,
    Router,
};
use order_room_core::{http::router, legacy::Registry};
use serde_json::{json, Value};
use tower::ServiceExt;
fn version(mode: &str) -> Value {
    json!({"protocol":2,"engineVersion":"7.0","physicsVersion":"7.0","cardMode":mode})
}
fn scene(side: i64) -> String {
    json!({"version":1,"title":"Online","engineVersion":"7.0","physicsVersion":"7.0","tick":0,"hasLoopRegion":false,"loopInTick":-1,"loopOutTick":-1,"rows":[{"identity":[side,0],"cards":[]}]}).to_string()
}
async fn request(
    app: &Router,
    method: &str,
    path: &str,
    data: Option<Value>,
    token: Option<&str>,
) -> (u16, Value) {
    let mut b = Request::builder().method(method).uri(path);
    if let Some(t) = token {
        b = b.header("authorization", format!("Bearer {t}"));
    }
    let body = if let Some(v) = data {
        let s = v.to_string();
        b = b
            .header("content-type", "application/json")
            .header("content-length", s.len());
        Body::from(s)
    } else {
        Body::empty()
    };
    let r = app.clone().oneshot(b.body(body).unwrap()).await.unwrap();
    let status = r.status().as_u16();
    let bytes = to_bytes(r.into_body(), 1024 * 1024).await.unwrap();
    (status, serde_json::from_slice(&bytes).unwrap())
}
#[tokio::test]
async fn legacy_http_roundtrip_hides_commits_and_preserves_revision() {
    let app = router(false);
    assert_eq!(
        request(&app, "GET", "/healthz", None, None).await,
        (200, json!({"ok":true,"protocol":2}))
    );
    let (status, left) = request(&app, "POST", "/v1/rooms", Some(version("all")), None).await;
    assert_eq!(status, 201);
    let code = left["state"]["code"].as_str().unwrap();
    let path = format!("/v1/rooms/{code}");
    let a = left["token"].as_str().unwrap();
    let (status, right) = request(
        &app,
        "POST",
        &format!("{path}/join"),
        Some(version("all")),
        None,
    )
    .await;
    assert_eq!(status, 200);
    let b = right["token"].as_str().unwrap();
    assert_eq!(request(&app, "GET", &path, None, Some("")).await.0, 401);
    let payload = json!({"revision":2,"scenario":scene(1)});
    let first = request(
        &app,
        "POST",
        &format!("{path}/turn"),
        Some(payload.clone()),
        Some(b),
    )
    .await;
    assert_eq!(first.0, 200);
    assert_eq!(first.1["revision"], 3);
    assert_eq!(first.1["blue"], "");
    assert_eq!(first.1["amber"], "");
    let retry = request(
        &app,
        "POST",
        &format!("{path}/turn"),
        Some(payload),
        Some(b),
    )
    .await;
    assert_eq!(retry.1["revision"], 3);
    let last = request(
        &app,
        "POST",
        &format!("{path}/turn"),
        Some(json!({"revision":2,"scenario":scene(-1)})),
        Some(a),
    )
    .await;
    assert_eq!(last.0, 200);
    assert_eq!(last.1["status"], "finished");
    assert_eq!(last.1["revision"], 4);
    assert_eq!(last.1["blue"], scene(-1));
    assert_eq!(last.1["amber"], scene(1));
    let report = json!({"transcriptHash":last.1["transcriptHash"],"verdict":"LeftWins"});
    assert_eq!(
        request(
            &app,
            "POST",
            &format!("{path}/result"),
            Some(report.clone()),
            Some(a)
        )
        .await
        .0,
        200
    );
    assert_eq!(
        request(
            &app,
            "POST",
            &format!("{path}/result"),
            Some(report),
            Some(b)
        )
        .await
        .1["resultState"],
        "agreed"
    );
}
#[tokio::test]
async fn protocol2_refuses_checkpoint_and_unauthorized_hand_reads() {
    let app = router(false);
    let mut bad = version("all");
    bad["checkpointSteps"] = json!(10);
    assert_eq!(
        request(&app, "POST", "/v1/rooms", Some(bad), None).await.0,
        422
    );
    let (_, left) = request(&app, "POST", "/v1/rooms", Some(version("random")), None).await;
    let code = left["state"]["code"].as_str().unwrap();
    let path = format!("/v1/rooms/{code}");
    let a = left["token"].as_str().unwrap();
    let (_, right) = request(
        &app,
        "POST",
        &format!("{path}/join"),
        Some(version("random")),
        None,
    )
    .await;
    let b = right["token"].as_str().unwrap();
    let left_read = request(&app, "GET", &path, None, Some(a)).await.1;
    let right_read = request(&app, "GET", &path, None, Some(b)).await.1;
    assert_eq!(left_read["hand"], left["state"]["hand"]);
    assert_eq!(right_read["hand"], right["state"]["hand"]);
    for state in [left_read, right_read] {
        assert_eq!(state["hand"].as_array().unwrap().len(), 7);
        assert!(state.get("hands").is_none());
        assert!(state.get("opponentHand").is_none());
    }
    assert_eq!(
        request(&app, "GET", &path, None, Some(&"x".repeat(43)))
            .await
            .0,
        403
    );
}
#[test]
fn legacy_grant_is_room_bound_single_use_and_deadline_is_shared() {
    let mut r = Registry::default();
    let host = r.create(&version("all"), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let a = host["token"].as_str().unwrap();
    let challenge = "A".repeat(43);
    let grant = r
        .issue_grant(
            code,
            a,
            &json!({"confirm":true,"side":1,"sessionChallenge":challenge}),
            1000,
        )
        .unwrap();
    let t = grant["grant"].as_str().unwrap();
    assert_eq!(
        r.join_mcp(code, &version("all"), t, &"B".repeat(43), 1000)
            .unwrap_err()
            .0,
        403
    );
    let guest = r
        .join_mcp(code, &version("all"), t, &challenge, 1000)
        .unwrap();
    assert_eq!(
        r.join_mcp(code, &version("all"), t, &challenge, 1000)
            .unwrap_err()
            .0,
        403
    );
    let b = guest["token"].as_str().unwrap();
    r.submit(code, b, &json!({"revision":2,"scenario":scene(1)}), 1001)
        .unwrap();
    let state = r.get(code, a, 61000).unwrap();
    assert_eq!(state["status"], "finished");
    assert_eq!(state["amber"], scene(1));
    assert_eq!(state["blue"], scene(-1));
}

#[test]
fn legacy_random_inventory_checks_expanded_function_count() {
    let mut r = Registry::default();
    let host = r.create(&version("random"), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let token = host["token"].as_str().unwrap();
    let hand = host["state"]["hand"].as_array().unwrap();
    let creator = hand
        .iter()
        .find(|c| matches!(c.as_str(), Some("CreateCube" | "CreateSphere")))
        .unwrap();
    let pushes = hand.iter().filter(|c| c.as_str() == Some("Push")).count();
    r.join(code, &version("random"), 1000).unwrap();
    let mut doc: Value = serde_json::from_str(&scene(-1)).unwrap();
    doc["rows"][0]["cards"] = json!([{"kind":creator,"modifier":"None"},{"kind":"Function","modifier":"None","repeat":pushes+1,"functionNodes":[{"parent":-1,"kind":"Push","modifier":"None","repeat":0}]}]);
    assert_eq!(
        r.submit(
            code,
            token,
            &json!({"revision":2,"scenario":doc.to_string()}),
            1001
        )
        .unwrap_err()
        .0,
        422
    );
    doc["rows"][0]["cards"] =
        json!([{"kind":creator,"modifier":"None"},{"kind":"Push","modifier":"None"}]);
    assert_eq!(
        r.submit(
            code,
            token,
            &json!({"revision":2,"scenario":doc.to_string()}),
            1001
        )
        .unwrap()["blueReady"],
        true
    );
}

#[tokio::test]
async fn pod_host_and_browser_cors_are_exact() {
    let app = router(true);
    let response = app
        .clone()
        .oneshot(
            Request::builder()
                .method("GET")
                .uri("/healthz")
                .header("host", "unrelated.example")
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(response.status().as_u16(), 403);
    let response = app
        .clone()
        .oneshot(
            Request::builder()
                .method("OPTIONS")
                .uri("/v1/rooms")
                .header("host", "order.bezrabotnyi.com")
                .header("origin", "https://spellduel.bezrabotnyi.com")
                .header("access-control-request-method", "POST")
                .header(
                    "access-control-request-headers",
                    "authorization, content-type",
                )
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(response.status().as_u16(), 204);
    assert_eq!(
        response
            .headers()
            .get("access-control-allow-origin")
            .unwrap(),
        "https://spellduel.bezrabotnyi.com"
    );
    let response = app
        .oneshot(
            Request::builder()
                .method("GET")
                .uri("/healthz")
                .header("host", "order.bezrabotnyi.com")
                .header("origin", "https://unrelated.example")
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(response.status().as_u16(), 403);
    assert!(response
        .headers()
        .get("access-control-allow-origin")
        .is_none());
}

#[tokio::test]
async fn grant_revoke_accepts_bodyless_post_as_legacy_does() {
    let app = router(false);
    let (_, host) = request(&app, "POST", "/v1/rooms", Some(version("all")), None).await;
    let code = host["state"]["code"].as_str().unwrap();
    let token = host["token"].as_str().unwrap();
    let path = format!("/v1/rooms/{code}/mcp-grant-revoke");
    assert_eq!(
        request(&app, "POST", &path, None, Some(token)).await,
        (200, json!({"revoked":true}))
    );
    assert_eq!(
        request(&app, "POST", "/unrecognized", None, None).await.0,
        404
    );
}

#[test]
fn legacy_room_names_reject_unicode_other_categories() {
    let mut r = Registry::default();
    for invalid in [
        "line\nfeed",
        "format\u{200b}",
        "private\u{e000}",
        "unassigned\u{0378}",
    ] {
        let mut v = version("all");
        v["roomName"] = json!(invalid);
        assert_eq!(r.create(&v, 1000).unwrap_err().0, 422);
    }
    let mut v = version("all");
    v["roomName"] = json!("Дуэль На Луне 月");
    assert_eq!(r.create(&v, 1000).unwrap()["state"]["status"], "waiting");
    assert_eq!(
        r.list(&version("all"), 1000).unwrap()["rooms"][0]["name"],
        "Дуэль На Луне 月"
    );
}

#[tokio::test]
async fn non_text_authority_headers_remain_refused() {
    let bad = axum::http::HeaderValue::from_bytes(&[0x80]).unwrap();
    let app = router(true);
    let response = app
        .clone()
        .oneshot(
            Request::builder()
                .method("GET")
                .uri("/healthz")
                .header("host", "order.bezrabotnyi.com")
                .header("origin", bad.clone())
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(response.status().as_u16(), 403);
    assert!(response
        .headers()
        .get("access-control-allow-origin")
        .is_none());
    let response = app
        .oneshot(
            Request::builder()
                .method("GET")
                .uri("/healthz")
                .header("host", bad)
                .body(Body::empty())
                .unwrap(),
        )
        .await
        .unwrap();
    assert_eq!(response.status().as_u16(), 403);
}
