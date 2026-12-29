//! Persistence boundary for future protocol 3; no production provider installed.
//! Storage revisions are independent from client-facing planning revisions:
//! peer reports, touch and grant metadata may change without advancing a turn.
use crate::Room;
mod archive;
pub use archive::{ArchiveConfig, ArchiveSummary};
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct StoredRoom {
    pub generation: u64,
    pub room: Room,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum StoreError {
    Conflict,
    Unavailable,
    Capacity,
    Corrupt,
}
pub trait RoomRepository {
    type Key;
    /// Read exactly one versioned room record using a stable key.
    fn get(&self, key: &Self::Key) -> Result<Option<StoredRoom>, StoreError>;
    /// Commit complete next room state *and* its completed replay prefix in
    /// one durable transaction, comparing generation independently of revision.
    /// Never acknowledge success before durability; do not overwrite if the
    /// expected generation differs, or create if Some(expected) is supplied.
    fn compare_and_swap(
        &self,
        key: &Self::Key,
        expected: Option<u64>,
        next: StoredRoom,
    ) -> Result<(), StoreError>;
}

// Local opaque persistence, separate from the room and HTTP contracts. No
// credential or player-supplied path is interpreted by this layer.
use base64::{engine::general_purpose::STANDARD, Engine as _};
use serde_json::{json, Value};
use sha2::{Digest, Sha256};
use std::fs::{self, File, OpenOptions};
use std::io::{self, Read, Write};
use std::path::{Path, PathBuf};
use std::sync::{
    atomic::{AtomicU64, Ordering},
    Mutex,
};

pub const RECORD_SCHEMA: u16 = 1;
pub const MAX_ACTIVE_BYTES: usize = 1024 * 1024;
pub const MAX_REPLAY_RECORD_BYTES: usize = 384 * 1024;
pub const MAX_REPLAY_RECORDS: usize = crate::MAX_PHASES + 1;
pub const MAX_REPLAY_BYTES: usize = crate::MAX_HISTORY_BYTES + MAX_REPLAY_RECORD_BYTES;
const MAX_FILE_BYTES: usize = 8 * 1024 * 1024;
static TEMP_SEQUENCE: AtomicU64 = AtomicU64::new(0);

/// Already-canonical bytes from the trusted owner/room adapter, never strictly
/// interpreted as JSON game state here. The prefix contains completed replay
/// phase records in order, and may grow but never replace or truncate them.
/// Deliberately not Debug or Serialize: active bytes may contain private hands
/// and hashed seat authority. The opaque envelope is not a public wire view.
#[derive(Clone, Eq, PartialEq)]
pub struct OpaqueRoomRecord {
    pub generation: u64,
    pub active: Vec<u8>,
    pub replay_prefix: Vec<Vec<u8>>,
}

fn valid_key(key: &str) -> bool {
    key.len() == 10
        && key
            .bytes()
            .all(|b| b.is_ascii_digit() || (b'A'..=b'F').contains(&b))
}

fn validate_record(record: &OpaqueRoomRecord) -> Result<(), StoreError> {
    if record.active.is_empty()
        || record.active.len() > MAX_ACTIVE_BYTES
        || record.replay_prefix.len() > MAX_REPLAY_RECORDS
    {
        return Err(StoreError::Capacity);
    }
    let mut total = 0usize;
    for phase in &record.replay_prefix {
        if phase.is_empty() || phase.len() > MAX_REPLAY_RECORD_BYTES {
            return Err(StoreError::Capacity);
        }
        total = total.checked_add(phase.len()).ok_or(StoreError::Capacity)?;
        if total > MAX_REPLAY_BYTES {
            return Err(StoreError::Capacity);
        }
    }
    Ok(())
}

/// Pure transition validation: a creation starts at generation zero; each
/// successful subsequent transition increments it exactly once regardless of
/// game revision. Existing completed replay records are immutable.
pub fn validate_opaque_transition(
    current: Option<&OpaqueRoomRecord>,
    expected: Option<u64>,
    next: &OpaqueRoomRecord,
) -> Result<(), StoreError> {
    validate_record(next)?;
    if let Some(record) = current {
        validate_record(record)?;
    }
    match (current, expected) {
        (None, None) if next.generation == 0 => Ok(()),
        (Some(existing), Some(generation)) if existing.generation == generation => {
            if next.generation != generation.checked_add(1).ok_or(StoreError::Capacity)?
                || !next.replay_prefix.starts_with(&existing.replay_prefix)
            {
                return Err(StoreError::Conflict);
            }
            Ok(())
        }
        _ => Err(StoreError::Conflict),
    }
}

fn encode_record(key: &str, record: &OpaqueRoomRecord) -> Result<Vec<u8>, StoreError> {
    validate_record(record)?;
    let replay: Vec<String> = record
        .replay_prefix
        .iter()
        .map(|p| STANDARD.encode(p))
        .collect();
    let body = json!({"schema": RECORD_SCHEMA, "key": key, "generation": record.generation,
                     "active": STANDARD.encode(&record.active), "replay_prefix": replay});
    let body_bytes = serde_json::to_vec(&body).map_err(|_| StoreError::Corrupt)?;
    let checksum = STANDARD.encode(Sha256::digest(&body_bytes));
    let bytes = serde_json::to_vec(&json!({"record": body, "sha256": checksum}))
        .map_err(|_| StoreError::Corrupt)?;
    if bytes.len() > MAX_FILE_BYTES {
        return Err(StoreError::Capacity);
    }
    Ok(bytes)
}

fn decode_record(key: &str, bytes: &[u8]) -> Result<OpaqueRoomRecord, StoreError> {
    if bytes.is_empty() || bytes.len() > MAX_FILE_BYTES {
        return Err(StoreError::Corrupt);
    }
    let envelope: Value = serde_json::from_slice(bytes).map_err(|_| StoreError::Corrupt)?;
    let body = envelope.get("record").ok_or(StoreError::Corrupt)?;
    if body.get("schema").and_then(Value::as_u64) != Some(RECORD_SCHEMA.into())
        || body.get("key").and_then(Value::as_str) != Some(key)
    {
        return Err(StoreError::Corrupt);
    }
    let generation = body
        .get("generation")
        .and_then(Value::as_u64)
        .ok_or(StoreError::Corrupt)?;
    let active = STANDARD
        .decode(
            body.get("active")
                .and_then(Value::as_str)
                .ok_or(StoreError::Corrupt)?,
        )
        .map_err(|_| StoreError::Corrupt)?;
    let rows = body
        .get("replay_prefix")
        .and_then(Value::as_array)
        .ok_or(StoreError::Corrupt)?;
    if rows.len() > MAX_REPLAY_RECORDS {
        return Err(StoreError::Corrupt);
    }
    let mut replay_prefix = Vec::with_capacity(rows.len());
    for row in rows {
        replay_prefix.push(
            STANDARD
                .decode(row.as_str().ok_or(StoreError::Corrupt)?)
                .map_err(|_| StoreError::Corrupt)?,
        );
    }
    let record = OpaqueRoomRecord {
        generation,
        active,
        replay_prefix,
    };
    // Exact canonical re-encoding verifies checksum and schema together. Also
    // rejects duplicate/unknown fields, noncanonical base64 and trailing bytes.
    // A checksum detects accidental corruption; it is NOT an auth signature.
    if encode_record(key, &record)
        .map_err(|_| StoreError::Corrupt)?
        .as_slice()
        != bytes
    {
        return Err(StoreError::Corrupt);
    }
    Ok(record)
}

/// One live instance per operator-owned directory, shared through Arc within
/// one process. No cross-process locking or untrusted directory writers are
/// supported. Do not mount this directory into an untrusted process, serve
/// files publicly, or log opaque bytes. `open` expects a pre-created private
/// local directory. Rename plus directory fsync require a filesystem offering
/// those durability semantics (a local Unix filesystem); unsupported fsync
/// fails without acknowledging a successful transaction.
pub struct FileRoomStore {
    directory: PathBuf,
    serial: Mutex<()>,
    archive: Option<archive::ArchiveState>,
}
impl FileRoomStore {
    pub fn open(directory: impl AsRef<Path>) -> Result<Self, StoreError> {
        let store = Self::open_private(directory)?;
        if Self::archive_markers_present(&store.directory)? {
            return Err(StoreError::Unavailable);
        }
        Ok(store)
    }
    fn open_private(directory: impl AsRef<Path>) -> Result<Self, StoreError> {
        let directory = directory.as_ref();
        let meta = fs::symlink_metadata(directory).map_err(|_| StoreError::Unavailable)?;
        if !meta.file_type().is_dir() {
            return Err(StoreError::Unavailable);
        }
        #[cfg(unix)]
        {
            use std::os::unix::fs::PermissionsExt;
            if meta.permissions().mode() & 0o077 != 0 {
                return Err(StoreError::Unavailable);
            }
        }
        let directory = fs::canonicalize(directory).map_err(|_| StoreError::Unavailable)?;
        // Preflight directory fsync before any state can be written.
        File::open(&directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)?;
        Ok(Self {
            directory,
            serial: Mutex::new(()),
            archive: None,
        })
    }
    fn destination(&self, key: &str) -> Result<PathBuf, StoreError> {
        if !valid_key(key) {
            return Err(StoreError::Corrupt);
        }
        Ok(self.directory.join(format!("{key}.json")))
    }
    fn read_record(&self, key: &str, path: &Path) -> Result<Option<OpaqueRoomRecord>, StoreError> {
        match fs::symlink_metadata(path) {
            Ok(meta) if !meta.file_type().is_file() || meta.len() > MAX_FILE_BYTES as u64 => {
                return Err(StoreError::Corrupt)
            }
            Ok(_) => {}
            Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(None),
            Err(_) => return Err(StoreError::Unavailable),
        }
        let mut bytes = Vec::new();
        let file = File::open(path).map_err(|_| StoreError::Unavailable)?;
        file.take(MAX_FILE_BYTES as u64 + 1)
            .read_to_end(&mut bytes)
            .map_err(|_| StoreError::Unavailable)?;
        decode_record(key, &bytes).map(Some)
    }
    /// List retained room identities with a hard admission inventory bound.
    /// The private directory is exclusive to this store; incomplete temp files
    /// from a crash are ignored, never treated as rooms or silently deleted.
    pub fn keys(&self, limit: usize) -> Result<Vec<String>, StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        if let Some(archive) = &self.archive {
            archive.verify_index()?;
        }
        let mut keys = Vec::new();
        let mut scanned = 0usize;
        for ent in fs::read_dir(&self.directory).map_err(|_| StoreError::Unavailable)? {
            scanned += 1;
            if scanned > limit.saturating_mul(2) {
                return Err(StoreError::Capacity);
            }
            let ent = ent.map_err(|_| StoreError::Unavailable)?;
            let name = ent.file_name();
            let name = name.to_str().ok_or(StoreError::Corrupt)?;
            if self.is_archive_metadata(name) {
                continue;
            }
            if name == "clock.json" {
                if !ent
                    .file_type()
                    .map_err(|_| StoreError::Unavailable)?
                    .is_file()
                {
                    return Err(StoreError::Corrupt);
                }
                continue;
            }
            if let Some(key) = name.strip_suffix(".json") {
                if !valid_key(key)
                    || !ent
                        .file_type()
                        .map_err(|_| StoreError::Unavailable)?
                        .is_file()
                {
                    return Err(StoreError::Corrupt);
                }
                if let Some(archive) = &self.archive {
                    if archive.contains(key)? {
                        return Err(StoreError::Corrupt);
                    }
                }
                keys.push(key.to_owned());
                if keys.len() > limit {
                    return Err(StoreError::Capacity);
                }
            } else if !(name.starts_with('.') && name.ends_with(".tmp")) {
                return Err(StoreError::Corrupt);
            }
        }
        keys.sort();
        Ok(keys)
    }
    /// Persist the maximum wall sample before a room is exposed or expired.
    /// A restart with a regressed clock must fail closed instead of reviving
    /// previously expired room identities. This metadata may advance even
    /// if a later room transition fails; it never creates, edits or deletes a room.
    pub fn advance_time(&self, now: u64, require_existing: bool) -> Result<(), StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        let destination = self.directory.join("clock.json");
        let encode = |n: u64| {
            let record = json!({"schema":1,"wallHighWaterMs":n});
            let body = serde_json::to_vec(&record).map_err(|_| StoreError::Corrupt)?;
            let checksum = STANDARD.encode(Sha256::digest(&body));
            serde_json::to_vec(&json!({"record":record,"sha256":checksum}))
                .map_err(|_| StoreError::Corrupt)
        };
        match fs::symlink_metadata(&destination) {
            Ok(meta) => {
                if !meta.file_type().is_file() || meta.len() > 256 {
                    return Err(StoreError::Corrupt);
                }
                let bytes = fs::read(&destination).map_err(|_| StoreError::Unavailable)?;
                let value: Value =
                    serde_json::from_slice(&bytes).map_err(|_| StoreError::Corrupt)?;
                let previous = value["record"]["wallHighWaterMs"]
                    .as_u64()
                    .ok_or(StoreError::Corrupt)?;
                // Checksum plus exact encoding covers canonical digit changes,
                // wrong schema and unexpected fields, not just malformed JSON.
                if encode(previous)? != bytes {
                    return Err(StoreError::Corrupt);
                }
                if now < previous {
                    return Err(StoreError::Conflict);
                }
                if now == previous {
                    return Ok(());
                }
            }
            Err(e) if e.kind() == io::ErrorKind::NotFound && !require_existing => (),
            Err(_) => return Err(StoreError::Unavailable),
        }
        let bytes = encode(now)?;
        let (temp, mut file) = self.temporary("clock")?;
        let written = file.write_all(&bytes).and_then(|_| file.sync_all());
        drop(file);
        if written.is_err() {
            let _ = fs::remove_file(&temp);
            return Err(StoreError::Unavailable);
        }
        if fs::rename(&temp, &destination).is_err() {
            let _ = fs::remove_file(&temp);
            return Err(StoreError::Unavailable);
        }
        File::open(&self.directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)
    }
    pub fn get(&self, key: &str) -> Result<Option<OpaqueRoomRecord>, StoreError> {
        let path = self.destination(key)?;
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        self.read_record(key, &path)
    }
    fn temporary(&self, key: &str) -> Result<(PathBuf, File), StoreError> {
        for _ in 0..64 {
            let nonce = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
            let path = self
                .directory
                .join(format!(".{key}.{}.{}.tmp", std::process::id(), nonce));
            let mut opts = OpenOptions::new();
            opts.write(true).create_new(true);
            #[cfg(unix)]
            {
                use std::os::unix::fs::OpenOptionsExt;
                opts.mode(0o600);
            }
            match opts.open(&path) {
                Ok(file) => return Ok((path, file)),
                Err(e) if e.kind() == io::ErrorKind::AlreadyExists => continue,
                Err(_) => return Err(StoreError::Unavailable),
            }
        }
        Err(StoreError::Unavailable)
    }
    /// Acknowledge only after file and directory fsync. Unavailable after a
    /// successful rename means UNKNOWN durable outcome: read back by key and
    /// generation before retrying. Never overwrite an unreadable/corrupt record.
    pub fn compare_and_swap(
        &self,
        key: &str,
        expected: Option<u64>,
        next: &OpaqueRoomRecord,
    ) -> Result<(), StoreError> {
        let destination = self.destination(key)?;
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        if let Some(archive) = &self.archive {
            archive.verify_index()?;
            if archive.contains(key)? {
                return Err(StoreError::Conflict);
            }
        }
        let current = self.read_record(key, &destination)?;
        validate_opaque_transition(current.as_ref(), expected, next)?;
        let bytes = encode_record(key, next)?;
        let (temporary, mut file) = self.temporary(key)?;
        let write_result = file.write_all(&bytes).and_then(|_| file.sync_all());
        drop(file);
        if write_result.is_err() {
            let _ = fs::remove_file(&temporary);
            return Err(StoreError::Unavailable);
        }
        if fs::rename(&temporary, &destination).is_err() {
            let _ = fs::remove_file(&temporary);
            return Err(StoreError::Unavailable);
        }
        File::open(&self.directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)?;
        Ok(())
    }
}
