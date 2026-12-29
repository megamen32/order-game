#[tokio::main]
async fn main() {
    // Candidate launch defaults local. Production routing and rollout remain
    // separate and require compatibility and deployment verification.
    let listener = tokio::net::TcpListener::bind("127.0.0.1:8080")
        .await
        .expect("listen");
    let registry = if let Some(directory) = std::env::var_os("ORDER_ROOM_PRIVATE_LOCAL_STORE") {
        let store = order_room_core::storage::FileRoomStore::open(directory)
            .expect("private store unavailable");
        let now = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .expect("wall clock")
            .as_millis() as u64;
        order_room_core::legacy::Registry::recover(std::sync::Arc::new(store), now)
            .expect("private room recovery refused")
    } else {
        order_room_core::legacy::Registry::default()
    };
    let registry = std::sync::Arc::new(std::sync::Mutex::new(registry));
    let room = order_room_core::http::router_with_registry(false, registry.clone());
    if std::env::args().skip(1).any(|arg| arg == "--local-player") {
        // Explicit local profile only; bind both before starting either
        // service and share the same room registry.
        let player = tokio::net::TcpListener::bind("127.0.0.1:8081")
            .await
            .expect("private player listen");
        tokio::try_join!(
            async move { axum::serve(listener, room).await },
            order_room_core::serve_local_player(player, registry),
        )
        .expect("serve local room and player");
    } else {
        axum::serve(listener, room).await.expect("serve");
    }
}
