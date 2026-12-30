use order_room_core::launch_profile::LaunchProfile;
use std::sync::{Arc, Mutex};
use tokio::sync::watch;

async fn shutdown_requested(mut receiver: watch::Receiver<bool>) {
    let _ = receiver.wait_for(|requested| *requested).await;
}

#[tokio::main]
async fn main() {
    // Register the Unix operator signal before opening either listener, so
    // startup readiness cannot precede installation of the shutdown handler.
    #[cfg(unix)]
    let mut terminate = tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate())
        .expect("install termination handler");

    // Defaults stay local. The explicit operator-managed pod profile selects
    // the same room HTTP port and strict transport, without a second listener.
    let args = std::env::args().skip(1).collect::<Vec<_>>();
    let local_store = std::env::var_os("ORDER_ROOM_PRIVATE_LOCAL_STORE");
    let pod_ip = std::env::var("ORDER_ROOM_POD_IP").ok();
    let probe_host = std::env::var("ORDER_ROOM_PROBE_HOST").ok();
    let production_store = std::env::var("ORDER_ROOM_PRODUCTION_STORE").ok();
    let profile = LaunchProfile::select(
        &args,
        pod_ip.as_deref(),
        probe_host.as_deref(),
        production_store.as_deref(),
        local_store.is_some(),
    )
    .expect("invalid room launch profile");
    let listener = tokio::net::TcpListener::bind(profile.room_bind())
        .await
        .expect("listen");
    let registry = if let Some(directory) = local_store {
        let store = order_room_core::storage::FileRoomStore::open(directory)
            .expect("private store unavailable");
        let now = std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .expect("wall clock")
            .as_millis() as u64;
        order_room_core::legacy::Registry::recover(Arc::new(store), now)
            .expect("private room recovery refused")
    } else {
        order_room_core::legacy::Registry::default()
    };
    let registry = Arc::new(Mutex::new(registry));
    let room = order_room_core::http::router_with_registry(profile.strict_pod(), registry.clone());
    let player = if profile.local_player() {
        // Explicit local profile only; bind both before starting either
        // service and share the same room registry.
        Some(
            tokio::net::TcpListener::bind("127.0.0.1:8081")
                .await
                .expect("private player listen"),
        )
    } else {
        None
    };

    let (sender, receiver) = watch::channel(false);
    let drain_registry = registry.clone();
    let signal_task = tokio::spawn(async move {
        #[cfg(unix)]
        tokio::select! {
            result = tokio::signal::ctrl_c() => result.expect("Ctrl-C handler"),
            _ = terminate.recv() => {},
        }
        #[cfg(not(unix))]
        tokio::signal::ctrl_c().await.expect("Ctrl-C handler");

        // Refuse room creation before asking either listener to stop
        // accepting. Already accepted retained-room operations may finish.
        // Poisoned registry already refuses all HTTP operations.
        if let Ok(mut rooms) = drain_registry.lock() {
            rooms.set_draining(true);
        }
        sender.send_replace(true);
    });

    if let Some(player) = player {
        let room_shutdown = shutdown_requested(receiver.clone());
        tokio::try_join!(
            async move {
                axum::serve(listener, room)
                    .with_graceful_shutdown(room_shutdown)
                    .await
            },
            order_room_core::serve_local_player_with_shutdown(
                player,
                registry,
                shutdown_requested(receiver),
            ),
        )
        .expect("serve local room and player");
    } else {
        axum::serve(listener, room)
            .with_graceful_shutdown(shutdown_requested(receiver))
            .await
            .expect("serve");
    }
    signal_task.abort();
    // Transport completion does not prove a zero-retained authority. In-memory
    // rooms still require a separately verified maintenance boundary.
}
