use order_room_core::{
    legacy::Registry,
    storage::{ArchiveConfig, FileRoomStore, OpaqueRoomRecord, StoreError},
};
use serde_json::{json, Value};
use std::{
    fs,
    path::PathBuf,
    sync::{
        atomic::{AtomicU64, Ordering},
        Arc,
    },
};
static SEQ: AtomicU64 = AtomicU64::new(0);
struct Fixture(PathBuf);
impl Fixture {
    fn new() -> Self {
        let p = std::env::temp_dir().join(format!(
            "order-archive-{}-{}",
            std::process::id(),
            SEQ.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&p).unwrap();
        fs::create_dir(p.join("cold-archive")).unwrap();
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            for path in [&p, &p.join("cold-archive")] {
                fs::set_permissions(path, fs::Permissions::from_mode(0o700)).unwrap();
            }
        }
        Self(p)
    }
    fn store(&self, count: usize, bytes: u64) -> Arc<FileRoomStore> {
        Arc::new(
            FileRoomStore::open_with_archive(
                &self.0,
                ArchiveConfig {
                    max_records: count,
                    max_bytes: bytes,
                },
            )
            .unwrap(),
        )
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
fn expired_completed_room_moves_exact_record_preserving_replay_and_never_rejoins() {
    let f = Fixture::new();
    let store = f.store(8, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let a = host["token"].as_str().unwrap();
    let guest = r.join(code, &v(), 1000).unwrap();
    let b = guest["token"].as_str().unwrap();
    r.submit(code, a, &json!({"revision":2,"scenario":scene(-1)}), 1001)
        .unwrap();
    let finish = r
        .submit(code, b, &json!({"revision":2,"scenario":scene(1)}), 1002)
        .unwrap();
    let report = json!({"transcriptHash":finish["transcriptHash"],"verdict":"LeftWins"});
    r.result(code, a, &report, 1002).unwrap();
    r.result(code, b, &report, 1002).unwrap();
    let replay = store.get(code).unwrap().unwrap().replay_prefix;
    assert_eq!(r.archive_expired(1003, 8).unwrap()["archived"], 0);
    let original = fs::read(f.0.join(format!("{code}.json"))).unwrap();
    let late = 1002 + 31 * 60 * 1000;
    let recent = r.create(&v(), late).unwrap();
    let recent_code = recent["state"]["code"].as_str().unwrap();
    let report = r.archive_expired(late, 8).unwrap();
    assert_eq!(report["archived"], 1);
    assert_eq!(report["archiveRecords"], 1);
    assert_eq!(store.archived_replay(code).unwrap().unwrap(), replay);
    assert_eq!(
        fs::read(f.0.join("cold-archive").join(format!("{code}.json"))).unwrap(),
        original
    );
    assert!(!f.0.join(format!("{code}.json")).exists());
    assert_eq!(r.get(code, a, late).unwrap_err().0, 404);
    assert_eq!(
        r.get(recent_code, recent["token"].as_str().unwrap(), late)
            .unwrap()["status"],
        "waiting"
    );
    let replacement = OpaqueRoomRecord {
        generation: 0,
        active: b"synthetic".to_vec(),
        replay_prefix: vec![],
    };
    assert_eq!(
        store.compare_and_swap(code, None, &replacement),
        Err(StoreError::Conflict)
    );
    drop(r);
    drop(store);
    assert!(FileRoomStore::open(&f.0).is_err());
    let store = f.store(8, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), late).unwrap();
    assert_eq!(store.archive_summary().unwrap().records, 1);
    assert_eq!(store.archived_replay(code).unwrap().unwrap(), replay);
    let archived = r.archived_result(code).unwrap();
    assert_eq!(archived["transcriptHash"], finish["transcriptHash"]);
    assert_eq!(archived["resultState"], "agreed");
    assert_eq!(archived["result"], "LeftWins");
    assert_eq!(archived["serverAuthoritative"], false);
    for key in ["token", "seats", "hand", "hands", "grant", "blue", "amber"] {
        assert!(archived.get(key).is_none());
    }
    assert_eq!(r.get(code, a, late).unwrap_err().0, 404);
    assert!(r.create(&v(), late).is_ok());
    assert!(finish["transcriptHash"].as_str().unwrap().len() > 0);
}
#[test]
fn budget_refusal_moves_nothing_and_existing_archive_never_overwrites() {
    let f = Fixture::new();
    let store = f.store(1, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let a = r.create(&v(), 1000).unwrap();
    let b = r.create(&v(), 1000).unwrap();
    let late = 1000 + 31 * 60 * 1000;
    assert_eq!(r.archive_expired(late, 2).unwrap_err().0, 503);
    assert_eq!(store.archive_summary().unwrap().records, 0);
    assert_eq!(r.archive_expired(late, 1).unwrap()["archived"], 1);
    assert_eq!(r.archive_expired(late, 1).unwrap_err().0, 503);
    assert_eq!(store.archive_summary().unwrap().records, 1);
    let retained = [a, b]
        .iter()
        .filter(|x| {
            store
                .get(x["state"]["code"].as_str().unwrap())
                .unwrap()
                .is_some()
        })
        .count();
    assert_eq!(retained, 1);
}
#[test]
fn corrupt_archive_or_missing_identity_refuses_recovery() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let late = 1000 + 31 * 60 * 1000;
    r.archive_expired(late, 2).unwrap();
    drop(r);
    drop(store);
    let target = f.0.join("cold-archive").join(format!("{code}.json"));
    let original = fs::read(&target).unwrap();
    fs::write(&target, b"corrupt").unwrap();
    assert!(FileRoomStore::open_with_archive(
        &f.0,
        ArchiveConfig {
            max_records: 4,
            max_bytes: 16 * 1024 * 1024
        }
    )
    .is_err());
    fs::write(&target, original).unwrap();
    fs::remove_file(f.0.join("cold-archive").join("identity.json")).unwrap();
    assert!(FileRoomStore::open_with_archive(
        &f.0,
        ArchiveConfig {
            max_records: 4,
            max_bytes: 16 * 1024 * 1024
        }
    )
    .is_err());
    assert!(FileRoomStore::open(&f.0).is_err());
}

#[test]
fn live_archive_identity_loss_blocks_new_room_admission() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    fs::remove_file(f.0.join("cold-archive").join("identity.json")).unwrap();
    assert_eq!(r.create(&v(), 1000).unwrap_err().0, 503);
    assert!(Registry::recover(store, 1000).is_err());
}

#[test]
fn byte_budget_refuses_before_moving_a_room() {
    let f = Fixture::new();
    let store = f.store(8, 1);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let path = f.0.join(format!("{code}.json"));
    let original = fs::read(&path).unwrap();
    assert_eq!(
        r.archive_expired(1000 + 31 * 60 * 1000, 1).unwrap_err().0,
        503
    );
    assert_eq!(fs::read(&path).unwrap(), original);
    assert_eq!(store.archive_summary().unwrap().records, 0);
}

#[test]
fn default_store_does_not_enable_archive_or_change_retention() {
    let f = Fixture::new();
    // This is a newly created synthetic empty directory, not actual room data.
    fs::remove_dir(f.0.join("cold-archive")).unwrap();
    let store = Arc::new(FileRoomStore::open(&f.0).unwrap());
    assert!(!store.archive_enabled());
    let mut r = Registry::recover(store, 1000).unwrap();
    assert_eq!(r.archive_expired(1000, 1).unwrap_err().0, 409);
}

#[test]
fn archived_only_store_requires_existing_clock_watermark() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    r.create(&v(), 1000).unwrap();
    let late = 1000 + 31 * 60 * 1000;
    assert_eq!(r.archive_expired(late, 4).unwrap()["archived"], 1);
    drop(r);
    drop(store);
    fs::remove_file(f.0.join("clock.json")).unwrap();
    let store = f.store(4, 16 * 1024 * 1024);
    assert!(Registry::recover(store, late).is_err());
}
#[test]
fn missing_archived_record_cannot_release_reserved_identity() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let late = 1000 + 31 * 60 * 1000;
    r.archive_expired(late, 4).unwrap();
    drop(r);
    drop(store);
    fs::remove_file(f.0.join("cold-archive").join(format!("{code}.json"))).unwrap();
    assert!(FileRoomStore::open_with_archive(
        &f.0,
        ArchiveConfig {
            max_records: 4,
            max_bytes: 16 * 1024 * 1024
        }
    )
    .is_err());
    assert!(FileRoomStore::open(&f.0).is_err());
}
#[test]
fn restart_finishes_only_exact_pre_reserved_archive_move() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let late = 1000 + 31 * 60 * 1000;
    r.archive_expired(late, 4).unwrap();
    drop(r);
    drop(store);
    let active = f.0.join(format!("{code}.json"));
    let cold = f.0.join("cold-archive").join(format!("{code}.json"));
    let exact = fs::read(&cold).unwrap();
    // Synthetic crash shape: durable reservation exists, exact source still
    // present, destination absent. Recovery may finish that prior authorized move.
    fs::rename(&cold, &active).unwrap();
    let store = f.store(4, 16 * 1024 * 1024);
    assert_eq!(store.archive_summary().unwrap().records, 1);
    assert_eq!(fs::read(cold).unwrap(), exact);
    assert!(!active.exists());
    assert!(Registry::recover(store, late).is_ok());
}

#[test]
fn pending_move_with_changed_source_refuses_without_discard() {
    let f = Fixture::new();
    let store = f.store(4, 16 * 1024 * 1024);
    let mut r = Registry::recover(store.clone(), 1000).unwrap();
    let host = r.create(&v(), 1000).unwrap();
    let code = host["state"]["code"].as_str().unwrap();
    let late = 1000 + 31 * 60 * 1000;
    r.archive_expired(late, 4).unwrap();
    drop(r);
    drop(store);
    let active = f.0.join(format!("{code}.json"));
    let cold = f.0.join("cold-archive").join(format!("{code}.json"));
    fs::rename(&cold, &active).unwrap();
    fs::write(&active, b"changed synthetic record").unwrap();
    assert!(FileRoomStore::open_with_archive(
        &f.0,
        ArchiveConfig {
            max_records: 4,
            max_bytes: 16 * 1024 * 1024
        }
    )
    .is_err());
    assert_eq!(fs::read(active).unwrap(), b"changed synthetic record");
    assert!(!cold.exists());
}
