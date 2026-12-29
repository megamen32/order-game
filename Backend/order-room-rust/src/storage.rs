//! Persistence boundary for future protocol 3; no production provider installed.
//! Storage revisions are independent from client-facing planning revisions:
//! peer reports, touch and grant metadata may change without advancing a turn.
use crate::Room;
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
