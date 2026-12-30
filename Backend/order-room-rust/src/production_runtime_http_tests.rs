//! Synthetic in-process tests for the activated strict launch profile.
//! No socket, production access, room data or operator credentials.
use crate::launch_profile::LaunchProfile;
use axum::{
    body::Body,
    http::{header, Request, StatusCode},
};
use tower::ServiceExt;

fn strict_profile() -> LaunchProfile {
    LaunchProfile::select(
        &["--production-pod".to_owned()],
        Some("10.255.255.254"),
        Some("order.bezrabotnyi.com"),
        Some("memory"),
        false,
    )
    .unwrap()
}

#[tokio::test]
async fn exact_existing_preflight_without_binding_socket() {
    for (host, method, status) in [
        ("order.bezrabotnyi.com", "GET", StatusCode::NO_CONTENT),
        ("order.bezrabotnyi.com", "DELETE", StatusCode::FORBIDDEN),
        ("example.invalid", "GET", StatusCode::FORBIDDEN),
    ] {
        let request = Request::builder()
            .method("OPTIONS")
            .uri("/healthz")
            .header(header::HOST, host)
            .header(header::ORIGIN, "https://spellduel.bezrabotnyi.com")
            .header(header::ACCESS_CONTROL_REQUEST_METHOD, method)
            .header(
                header::ACCESS_CONTROL_REQUEST_HEADERS,
                "Authorization, Content-Type",
            )
            .body(Body::empty())
            .unwrap();
        let response = crate::http::router(strict_profile().strict_pod())
            .oneshot(request)
            .await
            .unwrap();
        assert_eq!(response.status(), status);
    }
}

#[tokio::test]
async fn exact_existing_strict_router_without_binding_socket() {
    // Test actual existing router via in-process request dispatch; no
    // listener, room creation, admin route or player transport.
    for (hosts, origins, path, status) in [
        (
            vec!["order.bezrabotnyi.com"],
            vec![],
            "/healthz",
            StatusCode::OK,
        ),
        (
            vec!["order.bezrabotnyi.com:443"],
            vec!["https://spellduel.bezrabotnyi.com"],
            "/healthz",
            StatusCode::OK,
        ),
        (vec![], vec![], "/healthz", StatusCode::FORBIDDEN),
        (
            vec!["10.255.255.254:8080"],
            vec![],
            "/healthz",
            StatusCode::FORBIDDEN,
        ),
        (
            vec!["order.bezrabotnyi.com", "order.bezrabotnyi.com"],
            vec![],
            "/healthz",
            StatusCode::FORBIDDEN,
        ),
        (
            vec!["order.bezrabotnyi.com"],
            vec!["https://example.invalid"],
            "/healthz",
            StatusCode::FORBIDDEN,
        ),
        (
            vec!["order.bezrabotnyi.com"],
            vec![
                "https://spellduel.bezrabotnyi.com",
                "https://spellduel.bezrabotnyi.com",
            ],
            "/healthz",
            StatusCode::FORBIDDEN,
        ),
        (
            vec!["order.bezrabotnyi.com"],
            vec![],
            "/mcp",
            StatusCode::NOT_FOUND,
        ),
        (
            vec!["order.bezrabotnyi.com"],
            vec![],
            "/admin",
            StatusCode::NOT_FOUND,
        ),
    ] {
        let mut request = Request::builder().uri(path).body(Body::empty()).unwrap();
        for host in hosts {
            request
                .headers_mut()
                .append(header::HOST, host.parse().unwrap());
        }
        for origin in origins {
            request
                .headers_mut()
                .append(header::ORIGIN, origin.parse().unwrap());
        }
        let response = crate::http::router(strict_profile().strict_pod())
            .oneshot(request)
            .await
            .unwrap();
        assert_eq!(response.status(), status);
        if status == StatusCode::OK {
            let body = axum::body::to_bytes(response.into_body(), 1024)
                .await
                .unwrap();
            assert_eq!(
                serde_json::from_slice::<serde_json::Value>(&body).unwrap(),
                serde_json::json!({"ok":true,"protocol":2})
            );
        }
    }
}
