#![forbid(unsafe_code)]
mod mcp;
use ridge_policy::{Broker, Error::*, Resource::*, Role::*};
fn main() {
    match std::env::args().skip(1).collect::<Vec<_>>().as_slice() {
        [cmd] if cmd == "mcp" => {
            if let Err(error) = mcp::serve() {
                eprintln!("I/O failure: {error}");
                std::process::exit(1)
            }
            return;
        }
        [] => {}
        [cmd] if cmd == "demo" => {}
        _ => {
            eprintln!("usage: ridge [demo|mcp]");
            std::process::exit(2)
        }
    }
    let (broker, reviewer) = Broker::new();
    let a = broker.session(Editor);
    println!("Ridge policy demo | simulated review, no network");
    println!("Allowed read: {}", a.read(PublicGuide).unwrap());
    assert_eq!(a.read(PrivateProfile), Err(Forbidden));
    assert_eq!(broker.session(Researcher).propose("edit"), Err(Forbidden));
    let id = a.propose("Synthetic README update").unwrap();
    assert_eq!(a.execute(&id), Err(Pending));
    println!("Review: {:?}", reviewer.review(&id).unwrap());
    reviewer.decide(&id, true).unwrap();
    println!("Approved fixture revision {}", a.execute(&id).unwrap());
    assert_eq!(a.execute(&id), Err(Unknown));
    reviewer.stop();
    assert_eq!(a.read(PublicGuide), Err(Stopped));
    println!("Replay rejected. Emergency stop verified.");
}
