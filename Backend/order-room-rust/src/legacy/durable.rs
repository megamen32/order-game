//! Versioned private protocol-2 record; never a public wire response.
use super::*;
use crate::storage::{FileRoomStore, OpaqueRoomRecord, StoreError};
use std::sync::Arc;
const RECORD_VERSION: u64 = 1;
pub(super) const RETAINED_LIMIT: usize = 512;
pub(super) struct DurableState {
    pub store: Arc<FileRoomStore>,
    pub known: BTreeMap<String, u64>,
    pub blocked: bool,
}
fn bad() -> StoreError {
    StoreError::Corrupt
}
fn digest_value(v: &Option<[u8; 32]>) -> Value {
    v.map(|d| json!(URL_SAFE_NO_PAD.encode(d)))
        .unwrap_or(Value::Null)
}
fn digest_decode(v: &Value) -> Result<Option<[u8; 32]>, StoreError> {
    if v.is_null() {
        return Ok(None);
    }
    let bytes = URL_SAFE_NO_PAD
        .decode(v.as_str().ok_or_else(bad)?)
        .map_err(|_| bad())?;
    Ok(Some(bytes.try_into().map_err(|_| bad())?))
}
fn verdict_decode(v: &Value) -> Result<Option<Winner>, StoreError> {
    if v.is_null() {
        return Ok(None);
    }
    match v.as_str() {
        Some("LeftWins") => Ok(Some(Winner::Blue)),
        Some("RightWins") => Ok(Some(Winner::Amber)),
        Some("Draw") => Ok(Some(Winner::Draw)),
        _ => Err(bad()),
    }
}
impl Entry {
    pub(super) fn durable_record(&self, generation: u64) -> Result<OpaqueRoomRecord, StoreError> {
        let mut replay_prefix = vec![];
        let phase = if let Some(p) = &self.phase {
            let room = p.room();
            let turns: Vec<Value> = room
                .turns
                .iter()
                .map(|t| {
                    t.as_ref()
                        .map(|turn| json!(URL_SAFE_NO_PAD.encode(&turn.canonical)))
                        .unwrap_or(Value::Null)
                })
                .collect();
            let outcomes: Vec<Value> = room
                .verdicts
                .iter()
                .map(|v| v.map(|w| json!(winner(w))).unwrap_or(Value::Null))
                .collect();
            if room.status() == Status::Committed {
                let blue = room.turns[0].as_ref().ok_or_else(bad)?;
                let amber = room.turns[1].as_ref().ok_or_else(bad)?;
                replay_prefix.push(serde_json::to_vec(&json!({"schema":1,"phase":0,"engine":self.versions.engine(),"physics":self.versions.physics(),"blue":URL_SAFE_NO_PAD.encode(&blue.canonical),"amber":URL_SAFE_NO_PAD.encode(&amber.canonical),"transcript":transcript(&blue.canonical,&amber.canonical)})).map_err(|_|bad())?);
            }
            json!({"revision":room.revision(),"deadline":p.deadline(),"turns":turns,"verdicts":outcomes})
        } else {
            Value::Null
        };
        let grant=self.grant.as_ref().map(|g|json!({"token":URL_SAFE_NO_PAD.encode(g.token),"challenge":URL_SAFE_NO_PAD.encode(g.challenge),"expires":g.expires})).unwrap_or(Value::Null);
        let active=serde_json::to_vec(&json!({"schema":RECORD_VERSION,"code":self.code,"protocol":2,"engineVersion":self.versions.engine(),"physicsVersion":self.versions.physics(),"cardMode":wire_mode(self.mode),"hands":self.hands,"seats":[digest_value(&self.seats[0]),digest_value(&self.seats[1])],"touched":self.touched,"listed":self.listed,"name":self.name,"grant":grant,"phase":phase})).map_err(|_|bad())?;
        Ok(OpaqueRoomRecord {
            generation,
            active,
            replay_prefix,
        })
    }
    pub(super) fn recover_record(
        code: &str,
        record: &OpaqueRoomRecord,
    ) -> Result<Self, StoreError> {
        let value: Value = serde_json::from_slice(&record.active).map_err(|_| bad())?;
        if value["schema"].as_u64() != Some(RECORD_VERSION)
            || value["code"].as_str() != Some(code)
            || !valid_code(code)
        {
            return Err(bad());
        }
        let versions = versions(&value).map_err(|_| bad())?;
        let mode = mode(&value).map_err(|_| bad())?;
        let rows = value["hands"]
            .as_array()
            .filter(|v| v.len() == 2)
            .ok_or_else(bad)?;
        let mut hands = [vec![], vec![]];
        for i in 0..2 {
            for card in rows[i].as_array().ok_or_else(bad)? {
                let name = card.as_str().ok_or_else(bad)?;
                hands[i].push(SHELF.into_iter().find(|c| *c == name).ok_or_else(bad)?);
            }
        }
        let seats = value["seats"]
            .as_array()
            .filter(|v| v.len() == 2)
            .ok_or_else(bad)?;
        let seats = [digest_decode(&seats[0])?, digest_decode(&seats[1])?];
        if seats[0].is_none() || seats[0] == seats[1] {
            return Err(bad());
        }
        let touched = value["touched"].as_u64().ok_or_else(bad)?;
        let listed = value["listed"].as_bool().ok_or_else(bad)?;
        let name = value["name"].as_str().ok_or_else(bad)?.to_owned();
        if name.chars().count() > 40
            || (listed && (name.is_empty() || name.trim() != name))
            || (!listed && !name.is_empty())
            || name.chars().any(|c| {
                matches!(
                    get_general_category(c),
                    GeneralCategory::Control
                        | GeneralCategory::Format
                        | GeneralCategory::PrivateUse
                        | GeneralCategory::Surrogate
                        | GeneralCategory::Unassigned
                )
            })
        {
            return Err(bad());
        }
        let grant = if value["grant"].is_null() {
            None
        } else {
            if mode != DeckMode::All || seats[1].is_some() {
                return Err(bad());
            }
            let g = &value["grant"];
            Some(Grant {
                token: digest_decode(&g["token"])?.ok_or_else(bad)?,
                challenge: digest_decode(&g["challenge"])?.ok_or_else(bad)?,
                expires: g["expires"].as_u64().ok_or_else(bad)?,
            })
        };
        // Re-run the exact pinned validator and immutable transition checks.
        let mut room = Room::start(versions.clone(), Rules::legacy(mode), vec![], hands.clone())
            .map_err(|_| bad())?;
        let phase = if value["phase"].is_null() {
            if seats[1].is_some() {
                return Err(bad());
            }
            None
        } else {
            if seats[1].is_none() {
                return Err(bad());
            }
            let p = &value["phase"];
            let turns = p["turns"]
                .as_array()
                .filter(|v| v.len() == 2)
                .ok_or_else(bad)?;
            for (i, t) in turns.iter().enumerate() {
                if !t.is_null() {
                    let bytes = URL_SAFE_NO_PAD
                        .decode(t.as_str().ok_or_else(bad)?)
                        .map_err(|_| bad())?;
                    room = room
                        .submit(
                            if i == 0 { Seat::Blue } else { Seat::Amber },
                            0,
                            2,
                            bytes,
                            &LegacyValidator { mode },
                        )
                        .map_err(|_| bad())?;
                }
            }
            if Some(room.revision()) != p["revision"].as_u64() {
                return Err(bad());
            }
            let deadline = if p["deadline"].is_null() {
                None
            } else {
                Some(p["deadline"].as_u64().filter(|d| *d > 0).ok_or_else(bad)?)
            };
            if (room.status() == Status::Planning) != deadline.is_some() {
                return Err(bad());
            }
            let verdicts = p["verdicts"]
                .as_array()
                .filter(|v| v.len() == 2)
                .ok_or_else(bad)?;
            for (i, v) in verdicts.iter().enumerate() {
                if let Some(w) = verdict_decode(v)? {
                    let blue = room.turns[0].as_ref().ok_or_else(bad)?;
                    let amber = room.turns[1].as_ref().ok_or_else(bad)?;
                    let digest = transcript(&blue.canonical, &amber.canonical);
                    room = room
                        .report_legacy_result(
                            if i == 0 { Seat::Blue } else { Seat::Amber },
                            &digest,
                            w,
                            transcript,
                        )
                        .map_err(|_| bad())?;
                }
            }
            Some(TimedPhase { room, deadline })
        };
        let entry = Entry {
            code: code.into(),
            versions,
            mode,
            hands,
            seats,
            phase,
            touched,
            listed,
            name,
            grant,
        };
        // Canonical record equality also refuses missing/duplicate/unknown fields,
        // encoding drift, changed transcript and unsupported rules/schema.
        if entry.durable_record(record.generation)? != *record {
            return Err(bad());
        }
        Ok(entry)
    }
}
impl Registry {
    pub fn recover(store: Arc<FileRoomStore>, now: u64) -> Result<Self, StoreError> {
        let archived = if store.archive_enabled() {
            store.archive_summary()?.records
        } else {
            0
        };
        let keys = store.keys(RETAINED_LIMIT)?;
        store.advance_time(now, !keys.is_empty() || archived > 0)?;
        let mut registry = Self::default();
        let mut known = BTreeMap::new();
        for code in keys {
            let record = store.get(&code)?.ok_or_else(bad)?;
            let entry = Entry::recover_record(&code, &record)?;
            if entry.touched > now {
                return Err(bad());
            }
            known.insert(code.clone(), record.generation);
            if now.saturating_sub(entry.touched) < TTL {
                registry.rooms.insert(code, entry);
            }
        }
        if registry.rooms.len() > ROOM_LIMIT {
            return Err(StoreError::Capacity);
        }
        registry.occupied = known.keys().cloned().collect();
        registry.durable = Some(DurableState {
            store,
            known,
            blocked: false,
        });
        Ok(registry)
    }
    pub(super) fn transaction(
        &mut self,
        target: Option<&str>,
        now: u64,
        op: impl FnOnce(&mut Registry) -> Res<Value>,
    ) -> Res<Value> {
        let Some(d) = self.durable.as_mut() else {
            return op(self);
        };
        let unavailable = || fail(503, "durable room store unavailable; recovery required");
        if d.blocked {
            return Err(unavailable());
        }
        if d.store.advance_time(now, true).is_err() {
            d.blocked = true;
            return Err(unavailable());
        }
        let keys = d.store.keys(RETAINED_LIMIT).map_err(|_| {
            d.blocked = true;
            unavailable()
        })?;
        if keys.iter().ne(d.known.keys()) {
            d.blocked = true;
            return Err(unavailable());
        }
        // The directory/create entry point verifies all currently visible
        // records, and targeted operations verify their exact active record.
        for (code, entry) in &self.rooms {
            if target.is_some_and(|target| target != code.as_str()) {
                continue;
            }
            let generation = *d.known.get(code).ok_or_else(unavailable)?;
            let expected = entry
                .durable_record(generation)
                .map_err(|_| unavailable())?;
            if !matches!(d.store.get(code),Ok(Some(actual)) if actual==expected) {
                d.blocked = true;
                return Err(unavailable());
            }
        }
        let mut candidate = Self {
            rooms: self.rooms.clone(),
            draining: self.draining,
            occupied: self.occupied.clone(),
            durable: None,
        };
        let response = op(&mut candidate);
        let mut change = None;
        for (code, entry) in &candidate.rooms {
            let old = self.rooms.get(code);
            let generation = d.known.get(code).copied();
            let same = if let (Some(old), Some(g)) = (old, generation) {
                old.durable_record(g).map_err(|_| unavailable())?
                    == entry.durable_record(g).map_err(|_| unavailable())?
            } else {
                false
            };
            if same {
                continue;
            }
            if change.is_some() {
                d.blocked = true;
                return Err(unavailable());
            }
            if generation.is_none() && d.known.len() >= RETAINED_LIMIT {
                return Err(fail(503, "retained room capacity reached"));
            }
            let next_generation = match generation {
                Some(g) => g.checked_add(1).ok_or_else(unavailable)?,
                None => 0,
            };
            change = Some((
                code.clone(),
                generation,
                entry
                    .durable_record(next_generation)
                    .map_err(|_| unavailable())?,
            ));
        }
        if let Some((code, expected, next)) = change {
            if d.store.compare_and_swap(&code, expected, &next).is_err() {
                // Readback distinguishes a visible candidate from a definite
                // old/missing record. It cannot prove failed directory fsync
                // durable; refuse success and block further access until a
                // fresh operator recovery performs fsync and validates all records.
                let previous = match expected {
                    Some(g) => self
                        .rooms
                        .get(&code)
                        .and_then(|entry| entry.durable_record(g).ok()),
                    None => None,
                };
                let result = d.store.get(&code);
                let message = match result {
                    Ok(Some(actual)) if actual == next => {
                        "durable outcome unknown; recovery required"
                    }
                    Ok(Some(actual)) if previous.as_ref() == Some(&actual) => {
                        "durable commit refused; prior record visible; recovery required"
                    }
                    Ok(None) if expected.is_none() => {
                        "durable creation refused; no record visible; recovery required"
                    }
                    _ => "durable room store unavailable; recovery required",
                };
                d.blocked = true;
                return Err(fail(503, message));
            }
            d.known.insert(code.clone(), next.generation);
            candidate.occupied.insert(code);
        }
        self.rooms = candidate.rooms;
        self.occupied = candidate.occupied;
        response
    }
}

