use order_room_core::{
    settings::{CheckpointUnit, Horizon, Settings},
    DeckMode, Error, Versions, SHELF,
};
use serde_json::{json, Value};

fn preset(mode: DeckMode) -> Settings {
    Settings::preset(Versions::new(3, "7.0", "7.0", 1, 1).unwrap(), mode).unwrap()
}
#[test]
fn presets_and_custom_selection_use_identical_canonical_schema() {
    for mode in [DeckMode::All, DeckMode::Random] {
        let p = preset(mode);
        let wire = p.encode();
        assert_eq!(wire["deck"]["allowedCards"], json!(SHELF));
        assert_eq!(Settings::decode(&wire).unwrap().encode(), wire);
    }
    let mut wire = preset(DeckMode::Random).encode();
    wire["deck"]["allowedCards"] = json!(["Push", "CreateCube", "Pause"]);
    let custom = Settings::decode(&wire).unwrap();
    assert_eq!(
        custom.encode()["deck"]["allowedCards"],
        json!(["CreateCube", "Push", "Pause"])
    );
    let rules = custom.core_rules_without_engine().unwrap();
    assert_eq!(rules.allowed.len(), 3);
    assert_eq!(rules.mode, DeckMode::Random);
    assert_ne!(custom, preset(DeckMode::Random));
}
#[test]
fn checkpoint_units_explicit_and_never_implicitly_activated() {
    for (wire_unit, unit) in [
        ("commonRound", CheckpointUnit::CommonRound),
        ("playerTurn", CheckpointUnit::PlayerTurn),
        ("timelineStep", CheckpointUnit::TimelineStep),
    ] {
        let mut wire = preset(DeckMode::All).encode();
        wire["checkpoint"] = json!({"steps":10,"unit":wire_unit});
        let s = Settings::decode(&wire).unwrap();
        assert_eq!(s.horizon(), Some(Horizon { steps: 10, unit }));
        assert_eq!(s.core_rules_without_engine(), Err(Error::UnsupportedEngine));
        assert_eq!(s.encode(), wire);
    }
    let mut wire = preset(DeckMode::All).encode();
    wire["checkpoint"] = json!({"steps":10});
    assert_eq!(Settings::decode(&wire), Err(Error::InvalidRules));
}
#[test]
fn strict_schema_and_exact_compatibility_refuse_unknown_or_unpinned_rules() {
    let original = preset(DeckMode::All);
    let mut cases: Vec<Value> = vec![];
    let mut w = original.encode();
    w["protocol"] = json!(2);
    cases.push(w);
    let mut w = original.encode();
    w["rulesSchema"] = json!(2);
    cases.push(w);
    let mut w = original.encode();
    w["snapshotSchema"] = json!(0);
    cases.push(w);
    let mut w = original.encode();
    w["unexpected"] = json!(true);
    cases.push(w);
    let mut w = original.encode();
    w["deck"]["policy"] = json!("invented");
    cases.push(w);
    let mut w = original.encode();
    w["deck"]["allowedCards"] = json!(["Push", "Push", "CreateCube"]);
    cases.push(w);
    let mut w = original.encode();
    w["deck"]["allowedCards"] = json!(["Push", "FutureCard", "CreateCube"]);
    cases.push(w);
    let mut w = original.encode();
    w["deck"]["allowedCards"] = json!(["Push"]);
    cases.push(w);
    let mut w = original.encode();
    w["checkpoint"] = json!({"unit":"timelineStep","steps":0});
    cases.push(w);
    let mut w = original.encode();
    w["checkpoint"] = json!({"unit":"timelineStep","steps":10001});
    cases.push(w);
    for w in cases {
        assert!(Settings::decode(&w).is_err(), "{w}");
    }
    let changed =
        Settings::preset(Versions::new(3, "7.0", "8.0", 1, 1).unwrap(), DeckMode::All).unwrap();
    assert_eq!(original.compatible(&changed), Err(Error::VersionMismatch));
    assert_eq!(
        original.compatible(&preset(DeckMode::Random)),
        Err(Error::InvalidRules)
    );
    assert!(
        Settings::preset(Versions::new(2, "7.0", "7.0", 1, 1).unwrap(), DeckMode::All).is_err()
    );
}
