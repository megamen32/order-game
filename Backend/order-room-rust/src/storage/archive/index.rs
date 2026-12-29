//! Bounded root archive reservation index. Reserve before rename so a missing
//! cold file cannot silently release an identity. Trusted directory ownership
//! remains required; no destructive recovery or fabricated replacement.
use super::*;
pub(super) const INDEX_NAME: &str = "archive-index.json";
const MAX_INDEX_BYTES: u64 = 16 * 1024 * 1024;
pub(super) const MAX_INDEX_RECORDS: usize = 100_000;
pub(super) type Index = std::collections::BTreeMap<String, Indexed>;
#[derive(Clone, Eq, PartialEq)]
pub(super) struct Indexed {
    pub bytes: u64,
    pub digest: [u8; 32],
}
impl Indexed {
    pub fn from_bytes(bytes: &[u8]) -> Self {
        Self {
            bytes: bytes.len() as u64,
            digest: Sha256::digest(bytes).into(),
        }
    }
}
fn encode(id: &[u8; 32], index: &Index) -> Result<Vec<u8>, StoreError> {
    if index.len() > MAX_INDEX_RECORDS {
        return Err(StoreError::Capacity);
    }
    let rows: serde_json::Map<String, Value> = index
        .iter()
        .map(|(key, r)| {
            (
                key.clone(),
                json!({"bytes":r.bytes,"sha256":STANDARD.encode(r.digest)}),
            )
        })
        .collect();
    let record = json!({"schema":1,"archiveId":STANDARD.encode(id),"rooms":rows});
    let body = serde_json::to_vec(&record).map_err(|_| StoreError::Corrupt)?;
    let bytes = serde_json::to_vec(
        &json!({"record":record,"sha256":STANDARD.encode(Sha256::digest(&body))}),
    )
    .map_err(|_| StoreError::Corrupt)?;
    if bytes.len() as u64 > MAX_INDEX_BYTES {
        return Err(StoreError::Capacity);
    }
    Ok(bytes)
}
pub(super) fn read(
    root: &Path,
    id: &[u8; 32],
    config: ArchiveConfig,
) -> Result<Option<Index>, StoreError> {
    let path = root.join(INDEX_NAME);
    match fs::symlink_metadata(&path) {
        Ok(meta) => {
            if !meta.file_type().is_file() || meta.len() > MAX_INDEX_BYTES {
                return Err(StoreError::Corrupt);
            }
        }
        Err(e) if e.kind() == io::ErrorKind::NotFound => return Ok(None),
        Err(_) => return Err(StoreError::Unavailable),
    }
    let bytes = fs::read(path).map_err(|_| StoreError::Unavailable)?;
    let value: Value = serde_json::from_slice(&bytes).map_err(|_| StoreError::Corrupt)?;
    let rows = value["record"]["rooms"]
        .as_object()
        .ok_or(StoreError::Corrupt)?;
    if rows.len() > config.max_records || rows.len() > MAX_INDEX_RECORDS {
        return Err(StoreError::Capacity);
    }
    let mut index = Index::new();
    let mut total = 0u64;
    for (key, row) in rows {
        if !valid_key(key) {
            return Err(StoreError::Corrupt);
        }
        let size = row["bytes"]
            .as_u64()
            .filter(|n| *n > 0 && *n <= MAX_FILE_BYTES as u64)
            .ok_or(StoreError::Corrupt)?;
        let digest = STANDARD
            .decode(row["sha256"].as_str().ok_or(StoreError::Corrupt)?)
            .map_err(|_| StoreError::Corrupt)?
            .try_into()
            .map_err(|_| StoreError::Corrupt)?;
        total = total.checked_add(size).ok_or(StoreError::Capacity)?;
        if total > config.max_bytes {
            return Err(StoreError::Capacity);
        }
        index.insert(
            key.clone(),
            Indexed {
                bytes: size,
                digest,
            },
        );
    }
    if encode(id, &index)? != bytes {
        return Err(StoreError::Corrupt);
    }
    Ok(Some(index))
}
/// Atomically and durably reserve new key identities before moving a record.
/// A post-rename failure leaves an unknown outcome; a fresh open reads the
/// checksummed index and reconciles exact pending moves.
pub(super) fn write(root: &Path, id: &[u8; 32], index: &Index) -> Result<(), StoreError> {
    let bytes = encode(id, index)?;
    let destination = root.join(INDEX_NAME);
    for _ in 0..64 {
        let nonce = TEMP_SEQUENCE.fetch_add(1, Ordering::Relaxed);
        let temp = root.join(format!(
            ".archive-index.{}.{}.tmp",
            std::process::id(),
            nonce
        ));
        let mut opts = OpenOptions::new();
        opts.write(true).create_new(true);
        #[cfg(unix)]
        {
            use std::os::unix::fs::OpenOptionsExt;
            opts.mode(0o600);
        }
        let mut file = match opts.open(&temp) {
            Ok(f) => f,
            Err(e) if e.kind() == io::ErrorKind::AlreadyExists => continue,
            Err(_) => return Err(StoreError::Unavailable),
        };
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
        return File::open(root)
            .and_then(|f| f.sync_all())
            .map_err(|_| StoreError::Unavailable);
    }
    Err(StoreError::Unavailable)
}