impl Registry {
    /// Explicit internal operator maintenance, disabled on the default store.
    /// Select only protocol-2 records expired under the existing TTL. A batch
    /// preflight refuses insufficient archive budget before moving anything;
    /// each record move is independently atomic and durably acknowledged.
    pub fn archive_expired(&mut self, now: u64, max_rooms: usize) -> Res<Value> {
        if max_rooms == 0 || max_rooms > RETAINED_LIMIT {
            return Err(fail(422, "invalid archive batch size"));
        }
        let d = self
            .durable
            .as_mut()
            .ok_or_else(|| fail(409, "cold archive not enabled"))?;
        if !d.store.archive_enabled() {
            return Err(fail(409, "cold archive not enabled"));
        }
        let unavailable = || fail(503, "durable archive unavailable; recovery required");
        if d.blocked {
            return Err(unavailable());
        }
        if d.store.advance_time(now, true).is_err() {
            d.blocked = true;
            return Err(unavailable());
        }
        let keys = d.store.keys(RETAINED_LIMIT).map_err(|_| {
            d.blocked = true;
            unavailable()
        })?;
        if keys.iter().ne(d.known.keys()) {
            d.blocked = true;
            return Err(unavailable());
        }
        let mut candidates = Vec::new();
        for code in keys {
            let record = match d.store.get(&code) {
                Ok(Some(r)) => r,
                _ => {
                    d.blocked = true;
                    return Err(unavailable());
                }
            };
            if d.known.get(&code) != Some(&record.generation) {
                d.blocked = true;
                return Err(unavailable());
            }
            if let Some(resident) = self.rooms.get(&code) {
                if !matches!(resident.durable_record(record.generation),Ok(actual) if actual==record)
                {
                    d.blocked = true;
                    return Err(unavailable());
                }
            }
            let entry = match Entry::recover_record(&code, &record) {
                Ok(e) => e,
                Err(_) => {
                    d.blocked = true;
                    return Err(unavailable());
                }
            };
            if entry.touched > now {
                d.blocked = true;
                return Err(unavailable());
            }
            if now - entry.touched >= TTL {
                candidates.push((entry.touched, code));
            }
        }
        candidates.sort();
        let selected: Vec<String> = candidates
            .into_iter()
            .take(max_rooms)
            .map(|(_, code)| code)
            .collect();
        match d.store.archive_preflight(&selected) {
            Ok(()) => (),
            Err(StoreError::Capacity) => {
                return Err(fail(
                    503,
                    "cold archive budget exhausted; no room discarded",
                ))
            }
            Err(_) => {
                d.blocked = true;
                return Err(unavailable());
            }
        }
        let mut archived = 0usize;
        for code in selected {
            let record = match d.store.get(&code) {
                Ok(Some(r)) => r,
                _ => {
                    d.blocked = true;
                    return Err(unavailable());
                }
            };
            if d.known.get(&code) != Some(&record.generation) {
                d.blocked = true;
                return Err(unavailable());
            }
            if let Some(resident) = self.rooms.get(&code) {
                if !matches!(resident.durable_record(record.generation),Ok(actual) if actual==record)
                {
                    d.blocked = true;
                    return Err(unavailable());
                }
            }
            let entry = match Entry::recover_record(&code, &record) {
                Ok(e) => e,
                Err(_) => {
                    d.blocked = true;
                    return Err(unavailable());
                }
            };
            if now.saturating_sub(entry.touched) < TTL {
                d.blocked = true;
                return Err(unavailable());
            }
            match d.store.archive_record(&code, &record) {
                Ok(()) => {
                    d.known.remove(&code);
                    self.occupied.remove(&code);
                    self.rooms.remove(&code);
                    archived += 1;
                }
                // Post-rename failure may have moved the record. Do not retry
                // or advertise success; reopen both durable directories.
                Err(_) => {
                    let visible = d.store.archived_record_visible(&code, &record);
                    d.blocked = true;
                    return Err(if visible {
                        fail(
                            503,
                            "archive move visible; durability unconfirmed; recovery required",
                        )
                    } else {
                        unavailable()
                    });
                }
            }
        }
        let summary = d.store.archive_summary().map_err(|_| {
            d.blocked = true;
            unavailable()
        })?;
        Ok(
            json!({"archived":archived,"archiveRecords":summary.records,"archiveBytes":summary.bytes,"retained":d.known.len()}),
        )
    }
}

