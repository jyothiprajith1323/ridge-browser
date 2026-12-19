//! Local human review over a real local transport with real child processes.
//! Runs on Linux, and on Windows when the `windows-review` candidate feature is on.
//! The human is replaced by a closure only here. The shipped CLI accepts nothing but a terminal.
#![cfg(any(target_os = "linux", all(windows, feature = "windows-review")))]
use ridge_policy::review::*;
use ridge_policy::store::{State, Store};
use rusqlite::Connection;
use serde_json::{json, Value};
use std::{
    fs,
    io::{Read, Write},
    path::PathBuf,
    process::{Child, Command, Stdio},
    sync::{
        atomic::{AtomicBool, AtomicU64, AtomicUsize, Ordering},
        Arc,
    },
    thread,
    time::{Duration, Instant},
};

const BIN: &str = env!("CARGO_BIN_EXE_ridge");
const SESSION: &str = "0123456789abcdef0123456789abcdef";
static NEXT: AtomicUsize = AtomicUsize::new(0);

struct Temp(PathBuf);
impl Temp {
    fn new() -> Self {
        let path = std::env::temp_dir().join(format!(
            "ridge-rev-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&path).unwrap();
        Store::create(&path.join("data.db")).unwrap();
        Self(path)
    }
    fn db(&self) -> PathBuf {
        self.0.join("data.db")
    }
    fn sql(&self) -> Connection {
        Connection::open(self.db()).unwrap()
    }
    fn store(&self) -> Store {
        Store::open(&self.db()).unwrap()
    }
    fn job(&self) -> i64 {
        self.store().create_job(SESSION).unwrap()
    }
    fn events(&self, job: i64) -> Vec<String> {
        Connection::open(self.db())
            .unwrap()
            .prepare("SELECT event FROM audit WHERE job=?1 ORDER BY seq")
            .unwrap()
            .query_map([job], |r| r.get(0))
            .unwrap()
            .collect::<Result<_, _>>()
            .unwrap()
    }
    fn state(&self, job: i64) -> State {
        self.store().job(job).unwrap().state
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

fn cfg() -> Config {
    Config {
        ttl: Duration::from_secs(60),
        io_deadline: Duration::from_secs(5),
        accept_deadline: Duration::from_secs(8),
        lease_slack: Duration::from_secs(60),
    }
}

struct FakeClock(AtomicU64);
impl Clock for FakeClock {
    fn now_ms(&self) -> u64 {
        self.0.load(Ordering::SeqCst)
    }
}

fn wait_child(child: &mut Child) -> Option<i32> {
    let end = Instant::now() + Duration::from_secs(20);
    while Instant::now() < end {
        if let Some(s) = child.try_wait().unwrap() {
            return s.code();
        }
        thread::sleep(Duration::from_millis(20));
    }
    let _ = child.kill();
    let _ = child.wait();
    None
}

/// Owned child that never outlives its test.
struct Guard(Child);
impl Drop for Guard {
    fn drop(&mut self) {
        let _ = self.0.kill();
        let _ = self.0.wait();
    }
}
/// A long-lived process that is not the expected peer. `ridge mcp` blocks reading stdin.
fn bystander() -> Guard {
    Guard(
        Command::new(BIN)
            .arg("mcp")
            .stdin(Stdio::piped())
            .stdout(Stdio::null())
            .spawn()
            .unwrap(),
    )
}
fn own_expected() -> Expected {
    Expected::for_pid(std::process::id(), [7; 32])
}
fn approve(_: &View) -> Verdict {
    Verdict::Approve
}

/// Run the reviewer on this thread against a real worker child and return all outcomes.
fn real_run(
    t: &Temp,
    job: i64,
    config: Config,
    mut decider: impl FnMut(&View, &mut Child) -> Verdict,
) -> (Result<Summary, ReviewError>, Option<i32>, Vec<u8>, String) {
    let mut reviewer = Reviewer::bind(t.store(), Arc::new(SystemClock), config).unwrap();
    let endpoint = reviewer.endpoint();
    let (child, expected) = reviewer.launch(BIN.as_ref(), job).unwrap();
    let cell = std::cell::RefCell::new(Guard(child));
    let result = reviewer.serve(&expected, &mut |v: &View| {
        decider(v, &mut cell.borrow_mut().0)
    });
    let code = wait_child(&mut cell.borrow_mut().0);
    (result, code, expected.secret.to_vec(), endpoint)
}

/// Drive the reviewer from this process as an authenticated client. The reviewer claims the job.
fn with_client<R>(
    t: &Temp,
    job: i64,
    lease_ms: i64,
    config: Config,
    clock: Arc<dyn Clock>,
    decider: impl FnMut(&View) -> Verdict + Send,
    client: impl FnOnce(Client) -> R,
) -> (Result<Summary, ReviewError>, R) {
    let expected = own_expected();
    let mut reviewer = Reviewer::bind(t.store(), clock, config).unwrap();
    reviewer.begin_with_lease(job, lease_ms).unwrap();
    let endpoint = reviewer.endpoint();
    let mut decider = decider;
    thread::scope(|s| {
        let server = s.spawn(|| reviewer.serve(&expected, &mut decider));
        let c = Client::connect(&endpoint, &expected.secret, Duration::from_secs(8)).unwrap();
        let out = client(c);
        (server.join().unwrap(), out)
    })
}
fn original(c: &Client) -> Fields {
    c.fields(OPERATION, FIXTURE_PAYLOAD)
}

#[test]
fn approved_review_with_a_real_worker_process() {
    let t = Temp::new();
    let job = t.job();
    let seen = std::cell::RefCell::new(None);
    let (result, code, secret, endpoint) = real_run(&t, job, cfg(), |v, _| {
        *seen.borrow_mut() = Some(v.clone());
        Verdict::Approve
    });
    let summary = result.unwrap();
    assert_eq!(
        (
            summary.approved,
            summary.executed,
            summary.finished,
            summary.denied
        ),
        (1, 1, 1, 0)
    );
    assert_eq!(code, Some(0));
    assert_eq!(t.state(job), State::Completed);
    assert_eq!(
        t.events(job),
        [
            "job.created",
            "job.awaiting_approval",
            "review.requested",
            "job.running",
            "review.approved",
            "job.completed"
        ]
    );
    // The human saw fields from the real request and the database.
    let v = seen.borrow().clone().unwrap();
    assert_eq!(
        (v.job, v.state, v.operation.as_str()),
        (job as u64, "awaiting_approval", OPERATION)
    );
    assert_eq!(v.payload, FIXTURE_PAYLOAD);
    assert_eq!(v.confirm.len(), 8);
    // No secret, payload or endpoint name reaches the database file.
    let bytes = fs::read(t.db()).unwrap();
    let has = |needle: &[u8]| bytes.windows(needle.len()).any(|w| w == needle);
    assert!(!has(hex(&secret).as_bytes()) && !has(&secret));
    assert!(!has(FIXTURE_PAYLOAD.as_bytes()) && !has(b"synthetic.step"));
    assert!(!has(endpoint.as_bytes()) && !has(b"ridge-review") && !has(b"http"));
}

#[test]
fn denied_review_never_reaches_running() {
    let t = Temp::new();
    let job = t.job();
    let (result, code, _, _) = real_run(&t, job, cfg(), |_, _| Verdict::Deny);
    assert_eq!(result.unwrap().denied, 1);
    assert_eq!(code, Some(EXIT_DENIED));
    assert_eq!(t.state(job), State::Interrupted);
    let events = t.events(job);
    assert!(
        !events
            .iter()
            .any(|e| e == "job.running" || e == "review.approved"),
        "{events:?}"
    );
    assert_eq!(
        events,
        [
            "job.created",
            "job.awaiting_approval",
            "review.requested",
            "review.denied",
            "job.interrupted"
        ]
    );
}

#[test]
fn an_interrupted_job_needs_a_fresh_review_to_retry() {
    let t = Temp::new();
    let job = t.job();
    let _ = real_run(&t, job, cfg(), |_, _| Verdict::Deny);
    assert_eq!(t.state(job), State::Interrupted);
    let (result, code, _, _) = real_run(&t, job, cfg(), |_, _| Verdict::Approve);
    assert_eq!(result.unwrap().executed, 1);
    assert_eq!(code, Some(0));
    assert_eq!(t.state(job), State::Completed);
}

#[test]
fn a_peer_with_the_wrong_pid_is_never_served() {
    let t = Temp::new();
    let job = t.job();
    let other = bystander();
    let expected = Expected::for_pid(other.0.id(), [7; 32]);
    let called = AtomicBool::new(false);
    let mut reviewer = Reviewer::bind(
        t.store(),
        Arc::new(SystemClock),
        Config {
            accept_deadline: Duration::from_secs(2),
            ..cfg()
        },
    )
    .unwrap();
    reviewer.begin_with_lease(job, 60_000).unwrap();
    let endpoint = reviewer.endpoint();
    let result = thread::scope(|s| {
        let server = s.spawn(|| {
            reviewer.serve(&expected, &mut |_: &View| {
                called.store(true, Ordering::SeqCst);
                Verdict::Approve
            })
        });
        // Right user, right secret, wrong process: the reviewer drops it.
        let attempt = Client::connect(&endpoint, &expected.secret, Duration::from_secs(3));
        assert!(attempt.is_err());
        server.join().unwrap()
    });
    assert!(matches!(
        result,
        Err(ReviewError::Timeout | ReviewError::Rejected)
    ));
    assert!(!called.load(Ordering::SeqCst));
    assert!(!t
        .events(job)
        .iter()
        .any(|e| e == "review.requested" || e == "job.running"));
}

#[test]
fn a_wrong_session_secret_is_never_served_but_the_right_one_still_is() {
    let t = Temp::new();
    let job = t.job();
    let expected = own_expected();
    let calls = AtomicUsize::new(0);
    let (result, ()) = with_client_raw(&t, job, &expected, &calls);
    assert_eq!(result.unwrap().finished, 1);
    assert_eq!(calls.load(Ordering::SeqCst), 1);
    assert_eq!(t.state(job), State::Completed);
}
fn with_client_raw(
    t: &Temp,
    job: i64,
    expected: &Expected,
    calls: &AtomicUsize,
) -> (Result<Summary, ReviewError>, ()) {
    let mut reviewer = Reviewer::bind(t.store(), Arc::new(SystemClock), cfg()).unwrap();
    reviewer.begin_with_lease(job, 60_000).unwrap();
    let endpoint = reviewer.endpoint();
    thread::scope(|s| {
        let server = s.spawn(|| {
            reviewer.serve(expected, &mut |_: &View| {
                calls.fetch_add(1, Ordering::SeqCst);
                Verdict::Approve
            })
        });
        assert!(Client::connect(&endpoint, &[8; 32], Duration::from_secs(3)).is_err());
        let mut good =
            Client::connect(&endpoint, &expected.secret, Duration::from_secs(5)).unwrap();
        let f = original(&good);
        let id = good.request(&f).unwrap().unwrap();
        good.execute(id, &f).unwrap();
        good.finish(true).unwrap();
        drop(good);
        (server.join().unwrap(), ())
    })
}

#[test]
fn replay_and_every_changed_binding_field_are_refused() {
    let t = Temp::new();
    let job = t.job();
    let (result, ()) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        |_: &View| Verdict::Approve,
        |mut c| {
            let original = original(&c);
            let mutations: Vec<(&str, Fields)> = vec![
                (
                    "job",
                    Fields {
                        job: original.job + 1,
                        ..original.clone()
                    },
                ),
                (
                    "fence",
                    Fields {
                        fence: original.fence + 1,
                        ..original.clone()
                    },
                ),
                (
                    "revision",
                    Fields {
                        revision: original.revision + 1,
                        ..original.clone()
                    },
                ),
                (
                    "operation",
                    Fields {
                        operation: "synthetic.other".into(),
                        ..original.clone()
                    },
                ),
                (
                    "payload",
                    Fields {
                        payload: "different".into(),
                        ..original.clone()
                    },
                ),
            ];
            for (name, changed) in &mutations {
                let id = c.request(&original).unwrap().unwrap();
                assert!(
                    matches!(c.execute(id, changed), Err(ReviewError::Refused(_))),
                    "{name}"
                );
                // The wrong presentation burned the approval. The right one no longer works either.
                assert!(
                    matches!(c.execute(id, &original), Err(ReviewError::Refused(_))),
                    "{name} replay"
                );
                assert_eq!(t.state(job), State::AwaitingApproval, "{name}");
            }
            // The worker cannot finish a job the reviewer has not moved to running.
            assert!(matches!(c.finish(true), Err(ReviewError::Refused(_))));
            // An id the reviewer never issued.
            assert!(matches!(
                c.execute([9; 16], &original),
                Err(ReviewError::Refused(_))
            ));
            let id = c.request(&original).unwrap().unwrap();
            c.execute(id, &original).unwrap();
            // Replay after success.
            assert!(matches!(
                c.execute(id, &original),
                Err(ReviewError::Refused(_))
            ));
        },
    );
    let summary = result.unwrap();
    assert_eq!(summary.executed, 1);
    assert_eq!(
        t.events(job).iter().filter(|e| *e == "job.running").count(),
        1
    );
}

#[test]
fn expiry_uses_the_injected_clock() {
    let t = Temp::new();
    let job = t.job();
    let clock = Arc::new(FakeClock(AtomicU64::new(1_000)));
    let ttl_ms = cfg().ttl.as_millis() as u64;
    let c2 = clock.clone();
    let (result, ()) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        clock.clone(),
        |_: &View| Verdict::Approve,
        |mut c| {
            let f = original(&c);
            let first = c.request(&f).unwrap().unwrap();
            // One millisecond past the deadline the approval is dead. The exact-deadline edge is
            // covered by the approval table's unit test.
            c2.0.fetch_add(ttl_ms + 1, Ordering::SeqCst);
            assert_eq!(
                c.execute(first, &f).unwrap_err().to_string(),
                "refused: expired"
            );
            assert_eq!(t.state(job), State::AwaitingApproval);
            // A fresh review works again.
            let renewed = c.request(&f).unwrap().unwrap();
            c.execute(renewed, &f).unwrap();
        },
    );
    assert_eq!(result.unwrap().executed, 1);
    assert!(t.events(job).iter().any(|e| e == "review.expired"));
}

#[test]
fn a_decider_that_answers_too_late_is_expired() {
    let t = Temp::new();
    let job = t.job();
    let clock = Arc::new(FakeClock(AtomicU64::new(0)));
    let c2 = clock.clone();
    let ttl_ms = cfg().ttl.as_millis() as u64;
    let (result, granted) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        clock,
        move |_: &View| {
            c2.0.fetch_add(ttl_ms + 1, Ordering::SeqCst);
            Verdict::Approve
        },
        |mut c| {
            let f = original(&c);
            c.request(&f).unwrap()
        },
    );
    assert!(granted.is_none());
    assert_eq!(result.unwrap().expired, 1);
}

#[test]
fn cancellation_after_approval_voids_it() {
    let t = Temp::new();
    let job = t.job();
    let canceller = std::sync::Mutex::new(t.store());
    let (result, outcome) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        |_: &View| {
            // Cancelled while the human is deciding.
            canceller.lock().unwrap().cancel(SESSION, job).unwrap();
            Verdict::Approve
        },
        |mut c| {
            let f = original(&c);
            let id = c.request(&f).unwrap().unwrap();
            c.execute(id, &f)
        },
    );
    assert_eq!(outcome.unwrap_err().to_string(), "refused: stale");
    assert_eq!(result.unwrap().refused, 1);
    assert_eq!(t.state(job), State::Cancelled);
    assert!(t.events(job).iter().any(|e| e == "review.failed"));
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
}

