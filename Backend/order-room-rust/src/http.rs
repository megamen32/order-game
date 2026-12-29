use crate::legacy::{Failure, Registry, MAX_BODY};
use axum::{
    body::{to_bytes, Body},
    extract::State,
    http::{header, Request, Response, StatusCode},
    response::IntoResponse,
    Router,
};
use serde_json::{json, Map, Value};
use std::sync::{Arc, Mutex};
use std::time::{SystemTime, UNIX_EPOCH};
use tokio::sync::Semaphore;

const ORIGIN: &str = "https://spellduel.bezrabotnyi.com";
const HOST: &str = "order.bezrabotnyi.com";
#[derive(Clone)]
struct App {
    registry: Arc<Mutex<Registry>>,
    slots: Arc<Semaphore>,
    pod_host: bool,
}
pub fn router(pod_host: bool) -> Router {
    router_with_registry(pod_host, Arc::new(Mutex::new(Registry::default())))
}
pub fn router_with_registry(pod_host: bool, registry: Arc<Mutex<Registry>>) -> Router {
    Router::new().fallback(dispatch).with_state(App {
        registry,
        slots: Arc::new(Semaphore::new(32)),
        pod_host,
    })
}
fn now() -> u64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .unwrap_or_default()
        .as_millis() as u64
}
fn reply(status: u16, value: Value, approved: bool) -> Response<Body> {
    let bytes = serde_json::to_vec(&value).expect("fixed wire response");
    let mut resp = (
        StatusCode::from_u16(status).unwrap_or(StatusCode::INTERNAL_SERVER_ERROR),
        bytes,
    )
        .into_response();
    let h = resp.headers_mut();
    h.insert(
        header::CONTENT_TYPE,
        header::HeaderValue::from_static("application/json; charset=utf-8"),
    );
    h.insert(
        header::CACHE_CONTROL,
        header::HeaderValue::from_static("no-store"),
    );
    h.insert(
        header::X_CONTENT_TYPE_OPTIONS,
        header::HeaderValue::from_static("nosniff"),
    );
    h.insert(header::VARY, header::HeaderValue::from_static("Origin"));
    if approved {
        h.insert(
            header::ACCESS_CONTROL_ALLOW_ORIGIN,
            header::HeaderValue::from_static(ORIGIN),
        );
    }
    resp
}
fn err(f: Failure, approved: bool) -> Response<Body> {
    reply(f.0, json!({"error":f.1}), approved)
}
fn directory(query: &str) -> Result<Value, Failure> {
    let invalid = || Failure(422, "invalid room query");
    if query.len() > 256 || query.split('&').any(|p| !p.contains('=')) {
        return Err(invalid());
    }
    let decoded: Vec<(String, String)> =
        serde_urlencoded::from_str(query).map_err(|_| invalid())?;
    if decoded.len() < 3 || decoded.len() > 4 {
        return Err(invalid());
    }
    let mut map = Map::new();
    for (k, v) in decoded {
        if !matches!(
            k.as_str(),
            "protocol" | "engineVersion" | "physicsVersion" | "cardMode"
        ) || map.contains_key(&k)
        {
            return Err(invalid());
        }
        let value = if k == "protocol" {
            json!(v.parse::<u64>().map_err(|_| invalid())?)
        } else {
            json!(v)
        };
        map.insert(k, value);
    }
    if !["protocol", "engineVersion", "physicsVersion"]
        .iter()
        .all(|k| map.contains_key(*k))
    {
        return Err(invalid());
    }
    Ok(Value::Object(map))
}
async fn dispatch(State(app): State<App>, request: Request<Body>) -> Response<Body> {
    let (parts, body) = request.into_parts();
    let h = &parts.headers;
    let origins: Vec<_> = h.get_all(header::ORIGIN).iter().collect();
    let approved = origins.len() == 1 && origins[0].to_str().ok() == Some(ORIGIN);
    if !origins.is_empty() && !approved {
        return err(Failure(403, "origin not allowed"), false);
    }
    if app.pod_host {
        let hosts: Vec<_> = h.get_all(header::HOST).iter().collect();
        if hosts.len() != 1
            || !(hosts[0].to_str().ok() == Some(HOST)
                || hosts[0].to_str().ok() == Some("order.bezrabotnyi.com:443"))
        {
            return err(Failure(403, "host or origin not allowed"), approved);
        }
    }
    let method = parts.method.as_str();
    if method == "OPTIONS" {
        let m = h
            .get(header::ACCESS_CONTROL_REQUEST_METHOD)
            .and_then(|v| v.to_str().ok())
            .unwrap_or("");
        let headers = h
            .get(header::ACCESS_CONTROL_REQUEST_HEADERS)
            .and_then(|v| v.to_str().ok())
            .unwrap_or("");
        if !approved
            || !matches!(m, "GET" | "POST")
            || headers
                .split(',')
                .map(str::trim)
                .filter(|s| !s.is_empty())
                .any(|s| {
                    !s.eq_ignore_ascii_case("authorization")
                        && !s.eq_ignore_ascii_case("content-type")
                })
        {
            return err(Failure(403, "origin or preflight not allowed"), approved);
        }
        let mut r = Response::new(Body::empty());
        *r.status_mut() = StatusCode::NO_CONTENT;
        let h = r.headers_mut();
        for (k, v) in [
            (header::ACCESS_CONTROL_ALLOW_ORIGIN, ORIGIN),
            (
                header::VARY,
                "Origin, Access-Control-Request-Method, Access-Control-Request-Headers",
            ),
            (header::ACCESS_CONTROL_ALLOW_METHODS, "GET, POST"),
            (
                header::ACCESS_CONTROL_ALLOW_HEADERS,
                "Authorization, Content-Type",
            ),
            (header::ACCESS_CONTROL_MAX_AGE, "300"),
            (header::CACHE_CONTROL, "no-store"),
        ] {
            h.insert(k, header::HeaderValue::from_static(v));
        }
        return r;
    }
    let Ok(_permit) = app.slots.clone().try_acquire_owned() else {
        return err(Failure(503, "room service busy"), approved);
    };
    let path = parts
        .uri
        .path()
        .trim_matches('/')
        .split('/')
        .collect::<Vec<_>>();
    if method == "GET" && path == ["healthz"] {
        return reply(200, json!({"ok":true,"protocol":2}), approved);
    }
    let bearer = h
        .get(header::AUTHORIZATION)
        .and_then(|v| v.to_str().ok())
        .and_then(|s| s.strip_prefix("Bearer "))
        .unwrap_or("");
    let body_required = matches!(
        (method, path.as_slice()),
        ("POST", ["v1", "rooms"])
            | (
                "POST",
                ["v1", "rooms", _, "join" | "turn" | "result" | "mcp-grant"]
            )
    );
    let data = if body_required {
        let size = h
            .get(header::CONTENT_LENGTH)
            .and_then(|v| v.to_str().ok())
            .and_then(|v| v.parse::<usize>().ok())
            .unwrap_or(0);
        if size == 0 || size > MAX_BODY {
            return err(Failure(413, "request too large or empty"), approved);
        }
        let bytes =
            match tokio::time::timeout(std::time::Duration::from_secs(8), to_bytes(body, MAX_BODY))
                .await
            {
                Ok(Ok(b)) => b,
                _ => return err(Failure(400, "invalid request body"), approved),
            };
        match serde_json::from_slice::<Value>(&bytes) {
            Ok(v) if v.is_object() => v,
            Ok(_) => return err(Failure(400, "invalid request"), approved),
            _ => return err(Failure(400, "invalid JSON"), approved),
        }
    } else {
        Value::Null
    };
    let stamp = now();
    let Ok(mut registry) = app.registry.lock() else {
        return err(Failure(503, "room service unavailable"), approved);
    };
    let result = match (method, path.as_slice()) {
        ("GET", ["v1", "rooms"]) => directory(parts.uri.query().unwrap_or(""))
            .and_then(|v| registry.list(&v, stamp))
            .map(|v| (200, v)),
        ("POST", ["v1", "rooms"]) => registry.create(&data, stamp).map(|v| (201, v)),
        ("GET", ["v1", "rooms", code]) => registry.get(code, bearer, stamp).map(|v| (200, v)),
        ("POST", ["v1", "rooms", code, "join"]) => {
            registry.join(code, &data, stamp).map(|v| (200, v))
        }
        ("POST", ["v1", "rooms", code, "turn"]) => registry
            .submit(code, bearer, &data, stamp)
            .map(|v| (200, v)),
        ("POST", ["v1", "rooms", code, "result"]) => registry
            .result(code, bearer, &data, stamp)
            .map(|v| (200, v)),
        ("POST", ["v1", "rooms", code, "mcp-grant"]) => registry
            .issue_grant(code, bearer, &data, stamp)
            .map(|v| (201, v)),
        ("POST", ["v1", "rooms", code, "mcp-grant-revoke"]) => {
            registry.revoke_grant(code, bearer, stamp).map(|v| (200, v))
        }
        _ => Err(Failure(404, "not found")),
    };
    match result {
        Ok((status, v)) => reply(status, v, approved),
        Err(f) => err(f, approved),
    }
}
