//! Pure state transitions for the replacement room service.
//!
//! No transport, wall clock, token generation, disk operations or physics
//! inside this crate. The adapter must supply authenticated seats and
//! validated canonical scenarios; the trusted rules engine supplies results.
//! This is an intermediate source candidate, not an HTTP server.
use std::collections::{BTreeMap, BTreeSet};
pub mod http;
pub mod launch_profile;
#[cfg(test)]
mod production_runtime_http_tests;
pub mod legacy;
mod player;
mod player_sdk;
pub use player_sdk::{serve_local_player, serve_local_player_with_shutdown};
pub mod scenario;
pub mod settings;
pub mod storage;

pub const SHELF: [&str; 22] = [
    "CreateCube",
    "CreateSphere",
    "Push",
    "Split",
    "Compress",
    "Grow",
    "Shrink",
    "Heavier",
    "Lighter",
    "Spin",
    "Pause",
    "Attract",
    "Freeze",
    "Link",
    "RepulseArea",
    "Anchor",
    "Reflect",
    "Repel",
    "Fire",
    "Chill",
    "CreateWater",
    "CreateIce",
];
pub const CREATOR_KINDS: [&str; 4] = ["CreateCube", "CreateSphere", "CreateWater", "CreateIce"];
pub const HAND_SIZE: usize = 7;
pub const MAX_HORIZON: u32 = 10_000;
pub const MAX_PHASES: usize = 64;
pub const MAX_SNAPSHOT: usize = 128 * 1024;
pub const MAX_SCENARIO: usize = 124 * 1024;
pub const MAX_HISTORY_BYTES: usize = 4 * 1024 * 1024;

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Error {
    UnsupportedRules,
    VersionMismatch,
    InvalidRules,
    InsufficientEntropy,
    InvalidHand,
    InvalidScenario,
    CardUnavailable,
    StalePhase,
    StaleRevision,
    AlreadyCommitted,
    NotPlanning,
    NotReady,
    UnsupportedEngine,
    OversizedScenario,
    OversizedSnapshot,
    HistoryLimit,
    RevisionOverflow,
    TranscriptMismatch,
}

