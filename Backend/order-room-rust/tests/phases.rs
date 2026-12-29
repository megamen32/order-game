use order_room_core::*;

struct Engine;
impl DeterministicEngine for Engine {
    fn resolve(&self, base: &[u8], turns: [&[u8]; 2], horizon: u32) -> Result<Resolution, Error> {
        assert_eq!(horizon, 10);
        if turns[0] == b"win" { return Ok(Resolution::Won(Winner::Blue)); }
        let mut next = base.to_vec();
        next.extend_from_slice(turns[0]);
        next.extend_from_slice(turns[1]);
        Ok(Resolution::Checkpoint(next))
    }
}
fn start() -> Room {
    let versions=Versions::new(3,"7.0","7.0",1,1).unwrap();
    let mut rules=Rules::legacy(DeckMode::All);
    rules.checkpoint_steps=Some(10);
    Room::start(versions,rules,b"zero".to_vec(),[vec![],vec![]]).unwrap()
}
#[test]
fn same_phase_concurrent_seats_and_retry_freeze_history() {
    let room=start();
    let a=room.submit(Seat::Blue,0,room.revision(),b"a".to_vec()).unwrap();
    assert_eq!(a.view(Seat::Amber).opponent_turn,None);
    let b=a.submit(Seat::Amber,0,room.revision(),b"b".to_vec()).unwrap();
    assert_eq!(b.submit(Seat::Blue,0,room.revision(),b"a".to_vec()).unwrap(),b);
    let frozen=b.resolve(&Engine).unwrap();
    assert_eq!(frozen.phase(),1);
    assert_eq!(frozen.base_snapshot(),b"zeroab");
    assert_eq!(frozen.history()[0].turns(),[b"a".as_slice(),b"b".as_slice()]);
    assert_eq!(frozen.submit(Seat::Blue,0,room.revision(),b"late".to_vec()),Err(Error::StalePhase));
    let future=frozen.submit(Seat::Blue,1,frozen.revision(),b"c".to_vec()).unwrap();
    assert_eq!(future.history(),frozen.history());
}
#[test]
fn winner_at_horizon_is_finished_and_cannot_start_new_zero() {
    let r=start();
    let a=r.submit(Seat::Blue,0,r.revision(),b"win".to_vec()).unwrap();
    let b=a.submit(Seat::Amber,0,r.revision(),b"b".to_vec()).unwrap();
    let finished=b.resolve(&Engine).unwrap();
    assert_eq!(finished.status(),Status::Finished(Winner::Blue));
    assert_eq!(finished.phase(),0);
    assert_eq!(finished.submit(Seat::Blue,0,finished.revision(),b"changed".to_vec()),Err(Error::NotPlanning));
}
