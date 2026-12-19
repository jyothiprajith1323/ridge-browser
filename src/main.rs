#![forbid(unsafe_code)]
mod mcp;
use ridge_policy::store;
use ridge_policy::{Broker, Error::*, Resource::*, Role::*};
fn main() {
    match std::env::args().skip(1).collect::<Vec<_>>().as_slice() {
        [cmd, db, args @ ..] if cmd == "store" => {
            if let Err(e) = store::run(db.as_ref(), args) {
                eprintln!("Storage error: {e}");
                std::process::exit(1)
            }
            return;
        }
        [cmd, db, args @ ..] if cmd == "job" => {
            if let Err(e) = store::run_job(db.as_ref(), args) {
                eprintln!("Job error: {e}");
                std::process::exit(1)
            }
            return;
        }
        [cmd, db, job, rest @ ..] if cmd == "review" => {
            let job = job.parse::<i64>().ok().filter(|j| *j > 0);
            let result = job
                .ok_or(ridge_policy::review::ReviewError::Protocol("job id"))
                .and_then(|j| ridge_policy::review::run_review(db.as_ref(), j, rest));
            if let Err(e) = result {
                eprintln!("Review error: {e}");
                std::process::exit(1)
            }
            return;
        }
        [cmd, db, job] if cmd == "worker-session" => {
            let code = match job.parse::<i64>() {
                Ok(j) if j > 0 => ridge_policy::review::worker_main(db.as_ref(), j),
                _ => 2,
            };
            std::process::exit(code)
        }
        [cmd, option, db] if cmd == "mcp" && option == "--audit" => {
            let mut audit = store::Store::open(db.as_ref())
                .and_then(|store| store.begin())
                .unwrap_or_else(|_| {
                    eprintln!("Audit database unavailable");
                    std::process::exit(1)
                });
            let result = mcp::serve(Some(&mut audit));
            let event = if result.is_ok() {
                store::Event::Closed
            } else {
                store::Event::Aborted
            };
            if audit.record(event).is_err() || result.is_err() {
                eprintln!("Audited session failed");
                std::process::exit(1)
            }
            return;
        }
        [cmd] if cmd == "mcp" => {
            if let Err(error) = mcp::serve(None) {
                eprintln!("I/O failure: {error}");
                std::process::exit(1)
            }
            return;
        }
        [] => {}
        [cmd] if cmd == "demo" => {}
        _ => {
            eprintln!("usage: ridge demo | mcp [--audit DB] | store DB COMMAND | job DB COMMAND | review DB JOB [--ttl SECONDS]");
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