#[test]
fn a_changed_fence_or_lapsed_lease_voids_a_pending_approval() {
    let t = Temp::new();
    let job = t.job();
    let (result, outcome) = with_client(
        &t,
        job,
        1500,
        cfg(),
        Arc::new(SystemClock),
        approve,
        |mut c| {
            let f = original(&c);
            let id = c.request(&f).unwrap().unwrap();
            // Let the lease lapse, then reconcile: the fence advances.
            let end = Instant::now() + Duration::from_secs(10);
            let mut s = t.store();
            while s.reconcile(SESSION).unwrap() == 0 {
                assert!(Instant::now() < end, "lease never lapsed");
                thread::sleep(Duration::from_millis(100));
            }
            c.execute(id, &f)
        },
    );
    assert_eq!(outcome.unwrap_err().to_string(), "refused: stale");
    result.unwrap();
    assert_eq!(t.state(job), State::Interrupted);
}

#[test]
fn approvals_do_not_survive_a_reviewer_restart() {
    let t = Temp::new();
    let job = t.job();
    let (first, id) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        approve,
        |mut c| {
            let f = original(&c);
            c.request(&f).unwrap().unwrap()
        },
    );
    first.unwrap();
    // The first reviewer ended with an approval outstanding and released the job. The approval
    // lived only in its memory.
    assert_eq!(t.state(job), State::Interrupted);
    let (second, outcome) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        approve,
        |mut c| {
            let f = original(&c);
            c.execute(id, &f)
        },
    );
    second.unwrap();
    assert!(matches!(outcome, Err(ReviewError::Refused(_))));
}

