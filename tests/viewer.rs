//! The read-only viewer layer: what it reads, and that reading never changes anything.
use ridge_policy::store::{
    viewer::{load, Query, Tab, ViewError, PAGE_SIZE},
    State, Store,
};
use std::{
    fs,
    path::PathBuf,
    sync::atomic::{AtomicUsize, Ordering},
    time::SystemTime,
};

static NEXT: AtomicUsize = AtomicUsize::new(0);
const SESSION: &str = "0123456789abcdef0123456789abcdef";

struct Temp(PathBuf);
impl Temp {
    fn new() -> Self {
        let dir = std::env::temp_dir().join(format!(
            "ridge-viewer-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&dir).unwrap();
        Self(dir)
    }
    fn db(&self) -> PathBuf {
        self.0.join("data.db")
    }
    fn store(&self) -> Store {
        Store::create(&self.db()).unwrap();
        Store::open(&self.db()).unwrap()
    }
    fn sql(&self) -> rusqlite::Connection {
        rusqlite::Connection::open(self.db()).unwrap()
    }
    /// Names, bytes and modification times of everything in the directory.
    fn fingerprint(&self) -> Vec<(String, Vec<u8>, SystemTime)> {
        let mut all: Vec<_> = fs::read_dir(&self.0)
            .unwrap()
            .map(|e| {
                let e = e.unwrap();
                (
                    e.file_name().to_string_lossy().into_owned(),
                    fs::read(e.path()).unwrap(),
                    e.metadata().unwrap().modified().unwrap(),
                )
            })
            .collect();
        all.sort();
        all
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}
fn at(tab: Tab) -> Query {
    Query {
        tab,
        ..Query::default()
    }
}

#[test]
fn pending_history_activity_and_detail_are_read() {
    let t = Temp::new();
    let mut s = t.store();
    let queued = s.create_job(SESSION).unwrap();
    let cancelled = s.create_job(SESSION).unwrap();
    s.cancel(SESSION, cancelled).unwrap();
    let waiting = s.create_job(SESSION).unwrap();
    s.claim_awaiting(SESSION, waiting, 60_000).unwrap();

    let pending = load(&t.db(), at(Tab::Pending)).unwrap();
    assert_eq!((pending.counts.pending, pending.counts.history), (2, 1));
    let rows: Vec<_> = pending.jobs.iter().map(|j| (j.id, j.state)).collect();
    assert_eq!(
        rows,
        [(waiting, State::AwaitingApproval), (queued, State::Queued)]
    );
    assert!(pending.jobs[0].lease_left_ms.is_some_and(|ms| ms > 0));
    assert!(pending.jobs.iter().all(|j| j.created > 0));

    let history = load(&t.db(), at(Tab::History)).unwrap();
    assert_eq!(history.jobs.len(), 1);
    assert_eq!(history.jobs[0].state, State::Cancelled);

    let activity = load(&t.db(), at(Tab::Activity)).unwrap();
    assert_eq!(activity.activity.len(), activity.counts.activity);
    assert!(activity.activity.windows(2).all(|w| w[0].seq > w[1].seq));
    assert!(activity.activity.iter().all(|a| a.event != "unrecognized"));

    let detail = load(
        &t.db(),
        Query {
            selected: Some(cancelled),
            ..at(Tab::History)
        },
    )
    .unwrap()
    .detail
    .unwrap();
    assert_eq!(detail.0.id, cancelled);
    assert!(detail.1.iter().all(|a| a.job == Some(cancelled)));
    assert!(detail.1.iter().any(|a| a.event == "job.cancelled"));
}

#[test]
fn paging_is_bounded() {
    let t = Temp::new();
    let mut s = t.store();
    for _ in 0..PAGE_SIZE + 3 {
        s.create_job(SESSION).unwrap();
    }
    let first = load(&t.db(), at(Tab::Pending)).unwrap();
    let second = load(
        &t.db(),
        Query {
            page: 1,
            ..at(Tab::Pending)
        },
    )
    .unwrap();
    assert_eq!((first.jobs.len(), second.jobs.len()), (PAGE_SIZE, 3));
    assert!(first.jobs.last().unwrap().id > second.jobs[0].id);
    let past = load(
        &t.db(),
        Query {
            page: usize::MAX,
            ..at(Tab::Pending)
        },
    )
    .unwrap();
    assert!(past.jobs.is_empty());
}

#[test]
fn reading_changes_nothing() {
    let t = Temp::new();
    let mut s = t.store();
    let id = s.create_job(SESSION).unwrap();
    // A lapsed lease stays as it is: the viewer never reconciles.
    s.claim(SESSION, id, 100).unwrap();
    drop(s);
    std::thread::sleep(std::time::Duration::from_millis(200));
    let before = t.fingerprint();
    for tab in [Tab::Pending, Tab::History, Tab::Activity] {
        let loaded = load(
            &t.db(),
            Query {
                selected: Some(id),
                ..at(tab)
            },
        )
        .unwrap();
        assert_eq!(loaded.detail.unwrap().0.state, State::Running);
    }
    assert!(
        before == t.fingerprint(),
        "the viewer changed the directory"
    );
}

#[test]
fn bad_databases_are_reported_and_left_alone() {
    let t = Temp::new();
    assert_eq!(load(&t.db(), at(Tab::Pending)), Err(ViewError::Missing));
    assert!(!t.db().exists(), "a missing database must not be created");

    fs::write(t.db(), b"not a database at all, just text ".repeat(100)).unwrap();
    let before = t.fingerprint();
    assert_eq!(load(&t.db(), at(Tab::Pending)), Err(ViewError::NotRidge));
    assert!(before == t.fingerprint());
    fs::remove_file(t.db()).unwrap();

    drop(t.store());
    for (version, expected) in [(2, ViewError::Older), (9, ViewError::Newer)] {
        t.sql()
            .pragma_update(None, "user_version", version)
            .unwrap();
        let before = t.fingerprint();
        assert_eq!(load(&t.db(), at(Tab::Pending)), Err(expected));
        assert!(before == t.fingerprint(), "no migration");
    }
    t.sql().pragma_update(None, "user_version", 3).unwrap();
    t.sql().execute_batch("CREATE TABLE extra(x)").unwrap();
    assert_eq!(load(&t.db(), at(Tab::Pending)), Err(ViewError::Invalid));
    for error in [ViewError::Missing, ViewError::Older, ViewError::Invalid] {
        assert!(!error.message().contains(t.0.to_str().unwrap()));
    }
}

#[test]
fn a_busy_database_is_reported_without_hanging_and_recovers() {
    let t = Temp::new();
    drop(t.store());
    let writer = t.sql();
    writer.execute_batch("BEGIN EXCLUSIVE").unwrap();
    let start = std::time::Instant::now();
    assert_eq!(load(&t.db(), at(Tab::Pending)), Err(ViewError::Busy));
    assert!(start.elapsed() < std::time::Duration::from_secs(3));
    writer.execute_batch("ROLLBACK").unwrap();
    load(&t.db(), at(Tab::Pending)).unwrap();
}

#[test]
fn concurrent_writes_never_break_a_read() {
    let t = Temp::new();
    let mut s = t.store();
    let path = t.db();
    let done = std::sync::atomic::AtomicBool::new(false);
    std::thread::scope(|scope| {
        let reader = scope.spawn(|| {
            let mut good = 0;
            while !done.load(Ordering::Relaxed) {
                match load(&path, at(Tab::Pending)) {
                    // One transaction: the count and the rows always agree.
                    Ok(l) => {
                        assert_eq!(l.jobs.len(), l.counts.pending.min(PAGE_SIZE));
                        good += 1;
                    }
                    Err(e) => assert_eq!(e, ViewError::Busy),
                }
            }
            good
        });
        for _ in 0..40 {
            s.create_job(SESSION).unwrap();
        }
        done.store(true, Ordering::Relaxed);
        reader.join().unwrap();
    });
    assert_eq!(load(&path, at(Tab::Pending)).unwrap().counts.pending, 40);
}
