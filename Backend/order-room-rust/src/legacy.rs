//! Candidate protocol-2 I/O boundary. No checkpoint capability advertised.
use crate::scenario::{empty, LegacyValidator};
use crate::*;
use base64::{engine::general_purpose::URL_SAFE_NO_PAD, Engine as _};
use rand::{rngs::OsRng, RngCore};
use serde_json::{json, Value};
use sha2::{Digest, Sha256};
use std::collections::{BTreeMap, BTreeSet};
mod durable;
use durable::DurableState;
use subtle::ConstantTimeEq;
use unicode_general_category::{get_general_category, GeneralCategory};

const TTL: u64 = 30 * 60 * 1000;
const GRANT_TTL: u64 = 120000;
const ROOM_LIMIT: usize = 128;
pub const MAX_BODY: usize = 128 * 1024;
type Res<T> = Result<T, Failure>;
#[derive(Clone, Debug)]
pub struct Failure(pub u16, pub &'static str);
fn fail(status: u16, message: &'static str) -> Failure {
    Failure(status, message)
}
fn hash(s: &str) -> [u8; 32] {
    Sha256::digest(s.as_bytes()).into()
}
fn transcript(blue: &[u8], amber: &[u8]) -> String {
    let mut h = Sha256::new();
    h.update(blue);
    h.update(b"\n");
    h.update(amber);
    h.finalize().iter().map(|b| format!("{b:02x}")).collect()
}
fn token() -> String {
    let mut b = [0u8; 32];
    OsRng.fill_bytes(&mut b);
    URL_SAFE_NO_PAD.encode(b)
}
fn room_code() -> String {
    let mut b = [0u8; 5];
    OsRng.fill_bytes(&mut b);
    b.iter().map(|x| format!("{x:02X}")).collect()
}
fn valid_token(s: &str) -> bool {
    s.len() == 43
        && s.bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
}
fn valid_code(s: &str) -> bool {
    s.len() == 10
        && s.bytes()
            .all(|b| b.is_ascii_digit() || (b'A'..=b'F').contains(&b))
}
fn auth_match(a: &[u8; 32], b: &[u8; 32]) -> bool {
    bool::from(a.ct_eq(b))
}
fn mode(data: &Value) -> Res<DeckMode> {
    match data.get("cardMode") {
        None => Ok(DeckMode::All),
        Some(v) => match v.as_str() {
            Some("all") => Ok(DeckMode::All),
            Some("random") => Ok(DeckMode::Random),
            _ => Err(fail(422, "unsupported card mode")),
        },
    }
}
fn versions(data: &Value) -> Res<Versions> {
    if data["protocol"].as_u64() != Some(2)
        || data.get("rules").is_some()
        || data.get("checkpointSteps").is_some()
    {
        return Err(fail(422, "unsupported protocol or physics"));
    }
    Versions::new(
        2,
        data["engineVersion"].as_str().unwrap_or(""),
        data["physicsVersion"].as_str().unwrap_or(""),
        1,
        1,
    )
    .map_err(|_| fail(422, "unsupported protocol or physics"))
}
fn wire_mode(m: DeckMode) -> &'static str {
    match m {
        DeckMode::All => "all",
        DeckMode::Random => "random",
    }
}
fn winner(v: Winner) -> &'static str {
    match v {
        Winner::Blue => "LeftWins",
        Winner::Amber => "RightWins",
        Winner::Draw => "Draw",
    }
}
fn convert(e: Error) -> Failure {
    match e {
        Error::CardUnavailable => fail(422, "card not in hand"),
        Error::InvalidScenario | Error::OversizedScenario => fail(422, "invalid scenario"),
        Error::AlreadyCommitted => fail(409, "turn already committed"),
        Error::StaleRevision | Error::StalePhase | Error::NotPlanning => {
            fail(409, "not current round")
        }
        _ => fail(409, "invalid room transition"),
    }
}
#[derive(Clone)]
struct Grant {
    token: [u8; 32],
    challenge: [u8; 32],
    expires: u64,
}
#[derive(Clone)]
struct Entry {
    code: String,
    versions: Versions,
    mode: DeckMode,
    hands: [Vec<&'static str>; 2],
    seats: [Option<[u8; 32]>; 2],
    phase: Option<TimedPhase>,
    touched: u64,
    listed: bool,
    name: String,
    grant: Option<Grant>,
}
impl Entry {
    fn auth(&self, t: &str) -> Res<Seat> {
        if !valid_token(t) {
            return Err(fail(401, "authorization required"));
        }
        let d = hash(t);
        for (i, s) in self.seats.iter().enumerate() {
            if s.as_ref().is_some_and(|x| auth_match(x, &d)) {
                return Ok(if i == 0 { Seat::Blue } else { Seat::Amber });
            }
        }
        Err(fail(403, "not a room player"))
    }
    fn advance(&mut self, now: u64) -> Res<()> {
        if let Some(p) = &self.phase {
            let deadline = p.deadline();
            self.phase = Some(
                p.advance(now, &LegacyValidator { mode: self.mode }, |s| {
                    empty(s, &self.versions)
                })
                .map_err(convert)?,
            );
            if let Some(deadline) = deadline {
                if now >= deadline {
                    self.touched = deadline;
                }
            }
        }
        Ok(())
    }
    fn public(&self, viewer: Seat, now: u64) -> Value {
        let mut state = json!({"code":self.code,"status":"waiting","revision":1,"activeSide":0,"blueReady":false,"amberReady":false,"deadlineUnixMs":0,"serverTimeUnixMs":now,"blue":"","amber":"","transcriptHash":"","resultState":"","result":"","cardMode":wire_mode(self.mode)});
        if let Some(p) = &self.phase {
            let room = p.room();
            let left = room.view(Seat::Blue);
            let right = room.view(Seat::Amber);
            state["revision"] = json!(room.revision());
            state["deadlineUnixMs"] = json!(p.deadline().unwrap_or(0));
            state["blueReady"] = json!(left.own_ready);
            state["amberReady"] = json!(right.own_ready);
            if room.status() == Status::Planning {
                state["status"] = json!("planning");
            } else {
                state["status"] = json!("finished");
                if let (Some(blue), Some(amber)) = (right.opponent_turn, left.opponent_turn) {
                    state["transcriptHash"] = json!(transcript(&blue, &amber));
                    state["blue"] = json!(String::from_utf8_lossy(&blue));
                    state["amber"] = json!(String::from_utf8_lossy(&amber));
                }
            }
            match room.peer_agreement() {
                PeerAgreement::Pending => (),
                PeerAgreement::Different => state["resultState"] = json!("different"),
                PeerAgreement::Agreed(w) => {
                    state["resultState"] = json!("agreed");
                    state["result"] = json!(winner(w));
                }
            }
        }
        if self.mode == DeckMode::Random {
            state["hand"] = json!(self.hands[viewer.index()]);
        }
        state
    }
    fn join(&mut self, v: Versions, m: DeckMode, now: u64) -> Res<Value> {
        if self.phase.is_some() || v != self.versions || m != self.mode {
            return Err(fail(409, "room full, physics or card mode mismatch"));
        }
        let r = Room::start(v, Rules::legacy(m), vec![], self.hands.clone()).map_err(convert)?;
        self.phase = Some(TimedPhase::open(r, now).map_err(convert)?);
        let t = token();
        self.seats[1] = Some(hash(&t));
        self.grant = None;
        self.touched = now;
        Ok(json!({"token":t,"side":1,"state":self.public(Seat::Amber,now)}))
    }
}
/// Transport keeps bearer tokens hashed and never exposes entry/debug state.
#[derive(Default)]
pub struct Registry {
    rooms: BTreeMap<String, Entry>,
    draining: bool,
    occupied: BTreeSet<String>,
    durable: Option<DurableState>,
}
impl Registry {
    fn cleanup(&mut self, now: u64) {
        self.rooms
            .retain(|_, r| now.saturating_sub(r.touched) < TTL);
    }
    fn load(&mut self, code: &str, now: u64) -> Res<&mut Entry> {
        self.cleanup(now);
        if !valid_code(code) {
            return Err(fail(404, "room not found"));
        }
        let r = self
            .rooms
            .get_mut(code)
            .ok_or_else(|| fail(404, "room not found"))?;
        r.advance(now)?;
        Ok(r)
    }
    pub fn create(&mut self, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(None, now, |r| r.create(data, now));
        }
        let v = versions(data)?;
        let m = mode(data)?;
        let listed = match data.get("isPublic") {
            None => true,
            Some(x) => x
                .as_bool()
                .ok_or_else(|| fail(422, "invalid room visibility or name"))?,
        };
        let name = match data.get("roomName") {
            None => "",
            Some(x) => x
                .as_str()
                .ok_or_else(|| fail(422, "invalid room visibility or name"))?,
        };
        if name.chars().count() > 40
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
            return Err(fail(422, "invalid room visibility or name"));
        }
        self.cleanup(now);
        if self.draining {
            return Err(fail(503, "room creation paused for maintenance"));
        }
        if self.rooms.len() >= ROOM_LIMIT {
            return Err(fail(503, "room capacity reached"));
        }
        let mut code = room_code();
        while self.rooms.contains_key(&code) || self.occupied.contains(&code) {
            code = room_code();
        }
        let t = token();
        let rules = Rules::legacy(m);
        let mut hands = [vec![], vec![]];
        for hand in &mut hands {
            let mut words = [0u64; 32];
            for w in &mut words {
                *w = OsRng.next_u64();
            }
            *hand = rules
                .starting_hand(&words)
                .map_err(|_| fail(503, "room entropy unavailable"))?;
        }
        let r = Entry {
            code: code.clone(),
            versions: v,
            mode: m,
            hands,
            seats: [Some(hash(&t)), None],
            phase: None,
            touched: now,
            listed,
            name: if !listed {
                String::new()
            } else if name.trim().is_empty() {
                "Дуэль".into()
            } else {
                name.trim().into()
            },
            grant: None,
        };
        let reply = json!({"token":t,"side":-1,"state":r.public(Seat::Blue,now)});
        self.rooms.insert(code, r);
        Ok(reply)
    }
    pub fn list(&mut self, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(None, now, |r| r.list(data, now));
        }
        let v = versions(data)?;
        let m = mode(data)?;
        self.cleanup(now);
        let mut entries: Vec<_> = self
            .rooms
            .values()
            .filter(|r| r.listed && r.phase.is_none() && r.versions == v && r.mode == m)
            .collect();
        entries.sort_by(|a, b| b.touched.cmp(&a.touched).then(a.code.cmp(&b.code)));
        Ok(
            json!({"rooms":entries.iter().map(|r|json!({"code":r.code,"name":r.name,"players":1,"capacity":2})).collect::<Vec<_>>()}),
        )
    }
    pub fn join(&mut self, code: &str, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.join(code, data, now));
        }
        let v = versions(data)?;
        let m = mode(data)?;
        self.load(code, now)?.join(v, m, now)
    }
    pub fn get(&mut self, code: &str, t: &str, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.get(code, t, now));
        }
        let r = self.load(code, now)?;
        let seat = r.auth(t)?;
        r.touched = now;
        Ok(r.public(seat, now))
    }
    pub fn submit(&mut self, code: &str, t: &str, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.submit(code, t, data, now));
        }
        let r = self.load(code, now)?;
        let seat = r.auth(t)?;
        let scenario = data["scenario"]
            .as_str()
            .ok_or_else(|| fail(422, "invalid scenario"))?
            .as_bytes()
            .to_vec();
        let checked = LegacyValidator { mode: r.mode }
            .validate(&r.versions, seat, &[], &scenario)
            .map_err(convert)?;
        if let Some(p) = r.phase.as_ref() {
            let revision = data["revision"].as_u64().unwrap_or(0);
            let next = p
                .submit(
                    seat,
                    0,
                    revision,
                    checked.canonical,
                    now,
                    &LegacyValidator { mode: r.mode },
                    |s| empty(s, &r.versions),
                )
                .map_err(convert)?;
            if next.room().revision() != p.room().revision() {
                r.touched = now;
            }
            r.phase = Some(next);
            Ok(r.public(seat, now))
        } else {
            Err(fail(409, "not current round"))
        }
    }
    pub fn result(&mut self, code: &str, t: &str, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.result(code, t, data, now));
        }
        let r = self.load(code, now)?;
        let seat = r.auth(t)?;
        let p = r
            .phase
            .as_mut()
            .ok_or_else(|| fail(409, "invalid round result"))?;
        let verdict = match data["verdict"].as_str() {
            Some("LeftWins") => Winner::Blue,
            Some("RightWins") => Winner::Amber,
            Some("Draw") => Winner::Draw,
            _ => return Err(fail(409, "invalid round result")),
        };
        p.room = p
            .room
            .report_legacy_result(
                seat,
                data["transcriptHash"].as_str().unwrap_or(""),
                verdict,
                transcript,
            )
            .map_err(|e| {
                if e == Error::AlreadyCommitted {
                    fail(409, "result already committed")
                } else {
                    fail(409, "invalid round result")
                }
            })?;
        r.touched = now;
        Ok(r.public(seat, now))
    }
    pub fn issue_grant(&mut self, code: &str, t: &str, data: &Value, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.issue_grant(code, t, data, now));
        }
        let r = self.load(code, now)?;
        if r.auth(t)? != Seat::Blue {
            return Err(fail(403, "only the room host may grant the guest seat"));
        }
        let challenge = data["sessionChallenge"].as_str().unwrap_or("");
        if data["confirm"].as_bool() != Some(true)
            || data["side"].as_i64() != Some(1)
            || !valid_token(challenge)
        {
            return Err(fail(
                422,
                "explicit host consent, guest side and session challenge required",
            ));
        }
        if r.phase.is_some() {
            return Err(fail(409, "room is not waiting for a guest"));
        }
        if r.mode != DeckMode::All {
            return Err(fail(409, "MCP guest does not support random cards"));
        }
        let grant = token();
        let expiry = now
            .checked_add(GRANT_TTL)
            .ok_or_else(|| fail(503, "invalid grant clock"))?;
        r.grant = Some(Grant {
            token: hash(&grant),
            challenge: hash(challenge),
            expires: expiry,
        });
        r.touched = now;
        Ok(
            json!({"grant":grant,"roomCode":code,"side":1,"serverTimeUnixMs":now,"expiresUnixMs":expiry}),
        )
    }
    pub fn revoke_grant(&mut self, code: &str, t: &str, now: u64) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| r.revoke_grant(code, t, now));
        }
        let r = self.load(code, now)?;
        if r.auth(t)? != Seat::Blue {
            return Err(fail(403, "only the room host may grant the guest seat"));
        }
        r.grant = None;
        r.touched = now;
        Ok(json!({"revoked":true}))
    }
    pub fn join_mcp(
        &mut self,
        code: &str,
        data: &Value,
        grant: &str,
        challenge: &str,
        now: u64,
    ) -> Res<Value> {
        if self.durable.is_some() {
            return self.transaction(Some(code), now, |r| {
                r.join_mcp(code, data, grant, challenge, now)
            });
        }
        let refused = || fail(403, "valid room-bound MCP grant required");
        if !valid_token(grant) || !valid_token(challenge) {
            return Err(refused());
        }
        self.cleanup(now);
        let r = self.rooms.get_mut(code).ok_or_else(refused)?;
        if r.phase.is_some()
            || !r.grant.as_ref().is_some_and(|g| {
                now < g.expires
                    && auth_match(&g.token, &hash(grant))
                    && auth_match(&g.challenge, &hash(challenge))
            })
        {
            return Err(refused());
        }
        if r.mode != DeckMode::All || mode(data)? != DeckMode::All {
            return Err(fail(409, "MCP guest does not support random cards"));
        }
        r.join(versions(data)?, DeckMode::All, now)
    }
    pub fn set_draining(&mut self, enabled: bool) {
        self.draining = enabled;
    }
    pub fn maintenance_status(&mut self, now: u64) -> Value {
        if let Some(d) = self.durable.as_mut() {
            if d.blocked || d.store.advance_time(now, true).is_err() {
                d.blocked = true;
                return json!({"draining":self.draining,"retained":self.rooms.len(),"storageUnavailable":true,"ready_for_restart":false});
            }
        }
        self.cleanup(now);
        let mut waiting = 0;
        let mut planning = 0;
        let mut finished = 0;
        for r in self.rooms.values() {
            match r.phase.as_ref() {
                None => waiting += 1,
                Some(p) if p.deadline().is_some_and(|d| now < d) => planning += 1,
                _ => finished += 1,
            }
        }
        json!({"draining":self.draining,"retained":self.rooms.len(),"waiting":waiting,"planning":planning,"finished":finished,"ready_for_restart":self.draining&&self.rooms.is_empty()})
    }
}
