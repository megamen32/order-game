use order_room_core::{legacy::Registry, storage::FileRoomStore};
use serde_json::{json, Value};
use std::fs;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;
static SEQ: AtomicU64 = AtomicU64::new(0);
struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let p = std::env::temp_dir().join(format!(
            "order-room-durable-test-{}-{}",
            std::process::id(),
            SEQ.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&p).unwrap();
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            fs::set_permissions(&p, fs::Permissions::from_mode(0o700)).unwrap();
        }
        Self(p)
    }
    fn open(&self, now: u64) -> Registry {
        Registry::recover(Arc::new(FileRoomStore::open(&self.0).unwrap()), now).unwrap()
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn v() -> Value {
    json!({"protocol":2,"engineVersion":"7.0","physicsVersion":"7.0"})
}
fn scene(side: i64) -> String {
    json!({"version":1,"title":"Online","engineVersion":"7.0","physicsVersion":"7.0","tick":0,"hasLoopRegion":false,"loopInTick":-1,"loopOutTick":-1,"rows":[{"identity":[side,0],"cards":[]}]}).to_string()
}
#[test]
fn restart_preserves_seats_deadline_commits_results_and_replay() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let a = host["token"].as_str().unwrap();
    let guest = r.join(code, &v(), 1000).unwrap();
    let b = guest["token"].as_str().unwrap();
    r.submit(code, a, &json!({"revision":2,"scenario":scene(-1)}), 1001)
        .unwrap();
    drop(r);
    let mut r = f.open(2000);
    let past = r.get(code, b, 2000).unwrap();
    assert_eq!(past["revision"], 3);
    assert_eq!(past["deadlineUnixMs"], 61000);
    assert_eq!(past["blue"], "");
    let done = r
        .submit(code, b, &json!({"revision":2,"scenario":scene(1)}), 2001)
        .unwrap();
    let hash = done["transcriptHash"].clone();
    r.result(
        code,
        a,
        &json!({"transcriptHash":hash,"verdict":"LeftWins"}),
        2002,
    )
    .unwrap();
    drop(r);
    let mut r = f.open(3000);
    assert_eq!(r.get(code, a, 3000).unwrap()["transcriptHash"], hash);
    assert_eq!(
        r.result(
            code,
            b,
            &json!({"transcriptHash":hash,"verdict":"LeftWins"}),
            3001
        )
        .unwrap()["resultState"],
        "agreed"
    );
    drop(r);
    let raw = FileRoomStore::open(&f.0)
        .unwrap()
        .get(code)
        .unwrap()
        .unwrap();
    assert_eq!(raw.replay_prefix.len(), 1);
    let active = String::from_utf8(raw.active).unwrap();
    assert!(!active.contains(a));
    assert!(!active.contains(b));
}
#[test]
fn corrupt_or_missing_store_fails_closed_before_room_mutation() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    fs::write(f.0.join(format!("{code}.json")), b"corrupt").unwrap();
    assert_eq!(r.list(&v(), 1000).unwrap_err().0, 503);
    assert_eq!(r.join(code, &v(), 1000).unwrap_err().0, 503);
    assert_eq!(r.create(&v(), 1000).unwrap_err().0, 503);
    drop(r);
    assert!(Registry::recover(Arc::new(FileRoomStore::open(&f.0).unwrap()), 1000).is_err());
}
#[test]
fn grant_recovery_still_requires_exact_live_session_challenge() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let host = r.create(&v(), 1000).unwrap();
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
    let g = grant["grant"].as_str().unwrap();
    drop(r);
    let mut r = f.open(2000);
    assert_eq!(
        r.join_mcp(code, &v(), g, &"B".repeat(43), 2000)
            .unwrap_err()
            .0,
        403
    );
    assert_eq!(
        r.join_mcp(code, &v(), g, &challenge, 2000).unwrap()["side"],
        1
    );
    drop(r);
    let mut r = f.open(3000);
    assert_eq!(
        r.join_mcp(code, &v(), g, &challenge, 3000).unwrap_err().0,
        403
    );
}

#[test]
fn persisted_clock_watermark_prevents_expired_room_revival_after_restart() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let t = host["token"].as_str().unwrap();
    let late = 1000 + 31 * 60 * 1000;
    assert_eq!(r.list(&v(), late).unwrap()["rooms"], json!([]));
    drop(r);
    // Wall time moved back, but still later than the room's creation time.
    let store = Arc::new(FileRoomStore::open(&f.0).unwrap());
    assert!(Registry::recover(store, 2000).is_err());
    let mut r = f.open(late);
    assert_eq!(r.get(code, t, late).unwrap_err().0, 404);
}

