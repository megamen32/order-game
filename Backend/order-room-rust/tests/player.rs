use order_room_core::{legacy, CREATOR_KINDS, MAX_SCENARIO, SHELF};
#[path = "../src/player.rs"]
mod player;
use player::*;
use serde_json::json;
use std::sync::{Arc, Mutex};
fn key(id: &str) -> SessionKey {
    SessionKey::from_sdk(id).unwrap()
}
fn version() -> serde_json::Value {
    json!({"protocol":2,"engineVersion":"7.0","physicsVersion":"7.0"})
}
#[test]
fn shared_registry_explicit_grant_and_private_seat() {
    let shared = Arc::new(Mutex::new(legacy::Registry::default()));
    let mut hub = PlayerHub::new(shared.clone());
    let a = key("owner-approved-sdk-session");
    let b = key("another-sdk-session");
    hub.open(&a, 1000, [1; 32]).unwrap();
    hub.open(&b, 1000, [2; 32]).unwrap();
    let host = shared.lock().unwrap().create(&version(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let token = host["token"].as_str().unwrap();
    let challenge = hub.get_join_challenge(&a, 1000).unwrap()["sessionChallenge"]
        .as_str()
        .unwrap()
        .to_owned();
    assert!(hub.get_match(&a, 1000, 1000).is_err());
    let grant = shared
        .lock()
        .unwrap()
        .issue_grant(
            code,
            token,
            &json!({"confirm":true,"side":1,"sessionChallenge":challenge}),
            1000,
        )
        .unwrap();
    let g = grant["grant"].as_str().unwrap();
    assert!(hub
        .join_room(&b, 1000, 1000, code, g, 2, "7.0", "7.0")
        .is_err());
    let joined = hub
        .join_room(&a, 1000, 1000, code, g, 2, "7.0", "7.0")
        .unwrap();
    assert_eq!(joined["side"], 1);
    assert!(joined.get("token").is_none());
    assert_eq!(joined["state"]["status"], "planning");
    assert_eq!(
        shared.lock().unwrap().get(code, token, 1000).unwrap()["status"],
        "planning"
    );
    assert!(hub.get_join_challenge(&a, 1000).is_err());
    assert!(hub
        .join_room(&a, 1000, 1000, code, g, 2, "7.0", "7.0")
        .is_err());
    assert!(hub.get_match(&b, 1000, 1000).is_err());
    let scenario = |side| {
        json!({"version":1,"title":"Online","engineVersion":"7.0","physicsVersion":"7.0","tick":0,"hasLoopRegion":false,"rows":[{"identity":[side,0],"cards":[]}]}).to_string()
    };
    let turn = hub.submit_turn(&a, 1000, 1000, 2, &scenario(1)).unwrap();
    assert_eq!(turn["state"]["amberReady"], true);
    assert_eq!(turn["state"]["blue"], "");
    assert_eq!(turn["state"]["amber"], "");
    assert!(turn.get("token").is_none());
    let host_state = shared
        .lock()
        .unwrap()
        .submit(
            code,
            token,
            &json!({"revision":2,"scenario":scenario(-1)}),
            1000,
        )
        .unwrap();
    assert_eq!(host_state["status"], "finished");
    let result = hub.get_result(&a, 1000, 1000).unwrap();
    assert_eq!(result["transcriptHash"], host_state["transcriptHash"]);
    assert_eq!(result["serverAuthoritative"], false);
    assert!(result.get("token").is_none());
}
#[test]
fn session_rate_idle_lifetime_and_capacity_are_bounded() {
    let mut hub = PlayerHub::new(Arc::new(Mutex::new(legacy::Registry::default())));
    let a = key("a");
    hub.open(&a, 0, [1; 32]).unwrap();
    for _ in 0..MAX_REQUESTS {
        hub.get_rules(&a, 0).unwrap();
    }
    assert!(matches!(
        hub.get_rules(&a, 1),
        Err(PlayerError::RateLimited)
    ));
    assert!(hub.get_rules(&a, REQUEST_WINDOW_MS).is_ok());
    assert!(matches!(
        hub.get_rules(&a, REQUEST_WINDOW_MS + SESSION_IDLE_MS),
        Err(PlayerError::Expired)
    ));
    assert!(matches!(
        hub.get_rules(&a, REQUEST_WINDOW_MS + 1),
        Err(PlayerError::Expired)
    ));
    assert!(hub
        .open(&a, REQUEST_WINDOW_MS + SESSION_IDLE_MS, [2; 32])
        .is_err());
    hub.close(&a);
    for i in 0..MAX_SESSIONS {
        hub.open(&key(&format!("session-{i}")), 0, [i as u8; 32])
            .unwrap();
    }
    assert!(matches!(
        hub.open(&key("overflow"), 0, [200; 32]),
        Err(PlayerError::Capacity)
    ));
    hub.close(&key("session-0"));
    hub.open(&key("replacement"), 0, [201; 32]).unwrap();
    for t in (0..SESSION_MAX_AGE_MS).step_by((SESSION_IDLE_MS / 2) as usize) {
        hub.get_rules(&key("replacement"), t).unwrap();
    }
    assert!(matches!(
        hub.get_rules(&key("replacement"), SESSION_MAX_AGE_MS),
        Err(PlayerError::Expired)
    ));
}
#[test]
fn public_tools_keep_wire_rules_and_no_random_or_custom_join_mode() {
    let shared = Arc::new(Mutex::new(legacy::Registry::default()));
    let mut hub = PlayerHub::new(shared.clone());
    let s = key("sdk-session");
    hub.open(&s, 0, [3; 32]).unwrap();
    let rules = hub.get_rules(&s, 0).unwrap();
    assert_eq!(rules["protocol"], 2);
    assert_eq!(rules["maxRows"], 8);
    assert_eq!(rules["maxScenarioBytes"], MAX_SCENARIO);
    let mut random = version();
    random["cardMode"] = json!("random");
    shared.lock().unwrap().create(&random, 0).unwrap();
    assert_eq!(
        hub.list_rooms(&s, 0, 0, 2, "7.0", "7.0").unwrap()["rooms"],
        json!([])
    );
}