#[test]
fn database_tampering_is_caught_before_and_at_the_transition() {
    let t = Temp::new();
    let job = t.job();
    let db = std::sync::Mutex::new(t.sql());
    let tamper = || {
        db.lock()
            .unwrap()
            .execute(
                "UPDATE job SET owner=?1, revision=revision+1 WHERE id=?2",
                rusqlite::params!["f".repeat(32), job],
            )
            .unwrap();
    };
    // After approval but before execute: the reviewer's own claim no longer matches the row.
    let (result, outcome) = with_client(
        &t,
        job,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        approve,
        |mut c| {
            let f = original(&c);
            let id = c.request(&f).unwrap().unwrap();
            tamper();
            c.execute(id, &f)
        },
    );
    assert_eq!(outcome.unwrap_err().to_string(), "refused: stale");
    result.unwrap();
    assert!(t.events(job).iter().any(|e| e == "review.failed"));
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
    // Before the request: the reviewer refuses to even ask the human.
    let t2 = Temp::new();
    let job2 = t2.job();
    let db2 = std::sync::Mutex::new(t2.sql());
    let asked = AtomicBool::new(false);
    let (result, granted) = with_client(
        &t2,
        job2,
        120_000,
        cfg(),
        Arc::new(SystemClock),
        |_: &View| {
            asked.store(true, Ordering::SeqCst);
            Verdict::Approve
        },
        |mut c| {
            db2.lock()
                .unwrap()
                .execute(
                    "UPDATE job SET fence=fence+1, revision=revision+1 WHERE id=?1",
                    [job2],
                )
                .unwrap();
            let f = original(&c);
            c.request(&f).unwrap()
        },
    );
    assert!(granted.is_none());
    assert!(!asked.load(Ordering::SeqCst));
    assert_eq!(result.unwrap().denied, 1);
}

