//! Job lifecycle, ownership, fencing and recovery. Synthetic data, disposable databases,
//! and only child processes started by these tests. Waits are bounded and use handshakes.
use ridge_policy::store::{Grant, JobError, State, Store};
use rusqlite::Connection;
use std::{
    fs,
    io::{BufRead, BufReader, Read, Write},
    path::PathBuf,
    process::{Child, ChildStdin, Command, Stdio},
    sync::{
        atomic::{AtomicUsize, Ordering},
        mpsc::{self, Receiver},
        Arc, Mutex,
    },
    thread,
    time::{Duration, Instant},
};

static NEXT: AtomicUsize = AtomicUsize::new(0);
const BIN: &str = env!("CARGO_BIN_EXE_ridge");
const SESSION: &str = "0123456789abcdef0123456789abcdef";

struct Temp(PathBuf);
impl Temp {
    fn new() -> Self {
        let path = std::env::temp_dir().join(format!(
            "ridge-jobs-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&path).unwrap();
        let t = Self(path);
        t.ok(&["store", "data.db", "init"]);
        t
    }
    fn cmd(&self, args: &[&str]) -> std::process::Output {
        Command::new(BIN)
            .current_dir(&self.0)
            .args(args)
            .output()
            .unwrap()
    }
    fn ok(&self, args: &[&str]) -> String {
        let o = self.cmd(args);
        assert!(o.status.success(), "{args:?}: {o:?}");
        String::from_utf8(o.stdout).unwrap()
    }
    fn db(&self) -> PathBuf {
        self.0.join("data.db")
    }
    fn store(&self) -> Store {
        Store::open(&self.db()).unwrap()
    }
    fn sql(&self) -> Connection {
        Connection::open(self.db()).unwrap()
    }
    fn new_job(&self) -> i64 {
        self.ok(&["job", "data.db", "new"]).trim().parse().unwrap()
    }
    fn state(&self, id: i64) -> String {
        let out = self.ok(&["job", "data.db", "status", &id.to_string()]);
        serde_json::from_str::<serde_json::Value>(&out).unwrap()["state"]
            .as_str()
            .unwrap()
            .to_owned()
    }
    fn worker(&self, id: i64, extra: &[&str]) -> Worker {
        let mut child = Command::new(BIN)
            .current_dir(&self.0)
            .args(["job", "data.db", "run", &id.to_string()])
            .args(extra)
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped())
            .spawn()
            .unwrap();
        let stdin = child.stdin.take();
        // Kept so a failing assertion can show why a worker stopped (timings only).
        let errors = Arc::new(Mutex::new(String::new()));
        let mut err = child.stderr.take().unwrap();
        let sink = Arc::clone(&errors);
        thread::spawn(move || {
            let mut text = String::new();
            let _ = err.read_to_string(&mut text);
            sink.lock().unwrap().push_str(&text);
        });
        let out = BufReader::new(child.stdout.take().unwrap());
        let (tx, lines) = mpsc::channel();
        thread::spawn(move || {
            for line in out.lines().map_while(Result::ok) {
                if tx.send(line).is_err() {
                    break;
                }
            }
        });
        Worker {
            child,
            stdin,
            lines,
            errors,
        }
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

/// A child owned by one test. It is killed on drop and never outlives the test.
struct Worker {
    child: Child,
    stdin: Option<ChildStdin>,
    lines: Receiver<String>,
    errors: Arc<Mutex<String>>,
}
impl Worker {
    fn line(&self) -> Option<String> {
        self.lines.recv_timeout(Duration::from_secs(15)).ok()
    }
    fn send(&mut self, text: &str) {
        writeln!(self.stdin.as_mut().unwrap(), "{text}").unwrap();
    }
    fn exit_code(&mut self) -> Option<i32> {
        let end = Instant::now() + Duration::from_secs(15);
        while Instant::now() < end {
            if let Some(status) = self.child.try_wait().unwrap() {
                return status.code();
            }
            thread::sleep(Duration::from_millis(20));
        }
        None
    }
    fn kill(&mut self) {
        self.child.kill().unwrap();
        self.child.wait().unwrap();
    }
    /// The worker's standard error, complete once it has exited.
    fn errors(&self) -> String {
        thread::sleep(Duration::from_millis(200));
        self.errors.lock().unwrap().clone()
    }
}
impl Drop for Worker {
    fn drop(&mut self) {
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

fn wait_until(what: &str, mut f: impl FnMut() -> bool) {
    let end = Instant::now() + Duration::from_secs(20);
    while Instant::now() < end {
        if f() {
            return;
        }
        thread::sleep(Duration::from_millis(100));
    }
    panic!("timed out waiting for {what}");
}

/// Wait, bounded, until the job's lease has lapsed. No fixed sleeps.
fn lapse(s: &Store, id: i64) {
    wait_until("lease lapse", || s.job(id).unwrap().lease_ms == Some(0));
}

fn nap(ms: u64) {
    thread::sleep(Duration::from_millis(ms));
}

#[test]
fn schema_trigger_matches_the_lifecycle_table() {
    use State::*;
    let all = [
        Queued,
        AwaitingApproval,
        Running,
        Interrupted,
        Cancelled,
        Failed,
        Completed,
    ];
    for from in all {
        for to in all.into_iter().filter(|to| *to != from) {
            let t = Temp::new();
            let db = t.sql();
            let held = |s: State| matches!(s, Running | AwaitingApproval);
            let owner = |s: State| if held(s) { Some("a".repeat(32)) } else { None };
            let lease = |s: State| if held(s) { Some(i64::MAX) } else { None };
            db.execute(
                "INSERT INTO job(kind,state,owner,lease_ms) VALUES ('synthetic',?1,?2,?3)",
                rusqlite::params![from.label(), owner(from), lease(from)],
            )
            .unwrap();
            let changed = db.execute(
                "UPDATE job SET state=?1, owner=?2, lease_ms=?3, revision=revision+1, fence=fence+1",
                rusqlite::params![to.label(), owner(to), lease(to)],
            );
            assert_eq!(changed.is_ok(), from.allows(to), "{from:?} to {to:?}");
        }
    }
}

#[test]
fn schema_rejects_revision_skips_fence_rollback_and_deletion() {
    let t = Temp::new();
    let id = t.new_job();
    let db = t.sql();
    assert!(db
        .execute("UPDATE job SET revision=revision+2 WHERE id=?1", [id])
        .is_err());
    assert!(db.execute("DELETE FROM job WHERE id=?1", [id]).is_err());
    let mut s = t.store();
    s.cancel(SESSION, id).unwrap();
    assert!(db
        .execute("UPDATE job SET revision=revision+1 WHERE id=?1", [id])
        .is_err());
    assert_eq!(s.cancel(SESSION, id), Err(JobError::Illegal));
    assert_eq!(s.cancel(SESSION, 999), Err(JobError::Missing));
}

#[test]
fn stale_workers_are_fenced_out_and_retry_needs_fresh_review() {
    let t = Temp::new();
    let mut s = t.store();
    let id = s.create_job(SESSION).unwrap();
    let a = s.claim(SESSION, id, 2000).unwrap();
    // A second claim while the lease is live is refused.
    assert_eq!(s.claim(SESSION, id, 2000).unwrap_err(), JobError::Owned);
    lapse(&s, id);
    // Lapsed but unreconciled: nobody can claim, and the old owner cannot write.
    assert_eq!(
        s.claim(SESSION, id, 2000).unwrap_err(),
        JobError::NeedsReconcile
    );
    assert_eq!(
        s.finish(SESSION, &a, State::Completed),
        Err(JobError::Stale)
    );
    assert_eq!(s.reconcile(SESSION), Ok(1));
    assert_eq!(s.reconcile(SESSION), Ok(0), "repeat is a no-op");
    assert_eq!(s.job(id).unwrap().state, State::Interrupted);
    assert_eq!(
        s.finish(SESSION, &a, State::Completed),
        Err(JobError::Stale)
    );
    // Retry lands in awaiting_approval. Nothing is restored from before the restart.
    let b = s.claim(SESSION, id, 60_000).unwrap();
    assert_eq!(s.job(id).unwrap().state, State::AwaitingApproval);
    assert!(b.fence > a.fence);
    assert_eq!(
        s.finish(SESSION, &a, State::Completed),
        Err(JobError::Stale)
    );
    assert_eq!(
        s.heartbeat(SESSION, &a, 60_000).unwrap_err(),
        JobError::Stale
    );
    // Awaiting jobs cannot complete without passing through running.
    assert_eq!(
        s.finish(SESSION, &b, State::Completed),
        Err(JobError::Illegal)
    );
    let b = s
        .legacy_resume(SESSION, &b, Grant::synthetic(), 60_000)
        .unwrap();
    s.finish(SESSION, &b, State::Completed).unwrap();
    // Duplicate and stale completions fail.
    assert_eq!(
        s.finish(SESSION, &b, State::Completed),
        Err(JobError::Stale)
    );
    assert_eq!(s.claim(SESSION, id, 1000).unwrap_err(), JobError::Illegal);
    assert_eq!(s.job(id).unwrap().revision, 5);
}

#[test]
fn revoked_and_expired_authority_cannot_resume() {
    let t = Temp::new();
    let mut s = t.store();
    let id = s.create_job(SESSION).unwrap();
    let a = s.claim(SESSION, id, 60_000).unwrap();
    let a = s.await_approval(SESSION, &a, 60_000).unwrap();
    // Revocation by cancellation voids the lease even before it expires.
    s.cancel(SESSION, id).unwrap();
    assert_eq!(
        s.legacy_resume(SESSION, &a, Grant::synthetic(), 60_000)
            .unwrap_err(),
        JobError::Stale
    );
    // Expiry also voids it.
    let id = s.create_job(SESSION).unwrap();
    let a = s.claim(SESSION, id, 2000).unwrap();
    let a = s.await_approval(SESSION, &a, 2000).unwrap();
    lapse(&s, id);
    assert_eq!(
        s.legacy_resume(SESSION, &a, Grant::synthetic(), 60_000)
            .unwrap_err(),
        JobError::Stale
    );
}

#[test]
fn a_lease_cannot_be_used_on_another_job() {
    let t = Temp::new();
    let mut s = t.store();
    let (one, two) = (
        s.create_job(SESSION).unwrap(),
        s.create_job(SESSION).unwrap(),
    );
    let mut lease = s.claim(SESSION, one, 60_000).unwrap();
    let other = s.claim(SESSION, two, 60_000).unwrap();
    lease.job = two;
    assert_eq!(
        s.finish(SESSION, &lease, State::Completed),
        Err(JobError::Stale)
    );
    lease.job = 999;
    assert_eq!(
        s.finish(SESSION, &lease, State::Completed),
        Err(JobError::Missing)
    );
    s.finish(SESSION, &other, State::Completed).unwrap();
}

#[test]
fn heartbeat_protects_a_live_job_and_process_death_is_found_by_lease_expiry() {
    let t = Temp::new();
    let id = t.new_job();
    let mut w = t.worker(id, &["--lease", "4"]);
    assert_eq!(w.line().unwrap(), format!("ready {id} running"));
    // Another process reconciling repeatedly, across more than one lease period, changes nothing.
    // The lease is 4 s, not 2 s, because a loaded Windows release runner stalled a heartbeat once.
    for round in 0..10 {
        let said = t.ok(&["job", "data.db", "reconcile"]);
        if said.trim() != "reconciled 0" {
            // The worker finds out at its next renewal and prints how late it was; wait for that.
            let code = w.exit_code();
            panic!(
                "round {round}: {}; worker exit {code:?} said: {}",
                said.trim(),
                w.errors()
            );
        }
        nap(500);
    }
    assert_eq!(t.state(id), "running");
    // Kill the owned child. State stays running until the lease lapses: a PID is never consulted.
    w.kill();
    assert_eq!(t.state(id), "running");
    wait_until("lease expiry", || {
        t.ok(&["job", "data.db", "reconcile"]).trim() == "reconciled 1"
    });
    assert_eq!(t.state(id), "interrupted");
    assert_eq!(
        t.ok(&["job", "data.db", "reconcile"]).trim(),
        "reconciled 0"
    );
    let events: Vec<String> = t
        .sql()
        .prepare("SELECT event FROM audit WHERE job=?1 ORDER BY seq")
        .unwrap()
        .query_map([id], |r| r.get(0))
        .unwrap()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(
        events,
        ["job.created", "job.running", "job.interrupted"],
        "worker said: {}",
        w.errors()
    );
    // A retry is awaiting approval, never running.
    let mut again = t.worker(id, &["--lease", "2"]);
    assert_eq!(
        again.line().unwrap(),
        format!("ready {id} awaiting_approval")
    );
    again.send("complete");
    assert_eq!(
        again.exit_code(),
        Some(1),
        "completion from awaiting_approval is illegal"
    );
}

#[test]
fn killed_waiting_worker_loses_its_approval() {
    let t = Temp::new();
    let id = t.new_job();
    let mut w = t.worker(id, &["--lease", "2", "--await-approval"]);
    assert_eq!(w.line().unwrap(), format!("ready {id} awaiting_approval"));
    w.kill();
    wait_until("lease expiry", || {
        t.ok(&["job", "data.db", "reconcile"]).trim() == "reconciled 1"
    });
    assert_eq!(t.state(id), "interrupted");
    let row = t
        .sql()
        .query_row("SELECT owner, lease_ms FROM job WHERE id=?1", [id], |r| {
            Ok((r.get::<_, Option<String>>(0)?, r.get::<_, Option<i64>>(1)?))
        });
    assert_eq!(row.unwrap(), (None, None));
}

#[test]
fn simultaneous_launches_have_exactly_one_owner() {
    let t = Temp::new();
    let id = t.new_job();
    let mut workers: Vec<Worker> = (0..6).map(|_| t.worker(id, &["--lease", "5"])).collect();
    let mut winners = 0;
    for w in &mut workers {
        let first = w.lines.recv_timeout(Duration::from_secs(15));
        match first {
            Ok(line) => {
                assert_eq!(line, format!("ready {id} running"));
                winners += 1;
            }
            Err(_) => assert_eq!(w.exit_code(), Some(1)),
        }
    }
    assert_eq!(winners, 1);
    let mut index = None;
    for (i, w) in workers.iter_mut().enumerate() {
        if w.child.try_wait().unwrap().is_none() {
            index = Some(i);
        }
    }
    let winner = &mut workers[index.unwrap()];
    winner.send("complete");
    assert_eq!(winner.line().as_deref(), Some("completed"));
    assert_eq!(winner.exit_code(), Some(0));
    assert_eq!(t.state(id), "completed");
    let claims: i64 = t
        .sql()
        .query_row(
            "SELECT count(*) FROM audit WHERE job=?1 AND event='job.running'",
            [id],
            |r| r.get(0),
        )
        .unwrap();
    assert_eq!(claims, 1);
}

#[test]
fn concurrent_readers_never_fail_while_a_worker_writes() {
    let t = Temp::new();
    let id = t.new_job();
    let mut w = t.worker(id, &["--lease", "2"]);
    assert!(w.line().is_some());
    let root = t.0.clone();
    let readers: Vec<_> = (0..6)
        .map(|_| {
            let root = root.clone();
            thread::spawn(move || {
                for _ in 0..8 {
                    let o = Command::new(BIN)
                        .current_dir(&root)
                        .args(["job", "data.db", "status"])
                        .output()
                        .unwrap();
                    assert!(o.status.success(), "{o:?}");
                    assert!(String::from_utf8_lossy(&o.stdout).contains("\"state\":\"running\""));
                }
            })
        })
        .collect();
    for r in readers {
        r.join().unwrap();
    }
    w.send("complete");
    assert_eq!(w.exit_code(), Some(0));
}

#[test]
fn cancellation_stops_a_running_worker_without_letting_it_write() {
    let t = Temp::new();
    let id = t.new_job();
    let mut w = t.worker(id, &["--lease", "2"]);
    assert!(w.line().is_some());
    t.ok(&["job", "data.db", "cancel", &id.to_string()]);
    assert_eq!(
        w.exit_code(),
        Some(3),
        "worker must report lost authority at its next renewal"
    );
    assert_eq!(t.state(id), "cancelled");
    assert!(!t
        .cmd(&["job", "data.db", "cancel", &id.to_string()])
        .status
        .success());
}

#[test]
fn clean_release_marks_interrupted() {
    let t = Temp::new();
    let id = t.new_job();
    let mut w = t.worker(id, &["--lease", "5"]);
    assert!(w.line().is_some());
    drop(w.stdin.take());
    assert_eq!(w.line().as_deref(), Some("interrupted"));
    assert_eq!(w.exit_code(), Some(0));
    assert_eq!(t.state(id), "interrupted");
}

#[test]
fn job_commands_reject_bad_input() {
    let t = Temp::new();
    for args in [
        vec!["job", "data.db", "status", "0"],
        vec!["job", "data.db", "status", "-1"],
        vec!["job", "data.db", "status", "1; DROP TABLE job"],
        vec!["job", "data.db", "run", "1", "--lease", "0"],
        vec!["job", "data.db", "run", "1", "--lease", "3601"],
        vec!["job", "data.db", "run", "1", "--shell"],
        vec!["job", "data.db", "unknown"],
        vec!["job", "missing.db", "new"],
    ] {
        assert!(!t.cmd(&args).status.success(), "{args:?}");
    }
    assert!(!t.cmd(&["job", "data.db", "status", "99"]).status.success());
}

#[test]
fn events_and_files_are_content_free() {
    let t = Temp::new();
    let id = t.new_job();
    t.ok(&["job", "data.db", "demo"]);
    let mut w = t.worker(id, &["--lease", "5"]);
    assert!(w.line().is_some());
    let owner: String = t
        .sql()
        .query_row("SELECT owner FROM job WHERE id=?1", [id], |r| r.get(0))
        .unwrap();
    let mut shown = String::new();
    for args in [["job", "data.db", "status"], ["store", "data.db", "audit"]] {
        shown += &t.ok(&args);
    }
    assert!(!shown.contains(&owner), "lease owner must never be printed");
    w.send("fail");
    assert_eq!(w.exit_code(), Some(0));
    // Every event name is fixed, and the database holds neither the temp path nor its name.
    let db = t.sql();
    let bad: i64 = db
        .query_row(
            "SELECT count(*) FROM audit WHERE event NOT LIKE 'job.%' AND event NOT LIKE 'session.%'",
            [],
            |r| r.get(0),
        )
        .unwrap();
    assert_eq!(bad, 0);
    drop(db);
    let bytes = fs::read(t.db()).unwrap();
    let marker = t.0.file_name().unwrap().to_string_lossy().into_owned();
    assert!(!bytes.windows(marker.len()).any(|w| w == marker.as_bytes()));
    assert!(!bytes.windows(4).any(|w| w == b"http"));
}

#[test]
fn demo_runs_the_full_synthetic_lifecycle() {
    let t = Temp::new();
    let out = t.ok(&["job", "data.db", "demo"]);
    for line in [
        "awaiting_approval",
        "running",
        "completed",
        "Stale completion rejected",
    ] {
        assert!(out.contains(line), "{out}");
    }
}

#[test]
fn refused_and_stale_attempts_leave_content_free_events() {
    let t = Temp::new();
    let mut s = t.store();
    let id = s.create_job(SESSION).unwrap();
    let a = s.claim(SESSION, id, 2000).unwrap();
    assert_eq!(s.claim(SESSION, id, 2000).unwrap_err(), JobError::Owned);
    lapse(&s, id);
    assert_eq!(
        s.claim(SESSION, id, 2000).unwrap_err(),
        JobError::NeedsReconcile
    );
    assert_eq!(
        s.finish(SESSION, &a, State::Completed),
        Err(JobError::Stale)
    );
    assert_eq!(s.reconcile(SESSION), Ok(1));
    assert_eq!(
        s.finish(SESSION, &a, State::Completed),
        Err(JobError::Stale)
    );
    assert_eq!(s.cancel(SESSION, 999), Err(JobError::Missing));
    s.cancel(SESSION, id).unwrap();
    assert_eq!(s.cancel(SESSION, id), Err(JobError::Illegal));
    let events: Vec<String> = t
        .sql()
        .prepare("SELECT event FROM audit WHERE job=?1 ORDER BY seq")
        .unwrap()
        .query_map([id], |r| r.get(0))
        .unwrap()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(
        events,
        [
            "job.created",
            "job.running",
            "job.refused",
            "job.refused",
            "job.stale",
            "job.interrupted",
            "job.stale",
            "job.cancelled",
            "job.refused",
        ]
    );
    // An unknown job id leaves no trace that could be forged into the log.
    let unknown: i64 = t
        .sql()
        .query_row("SELECT count(*) FROM audit WHERE job=999", [], |r| r.get(0))
        .unwrap();
    assert_eq!(unknown, 0);
    let owner = a.owner_digest();
    let bytes = fs::read(t.db()).unwrap();
    assert!(!bytes.windows(32).any(|w| w == owner));
}

#[test]
fn retention_removes_only_old_final_jobs_and_never_reuses_ids() {
    let t = Temp::new();
    let db = t.sql();
    // Synthetic rows with an old update time. Old final jobs are eligible, nothing else is.
    for state in ["completed", "failed", "cancelled"] {
        db.execute(
            "INSERT INTO job(kind,state,updated) VALUES ('synthetic',?1,0)",
            [state],
        )
        .unwrap();
    }
    db.execute(
        "INSERT INTO job(kind,state,updated) VALUES ('synthetic','queued',0)",
        [],
    )
    .unwrap();
    db.execute(
        "INSERT INTO job(kind,state,updated) VALUES ('synthetic','interrupted',0)",
        [],
    )
    .unwrap();
    let recent_final = t.new_job();
    let mut s = t.store();
    s.cancel(SESSION, recent_final).unwrap();
    let live = t.new_job();
    let lease = s.claim(SESSION, live, 60_000).unwrap();
    // The database itself refuses early or non-final deletion.
    assert!(db
        .execute("DELETE FROM job WHERE id=?1", [recent_final])
        .is_err());
    assert!(db
        .execute(
            "DELETE FROM job WHERE state IN ('queued','interrupted')",
            []
        )
        .is_err());
    assert!(db.execute("DELETE FROM job WHERE id=?1", [live]).is_err());
    assert_eq!(s.prune(SESSION, 0), Err(JobError::Illegal));
    assert_eq!(s.prune(SESSION, 3651), Err(JobError::Illegal));
    assert_eq!(s.prune(SESSION, 1), Ok(3));
    assert_eq!(s.prune(SESSION, 1), Ok(0), "repeating is a no-op");
    let left: Vec<i64> = s.jobs(None).unwrap().iter().map(|j| j.id).collect();
    assert_eq!(left, [4, 5, recent_final, live]);
    // Recoverable and live jobs keep working.
    assert_eq!(s.job(5).unwrap().state, State::Interrupted);
    s.finish(SESSION, &lease, State::Completed).unwrap();
    assert_eq!(s.claim(SESSION, 5, 1000).map(|_| ()), Ok(()));
    // Identifiers keep increasing even when the newest row is the one deleted.
    db.execute(
        "INSERT INTO job(kind,state,updated) VALUES ('synthetic','completed',0)",
        [],
    )
    .unwrap();
    let doomed: i64 = db
        .query_row("SELECT max(id) FROM job", [], |r| r.get(0))
        .unwrap();
    assert_eq!(s.prune(SESSION, 1), Ok(1));
    let next = t.new_job();
    assert!(next > doomed, "{next} must be greater than {doomed}");
    let pruned: Vec<i64> = db
        .prepare("SELECT job FROM audit WHERE event='job.pruned' ORDER BY seq")
        .unwrap()
        .query_map([], |r| r.get(0))
        .unwrap()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(pruned, [1, 2, 3, doomed]);
}

#[test]
fn prune_command_validates_its_argument() {
    let t = Temp::new();
    assert_eq!(t.ok(&["job", "data.db", "prune", "30"]).trim(), "pruned 0");
    for bad in ["0", "-1", "3651", "x", "1.5"] {
        assert!(
            !t.cmd(&["job", "data.db", "prune", bad]).status.success(),
            "{bad}"
        );
    }
}
