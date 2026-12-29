//! Optional cold archive: private, bounded, non-destructive and same-filesystem.
//! Only the room registry may move a validated expired record. No public room
//! route consults archive bytes, and replay readback excludes active authority.
use super::*;
use rand::{rngs::OsRng, RngCore};
mod index;
use index::{Index, Indexed};
const DIR: &str = "cold-archive";
const ROOT_MARKER: &str = "archive-enabled.json";
const ID_MARKER: &str = "identity.json";
const MAX_IDENTITY_BYTES: u64 = 256;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct ArchiveConfig {
    pub max_records: usize,
    pub max_bytes: u64,
}
#[derive(Clone, Copy, Debug, Default, Eq, PartialEq)]
pub struct ArchiveSummary {
    pub records: usize,
    pub bytes: u64,
}
pub(super) struct ArchiveState {
    directory: PathBuf,
    config: ArchiveConfig,
    root_marker: PathBuf,
    identity: [u8; 32],
    index: Mutex<Index>,
}
fn identity_bytes(id: &[u8; 32]) -> Result<Vec<u8>, StoreError> {
    let record = json!({"schema":1,"archiveId":STANDARD.encode(id)});
    let body = serde_json::to_vec(&record).map_err(|_| StoreError::Corrupt)?;
    serde_json::to_vec(&json!({"record":record,"sha256":STANDARD.encode(Sha256::digest(&body))}))
        .map_err(|_| StoreError::Corrupt)
}
fn read_identity(path: &Path) -> Result<Option<[u8; 32]>, StoreError> {
    match fs::symlink_metadata(path) {
        Ok(meta) => {
            if !meta.file_type().is_file() || meta.len() > MAX_IDENTITY_BYTES {
                return Err(StoreError::Corrupt);
            }
        }
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(_) => return Err(StoreError::Unavailable),
    }
    let bytes = fs::read(path).map_err(|_| StoreError::Unavailable)?;
    let v: Value = serde_json::from_slice(&bytes).map_err(|_| StoreError::Corrupt)?;
    let id: [u8; 32] = STANDARD
        .decode(
            v["record"]["archiveId"]
                .as_str()
                .ok_or(StoreError::Corrupt)?,
        )
        .map_err(|_| StoreError::Corrupt)?
        .try_into()
        .map_err(|_| StoreError::Corrupt)?;
    if identity_bytes(&id)? != bytes {
        return Err(StoreError::Corrupt);
    }
    Ok(Some(id))
}
fn write_identity(path: &Path, id: &[u8; 32]) -> Result<(), StoreError> {
    let mut opts = OpenOptions::new();
    opts.write(true).create_new(true);
    #[cfg(unix)]
    {
        use std::os::unix::fs::OpenOptionsExt;
        opts.mode(0o600);
    }
    let mut file = opts.open(path).map_err(|_| StoreError::Unavailable)?;
    file.write_all(&identity_bytes(id)?)
        .and_then(|_| file.sync_all())
        .map_err(|_| StoreError::Unavailable)?;
    File::open(path.parent().ok_or(StoreError::Corrupt)?)
        .and_then(|f| f.sync_all())
        .map_err(|_| StoreError::Unavailable)
}
fn exists(path: &Path) -> Result<bool, StoreError> {
    match fs::symlink_metadata(path) {
        Ok(_) => Ok(true),
        Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(false),
        Err(_) => Err(StoreError::Unavailable),
    }
}
impl ArchiveState {
    fn open(root: &Path, config: ArchiveConfig) -> Result<Self, StoreError> {
        if config.max_records == 0
            || config.max_records > index::MAX_INDEX_RECORDS
            || config.max_bytes == 0
        {
            return Err(StoreError::Capacity);
        }
        let directory = root.join(DIR);
        let meta = fs::symlink_metadata(&directory).map_err(|_| StoreError::Unavailable)?;
        if !meta.file_type().is_dir() {
            return Err(StoreError::Corrupt);
        }
        #[cfg(unix)]
        {
            use std::os::unix::fs::{MetadataExt, PermissionsExt};
            let root_meta = fs::metadata(root).map_err(|_| StoreError::Unavailable)?;
            if meta.permissions().mode() & 0o077 != 0
                || meta.dev() != root_meta.dev()
                || meta.uid() != root_meta.uid()
            {
                return Err(StoreError::Unavailable);
            }
        }
        #[cfg(not(unix))]
        {
            return Err(StoreError::Unavailable);
        }
        File::open(&directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)?;
        let root_marker = root.join(ROOT_MARKER);
        let archive_marker = directory.join(ID_MARKER);
        let (identity, fresh) = match (
            read_identity(&root_marker)?,
            read_identity(&archive_marker)?,
        ) {
            (Some(a), Some(b)) if a == b => (a, false),
            (None, None) => {
                if exists(&root.join(index::INDEX_NAME))? {
                    return Err(StoreError::Corrupt);
                }
                if fs::read_dir(&directory)
                    .map_err(|_| StoreError::Unavailable)?
                    .next()
                    .is_some()
                {
                    return Err(StoreError::Corrupt);
                }
                let mut id = [0u8; 32];
                OsRng
                    .try_fill_bytes(&mut id)
                    .map_err(|_| StoreError::Unavailable)?;
                // A crash between marker writes leaves a fail-closed unmatched
                // identity; never invent a replacement or reuse archive IDs.
                write_identity(&archive_marker, &id)?;
                write_identity(&root_marker, &id)?;
                (id, true)
            }
            _ => return Err(StoreError::Corrupt),
        };
        let stored_index = match index::read(root, &identity, config)? {
            Some(index) if !fresh => index,
            None if fresh => {
                let empty = Index::new();
                index::write(root, &identity, &empty)?;
                empty
            }
            _ => return Err(StoreError::Corrupt),
        };
        let state = Self {
            directory,
            config,
            root_marker,
            identity,
            index: Mutex::new(stored_index),
        };
        state.finish_reserved_moves(root)?;
        state.summary(true)?;
        Ok(state)
    }
    pub(super) fn verify_identity(&self) -> Result<(), StoreError> {
        let meta = fs::symlink_metadata(&self.directory).map_err(|_| StoreError::Unavailable)?;
        if !meta.file_type().is_dir() {
            return Err(StoreError::Corrupt);
        }
        #[cfg(unix)]
        {
            use std::os::unix::fs::{MetadataExt, PermissionsExt};
            let root = fs::metadata(self.root_marker.parent().ok_or(StoreError::Corrupt)?)
                .map_err(|_| StoreError::Unavailable)?;
            if meta.permissions().mode() & 0o077 != 0
                || meta.dev() != root.dev()
                || meta.uid() != root.uid()
            {
                return Err(StoreError::Unavailable);
            }
        }
        if read_identity(&self.root_marker)? != Some(self.identity)
            || read_identity(&self.directory.join(ID_MARKER))? != Some(self.identity)
        {
            return Err(StoreError::Corrupt);
        }
        Ok(())
    }
    pub(super) fn verify_index(&self) -> Result<(), StoreError> {
        self.verify_identity()?;
        let root = self.root_marker.parent().ok_or(StoreError::Corrupt)?;
        let stored = index::read(root, &self.identity, self.config)?.ok_or(StoreError::Corrupt)?;
        if stored != *self.index.lock().map_err(|_| StoreError::Unavailable)? {
            return Err(StoreError::Corrupt);
        }
        Ok(())
    }
    fn exact_record(path: &Path, key: &str, want: &Indexed) -> Result<bool, StoreError> {
        match fs::symlink_metadata(path) {
            Ok(m) if m.file_type().is_file() && m.len() == want.bytes => (),
            Ok(_) => return Err(StoreError::Corrupt),
            Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(false),
            Err(_) => return Err(StoreError::Unavailable),
        }
        let bytes = fs::read(path).map_err(|_| StoreError::Unavailable)?;
        if Indexed::from_bytes(&bytes) != *want {
            return Err(StoreError::Corrupt);
        }
        decode_record(key, &bytes)?;
        Ok(true)
    }
    /// The durable index is written before moving a validated expired record.
    /// On reopen, finish only that exact prior reservation if the source is
    /// unchanged and destination is absent. Never overwrite, delete duplicates,
    /// guess state, or release a lost key identity.
    fn finish_reserved_moves(&self, root: &Path) -> Result<(), StoreError> {
        self.verify_index()?;
        let index = self.index.lock().map_err(|_| StoreError::Unavailable)?;
        for (key, want) in index.iter() {
            let source = root.join(format!("{key}.json"));
            let dest = self.destination(key)?;
            let has_source = Self::exact_record(&source, key, want)?;
            let has_dest = Self::exact_record(&dest, key, want)?;
            match (has_source, has_dest) {
                (false, true) => (),
                (true, false) => {
                    fs::rename(&source, &dest).map_err(|_| StoreError::Unavailable)?;
                    File::open(&self.directory)
                        .and_then(|f| f.sync_all())
                        .map_err(|_| StoreError::Unavailable)?;
                    File::open(root)
                        .and_then(|f| f.sync_all())
                        .map_err(|_| StoreError::Unavailable)?;
                    if exists(&source)? || !Self::exact_record(&dest, key, want)? {
                        return Err(StoreError::Corrupt);
                    }
                }
                _ => return Err(StoreError::Corrupt),
            }
        }
        Ok(())
    }
    pub(super) fn destination(&self, key: &str) -> Result<PathBuf, StoreError> {
        if !valid_key(key) {
            return Err(StoreError::Corrupt);
        }
        Ok(self.directory.join(format!("{key}.json")))
    }
    pub(super) fn contains(&self, key: &str) -> Result<bool, StoreError> {
        self.verify_identity()?;
        let path = self.destination(key)?;
        let index = self.index.lock().map_err(|_| StoreError::Unavailable)?;
        let reserved = index.get(key);
        match (reserved, fs::symlink_metadata(path)) {
            (Some(want), Ok(m)) if m.file_type().is_file() && m.len() == want.bytes => Ok(true),
            (None, Err(e)) if e.kind() == io::ErrorKind::NotFound => Ok(false),
            (_, Err(e)) if e.kind() != io::ErrorKind::NotFound => Err(StoreError::Unavailable),
            _ => Err(StoreError::Corrupt),
        }
    }
    fn summary(&self, verify: bool) -> Result<ArchiveSummary, StoreError> {
        self.verify_index()?;
        let index = self.index.lock().map_err(|_| StoreError::Unavailable)?;
        let mut summary = ArchiveSummary::default();
        let mut marker = false;
        for e in fs::read_dir(&self.directory).map_err(|_| StoreError::Unavailable)? {
            let e = e.map_err(|_| StoreError::Unavailable)?;
            let name = e.file_name();
            let name = name.to_str().ok_or(StoreError::Corrupt)?;
            if name == ID_MARKER {
                if read_identity(&e.path())?.is_none() {
                    return Err(StoreError::Corrupt);
                }
                marker = true;
                continue;
            }
            let key = name
                .strip_suffix(".json")
                .filter(|k| valid_key(k))
                .ok_or(StoreError::Corrupt)?;
            let meta = fs::symlink_metadata(e.path()).map_err(|_| StoreError::Unavailable)?;
            let want = index.get(key).ok_or(StoreError::Corrupt)?;
            if !meta.file_type().is_file()
                || meta.len() != want.bytes
                || meta.len() > MAX_FILE_BYTES as u64
            {
                return Err(StoreError::Corrupt);
            }
            summary.records = summary.records.checked_add(1).ok_or(StoreError::Capacity)?;
            summary.bytes = summary
                .bytes
                .checked_add(meta.len())
                .ok_or(StoreError::Capacity)?;
            if summary.records > self.config.max_records || summary.bytes > self.config.max_bytes {
                return Err(StoreError::Capacity);
            }
            if verify {
                let bytes = fs::read(e.path()).map_err(|_| StoreError::Unavailable)?;
                if Indexed::from_bytes(&bytes) != *want {
                    return Err(StoreError::Corrupt);
                }
                decode_record(key, &bytes)?;
            }
        }
        if !marker || summary.records != index.len() {
            return Err(StoreError::Corrupt);
        }
        Ok(summary)
    }
    fn fits(&self, summary: ArchiveSummary, records: usize, bytes: u64) -> Result<(), StoreError> {
        if summary
            .records
            .checked_add(records)
            .ok_or(StoreError::Capacity)?
            > self.config.max_records
            || summary
                .bytes
                .checked_add(bytes)
                .ok_or(StoreError::Capacity)?
                > self.config.max_bytes
        {
            return Err(StoreError::Capacity);
        }
        Ok(())
    }
}
impl FileRoomStore {
    pub(super) fn archive_markers_present(directory: &Path) -> Result<bool, StoreError> {
        Ok(exists(&directory.join(DIR))?
            || exists(&directory.join(ROOT_MARKER))?
            || exists(&directory.join(index::INDEX_NAME))?)
    }
    /// Explicit operator opt-in, never selected by the default binary. A fixed
    /// private subdirectory must already exist and reside on the same filesystem.
    pub fn open_with_archive(
        directory: impl AsRef<Path>,
        config: ArchiveConfig,
    ) -> Result<Self, StoreError> {
        let mut store = Self::open_private(directory)?;
        store.archive = Some(ArchiveState::open(&store.directory, config)?);
        Ok(store)
    }
    pub fn archive_enabled(&self) -> bool {
        self.archive.is_some()
    }
    pub(super) fn is_archive_metadata(&self, name: &str) -> bool {
        self.archive.is_some() && (name == DIR || name == ROOT_MARKER || name == index::INDEX_NAME)
    }
    pub fn archive_summary(&self) -> Result<ArchiveSummary, StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        let archive = self.archive.as_ref().ok_or(StoreError::Unavailable)?;
        archive.summary(true)
    }
    /// Operator/internal replay readback only: no active private seat/grant
    /// record or opponent hand leaves this boundary. Expired unfinished rooms
    /// have an empty replay prefix. This does not reactivate a room.
    pub fn archived_replay(&self, key: &str) -> Result<Option<Vec<Vec<u8>>>, StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        self.archived_record_locked(key)
            .map(|record| record.map(|r| r.replay_prefix))
    }
    fn archived_record_locked(&self, key: &str) -> Result<Option<OpaqueRoomRecord>, StoreError> {
        let archive = self.archive.as_ref().ok_or(StoreError::Unavailable)?;
        archive.verify_index()?;
        let index = archive.index.lock().map_err(|_| StoreError::Unavailable)?;
        let path = archive.destination(key)?;
        match index.get(key) {
            Some(want) => {
                if !ArchiveState::exact_record(&path, key, want)? {
                    return Err(StoreError::Corrupt);
                }
                self.read_record(key, &path)
            }
            None => {
                if exists(&path)? {
                    return Err(StoreError::Corrupt);
                }
                Ok(None)
            }
        }
    }
    pub(crate) fn archived_record(
        &self,
        key: &str,
    ) -> Result<Option<OpaqueRoomRecord>, StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        self.archived_record_locked(key)
    }
    /// Readback visibility only, never durable success after a failed fsync.
    pub(crate) fn archived_record_visible(&self, key: &str, expected: &OpaqueRoomRecord) -> bool {
        matches!(self.archived_record(key),Ok(Some(actual)) if actual==*expected)
    }
    /// Validate the entire selected batch's count/byte allowance before any
    /// movement. The registry must first prove every room is expired.
    pub(crate) fn archive_preflight(&self, keys: &[String]) -> Result<(), StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        let archive = self.archive.as_ref().ok_or(StoreError::Unavailable)?;
        let summary = archive.summary(true)?;
        let mut bytes = 0u64;
        let mut unique = std::collections::BTreeSet::new();
        for key in keys {
            if !unique.insert(key) || archive.contains(key)? {
                return Err(StoreError::Conflict);
            }
            let path = self.destination(key)?;
            let meta = fs::symlink_metadata(&path).map_err(|_| StoreError::Unavailable)?;
            if !meta.file_type().is_file() || meta.len() > MAX_FILE_BYTES as u64 {
                return Err(StoreError::Corrupt);
            }
            bytes = bytes.checked_add(meta.len()).ok_or(StoreError::Capacity)?;
        }
        archive.fits(summary, keys.len(), bytes)
    }
    /// Atomically move an exact previously verified expired record. With one
    /// exclusive private store and serial mutex, the destination precheck
    /// cannot race another writer. No destination overwrite or record rewrite.
    /// Both directories are synced; readback alone is not durability proof.
    pub(crate) fn archive_record(
        &self,
        key: &str,
        expected: &OpaqueRoomRecord,
    ) -> Result<(), StoreError> {
        let _guard = self.serial.lock().map_err(|_| StoreError::Unavailable)?;
        let archive = self.archive.as_ref().ok_or(StoreError::Unavailable)?;
        let source = self.destination(key)?;
        let destination = archive.destination(key)?;
        if archive.contains(key)? {
            return Err(StoreError::Conflict);
        }
        let current = self
            .read_record(key, &source)?
            .ok_or(StoreError::Conflict)?;
        if current != *expected {
            return Err(StoreError::Conflict);
        }
        let size = fs::symlink_metadata(&source)
            .map_err(|_| StoreError::Unavailable)?
            .len();
        archive.fits(archive.summary(false)?, 1, size)?;
        let bytes = fs::read(&source).map_err(|_| StoreError::Unavailable)?;
        let indexed = Indexed::from_bytes(&bytes);
        if indexed.bytes != size || decode_record(key, &bytes)? != *expected {
            return Err(StoreError::Corrupt);
        }
        {
            let mut index = archive.index.lock().map_err(|_| StoreError::Unavailable)?;
            let mut next = index.clone();
            if next.insert(key.into(), indexed).is_some() {
                return Err(StoreError::Conflict);
            }
            index::write(&self.directory, &archive.identity, &next)?;
            *index = next;
        }
        fs::rename(&source, &destination).map_err(|_| StoreError::Unavailable)?;
        File::open(&archive.directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)?;
        File::open(&self.directory)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable)?;
        if exists(&source)?
            || !matches!(self.read_record(key,&destination),Ok(Some(actual)) if actual==*expected)
        {
            return Err(StoreError::Corrupt);
        }
        Ok(())
    }
}
