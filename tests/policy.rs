use ridge_policy::{Actor::*, Broker, Error::*, Resource::*};
#[test]
fn public_reads_only() {
    let b = Broker::default();
    assert!(b.read(PublicGuide).is_ok());
    assert_eq!(b.read(PrivateProfile), Err(Forbidden));
}
#[test]
fn researcher_cannot_write_or_steal_an_approval() {
    let mut b = Broker::default();
    assert_eq!(b.propose(Researcher, "update"), Err(Forbidden));
    let id = b.propose(Editor, "update").unwrap();
    b.decide(id, true).unwrap();
    assert_eq!(b.execute(Researcher, id), Err(Forbidden));
    assert_eq!(b.execute(Editor, id), Ok(1));
}
#[test]
fn explicit_rejection_is_final() {
    let mut b = Broker::default();
    let id = b.propose(Editor, "blocked").unwrap();
    assert_eq!(b.execute(Editor, id), Err(Pending));
    b.decide(id, false).unwrap();
    assert_eq!(b.execute(Editor, id), Err(Unknown));
    assert_eq!(b.fixture(), ("", 0));
}
#[test]
fn immutable_proposal_and_replay() {
    let mut b = Broker::default();
    let id = b.propose(Editor, "exact").unwrap();
    assert_eq!(b.review(id).unwrap().text, "exact");
    b.decide(id, true).unwrap();
    assert_eq!(b.decide(id, true), Err(Invalid));
    assert_eq!(b.execute(Editor, id), Ok(1));
    assert_eq!(b.execute(Editor, id), Err(Unknown));
    assert_eq!(b.fixture(), ("exact", 1));
}
#[test]
fn changed_revision_requires_new_review() {
    let mut b = Broker::default();
    let a = b.propose(Editor, "A").unwrap();
    let c = b.propose(Editor, "B").unwrap();
    for id in [a, c] {
        b.decide(id, true).unwrap()
    }
    b.execute(Editor, c).unwrap();
    assert_eq!(b.execute(Editor, a), Err(Stale));
    assert_eq!(b.fixture(), ("B", 1));
}
#[test]
fn emergency_stop_blocks_existing_and_new_jobs() {
    let mut b = Broker::default();
    let id = b.propose(Editor, "new").unwrap();
    b.decide(id, true).unwrap();
    b.stop();
    assert_eq!(b.execute(Editor, id), Err(Stopped));
    assert_eq!(b.read(PublicGuide), Err(Stopped));
    assert_eq!(b.propose(Editor, "new"), Err(Stopped));
}
#[test]
fn input_and_queue_bounds() {
    let mut b = Broker::default();
    for invalid in [" ", "\ninvalid", &"a".repeat(4097)] {
        assert_eq!(b.propose(Editor, invalid), Err(Invalid))
    }
    for _ in 0..32 {
        b.propose(Editor, "valid").unwrap();
    }
    assert_eq!(b.propose(Editor, "extra"), Err(Busy));
}
#[test]
fn serialized_concurrent_requests_write_once() {
    use std::sync::{Arc, Mutex};
    let mut b = Broker::default();
    let id = b.propose(Editor, "once").unwrap();
    b.decide(id, true).unwrap();
    let shared = Arc::new(Mutex::new(b));
    let threads: Vec<_> = (0..8)
        .map(|_| {
            let shared = Arc::clone(&shared);
            std::thread::spawn(move || shared.lock().unwrap().execute(Editor, id))
        })
        .collect();
    let outcomes: Vec<_> = threads.into_iter().map(|t| t.join().unwrap()).collect();
    assert_eq!(outcomes.iter().filter(|r| r.is_ok()).count(), 1);
    assert_eq!(shared.lock().unwrap().fixture(), ("once", 1));
}