impl Registry {
    /// Internal operator projection only, never a public room rejoin or HTTP
    /// endpoint. Legacy results remain peer agreement, not physics authority.
    pub fn archived_result(&mut self, code: &str) -> Res<Value> {
        if !valid_code(code) {
            return Err(fail(404, "archived room not found"));
        }
        let d = self
            .durable
            .as_mut()
            .ok_or_else(|| fail(409, "cold archive not enabled"))?;
        if !d.store.archive_enabled() {
            return Err(fail(409, "cold archive not enabled"));
        }
        if d.blocked {
            return Err(fail(503, "durable archive unavailable; recovery required"));
        }
        let record = match d.store.archived_record(code) {
            Ok(Some(record)) => record,
            Ok(None) => return Err(fail(404, "archived room not found")),
            Err(_) => {
                d.blocked = true;
                return Err(fail(503, "durable archive unavailable; recovery required"));
            }
        };
        let entry = match Entry::recover_record(code, &record) {
            Ok(e) => e,
            Err(_) => {
                d.blocked = true;
                return Err(fail(503, "durable archive unavailable; recovery required"));
            }
        };
        let mut state = json!({"code":code,"status":"waiting","transcriptHash":"","resultState":"","result":"","serverAuthoritative":false,"replayRecords":record.replay_prefix.len()});
        if let Some(phase) = entry.phase {
            let room = phase.room();
            state["status"] = json!(if room.status() == Status::Planning {
                "planning"
            } else {
                "finished"
            });
            if room.status() == Status::Committed {
                let blue = room.turns[0]
                    .as_ref()
                    .ok_or_else(|| fail(503, "durable archive invalid"))?;
                let amber = room.turns[1]
                    .as_ref()
                    .ok_or_else(|| fail(503, "durable archive invalid"))?;
                state["transcriptHash"] = json!(transcript(&blue.canonical, &amber.canonical));
                match room.peer_agreement() {
                    PeerAgreement::Pending => (),
                    PeerAgreement::Different => state["resultState"] = json!("different"),
                    PeerAgreement::Agreed(w) => {
                        state["resultState"] = json!("agreed");
                        state["result"] = json!(winner(w));
                    }
                }
            }
        }
        Ok(state)
    }
}
