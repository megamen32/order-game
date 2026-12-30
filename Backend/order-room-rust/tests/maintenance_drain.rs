use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine};
use order_room_core::legacy::{Failure, Registry};
use serde_json::{json, Value};

const START: u64 = 1_000;
const IDLE_TTL_MS: u64 = 30 * 60 * 1000;
const TURN_MS: u64 = 60 * 1000;

fn version() -> Value {
    json!({"protocol":2,"engineVersion":"7.0","physicsVersion":"7.0"})
}
fn status(draining: bool, waiting: usize, planning: usize, finished: usize) -> Value {
    let retained = waiting + planning + finished;
    json!({"draining":draining,"retained":retained,"waiting":waiting,
        "planning":planning,"finished":finished,"ready_for_restart":draining&&retained==0})
}
fn code(host: &Value) -> &str {
    host["state"]["code"].as_str().unwrap()
}
fn token(host: &Value) -> &str {
    host["token"].as_str().unwrap()
}

#[test]
fn empty_directory_and_turn_timeout_do_not_prove_safe_restart() {
    let mut rooms = Registry::default();
    let mut private = version();
    private["isPublic"] = json!(false);
    rooms.create(&private, START).unwrap();
    let active = rooms.create(&version(), START).unwrap();
    rooms.join(code(&active), &version(), START).unwrap();

    // Public directory does not include private waiting or active rooms.
    assert_eq!(rooms.list(&version(), START).unwrap()["rooms"], json!([]));
    assert_eq!(rooms.maintenance_status(START), status(false, 1, 1, 0));
    rooms.set_draining(true);
    assert_eq!(rooms.maintenance_status(START), status(true, 1, 1, 0));
    assert!(matches!(
        rooms.create(&version(), START),
        Err(Failure(503, _))
    ));

    // Deadline elapsed, but completed match and private waiting room are
    // retained. The restart gate is not tied to planning completion.
    assert_eq!(
        rooms.maintenance_status(START + TURN_MS),
        status(true, 1, 0, 1)
    );
    let last_touch = START + IDLE_TTL_MS - 1;
    let read = rooms
        .get(code(&active), token(&active), last_touch)
        .unwrap();
    assert_eq!(read["status"], "finished");
    // Authenticated ongoing reads renew idle TTL; the private room alone
    // expires at the original deadline, not the finished room just read.
    assert_eq!(
        rooms.maintenance_status(START + IDLE_TTL_MS),
        status(true, 0, 0, 1)
    );
    assert_eq!(
        rooms.maintenance_status(last_touch + IDLE_TTL_MS - 1),
        status(true, 0, 0, 1)
    );
    assert_eq!(
        rooms.maintenance_status(last_touch + IDLE_TTL_MS),
        status(true, 0, 0, 0)
    );

    // Draining remains on until explicitly reversed, despite zero retained.
    assert!(matches!(
        rooms.create(&version(), last_touch + IDLE_TTL_MS),
        Err(Failure(503, _))
    ));
    rooms.set_draining(false);
    assert_eq!(
        rooms.maintenance_status(last_touch + IDLE_TTL_MS),
        status(false, 0, 0, 0)
    );
    rooms.create(&version(), last_touch + IDLE_TTL_MS).unwrap();
}

#[test]
fn existing_owner_grant_and_seat_remain_valid_during_drain_and_resume() {
    let mut rooms = Registry::default();
    let host = rooms.create(&version(), START).unwrap();
    let challenge = URL_SAFE_NO_PAD.encode([7u8; 32]);
    let grant = rooms
        .issue_grant(
            code(&host),
            token(&host),
            &json!({"confirm":true,"side":1,"sessionChallenge":challenge}),
            START,
        )
        .unwrap();
    rooms.set_draining(true);
    assert_eq!(rooms.maintenance_status(START), status(true, 1, 0, 0));
    assert!(matches!(
        rooms.create(&version(), START),
        Err(Failure(503, _))
    ));
    let joined = rooms
        .join_mcp(
            code(&host),
            &version(),
            grant["grant"].as_str().unwrap(),
            &challenge,
            START,
        )
        .unwrap();
    assert_eq!(joined["state"]["status"], "planning");
    assert_eq!(rooms.maintenance_status(START), status(true, 0, 1, 0));
    rooms.set_draining(false);
    assert_eq!(rooms.maintenance_status(START), status(false, 0, 1, 0));
    let read = rooms.get(code(&host), token(&host), START).unwrap();
    assert_eq!(read["status"], "planning");
    rooms.create(&version(), START).unwrap();
}
