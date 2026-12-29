//! Strict protocol-3 settings codec. This is not a public capability or
//! simulation adapter. The time-window unit is explicit so a client cannot
//! silently reinterpret a common round as one player's action or physics tick.
use crate::{DeckMode, Error, Rules, Versions, MAX_HORIZON, SHELF};
use serde_json::{json, Value};

const SETTINGS_SCHEMA: u64 = 1;
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum CheckpointUnit {
    CommonRound,
    PlayerTurn,
    TimelineStep,
}
impl CheckpointUnit {
    fn wire(self) -> &'static str {
        match self {
            Self::CommonRound => "commonRound",
            Self::PlayerTurn => "playerTurn",
            Self::TimelineStep => "timelineStep",
        }
    }
    fn parse(value: &Value) -> Result<Self, Error> {
        match value.as_str() {
            Some("commonRound") => Ok(Self::CommonRound),
            Some("playerTurn") => Ok(Self::PlayerTurn),
            Some("timelineStep") => Ok(Self::TimelineStep),
            _ => Err(Error::InvalidRules),
        }
    }
}
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub struct Horizon {
    pub steps: u32,
    pub unit: CheckpointUnit,
}
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct Settings {
    versions: Versions,
    deck: Rules,
    horizon: Option<Horizon>,
}
fn exact_keys(value: &Value, keys: &[&str]) -> bool {
    value
        .as_object()
        .is_some_and(|o| o.len() == keys.len() && keys.iter().all(|k| o.contains_key(*k)))
}
impl Settings {
    pub fn preset(versions: Versions, mode: DeckMode) -> Result<Self, Error> {
        if versions.protocol() != 3 {
            return Err(Error::UnsupportedRules);
        }
        Ok(Self {
            versions,
            deck: Rules::legacy(mode),
            horizon: None,
        })
    }
    pub fn horizon(&self) -> Option<Horizon> {
        self.horizon
    }
    pub fn versions(&self) -> &Versions {
        &self.versions
    }
    pub fn encode(&self) -> Value {
        let cards: Vec<_> = SHELF
            .into_iter()
            .filter(|c| self.deck.allowed.contains(c))
            .collect();
        let checkpoint = self
            .horizon
            .map(|h| json!({"steps":h.steps,"unit":h.unit.wire()}))
            .unwrap_or(Value::Null);
        json!({"schemaVersion":SETTINGS_SCHEMA,"protocol":self.versions.protocol(),"engineVersion":self.versions.engine(),"physicsVersion":self.versions.physics(),"rulesSchema":self.versions.rules_schema,"snapshotSchema":self.versions.snapshot_schema,
            "deck":{"policy":match self.deck.mode{DeckMode::All=>"all",DeckMode::Random=>"random"},"allowedCards":cards},"checkpoint":checkpoint})
    }
    pub fn decode(value: &Value) -> Result<Self, Error> {
        if !exact_keys(
            value,
            &[
                "schemaVersion",
                "protocol",
                "engineVersion",
                "physicsVersion",
                "rulesSchema",
                "snapshotSchema",
                "deck",
                "checkpoint",
            ],
        ) {
            return Err(Error::InvalidRules);
        }
        if value["schemaVersion"].as_u64() != Some(SETTINGS_SCHEMA)
            || value["protocol"].as_u64() != Some(3)
        {
            return Err(Error::UnsupportedRules);
        }
        let schema = |key: &str| {
            value[key]
                .as_u64()
                .and_then(|n| u16::try_from(n).ok())
                .ok_or(Error::UnsupportedRules)
        };
        let versions = Versions::new(
            3,
            value["engineVersion"]
                .as_str()
                .ok_or(Error::UnsupportedRules)?,
            value["physicsVersion"]
                .as_str()
                .ok_or(Error::UnsupportedRules)?,
            schema("rulesSchema")?,
            schema("snapshotSchema")?,
        )?;
        let deck_value = &value["deck"];
        if !exact_keys(deck_value, &["policy", "allowedCards"]) {
            return Err(Error::InvalidRules);
        }
        let mode = match deck_value["policy"].as_str() {
            Some("all") => DeckMode::All,
            Some("random") => DeckMode::Random,
            _ => return Err(Error::InvalidRules),
        };
        let rows = deck_value["allowedCards"]
            .as_array()
            .filter(|rows| !rows.is_empty() && rows.len() <= SHELF.len())
            .ok_or(Error::InvalidRules)?;
        let mut deck = Rules::legacy(mode);
        deck.allowed.clear();
        for row in rows {
            let id = row.as_str().ok_or(Error::InvalidRules)?;
            let card = SHELF
                .into_iter()
                .find(|c| *c == id)
                .ok_or(Error::InvalidRules)?;
            if !deck.allowed.insert(card) {
                return Err(Error::InvalidRules);
            }
        }
        deck.validate()?;
        let checkpoint = &value["checkpoint"];
        let horizon = if checkpoint.is_null() {
            None
        } else {
            if !exact_keys(checkpoint, &["steps", "unit"]) {
                return Err(Error::InvalidRules);
            }
            let steps = checkpoint["steps"]
                .as_u64()
                .and_then(|n| u32::try_from(n).ok())
                .filter(|n| *n > 0 && *n <= MAX_HORIZON)
                .ok_or(Error::InvalidRules)?;
            Some(Horizon {
                steps,
                unit: CheckpointUnit::parse(&checkpoint["unit"])?,
            })
        };
        Ok(Self {
            versions,
            deck,
            horizon,
        })
    }
    pub fn compatible(&self, peer: &Self) -> Result<(), Error> {
        if self.versions != peer.versions {
            return Err(Error::VersionMismatch);
        }
        if self.deck != peer.deck || self.horizon != peer.horizon {
            return Err(Error::InvalidRules);
        }
        Ok(())
    }
    /// Until the owner chooses the horizon semantics and a verified engine
    /// registers that exact unit, no settings codec may turn it into the
    /// internal checkpoint_steps field or enable an HTTP capability.
    pub fn core_rules_without_engine(&self) -> Result<Rules, Error> {
        if self.horizon.is_some() {
            return Err(Error::UnsupportedEngine);
        }
        Ok(self.deck.clone())
    }
}
