#![cfg(unix)]
use order_room_core::storage::{
    validate_opaque_transition, FileRoomStore, OpaqueRoomRecord, StoreError, MAX_ACTIVE_BYTES,
    MAX_REPLAY_RECORD_BYTES,
};
use std::fs::{self, DirBuilder};
use std::os::unix::fs::{symlink, DirBuilderExt, PermissionsExt};
use std::path::PathBuf;
use std::sync::{
    atomic::{AtomicU64, Ordering},
    Arc, Barrier,
};

const KEY: &str = "A1B2C3D4E5";
const OTHER: &str = "ABCDE12345";
static FIXTURE: AtomicU64 = AtomicU64::new(0);
struct Directory(PathBuf);
impl Directory {
    fn new() -> Self {
        loop {
            let nonce = FIXTURE.fetch_add(1, Ordering::Relaxed);
            let path = std::env::temp_dir().join(format!(
                "order-room-store-test-{}-{nonce}",
                std::process::id()
            ));
            match DirBuilder::new().mode(0o700).create(&path) {
                Ok(()) => return Self(path),
                Err(e) if e.kind() == std::io::ErrorKind::AlreadyExists => continue,
                Err(e) => panic!("could not create fixture directory: {e}"),
            }
        }
    }
}
impl Drop for Directory {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn record(generation: u64, active: &[u8], phases: &[&[u8]]) -> OpaqueRoomRecord {
    OpaqueRoomRecord {
        generation,
        active: active.to_vec(),
        replay_prefix: phases.iter().map(|p| p.to_vec()).collect(),
    }
}

#[test]
fn creation_cas_and_restart_preserve_private_opaque_record_and_replay_prefix() {
    let directory = Directory::new();
    let initial = record(0, b"synthetic-private-active", &[]);
    let one = record(1, b"synthetic-next-active", &[b"phase-zero"]);
    let two = record(2, b"synthetic-final-active", &[b"phase-zero", b"phase-one"]);
    {
        let store = FileRoomStore::open(&directory.0).unwrap();
        assert!(store.get(KEY).unwrap().is_none());
        assert_eq!(
            store.compare_and_swap(KEY, Some(0), &initial),
            Err(StoreError::Conflict)
        );
        assert_eq!(
            store.compare_and_swap(KEY, None, &one),
            Err(StoreError::Conflict)
        );
        store.compare_and_swap(KEY, None, &initial).unwrap();
        assert_eq!(
            store.compare_and_swap(KEY, None, &initial),
            Err(StoreError::Conflict)
        );
        store.compare_and_swap(KEY, Some(0), &one).unwrap();
        assert_eq!(
            store.compare_and_swap(KEY, Some(0), &two),
            Err(StoreError::Conflict)
        );
        assert_eq!(
            store.compare_and_swap(KEY, Some(1), &record(2, b"different", &[])),
            Err(StoreError::Conflict)
        );
        assert_eq!(
            store.compare_and_swap(KEY, Some(1), &record(2, b"different", &[b"rewritten"])),
            Err(StoreError::Conflict)
        );
        assert!(store.get(KEY).unwrap().unwrap() == one);
        store.compare_and_swap(KEY, Some(1), &two).unwrap();
        assert_eq!(
            fs::metadata(directory.0.join(format!("{KEY}.json")))
                .unwrap()
                .permissions()
                .mode()
                & 0o777,
            0o600
        );
    }
    // A crash may leave an incomplete temp, which is not the committed path.
    fs::write(directory.0.join(format!(".{KEY}.crash.tmp")), b"incomplete").unwrap();
    let reopened = FileRoomStore::open(&directory.0).unwrap();
    assert!(reopened.get(KEY).unwrap().unwrap() == two);
    assert_eq!(
        reopened.compare_and_swap(KEY, Some(1), &record(2, b"stale", &[])),
        Err(StoreError::Conflict)
    );
    assert!(reopened.get(KEY).unwrap().unwrap() == two);
}

#[test]
fn corrupt_truncated_or_copied_record_is_not_overwritten() {
    let directory = Directory::new();
    let store = FileRoomStore::open(&directory.0).unwrap();
    let initial = record(0, b"fixture", &[b"completed"]);
    store.compare_and_swap(KEY, None, &initial).unwrap();
    let path = directory.0.join(format!("{KEY}.json"));
    let bytes = fs::read(&path).unwrap();
    fs::write(directory.0.join(format!("{OTHER}.json")), &bytes).unwrap();
    assert!(matches!(store.get(OTHER), Err(StoreError::Corrupt)));
    let mut damaged: serde_json::Value = serde_json::from_slice(&bytes).unwrap();
    damaged["record"]["generation"] = serde_json::json!(12);
    let damaged = serde_json::to_vec(&damaged).unwrap();
    fs::write(&path, &damaged).unwrap();
    assert!(matches!(store.get(KEY), Err(StoreError::Corrupt)));
    assert_eq!(
        store.compare_and_swap(KEY, Some(0), &record(1, b"no", &[b"completed"])),
        Err(StoreError::Corrupt)
    );
    assert_eq!(fs::read(&path).unwrap(), damaged);
    fs::write(&path, &bytes[..bytes.len() / 2]).unwrap();
    assert!(matches!(
        FileRoomStore::open(&directory.0).unwrap().get(KEY),
        Err(StoreError::Corrupt)
    ));
    assert_eq!(
        store.compare_and_swap(KEY, None, &initial),
        Err(StoreError::Corrupt)
    );
    assert_eq!(fs::read(&path).unwrap(), &bytes[..bytes.len() / 2]);
}

#[test]
fn same_instance_serializes_concurrent_writers() {
    let directory = Directory::new();
    let store = Arc::new(FileRoomStore::open(&directory.0).unwrap());
    store
        .compare_and_swap(KEY, None, &record(0, b"initial", &[]))
        .unwrap();
    let barrier = Arc::new(Barrier::new(2));
    let mut workers = Vec::new();
    for value in [b'a', b'b'] {
        let store = Arc::clone(&store);
        let barrier = Arc::clone(&barrier);
        workers.push(std::thread::spawn(move || {
            barrier.wait();
            (
                value,
                store.compare_and_swap(KEY, Some(0), &record(1, &[value], &[b"completed"])),
            )
        }));
    }
    let outcomes: Vec<_> = workers.into_iter().map(|w| w.join().unwrap()).collect();
    assert_eq!(outcomes.iter().filter(|(_, r)| r.is_ok()).count(), 1);
    assert_eq!(
        outcomes
            .iter()
            .filter(|(_, r)| *r == Err(StoreError::Conflict))
            .count(),
        1
    );
    let winner = outcomes.iter().find(|(_, r)| r.is_ok()).unwrap().0;
    let final_record = store.get(KEY).unwrap().unwrap();
    assert!(final_record == record(1, &[winner], &[b"completed"]));
}

#[test]
fn bounds_generation_key_and_symlink_are_fail_closed() {
    let directory = Directory::new();
    let store = FileRoomStore::open(&directory.0).unwrap();
    let initial = record(0, b"private fixture", &[]);
    for key in ["../escape", "a1b2c3d4e5", "A1B2C3D4E", "A1B2C3D4EX"] {
        assert!(matches!(store.get(key), Err(StoreError::Corrupt)));
        assert_eq!(
            store.compare_and_swap(key, None, &initial),
            Err(StoreError::Corrupt)
        );
    }
    assert_eq!(
        store.compare_and_swap(KEY, None, &record(0, &vec![0; MAX_ACTIVE_BYTES + 1], &[])),
        Err(StoreError::Capacity)
    );
    assert_eq!(
        store.compare_and_swap(
            KEY,
            None,
            &record(0, b"a", &[&vec![0; MAX_REPLAY_RECORD_BYTES + 1]])
        ),
        Err(StoreError::Capacity)
    );
    let maximum = record(u64::MAX, b"a", &[]);
    assert_eq!(
        validate_opaque_transition(Some(&maximum), Some(u64::MAX), &initial),
        Err(StoreError::Capacity)
    );
    assert!(store.get(KEY).unwrap().is_none());
    let target = directory.0.join("fixture-not-room");
    fs::write(&target, b"untouched").unwrap();
    symlink(&target, directory.0.join(format!("{KEY}.json"))).unwrap();
    assert!(matches!(store.get(KEY), Err(StoreError::Corrupt)));
    assert_eq!(
        store.compare_and_swap(KEY, None, &initial),
        Err(StoreError::Corrupt)
    );
    assert_eq!(fs::read(target).unwrap(), b"untouched");
    let public = directory.0.join("public");
    DirBuilder::new().mode(0o755).create(&public).unwrap();
    fs::set_permissions(&public, fs::Permissions::from_mode(0o755)).unwrap();
    assert!(matches!(
        FileRoomStore::open(&public),
        Err(StoreError::Unavailable)
    ));
}