#[test]
fn malformed_oversized_and_unexpected_frames_end_the_session_without_a_prompt() {
    let cases: Vec<(&str, Vec<u8>)> = vec![
        ("oversized", ((MAX_FRAME + 1) as u32).to_be_bytes().to_vec()),
        ("zero length", vec![0, 0, 0, 0]),
        ("not json", [&5u32.to_be_bytes()[..], b"hello"].concat()),
        ("array", [&3u32.to_be_bytes()[..], b"[1]"].concat()),
        ("unknown type", frame(&json!({"t": "approve"}))),
        ("extra field", frame(&request_json(1, 1, 1, "x", "extra"))),
        (
            "wrong type",
            frame(&json!({"t":"request","job":"1","fence":1,"revision":1,"op":"x","payload":"p"})),
        ),
        (
            "huge payload",
            frame(&request_json(
                1,
                1,
                1,
                OPERATION,
                &"p".repeat(MAX_PAYLOAD + 1),
            )),
        ),
        (
            "bad outcome",
            frame(&json!({"t":"finish","outcome":"maybe"})),
        ),
    ];
    for (name, bytes) in cases {
        let t = Temp::new();
        let job = t.job();
        let prompted = AtomicBool::new(false);
        let (result, ()) = with_client(
            &t,
            job,
            60_000,
            cfg(),
            Arc::new(SystemClock),
            |_: &View| {
                prompted.store(true, Ordering::SeqCst);
                Verdict::Approve
            },
            |mut c| {
                let _ = c.stream().raw().write_all(&bytes);
                let mut sink = Vec::new();
                let _ = c.stream().raw().read_to_end(&mut sink);
            },
        );
        assert!(
            matches!(result, Err(ReviewError::Protocol(_))),
            "{name}: {result:?}"
        );
        assert!(!prompted.load(Ordering::SeqCst), "{name}");
        assert!(!t.events(job).iter().any(|e| e == "job.running"), "{name}");
    }
}
fn frame(v: &Value) -> Vec<u8> {
    let body = serde_json::to_vec(v).unwrap();
    [&(body.len() as u32).to_be_bytes()[..], &body].concat()
}
fn request_json(job: u64, fence: u64, revision: u64, op: &str, payload: &str) -> Value {
    let mut v = json!({"t":"request","job":job,"fence":fence,"revision":revision,"op":op,"payload":payload});
    if payload == "extra" {
        v["extra"] = json!(1);
    }
    v
}

