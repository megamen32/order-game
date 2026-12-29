use order_room_core::*;
struct Validator;
impl ScenarioValidator for Validator {
    fn validate(
        &self,
        _: &Versions,
        _: Seat,
        _: &[u8],
        scenario: &[u8],
    ) -> Result<ValidatedScenario, Error> {
        Ok(ValidatedScenario {
            canonical: scenario.to_vec(),
            spent: Default::default(),
        })
    }
}
fn start() -> Room {
    Room::start(
        Versions::new(2, "7.0", "7.0", 1, 1).unwrap(),
        Rules::legacy(DeckMode::All),
        vec![],
        [vec![], vec![]],
    )
    .unwrap()
}
#[test]
fn shared_deadline_only_fills_uncommitted_seat() {
    let r = start();
    let timed = TimedPhase::open(r, 1000).unwrap();
    let committed = timed
        .submit(
            Seat::Amber,
            0,
            2,
            b"amber".to_vec(),
            60999,
            &Validator,
            |_| b"empty".to_vec(),
        )
        .unwrap();
    assert_eq!(committed.deadline(), Some(61000));
    let finished = committed
        .advance(61000, &Validator, |_| b"empty".to_vec())
        .unwrap();
    assert_eq!(finished.deadline(), None);
    assert_eq!(
        finished.room().view(Seat::Amber).opponent_turn,
        Some(b"empty".to_vec())
    );
    assert_eq!(
        finished.room().view(Seat::Blue).opponent_turn,
        Some(b"amber".to_vec())
    );
    assert_eq!(finished.room().revision(), 4);
    assert_eq!(
        finished.submit(
            Seat::Blue,
            0,
            2,
            b"late".to_vec(),
            61000,
            &Validator,
            |_| b"empty".to_vec()
        ),
        Err(Error::AlreadyCommitted)
    );
}
#[test]
fn legacy_peer_verdicts_are_not_authoritative_and_cannot_be_changed() {
    let r = start();
    let r = r
        .submit(Seat::Blue, 0, 2, b"blue".to_vec(), &Validator)
        .unwrap();
    let r = r
        .submit(Seat::Amber, 0, 2, b"amber".to_vec(), &Validator)
        .unwrap();
    let hash = |blue: &[u8], amber: &[u8]| {
        assert_eq!(blue, b"blue");
        assert_eq!(amber, b"amber");
        "test-only".into()
    };
    assert_eq!(
        r.report_legacy_result(Seat::Blue, "wrong", Winner::Blue, hash),
        Err(Error::TranscriptMismatch)
    );
    let a = r
        .report_legacy_result(Seat::Blue, "test-only", Winner::Blue, hash)
        .unwrap();
    assert_eq!(a.peer_agreement(), PeerAgreement::Pending);
    let b = a
        .report_legacy_result(Seat::Amber, "test-only", Winner::Amber, hash)
        .unwrap();
    assert_eq!(b.peer_agreement(), PeerAgreement::Different);
    assert_eq!(
        b.report_legacy_result(Seat::Amber, "test-only", Winner::Blue, hash),
        Err(Error::AlreadyCommitted)
    );
    assert_eq!(b.status(), Status::Committed);
    assert_eq!(b.revision(), r.revision());
}

#[test]
fn legacy_canonical_preserves_python_float_exponent_form() {
    let value: serde_json::Value =
        serde_json::from_str(r#"{"z":1e-07,"a":-0.0,"b":1e16,"c":1.0,"d":0.0001,"e":1e-5}"#)
            .unwrap();
    assert_eq!(
        String::from_utf8(order_room_core::scenario::canonical(&value)).unwrap(),
        r#"{"a":-0.0,"b":1e+16,"c":1.0,"d":0.0001,"e":1e-05,"z":1e-07}"#
    );
}
