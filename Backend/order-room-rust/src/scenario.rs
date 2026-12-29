use crate::{
    DeckMode, Error, ScenarioValidator, Seat, ValidatedScenario, Versions, CREATOR_KINDS,
    MAX_SCENARIO, SHELF,
};
use serde_json::{json, Value};
use std::collections::{BTreeMap, BTreeSet};

// Python legacy contract uses sorted keys, compact Unicode JSON and
// Python's exponent thresholds. Ordinary serde JSON differs for floats.
pub fn canonical(value: &Value) -> Vec<u8> {
    fn write(value: &Value, out: &mut String) {
        match value {
            Value::Null => out.push_str("null"),
            Value::Bool(v) => out.push_str(if *v { "true" } else { "false" }),
            Value::String(s) => out.push_str(&serde_json::to_string(s).expect("string")),
            Value::Number(n) => {
                if n.is_f64() {
                    let f = n.as_f64().expect("finite JSON float");
                    if f != 0. && (f.abs() < 0.0001 || f.abs() >= 1e16) {
                        let exp = format!("{f:e}");
                        let (mantissa, exponent) =
                            exp.split_once('e').expect("scientific formatting");
                        let exponent = exponent.parse::<i32>().expect("bounded float exponent");
                        out.push_str(mantissa);
                        out.push('e');
                        out.push(if exponent < 0 { '-' } else { '+' });
                        out.push_str(&format!("{:02}", exponent.unsigned_abs()));
                    } else {
                        let decimal = f.to_string();
                        out.push_str(&decimal);
                        if !decimal.contains('.') {
                            out.push_str(".0");
                        }
                    }
                } else {
                    out.push_str(&n.to_string());
                }
            }
            Value::Array(values) => {
                out.push('[');
                for (i, v) in values.iter().enumerate() {
                    if i > 0 {
                        out.push(',');
                    }
                    write(v, out);
                }
                out.push(']');
            }
            Value::Object(values) => {
                out.push('{');
                for (i, (k, v)) in values.iter().enumerate() {
                    if i > 0 {
                        out.push(',');
                    }
                    out.push_str(&serde_json::to_string(k).expect("key"));
                    out.push(':');
                    write(v, out);
                }
                out.push('}');
            }
        }
    }
    let mut out = String::new();
    write(value, &mut out);
    out.into_bytes()
}

