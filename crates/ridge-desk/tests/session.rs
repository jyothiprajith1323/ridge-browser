//! The window's reviewer session against a real reviewer and a real `ridge` worker process.
//! The "human" is the test calling `deny` or `close`: simulated, never real input.
#![cfg(target_os = "linux")]
mod common;

use common::{Temp, SESSION};
use ridge_desk::{
    decision::{Outcome, Phase},
    session::Session,
};
use ridge_policy::store::{
    viewer::{load, Query},
    State,
};
use std::{
    path::PathBuf,
    process::{Command, Stdio},
    sync::OnceLock,
    time::{Duration, Instant},
};

/// `cargo test -p ridge-desk` does not build the worker, so build it and ask Cargo where it is.
fn worker() -> PathBuf {
    static PATH: OnceLock<PathBuf> = OnceLock::new();
    PATH.get_or_init(|| {
        let mut args = vec!["build", "-p", "ridge-policy", "--bin", "ridge", "--offline"];
        args.push("--message-format=json-render-diagnostics");
        if !cfg!(debug_assertions) {
            args.push("--release");
        }
        let out = Command::new(env!("CARGO"))
            .args(args)
            .current_dir(env!("CARGO_MANIFEST_DIR"))
            .stderr(Stdio::inherit())
            .output()
            .unwrap();
        assert!(out.status.success());
        String::from_utf8(out.stdout)
            .unwrap()
            .lines()
            .filter_map(|l| serde_json::from_str::<serde_json::Value>(l).ok())
            .filter(|v| v["target"]["name"] == "ridge")
            .find_map(|v| v["executable"].as_str().map(PathBuf::from))
            .expect("ridge executable")
    })
    .clone()
}

fn start(t: &Temp, job: i64, ttl: u64) -> Session {
    Session::start(t.db(), job, Duration::from_secs(ttl), worker(), || {})
}
fn until(s: &mut Session, what: &str, done: impl Fn(&Session) -> bool) {
    let end = Instant::now() + Duration::from_secs(20);
    loop {
        s.poll();
        if done(s) {
            return;
        }
        assert!(Instant::now() < end, "timed out waiting for {what}");
        std::thread::sleep(Duration::from_millis(10));
    }
}
fn waiting(t: &Temp) -> (Session, i64) {
    let job = t.store().create_job(SESSION).unwrap();
    let mut s = start(t, job, 30);
    until(&mut s, "the request", |s| {
        matches!(s.decision.phase(), Phase::Waiting { .. })
    });
    (s, job)
}
fn finish(s: &mut Session, outcome: Outcome) {
    until(s, "the reviewer to finish", Session::reviewer_done);
    assert_eq!(s.decision.phase(), Phase::Ended(outcome));
}
/// The job's state and event names, oldest first. Nothing may ever have run.
fn record(t: &Temp, job: i64) -> (State, Vec<&'static str>) {
    let query = Query {
        selected: Some(job),
        ..Query::default()
    };
    let (row, events) = load(&t.db(), query).unwrap().detail.unwrap();
    let names: Vec<_> = events.iter().rev().map(|e| e.event).collect();
    assert!(!names.contains(&"review.approved"), "{names:?}");
    assert!(!names.contains(&"job.completed"), "{names:?}");
    assert!(
        !names.contains(&"job.running") || names[1] == "job.running",
        "{names:?}"
    );
    (row.state, names)
}

#[test]
fn the_request_shown_is_the_bound_one_and_deny_is_recorded_once() {
    let t = Temp::new();
    let (mut s, job) = waiting(&t);
    let view = s.view.clone().unwrap();
    assert_eq!(view.job, job as u64);
    assert_eq!(view.operation, "synthetic.step");
    assert_eq!(view.payload_full, "Synthetic review fixture step");
    assert!(s.remaining().unwrap() <= Duration::from_secs(30));
    s.deny();
    s.deny();
    finish(&mut s, Outcome::Denied);
    s.close();
    assert_eq!(s.decision.phase(), Phase::Ended(Outcome::Denied));
    let (state, events) = record(&t, job);
    assert_eq!(state, State::Interrupted);
    assert_eq!(events.iter().filter(|e| **e == "review.denied").count(), 1);
}

#[test]
fn closing_the_window_denies_and_releases_the_job() {
    let t = Temp::new();
    let (mut s, job) = waiting(&t);
    s.close();
    assert!(s.reviewer_done());
    assert_eq!(s.decision.phase(), Phase::Ended(Outcome::Closed));
    let (state, events) = record(&t, job);
    assert_eq!(state, State::Interrupted);
    assert!(events.contains(&"review.denied"));
}

#[test]
fn silence_expires() {
    let t = Temp::new();
    let job = t.store().create_job(SESSION).unwrap();
    let mut s = start(&t, job, 1);
    finish(&mut s, Outcome::Expired);
    let (state, events) = record(&t, job);
    assert_eq!(state, State::Interrupted);
    assert!(events.contains(&"review.expired"));
}

#[test]
fn outside_cancellation_and_a_changed_revision_end_the_request() {
    let t = Temp::new();
    let (mut s, job) = waiting(&t);
    t.store().cancel(SESSION, job).unwrap();
    finish(&mut s, Outcome::Cancelled);
    assert_eq!(record(&t, job).0, State::Cancelled);

    let t = Temp::new();
    let (mut s, job) = waiting(&t);
    rusqlite::Connection::open(t.db())
        .unwrap()
        .execute("UPDATE job SET revision=revision+1 WHERE id=?1", [job])
        .unwrap();
    finish(&mut s, Outcome::Stale);
    record(&t, job);
}

#[test]
fn a_dead_worker_ends_the_request() {
    let t = Temp::new();
    let (mut s, job) = waiting(&t);
    // Only the worker this test's session started.
    let pid = s.worker_id().unwrap().to_string();
    assert!(Command::new("kill")
        .args(["-9", &pid])
        .status()
        .unwrap()
        .success());
    finish(&mut s, Outcome::WorkerLost);
    assert_eq!(record(&t, job).0, State::Interrupted);
}

#[test]
fn a_review_that_cannot_start_says_why_without_paths() {
    let t = Temp::new();
    let done = t.store().create_job(SESSION).unwrap();
    t.store().cancel(SESSION, done).unwrap();
    let missing_worker = Session::start(
        t.db(),
        done,
        Duration::from_secs(5),
        t.0.join("ridge"),
        || {},
    );
    for mut s in [start(&t, done, 5), start(&t, 999, 5), missing_worker] {
        until(&mut s, "the failure", Session::reviewer_done);
        let why = s.problem.expect("a reason");
        assert!(!why.contains(t.0.to_str().unwrap()));
        assert!(s.view.is_none());
        assert!(matches!(s.decision.phase(), Phase::Ended(_)));
    }
}

#[test]
fn the_desktop_crate_has_no_way_to_approve() {
    let sources = concat!(
        include_str!("../src/lib.rs"),
        include_str!("../src/main.rs"),
        include_str!("../src/session.rs"),
        include_str!("../src/review.rs"),
        include_str!("../src/decision.rs"),
        include_str!("../src/viewer.rs"),
    );
    assert!(!sources.contains("Verdict::Approve"));
    assert!(!sources.contains("approve_resume"));
    assert!(sources.contains("Verdict::Deny"));
}
