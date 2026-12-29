use order_room_core::*;

fn rules() -> Rules {
    Rules::legacy(DeckMode::Random)
}

#[test]
fn legacy_protocol_two_accepts_only_legacy_presets() {
    let v2 = Versions::new(2, "7.0", "7.0", 1, 1).unwrap();
    assert!(rules().compatible(&v2, &v2).is_ok());
    let mut custom = rules();
    custom.allowed.retain(|c| *c != "Fire");
    assert_eq!(custom.compatible(&v2, &v2), Err(Error::UnsupportedRules));
    let mut horizon = rules();
    horizon.checkpoint_steps = Some(10);
    assert_eq!(horizon.compatible(&v2, &v2), Err(Error::UnsupportedRules));
    let different = Versions::new(2, "7.0", "7.1", 1, 1).unwrap();
    assert_eq!(
        rules().compatible(&v2, &different),
        Err(Error::VersionMismatch)
    );
}

#[test]
fn presets_and_custom_share_one_config_and_draw_is_reproducible() {
    let all = Rules::legacy(DeckMode::All);
    assert!(all.allowed.contains(&"Push"));
    let mut random = rules();
    random.allowed.retain(|c| *c != "Fire");
    let entropy = [7u64, 4, 8, 0, 3];
    let a = random.starting_hand(&entropy).unwrap();
    assert_eq!(a, random.starting_hand(&entropy).unwrap());
    assert_eq!(a.len(), 7);
    assert!(a.iter().all(|c| random.allowed.contains(c)));
    assert!(a[..2].iter().all(|c| CREATOR_KINDS.contains(c)));
    assert!(a.contains(&"Push") && a.contains(&"Pause"));
    assert_eq!(random.starting_hand(&[1]), Err(Error::InsufficientEntropy));
}

#[test]
fn invalid_rule_settings_do_not_silently_change() {
    let mut bad = rules();
    bad.allowed.clear();
    assert_eq!(bad.validate(), Err(Error::InvalidRules));
    bad = rules();
    bad.allowed.retain(|c| *c != "Push");
    assert!(bad.validate().is_ok());
    assert!(!bad
        .starting_hand(&[1, 2, 3, 4, 5, 6, 7])
        .unwrap()
        .contains(&"Push"));
    bad = rules();
    bad.checkpoint_steps = Some(0);
    assert_eq!(bad.validate(), Err(Error::InvalidRules));
}

#[test]
fn start_refuses_fabricated_random_hand() {
    let v = Versions::new(2, "7.0", "7.0", 1, 1).unwrap();
    let r = Rules::legacy(DeckMode::Random);
    let valid = r.starting_hand(&[1, 2, 3, 4, 5]).unwrap();
    assert_eq!(
        Room::start(v, r, vec![], [vec!["Push"; 7], valid]),
        Err(Error::InvalidHand)
    );
}
