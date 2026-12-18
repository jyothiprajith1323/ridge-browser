#![forbid(unsafe_code)]
use ridge_policy::{Actor::*, Broker, Error::*, Resource::*, PROTOCOL_VERSION};
fn main() {
    let mut b = Broker::default();
    println!("Ridge v{PROTOCOL_VERSION} policy demo | simulated review, no network");
    println!("Allowed read: {}", b.read(PublicGuide).unwrap());
    assert_eq!(b.read(PrivateProfile), Err(Forbidden));
    assert_eq!(b.propose(Researcher, "edit"), Err(Forbidden));
    println!("Private read and researcher write blocked");
    let id = b.propose(Editor, "Synthetic README update").unwrap();
    assert_eq!(b.execute(Editor, id), Err(Pending));
    println!("Awaiting review: {:?}", b.review(id).unwrap());
    b.decide(id, true).unwrap();
    println!(
        "Approved fixture revision {}",
        b.execute(Editor, id).unwrap()
    );
    assert_eq!(b.execute(Editor, id), Err(Unknown));
    b.stop();
    assert_eq!(b.read(PublicGuide), Err(Stopped));
    println!("Replay rejected. Emergency stop verified.");
}