pub struct LegacyValidator {
    pub mode: DeckMode,
}
fn bad() -> Error {
    Error::InvalidScenario
}
fn kind(card: &Value) -> Result<&str, Error> {
    card.get("kind").and_then(Value::as_str).ok_or_else(bad)
}
fn array<'a>(v: &'a Value, key: &str) -> Result<&'a [Value], Error> {
    match v.get(key) {
        None => Ok(&[]),
        Some(x) => x.as_array().map(Vec::as_slice).ok_or_else(bad),
    }
}
fn scalar(v: &Value) -> bool {
    v.as_f64()
        .is_some_and(|x| x.is_finite() && x.abs() <= 100000.)
}
fn check_card(card: &Value, node: bool) -> Result<(), Error> {
    let k = kind(card)?;
    if (k != "Function" && !SHELF.contains(&k))
        || !matches!(
            card.get("modifier").and_then(Value::as_str),
            Some("None" | "AimAtVial" | "AxisX" | "AxisY" | "AxisZ")
        )
    {
        return Err(bad());
    }
    for key in ["parameters", "direction", "spawnEuler", "waveCenter"] {
        let a = array(card, key)?;
        if a.len() > 4 || !a.iter().all(scalar) {
            return Err(bad());
        }
    }
    for key in [
        "pauseTicks",
        "duration",
        "radius",
        "linkSlot",
        "linkRestLength",
        "repeat",
    ] {
        if card.get(key).is_some_and(|x| !scalar(x)) {
            return Err(bad());
        }
    }
    if let Some(name) = card.get("functionName") {
        if !name.is_null() && name.as_str().map_or(true, |s| s.chars().count() > 80) {
            return Err(bad());
        }
    }
    let raw = card.get("functionNodes");
    let nodes = if raw.is_some_and(Value::is_null) {
        &[][..]
    } else {
        array(card, "functionNodes")?
    };
    if (node && !nodes.is_empty()) || nodes.len() > 48 || (!nodes.is_empty() && k != "Function") {
        return Err(bad());
    }
    for (i, n) in nodes.iter().enumerate() {
        check_card(n, true)?;
        let p = n.get("parent").and_then(Value::as_i64).ok_or_else(bad)?;
        if p < -1 || p >= i as i64 {
            return Err(bad());
        }
    }
    Ok(())
}
fn expand(root: &Value, counts: &mut BTreeMap<&'static str, u16>) -> Result<(), Error> {
    let nodes = if root.get("functionNodes").is_some_and(Value::is_null) {
        &[][..]
    } else {
        array(root, "functionNodes")?
    };
    let mut children: BTreeMap<i64, Vec<usize>> = BTreeMap::new();
    for (i, n) in nodes.iter().enumerate() {
        let p = n["parent"].as_i64().ok_or_else(bad)?;
        if p >= 0 && kind(&nodes[p as usize])? != "Function" {
            return Err(bad());
        }
        children.entry(p).or_default().push(i);
    }
    fn walk(
        card: &Value,
        index: i64,
        depth: u8,
        nodes: &[Value],
        children: &BTreeMap<i64, Vec<usize>>,
    ) -> Result<BTreeMap<&'static str, u16>, Error> {
        let k = kind(card)?;
        let body = children.get(&index).map(Vec::as_slice).unwrap_or(&[]);
        if k != "Function" {
            if !body.is_empty() || card.get("repeat").is_some_and(|v| v.as_f64() != Some(0.)) {
                return Err(bad());
            }
            let known = SHELF.into_iter().find(|x| *x == k).ok_or_else(bad)?;
            return Ok([(known, 1)].into_iter().collect());
        }
        let repeat = card
            .get("repeat")
            .and_then(Value::as_u64)
            .filter(|r| *r <= 8)
            .ok_or_else(bad)? as u16;
        if depth >= 3 || body.is_empty() {
            return Err(bad());
        }
        let mut one = BTreeMap::new();
        for &i in body {
            for (k, v) in walk(&nodes[i], i as i64, depth + 1, nodes, children)? {
                let entry = one.entry(k).or_insert(0u16);
                *entry = entry.checked_add(v).ok_or_else(bad)?;
            }
        }
        if one.values().map(|x| u32::from(*x)).sum::<u32>() * u32::from(repeat) > 128 {
            return Err(bad());
        }
        Ok(one
            .into_iter()
            .filter_map(|(k, v)| {
                let n = v * repeat;
                (n > 0).then_some((k, n))
            })
            .collect())
    }
    for (k, v) in walk(root, -1, 0, nodes, &children)? {
        let entry = counts.entry(k).or_insert(0);
        *entry = entry.checked_add(v).ok_or_else(bad)?;
    }
    Ok(())
}
pub fn empty(side: Seat, versions: &Versions) -> Vec<u8> {
    canonical(
        &json!({"version":1,"title":"Online","engineVersion":versions.engine(),"physicsVersion":versions.physics(),"tick":0,"hasLoopRegion":false,"loopInTick":-1,"loopOutTick":-1,"rows":[{"identity":[if side==Seat::Blue{-1}else{1},0],"cards":[]}]}),
    )
}
impl ScenarioValidator for LegacyValidator {
    fn validate(
        &self,
        versions: &Versions,
        side: Seat,
        _: &[u8],
        scenario: &[u8],
    ) -> Result<ValidatedScenario, Error> {
        if versions.protocol() != 2 {
            return Err(Error::UnsupportedRules);
        }
        if scenario.is_empty() || scenario.len() > MAX_SCENARIO {
            return Err(bad());
        }
        let value: Value = serde_json::from_slice(scenario).map_err(|_| bad())?;
        if value["version"].as_i64() != Some(1)
            || value["engineVersion"].as_str() != Some(versions.engine())
            || value["physicsVersion"].as_str() != Some(versions.physics())
            || value.get("tick").is_some_and(|v| v.as_i64() != Some(0))
            || value
                .get("hasLoopRegion")
                .is_some_and(|v| v.as_bool() != Some(false))
        {
            return Err(bad());
        }
        let rows = array(&value, "rows")?;
        if rows.is_empty() || rows.len() > 8 {
            return Err(bad());
        }
        let mut slots = BTreeSet::new();
        let mut total = 0;
        let mut spent = BTreeMap::new();
        for row in rows {
            let id = array(row, "identity")?;
            if id.len() != 2 || id[0].as_i64() != Some(if side == Seat::Blue { -1 } else { 1 }) {
                return Err(bad());
            }
            let slot = id[1].as_u64().filter(|x| *x < 8).ok_or_else(bad)?;
            if !slots.insert(slot) {
                return Err(bad());
            }
            let cards = row.get("cards").and_then(Value::as_array).ok_or_else(bad)?;
            total += cards.len();
            if cards.len() > 64 || total > 128 {
                return Err(bad());
            }
            let mut creators = 0;
            for c in cards {
                check_card(c, false)?;
                if CREATOR_KINDS.contains(&kind(c)?) {
                    creators += 1;
                }
                if self.mode == DeckMode::Random {
                    expand(c, &mut spent)?;
                }
            }
            if !cards.is_empty() && (!CREATOR_KINDS.contains(&kind(&cards[0])?) || creators != 1) {
                return Err(bad());
            }
        }
        if slots.iter().copied().ne(0..rows.len() as u64) {
            return Err(bad());
        }
        Ok(ValidatedScenario {
            canonical: canonical(&value),
            spent,
        })
    }
}