#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Versions {
    protocol: u16,
    engine: String,
    physics: String,
    rules_schema: u16,
    snapshot_schema: u16,
}
impl Versions {
    pub fn new(
        protocol: u16,
        engine: &str,
        physics: &str,
        rules_schema: u16,
        snapshot_schema: u16,
    ) -> Result<Self, Error> {
        fn valid(s: &str) -> bool {
            !s.is_empty()
                && s.len() <= 32
                && s.bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'.' || b == b'-')
        }
        if !matches!(protocol, 2 | 3)
            || !valid(engine)
            || !valid(physics)
            || rules_schema != 1
            || snapshot_schema != 1
        {
            return Err(Error::UnsupportedRules);
        }
        Ok(Self {
            protocol,
            engine: engine.into(),
            physics: physics.into(),
            rules_schema,
            snapshot_schema,
        })
    }
    pub fn protocol(&self) -> u16 {
        self.protocol
    }
    pub fn engine(&self) -> &str {
        &self.engine
    }
    pub fn physics(&self) -> &str {
        &self.physics
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum DeckMode {
    All,
    Random,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Rules {
    pub mode: DeckMode,
    pub allowed: BTreeSet<&'static str>,
    pub checkpoint_steps: Option<u32>,
}
impl Rules {
    pub fn legacy(mode: DeckMode) -> Self {
        Self {
            mode,
            allowed: SHELF.into_iter().collect(),
            checkpoint_steps: None,
        }
    }
    pub fn validate(&self) -> Result<(), Error> {
        if self.allowed.is_empty()
            || self.allowed.iter().any(|c| !SHELF.contains(c))
            || !self.allowed.iter().any(|c| CREATOR_KINDS.contains(c))
            || self
                .checkpoint_steps
                .is_some_and(|n| n == 0 || n > MAX_HORIZON)
        {
            return Err(Error::InvalidRules);
        }
        Ok(())
    }
    fn legacy_cards(&self) -> bool {
        self.allowed.len() == SHELF.len()
    }
    pub fn compatible(&self, host: &Versions, peer: &Versions) -> Result<(), Error> {
        self.validate()?;
        if host != peer {
            return Err(Error::VersionMismatch);
        }
        if host.protocol == 2 && (!self.legacy_cards() || self.checkpoint_steps.is_some()) {
            return Err(Error::UnsupportedRules);
        }
        Ok(())
    }
    fn accepts_starting_hand(&self, hand: &[&str]) -> bool {
        if self.mode == DeckMode::All {
            return hand.is_empty();
        }
        if hand.len() != HAND_SIZE || !hand.iter().all(|c| self.allowed.contains(*c)) {
            return false;
        }
        if self.legacy_cards() {
            return hand[..2].iter().all(|c| SHELF[..2].contains(c))
                && hand[2] == "Push"
                && hand[3] == "Pause"
                && hand[4..].iter().all(|c| SHELF[2..].contains(c));
        }
        if !hand[..2].iter().all(|c| CREATOR_KINDS.contains(c)) {
            return false;
        }
        let mut i = 2;
        for required in ["Push", "Pause"] {
            if self.allowed.contains(required) {
                if hand[i] != required {
                    return false;
                }
                i += 1;
            }
        }
        true
    }
    /// Uniform draws with replacement, consuming independently supplied secret
    /// entropy per seat. No room seed is exposed in any view.
    /// The caller is responsible for a CSPRNG and sufficiently many words.
    pub fn starting_hand(&self, entropy: &[u64]) -> Result<Vec<&'static str>, Error> {
        self.validate()?;
        if self.mode == DeckMode::All {
            return Ok(vec![]);
        }
        fn pick(
            pool: &[&'static str],
            entropy: &mut std::slice::Iter<'_, u64>,
        ) -> Result<&'static str, Error> {
            let n = pool.len() as u64;
            // Rejection yields a uniform multiple of n, unlike word % n.
            let ceiling = u64::MAX - u64::MAX % n;
            for &word in entropy {
                if word < ceiling {
                    return Ok(pool[(word % n) as usize]);
                }
            }
            Err(Error::InsufficientEntropy)
        }
        let mut words = entropy.iter();
        // Preserve the actual protocol 2 draw distribution for both presets.
        let creators: Vec<_> = if self.legacy_cards() {
            SHELF[..2].to_vec()
        } else {
            SHELF
                .into_iter()
                .filter(|c| CREATOR_KINDS.contains(c) && self.allowed.contains(c))
                .collect()
        };
        let mut hand = vec![pick(&creators, &mut words)?, pick(&creators, &mut words)?];
        for required in ["Push", "Pause"] {
            if self.allowed.contains(required) {
                hand.push(required);
            }
        }
        let pool: Vec<_> = if self.legacy_cards() {
            SHELF[2..].to_vec()
        } else {
            SHELF
                .into_iter()
                .filter(|c| self.allowed.contains(c))
                .collect()
        };
        while hand.len() < HAND_SIZE {
            hand.push(pick(&pool, &mut words)?);
        }
        Ok(hand)
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Seat {
    Blue,
    Amber,
}
impl Seat {
    fn index(self) -> usize {
        match self {
            Self::Blue => 0,
            Self::Amber => 1,
        }
    }
}

#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Winner {
    Blue,
    Amber,
    Draw,
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum Status {
    Planning,
    Committed,
    Finished(Winner),
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum PeerAgreement {
    Pending,
    Agreed(Winner),
    Different,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub enum Resolution {
    Won(Winner),
    Checkpoint(Vec<u8>),
}
/// Only implemented by a server-trusted, version-pinned deterministic engine.
/// The HTTP adapter must never accept this result or a snapshot from a player.
pub trait DeterministicEngine {
    fn versions(&self) -> Versions;
    fn initial_snapshot(&self) -> Result<Vec<u8>, Error>;
    fn resolve(&self, base: &[u8], turns: [&[u8]; 2], horizon: u32) -> Result<Resolution, Error>;
}

/// The transport parser must validate canonical scenario structure, ownership,
/// versions and expanded nested-function counts before returning this value.
/// Only a server-controlled implementation may be installed.
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct ValidatedScenario {
    pub canonical: Vec<u8>,
    pub spent: BTreeMap<&'static str, u16>,
}
pub trait ScenarioValidator {
    fn validate(
        &self,
        versions: &Versions,
        seat: Seat,
        base: &[u8],
        scenario: &[u8],
    ) -> Result<ValidatedScenario, Error>;
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct SealedPhase {
    phase: u32,
    base: Vec<u8>,
    turns: [ValidatedScenario; 2],
}
impl SealedPhase {
    pub fn phase(&self) -> u32 {
        self.phase
    }
    pub fn base(&self) -> &[u8] {
        &self.base
    }
    pub fn turns(&self) -> [&[u8]; 2] {
        [&self.turns[0].canonical, &self.turns[1].canonical]
    }
    fn stored_bytes(&self) -> usize {
        self.base.len() + self.turns.iter().map(|t| t.canonical.len()).sum::<usize>()
    }
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct View {
    pub phase: u32,
    pub revision: u64,
    pub status: Status,
    pub own_hand: Vec<&'static str>,
    pub own_ready: bool,
    pub opponent_ready: bool,
    pub opponent_turn: Option<Vec<u8>>,
}

#[derive(Clone, Eq, PartialEq)]
pub struct Room {
    versions: Versions,
    rules: Rules,
    phase: u32,
    revision: u64,
    planning_revision: u64,
    base: Vec<u8>,
    hands: [Vec<&'static str>; 2],
    turns: [Option<ValidatedScenario>; 2],
    history: Vec<SealedPhase>,
    status: Status,
    verdicts: [Option<Winner>; 2],
}
impl std::fmt::Debug for Room {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("Room")
            .field("phase", &self.phase)
            .field("revision", &self.revision)
            .field("status", &self.status)
            .field("completed", &self.history.len())
            .finish_non_exhaustive()
    }
}
impl Room {
    pub fn start(
        versions: Versions,
        rules: Rules,
        base: Vec<u8>,
        hands: [Vec<&'static str>; 2],
    ) -> Result<Self, Error> {
        if rules.checkpoint_steps.is_some() {
            return Err(Error::UnsupportedEngine);
        }
        Self::start_validated(versions, rules, base, hands)
    }
    pub fn start_with_engine(
        versions: Versions,
        rules: Rules,
        hands: [Vec<&'static str>; 2],
        engine: &impl DeterministicEngine,
    ) -> Result<Self, Error> {
        if engine.versions() != versions {
            return Err(Error::VersionMismatch);
        }
        rules.compatible(&versions, &versions)?;
        let base = engine.initial_snapshot()?;
        Self::start_validated(versions, rules, base, hands)
    }
    fn start_validated(
        versions: Versions,
        rules: Rules,
        base: Vec<u8>,
        hands: [Vec<&'static str>; 2],
    ) -> Result<Self, Error> {
        rules.compatible(&versions, &versions)?;
        if base.len() > MAX_SNAPSHOT {
            return Err(Error::OversizedSnapshot);
        }
        for hand in &hands {
            if !rules.accepts_starting_hand(hand) {
                return Err(Error::InvalidHand);
            }
        }
        Ok(Self {
            versions,
            rules,
            phase: 0,
            revision: 2,
            planning_revision: 2,
            base,
            hands,
            turns: [None, None],
            history: vec![],
            status: Status::Planning,
            verdicts: [None, None],
        })
    }
    pub fn revision(&self) -> u64 {
        self.revision
    }
    pub fn phase(&self) -> u32 {
        self.phase
    }
    pub fn base_snapshot(&self) -> &[u8] {
        &self.base
    }
    pub fn history(&self) -> &[SealedPhase] {
        &self.history
    }
    /// Internal durable replay view includes the final committed phase too.
    /// No private inventory or uncommitted scenarios leave this boundary.
    pub fn completed_archive(&self) -> Vec<SealedPhase> {
        let mut archive = self.history.clone();
        if matches!(self.status, Status::Finished(_)) {
            if let (Some(blue), Some(amber)) = (&self.turns[0], &self.turns[1]) {
                archive.push(SealedPhase {
                    phase: self.phase,
                    base: self.base.clone(),
                    turns: [blue.clone(), amber.clone()],
                });
            }
        }
        archive
    }
    pub fn status(&self) -> Status {
        self.status
    }
    pub fn view(&self, seat: Seat) -> View {
        let own = seat.index();
        let opponent = 1 - own;
        View {
            phase: self.phase,
            revision: self.revision,
            status: self.status,
            own_hand: self.hands[own].clone(),
            own_ready: self.turns[own].is_some(),
            opponent_ready: self.turns[opponent].is_some(),
            opponent_turn: if self.status != Status::Planning {
                self.turns[opponent].as_ref().map(|s| s.canonical.clone())
            } else {
                None
            },
        }
    }
    /// Apply a canonical, already validated scenario from one authorized seat.
    /// Retries of the exact accepted bytes in this phase are idempotent.
    /// Both seats can submit against the revision at opening of this phase.
    pub fn submit(
        &self,
        seat: Seat,
        phase: u32,
        revision: u64,
        scenario: Vec<u8>,
        validator: &impl ScenarioValidator,
    ) -> Result<Self, Error> {
        if phase != self.phase {
            return Err(Error::StalePhase);
        }
        if matches!(self.status, Status::Finished(_)) {
            return Err(Error::NotPlanning);
        }
        if scenario.len() > MAX_SCENARIO {
            return Err(Error::OversizedScenario);
        }
        let scenario = validator.validate(&self.versions, seat, &self.base, &scenario)?;
        if scenario.canonical.len() > MAX_SCENARIO {
            return Err(Error::OversizedScenario);
        }
        let index = seat.index();
        for (card, count) in &scenario.spent {
            if !self.rules.allowed.contains(card) || *count == 0 {
                return Err(Error::CardUnavailable);
            }
            if self.rules.mode == DeckMode::Random
                && self.hands[index].iter().filter(|c| *c == card).count() < usize::from(*count)
            {
                return Err(Error::CardUnavailable);
            }
        }
        if let Some(existing) = &self.turns[index] {
            return if *existing == scenario {
                Ok(self.clone())
            } else {
                Err(Error::AlreadyCommitted)
            };
        }
        if self.status != Status::Planning {
            return Err(Error::NotPlanning);
        }
        if revision < self.planning_revision || revision > self.revision {
            return Err(Error::StaleRevision);
        }
        let mut next = self.clone();
        next.turns[index] = Some(scenario);
        next.revision = next
            .revision
            .checked_add(1)
            .ok_or(Error::RevisionOverflow)?;
        if next.turns.iter().all(Option::is_some) {
            next.status = Status::Committed;
        }
        Ok(next)
    }
    /// Protocol 2 agreement is based on immutable peer reports, not a winner
    /// calculated by the server. Digest must be the legacy canonical
    /// SHA-256(blue + newline + amber), supplied by the pure wire adapter.
    pub fn report_legacy_result(
        &self,
        seat: Seat,
        reported_hash: &str,
        verdict: Winner,
        digest: impl FnOnce(&[u8], &[u8]) -> String,
    ) -> Result<Self, Error> {
        if self.versions.protocol != 2 || self.status != Status::Committed {
            return Err(Error::NotReady);
        }
        let blue = &self.turns[0].as_ref().ok_or(Error::NotReady)?.canonical;
        let amber = &self.turns[1].as_ref().ok_or(Error::NotReady)?.canonical;
        if digest(blue, amber) != reported_hash {
            return Err(Error::TranscriptMismatch);
        }
        let index = seat.index();
        if self.verdicts[index].is_some_and(|existing| existing != verdict) {
            return Err(Error::AlreadyCommitted);
        }
        let mut next = self.clone();
        next.verdicts[index] = Some(verdict);
        Ok(next)
    }
    pub fn peer_agreement(&self) -> PeerAgreement {
        match self.verdicts {
            [Some(a), Some(b)] if a == b => PeerAgreement::Agreed(a),
            [Some(_), Some(_)] => PeerAgreement::Different,
            _ => PeerAgreement::Pending,
        }
    }
    /// Freeze only after both scenarios have committed and the trusted engine
    /// has simulated the configured horizon with the *pinned* rule/physics
    /// version. The immutable prefix and next zero-frame snapshot are atomic.
    pub fn resolve(&self, engine: &impl DeterministicEngine) -> Result<Self, Error> {
        if self.status != Status::Committed {
            return Err(Error::NotReady);
        }
        if engine.versions() != self.versions {
            return Err(Error::VersionMismatch);
        }
        let horizon = self
            .rules
            .checkpoint_steps
            .ok_or(Error::UnsupportedEngine)?;
        let blue = self.turns[0].as_ref().ok_or(Error::NotReady)?;
        let amber = self.turns[1].as_ref().ok_or(Error::NotReady)?;
        let answer = engine.resolve(&self.base, [&blue.canonical, &amber.canonical], horizon)?;
        let mut next = self.clone();
        match answer {
            Resolution::Won(winner) => {
                next.status = Status::Finished(winner);
            }
            Resolution::Checkpoint(snapshot) => {
                if snapshot.len() > MAX_SNAPSHOT {
                    return Err(Error::OversizedSnapshot);
                }
                let phase = SealedPhase {
                    phase: self.phase,
                    base: self.base.clone(),
                    turns: [blue.clone(), amber.clone()],
                };
                let history_bytes = self
                    .history
                    .iter()
                    .map(SealedPhase::stored_bytes)
                    .sum::<usize>();
                if self.history.len() >= MAX_PHASES
                    || history_bytes + phase.stored_bytes() > MAX_HISTORY_BYTES
                {
                    return Err(Error::HistoryLimit);
                }
                next.history.push(phase);
                if self.rules.mode == DeckMode::Random {
                    for (seat, turn) in [blue, amber].into_iter().enumerate() {
                        for (card, count) in &turn.spent {
                            for _ in 0..*count {
                                let index = next.hands[seat]
                                    .iter()
                                    .position(|c| c == card)
                                    .ok_or(Error::CardUnavailable)?;
                                next.hands[seat].remove(index);
                            }
                        }
                    }
                }
                next.phase = next.phase.checked_add(1).ok_or(Error::RevisionOverflow)?;
                next.base = snapshot;
                next.turns = [None, None];
                next.status = Status::Planning;
            }
        }
        next.revision = next
            .revision
            .checked_add(1)
            .ok_or(Error::RevisionOverflow)?;
        next.planning_revision = next.revision;
        Ok(next)
    }
}

/// Shared clock boundary; an adapter supplies a monotonic wall-time sample.
/// Deadline expiry is a deterministic transition, not a separate worker
/// writing a room behind the caller. The adapter commits advance before
/// reporting a refused late submission to preserve the legacy semantics.
pub const TURN_MILLIS: u64 = 60_000;
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct TimedPhase {
    room: Room,
    deadline: Option<u64>,
}
impl TimedPhase {
    pub fn open(room: Room, now: u64) -> Result<Self, Error> {
        if room.status() != Status::Planning {
            return Err(Error::NotPlanning);
        }
        Ok(Self {
            room,
            deadline: Some(
                now.checked_add(TURN_MILLIS)
                    .ok_or(Error::RevisionOverflow)?,
            ),
        })
    }
    pub fn room(&self) -> &Room {
        &self.room
    }
    pub fn deadline(&self) -> Option<u64> {
        self.deadline
    }
    pub fn advance(
        &self,
        now: u64,
        validator: &impl ScenarioValidator,
        empty: impl Fn(Seat) -> Vec<u8>,
    ) -> Result<Self, Error> {
        let mut next = self.clone();
        if self.deadline.is_some_and(|deadline| now >= deadline) {
            for seat in [Seat::Blue, Seat::Amber] {
                if next.room.turns[seat.index()].is_none() {
                    let phase = next.room.phase();
                    let revision = next.room.revision();
                    next.room = next
                        .room
                        .submit(seat, phase, revision, empty(seat), validator)?;
                }
            }
            next.deadline = None;
        }
        Ok(next)
    }
    pub fn submit(
        &self,
        seat: Seat,
        phase: u32,
        revision: u64,
        scenario: Vec<u8>,
        now: u64,
        validator: &impl ScenarioValidator,
        empty: impl Fn(Seat) -> Vec<u8>,
    ) -> Result<Self, Error> {
        let mut next = self.advance(now, validator, empty)?;
        next.room = next
            .room
            .submit(seat, phase, revision, scenario, validator)?;
        if next.room.status() != Status::Planning {
            next.deadline = None;
        }
        Ok(next)
    }
}
