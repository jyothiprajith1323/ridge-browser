use ridge_policy::{Broker, Error::*, Resource::*, Role::*};
#[test]
fn public_reads_only() {
    let (b, _) = Broker::new();
    let a = b.session(Researcher);
    assert!(a.read(PublicGuide).is_ok());
    assert_eq!(a.read(PrivateProfile), Err(Forbidden));
    assert_eq!(a.propose("edit"), Err(Forbidden));
}
#[test]
fn same_role_different_session() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let other = b.session(Editor);
    let id = a.propose("exact").unwrap();
    r.decide(&id, true).unwrap();
    assert_eq!(other.execute(&id), Err(Forbidden));
    assert_eq!(other.cancel(&id), Err(Forbidden));
    assert_eq!(a.execute(&id), Ok(1));
    assert_eq!(r.fixture(), ("exact".into(), 1));
}
#[test]
fn rejects_other_broker_and_restart() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let old = a.propose("old").unwrap();
    r.decide(&old, true).unwrap();
    drop((a, b, r));
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let new = a.propose("new").unwrap();
    assert_eq!(r.decide(&old, true), Err(Unknown));
    assert_eq!(a.execute(&old), Err(Unknown));
    assert_eq!(a.execute(&new), Err(Pending));
}
#[test]
fn rejection_and_revocation() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    for granted in [true, false] {
        let id = a.propose("pending").unwrap();
        if granted {
            r.decide(&id, true).unwrap();
        }
        r.decide(&id, false).unwrap();
        assert_eq!(a.execute(&id), Err(Unknown));
    }
    let id = a.propose("revoke").unwrap();
    r.decide(&id, true).unwrap();
    r.revoke(&a).unwrap();
    assert_eq!(a.execute(&id), Err(Revoked));
    assert_eq!(a.propose("new"), Err(Revoked));
    assert_eq!(r.fixture(), ("".into(), 0));
}
#[test]
fn stale_and_replay() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let id = a.propose("A").unwrap();
    let other = a.propose("B").unwrap();
    assert_eq!(r.review(&id).unwrap().text, "A");
    for h in [&id, &other] {
        r.decide(h, true).unwrap()
    }
    assert_eq!(r.decide(&id, true), Err(Invalid));
    assert_eq!(a.execute(&id), Ok(1));
    assert_eq!(a.execute(&id), Err(Unknown));
    assert_eq!(a.execute(&other), Err(Stale));
}
#[test]
fn stop_and_cancel() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let id = a.propose("before").unwrap();
    a.cancel(&id).unwrap();
    assert_eq!(r.decide(&id, true), Err(Unknown));
    let id = a.propose("stop").unwrap();
    r.decide(&id, true).unwrap();
    r.stop();
    assert_eq!(a.execute(&id), Err(Stopped));
    assert_eq!(b.session(Editor).read(PublicGuide), Err(Stopped));
    assert_eq!(a.propose("later"), Err(Stopped));
}
#[test]
fn input_and_queue_bounds() {
    let (b, _) = Broker::new();
    let a = b.session(Editor);
    for text in [" ", "\ninvalid", &"a".repeat(4097)] {
        assert_eq!(a.propose(text), Err(Invalid))
    }
    for _ in 0..32 {
        a.propose("valid").unwrap();
    }
    assert_eq!(a.propose("extra"), Err(Busy));
}
#[test]
fn concurrent_requests_write_once() {
    let (b, r) = Broker::new();
    let a = b.session(Editor);
    let id = a.propose("once").unwrap();
    r.decide(&id, true).unwrap();
    std::thread::scope(|scope| {
        let threads: Vec<_> = (0..8).map(|_| scope.spawn(|| a.execute(&id))).collect();
        assert_eq!(
            threads
                .into_iter()
                .map(|t| t.join().unwrap())
                .filter(Result::is_ok)
                .count(),
            1
        );
    });
    assert_eq!(r.fixture(), ("once".into(), 1));
}
