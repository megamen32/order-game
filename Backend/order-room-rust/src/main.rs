#[tokio::main]
async fn main() {
    // Candidate launch defaults local. Production routing and rollout remain
    // separate and require compatibility and deployment verification.
    let listener = tokio::net::TcpListener::bind("127.0.0.1:8080")
        .await
        .expect("listen");
    axum::serve(listener, order_room_core::http::router(false))
        .await
        .expect("serve");
}