#[test]
fn silence_and_absence_time_out() {
    let t = Temp::new();
    let job = t.job();
    // Nobody connects.
    let mut reviewer = Reviewer::bind(
        t.store(),
        Arc::new(SystemClock),
        Config {
            accept_deadline: Duration::from_millis(300),
            ..cfg()
        },
    )
    .unwrap();
    reviewer.begin_with_lease(job, 60_000).unwrap();
    let start = Instant::now();
    assert!(matches!(
        reviewer.serve(&own_expected(), &mut |_: &View| Verdict::Approve),
        Err(ReviewError::Timeout)
    ));
    assert!(start.elapsed() < Duration::from_secs(5));
    drop(reviewer);
    // An authenticated peer that then says nothing.
    let (result, ()) = with_client(
        &t,
        job,
        60_000,
        Config {
            io_deadline: Duration::from_millis(400),
            ..cfg()
        },
        Arc::new(SystemClock),
        approve,
        |_c| thread::sleep(Duration::from_millis(1500)),
    );
    assert!(matches!(result, Err(ReviewError::Timeout)));
    assert_eq!(t.state(job), State::Interrupted);
}

#[test]
fn worker_death_discards_the_approval_and_the_reviewer_releases_the_job() {
    let t = Temp::new();
    let job = t.job();
    let mut reviewer = Reviewer::bind(t.store(), Arc::new(SystemClock), cfg()).unwrap();
    let (child, expected) = reviewer.launch(BIN.as_ref(), job).unwrap();
    let guard = std::cell::RefCell::new(Guard(child));
    let result = reviewer.serve(&expected, &mut |_: &View| {
        // The worker dies while the human is still deciding.
        let mut g = guard.borrow_mut();
        g.0.kill().unwrap();
        g.0.wait().unwrap();
        Verdict::Approve
    });
    assert!(
        !matches!(result, Ok(Summary { executed: 1, .. })),
        "{result:?}"
    );
    assert_eq!(reviewer.pending_approvals(), 0);
    // The reviewer owns the lease, so recovery is immediate and needs no lease expiry.
    assert_eq!(t.state(job), State::Interrupted);
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
}