#[test]
fn random_hands_and_idempotent_timeout_survive_restart() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let mut random = v();
    random["cardMode"] = json!("random");
    let host = r.create(&random, 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let a = host["token"].as_str().unwrap();
    let guest = r.join(code, &random, 1000).unwrap();
    let b = guest["token"].as_str().unwrap();
    let turn = json!({"revision":2,"scenario":scene(-1)});
    let one = r.submit(code, a, &turn, 1001).unwrap();
    drop(r);
    let mut r = f.open(2000);
    let restored_a = r.get(code, a, 2000).unwrap();
    assert_eq!(restored_a["hand"], host["state"]["hand"]);
    for key in [
        "hands",
        "opponentHand",
        "seats",
        "grant",
        "token",
        "challenge",
    ] {
        assert!(restored_a.get(key).is_none());
    }
    assert_eq!(
        r.get(code, b, 2000).unwrap()["hand"],
        guest["state"]["hand"]
    );
    assert_eq!(
        r.submit(code, a, &turn, 2001).unwrap()["revision"],
        one["revision"]
    );
    let state = r.get(code, b, 61000).unwrap();
    assert_eq!(state["status"], "finished");
    assert_eq!(state["blue"], scene(-1));
    assert_eq!(state["amber"], scene(1));
    for key in [
        "hands",
        "opponentHand",
        "seats",
        "grant",
        "token",
        "challenge",
    ] {
        assert!(state.get(key).is_none());
    }
    let hash = state["transcriptHash"].clone();
    assert_eq!(
        r.result(
            code,
            a,
            &json!({"transcriptHash":"wrong","verdict":"LeftWins"}),
            61001
        )
        .unwrap_err()
        .0,
        409
    );
    r.result(
        code,
        a,
        &json!({"transcriptHash":hash,"verdict":"LeftWins"}),
        61001,
    )
    .unwrap();
    drop(r);
    let mut r = f.open(62000);
    assert_eq!(
        r.result(
            code,
            a,
            &json!({"transcriptHash":hash,"verdict":"RightWins"}),
            62000
        )
        .unwrap_err()
        .0,
        409
    );
    assert_eq!(
        r.result(
            code,
            b,
            &json!({"transcriptHash":hash,"verdict":"RightWins"}),
            62001
        )
        .unwrap()["resultState"],
        "different"
    );
}
#[test]
fn revoked_and_expired_grants_never_revive() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let a = host["token"].as_str().unwrap();
    let challenge = "A".repeat(43);
    let request = json!({"confirm":true,"side":1,"sessionChallenge":challenge});
    let first = r.issue_grant(code, a, &request, 1000).unwrap();
    r.revoke_grant(code, a, 1001).unwrap();
    drop(r);
    let mut r = f.open(2000);
    assert_eq!(
        r.join_mcp(
            code,
            &v(),
            first["grant"].as_str().unwrap(),
            &challenge,
            2000
        )
        .unwrap_err()
        .0,
        403
    );
    let second = r.issue_grant(code, a, &request, 2001).unwrap();
    drop(r);
    let mut r = f.open(122001);
    assert_eq!(
        r.join_mcp(
            code,
            &v(),
            second["grant"].as_str().unwrap(),
            &challenge,
            122001
        )
        .unwrap_err()
        .0,
        403
    );
}

#[test]
fn canonical_digit_corruption_of_clock_watermark_refuses_recovery() {
    let f = Fixture::new();
    let mut r = f.open(1000);
    r.create(&v(), 1000).unwrap();
    r.list(&v(), 2000).unwrap();
    let path = f.0.join("clock.json");
    let mut clock: Value = serde_json::from_slice(&fs::read(&path).unwrap()).unwrap();
    // A lower integer is still syntactically valid canonical JSON; retaining
    // the old checksum must fail closed even when now exceeds both values.
    if clock.get("record").is_some() {
        clock["record"]["wallHighWaterMs"] = json!(1500);
    } else {
        clock["wallHighWaterMs"] = json!(1500);
    }
    fs::write(&path, serde_json::to_vec(&clock).unwrap()).unwrap();
    assert_eq!(r.list(&v(), 3000).unwrap_err().0, 503);
    drop(r);
    assert!(Registry::recover(Arc::new(FileRoomStore::open(&f.0).unwrap()), 3000).is_err());
}

#[test]
fn durable_drain_gate_is_bound_to_retained_authority_and_not_persisted_flag() {
    use order_room_core::legacy::Failure;

    let fixture = Fixture::new();
    let mut authority = fixture.open(1000);
    let host = authority.create(&v(), 1000).unwrap();
    let room = host["state"]["code"].as_str().unwrap();
    let owner = host["token"].as_str().unwrap();
    authority.set_draining(true);
    assert_eq!(
        authority.maintenance_status(1000),
        json!({"draining":true,"retained":1,"waiting":1,"planning":0,"finished":0,
            "ready_for_restart":false})
    );
    // A replacement can report empty while the actual authority still retains
    // an acknowledged capability. Its gate cannot authorize a rollback.
    let mut wrong_authority = Registry::default();
    wrong_authority.set_draining(true);
    assert_eq!(
        wrong_authority.maintenance_status(1000)["ready_for_restart"],
        true
    );
    assert!(matches!(
        wrong_authority.get(room, owner, 1000),
        Err(Failure(404, _))
    ));
    assert_eq!(
        authority.get(room, owner, 1000).unwrap()["status"],
        "waiting"
    );
    drop(authority);

    // Reopening the exact durable store recovers the room, not an old in-memory
    // drain decision. Readiness must be checked on the current incarnation.
    let mut recovered = fixture.open(2000);
    assert_eq!(
        recovered.maintenance_status(2000),
        json!({"draining":false,"retained":1,"waiting":1,"planning":0,"finished":0,
            "ready_for_restart":false})
    );
    recovered.set_draining(true);
    assert_eq!(
        recovered.get(room, owner, 2000).unwrap()["status"],
        "waiting"
    );
    let expiry = 2000 + 30 * 60 * 1000;
    assert_eq!(
        recovered.maintenance_status(expiry - 1)["ready_for_restart"],
        false
    );
    assert_eq!(
        recovered.maintenance_status(expiry),
        json!({"draining":true,"retained":0,"waiting":0,"planning":0,"finished":0,
            "ready_for_restart":true})
    );
    assert!(matches!(
        recovered.create(&v(), expiry),
        Err(Failure(503, _))
    ));
    assert!(matches!(
        recovered.get(room, owner, expiry),
        Err(Failure(404, _))
    ));
    drop(recovered);
    // Expired operational rooms no longer hold the gate; history is preserved.
    let store = FileRoomStore::open(&fixture.0).unwrap();
    assert!(store.get(room).unwrap().is_some());
}