#[test]
fn reviewer_death_leaves_a_job_that_lapses_into_recovery() {
    let t = Temp::new();
    let job = t.job();
    let config = Config {
        ttl: Duration::from_secs(2),
        lease_slack: Duration::from_secs(1),
        ..cfg()
    };
    let mut reviewer = Reviewer::bind(t.store(), Arc::new(SystemClock), config).unwrap();
    let (child, expected) = reviewer.launch(BIN.as_ref(), job).unwrap();
    let mut guard = Guard(child);
    let dying = thread::spawn(move || {
        let mut reviewer = reviewer;
        let _ = reviewer.serve(&expected, &mut |_: &View| -> Verdict {
            panic!("reviewer crashed")
        });
    });
    assert!(dying.join().is_err());
    // The worker has no database, so it only learns the reviewer is gone.
    assert_eq!(wait_child(&mut guard.0), Some(EXIT_REVIEWER_GONE));
    // A crashed reviewer cannot release, so the lease has to lapse and be reconciled.
    assert_eq!(t.state(job), State::AwaitingApproval);
    let mut s = t.store();
    let end = Instant::now() + Duration::from_secs(15);
    while s.reconcile(SESSION).unwrap() == 0 {
        assert!(Instant::now() < end, "lease never lapsed");
        thread::sleep(Duration::from_millis(100));
    }
    assert_eq!(t.state(job), State::Interrupted);
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
}

#[test]
fn the_cli_fails_closed_without_a_terminal_or_a_bootstrap_pipe() {
    let t = Temp::new();
    let job = t.job();
    let out = Command::new(BIN)
        .args(["review", t.db().to_str().unwrap(), &job.to_string()])
        .stdin(Stdio::null())
        .output()
        .unwrap();
    assert!(!out.status.success());
    assert!(String::from_utf8_lossy(&out.stderr).contains("terminal"));
    assert_eq!(t.state(job), State::Queued);
    // A worker started by hand has no bootstrap, no database and no job to touch.
    let out = Command::new(BIN)
        .arg("worker-session")
        .stdin(Stdio::null())
        .output()
        .unwrap();
    assert!(!out.status.success());
    assert_eq!(t.state(job), State::Queued);
    // The old three-argument form no longer exists: a worker is never told a database path.
    let out = Command::new(BIN)
        .args(["worker-session", t.db().to_str().unwrap(), &job.to_string()])
        .stdin(Stdio::null())
        .output()
        .unwrap();
    assert!(!out.status.success());
    assert_eq!(t.state(job), State::Queued);
    for bad in [
        vec!["review", "x.db", "0"],
        vec!["review", "x.db", "1", "--ttl", "1"],
        vec!["review", "x.db", "1", "--shell"],
    ] {
        assert!(!Command::new(BIN)
            .args(&bad)
            .stdin(Stdio::null())
            .output()
            .unwrap()
            .status
            .success());
    }
}

#[test]
fn legacy_paths_are_labelled_and_the_reviewed_path_has_no_shortcut() {
    let t = Temp::new();
    let out = Command::new(BIN)
        .current_dir(&t.0)
        .args(["job", "data.db", "demo"])
        .output()
        .unwrap();
    assert!(String::from_utf8_lossy(&out.stdout).contains("LEGACY SIMULATION"));
    let job = t.job();
    let out = Command::new(BIN)
        .current_dir(&t.0)
        .args(["job", "data.db", "run", &job.to_string()])
        .stdin(Stdio::null())
        .output()
        .unwrap();
    assert!(String::from_utf8_lossy(&out.stderr).contains("LEGACY SIMULATION"));
    // The reviewed claim parks queued and interrupted jobs in awaiting_approval and records no
    // running event of its own.
    let job = t.job();
    let mut s = t.store();
    let lease = s.claim_awaiting(SESSION, job, 60_000).unwrap();
    assert_eq!(t.state(job), State::AwaitingApproval);
    assert!(s.finish(SESSION, &lease, State::Completed).is_err());
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
    s.finish(SESSION, &lease, State::Interrupted).unwrap();
    let again = s.claim_awaiting(SESSION, job, 60_000).unwrap();
    assert!(again.fence > lease.fence);
    assert_eq!(t.state(job), State::AwaitingApproval);
    assert!(!t.events(job).iter().any(|e| e == "job.running"));
}

#[test]
fn the_four_mcp_tools_are_unchanged_and_cannot_reach_review() {
    let mut p = Command::new(BIN)
        .arg("mcp")
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::null())
        .spawn()
        .unwrap();
    let msgs = [
        json!({"jsonrpc":"2.0","id":1,"method":"initialize","params":{"clientInfo":{"name":"t","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}}),
        json!({"jsonrpc":"2.0","method":"notifications/initialized"}),
        json!({"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}),
        json!({"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"review.approve","arguments":{"job":1}}}),
        json!({"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"job.status","arguments":{}}}),
        json!({"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"guide.read","arguments":{"endpoint":"x"}}}),
    ];
    let mut stdin = p.stdin.take().unwrap();
    for m in &msgs {
        writeln!(stdin, "{m}").unwrap();
    }
    drop(stdin);
    let out = p.wait_with_output().unwrap();
    let replies: Vec<Value> = String::from_utf8(out.stdout)
        .unwrap()
        .lines()
        .map(|l| serde_json::from_str(l).unwrap())
        .collect();
    let mut names: Vec<&str> = replies[1]["result"]["tools"]
        .as_array()
        .unwrap()
        .iter()
        .map(|t| t["name"].as_str().unwrap())
        .collect();
    names.sort_unstable();
    assert_eq!(
        names,
        ["draft.cancel", "draft.create", "draft.list", "guide.read"]
    );
    for r in &replies[2..] {
        assert!(
            r.get("error").is_some() || r["result"]["isError"] == true,
            "{r}"
        );
    }
}
