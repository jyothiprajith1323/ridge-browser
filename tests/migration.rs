//! Schema 1 to 2 migration through the CLI. Disposable synthetic databases only.
use rusqlite::Connection;
use std::{
    fs,
    path::PathBuf,
    process::{Command, Output},
    sync::atomic::{AtomicUsize, Ordering},
};

static NEXT: AtomicUsize = AtomicUsize::new(0);
const V1: &str = concat!(
    include_str!("../src/sql/workspace.sql"),
    include_str!("../src/sql/v1_audit.sql")
);
const V2: &str = concat!(
    include_str!("../src/sql/workspace.sql"),
    include_str!("../src/sql/audit_v2.sql"),
    include_str!("../src/sql/job.sql"),
    include_str!("../src/sql/delete_v2.sql")
);
const APP_ID: i64 = 0x52494447;

struct Temp(PathBuf);
impl Temp {
    fn v1() -> Self {
        let path = std::env::temp_dir().join(format!(
            "ridge-mig-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&path).unwrap();
        let t = Self(path);
        let db = t.sql();
        db.execute_batch(V1).unwrap();
        db.execute_batch(
            "INSERT INTO workspace(profile,label) VALUES ('development','Alpha'),('research','Beta');
             INSERT INTO audit(session,event) VALUES ('11111111111111111111111111111111','session.started'),
               ('11111111111111111111111111111111','draft.created'),
               ('11111111111111111111111111111111','session.closed');
             PRAGMA user_version=1;",
        )
        .unwrap();
        db.pragma_update(None, "application_id", APP_ID).unwrap();
        t
    }
    fn sql(&self) -> Connection {
        Connection::open(self.0.join("data.db")).unwrap()
    }
    fn run(&self, args: &[&str]) -> Output {
        Command::new(env!("CARGO_BIN_EXE_ridge"))
            .current_dir(&self.0)
            .args(args)
            .output()
            .unwrap()
    }
    fn bytes(&self) -> Vec<u8> {
        fs::read(self.0.join("data.db")).unwrap()
    }
    fn version(&self) -> i64 {
        self.sql()
            .pragma_query_value(None, "user_version", |r| r.get(0))
            .unwrap()
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn old_databases_are_refused_until_migrated() {
    let t = Temp::v1();
    for args in [
        ["store", "data.db", "check"],
        ["job", "data.db", "new"],
        ["store", "data.db", "list"],
    ] {
        let o = t.run(&args);
        assert!(!o.status.success());
        assert!(
            String::from_utf8_lossy(&o.stderr).contains("migrate"),
            "{o:?}"
        );
    }
    assert!(!t.run(&["mcp", "--audit", "data.db"]).status.success());
}

#[test]
fn dry_run_changes_nothing() {
    let t = Temp::v1();
    let before = t.bytes();
    let o = t.run(&["store", "data.db", "migrate", "--dry-run"]);
    assert!(o.status.success(), "{o:?}");
    assert!(String::from_utf8_lossy(&o.stdout).contains("2 workspaces and 3 events"));
    assert_eq!(before, t.bytes());
    assert_eq!(t.version(), 1);
}

#[test]
fn migration_backs_up_first_and_preserves_data() {
    let t = Temp::v1();
    let o = t.run(&["store", "data.db", "migrate", "before.db"]);
    assert!(o.status.success(), "{o:?}");
    assert_eq!(t.version(), 3);
    let backup = Connection::open(t.0.join("before.db")).unwrap();
    assert_eq!(
        backup
            .pragma_query_value(None, "user_version", |r| r.get::<_, i64>(0))
            .unwrap(),
        1
    );
    assert_eq!(
        backup
            .query_row("SELECT count(*) FROM audit", [], |r| r.get::<_, i64>(0))
            .unwrap(),
        3
    );
    drop(backup);
    assert!(t.run(&["store", "data.db", "check"]).status.success());
    let list = String::from_utf8(t.run(&["store", "data.db", "list"]).stdout).unwrap();
    assert!(list.contains("Alpha") && list.contains("Beta"));
    let seqs: Vec<i64> = t
        .sql()
        .prepare("SELECT seq FROM audit ORDER BY seq")
        .unwrap()
        .query_map([], |r| r.get(0))
        .unwrap()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(seqs, [1, 2, 3]);
    // The upgraded store accepts jobs, and sequence numbers continue.
    assert!(t.run(&["job", "data.db", "new"]).status.success());
    let last: i64 = t
        .sql()
        .query_row("SELECT max(seq) FROM audit", [], |r| r.get(0))
        .unwrap();
    assert_eq!(last, 4);
    // Running it again is refused rather than repeated.
    assert!(!t
        .run(&["store", "data.db", "migrate", "again.db"])
        .status
        .success());
    assert!(
        !t.0.join("again.db").exists(),
        "validation runs before any backup file is reserved"
    );
}

#[test]
fn an_existing_backup_path_aborts_before_any_change() {
    let t = Temp::v1();
    fs::write(t.0.join("keep.db"), b"mine").unwrap();
    let before = t.bytes();
    assert!(!t
        .run(&["store", "data.db", "migrate", "keep.db"])
        .status
        .success());
    assert_eq!(fs::read(t.0.join("keep.db")).unwrap(), b"mine");
    assert_eq!(before, t.bytes());
    assert_eq!(t.version(), 1);
}

#[test]
fn foreign_modified_and_future_databases_are_rejected_unchanged() {
    let cases: [(&str, &str); 4] = [
        ("foreign", "PRAGMA application_id=1;"),
        ("modified", "CREATE TABLE extra(x);"),
        ("future", "PRAGMA user_version=3;"),
        ("tampered column", "DROP INDEX audit_created;"),
    ];
    for (name, sql) in cases {
        let t = Temp::v1();
        t.sql().execute_batch(sql).unwrap();
        let before = t.bytes();
        for target in ["--dry-run", "backup.db"] {
            let o = t.run(&["store", "data.db", "migrate", target]);
            assert!(!o.status.success(), "{name} {target}");
        }
        assert_eq!(before, t.bytes(), "{name}");
        assert!(
            !t.0.join("backup.db").exists(),
            "{name}: no backup for a rejected source"
        );
    }
}

#[test]
fn damaged_database_is_not_migrated() {
    let t = Temp::v1();
    let mut bytes = t.bytes();
    bytes[..16].fill(0xA5); // destroy the SQLite header
    fs::write(t.0.join("data.db"), &bytes).unwrap();
    for target in ["--dry-run", "bak.db"] {
        assert!(!t
            .run(&["store", "data.db", "migrate", target])
            .status
            .success());
    }
    assert_eq!(bytes, t.bytes());
    assert!(!t.0.join("bak.db").exists());
}

fn v2() -> Temp {
    let t = Temp::v1();
    let path = t.0.join("data.db");
    fs::remove_file(&path).unwrap();
    let db = t.sql();
    db.execute_batch(V2).unwrap();
    db.execute_batch(
        "INSERT INTO workspace(profile,label) VALUES ('testing','Gamma');
         INSERT INTO job(kind,state) VALUES ('synthetic','queued');
         INSERT INTO job(kind,state,revision,fence) VALUES ('synthetic','cancelled',1,1);
         INSERT INTO audit(session,event,job) VALUES ('22222222222222222222222222222222','job.created',1);
         INSERT INTO audit(session,event) VALUES ('22222222222222222222222222222222','session.started');
         PRAGMA user_version=2;",
    )
    .unwrap();
    db.pragma_update(None, "application_id", APP_ID).unwrap();
    drop(db);
    t
}

#[test]
fn schema_two_migrates_with_jobs_and_job_ids_intact() {
    let t = v2();
    let before = t.bytes();
    let o = t.run(&["store", "data.db", "migrate", "--dry-run"]);
    assert!(o.status.success(), "{o:?}");
    assert_eq!(before, t.bytes());
    assert!(t
        .run(&["store", "data.db", "migrate", "v2-backup.db"])
        .status
        .success());
    assert_eq!(t.version(), 3);
    let backup = Connection::open(t.0.join("v2-backup.db")).unwrap();
    assert_eq!(
        backup
            .pragma_query_value(None, "user_version", |r| r.get::<_, i64>(0))
            .unwrap(),
        2
    );
    drop(backup);
    let status = String::from_utf8(t.run(&["job", "data.db", "status"]).stdout).unwrap();
    assert!(status.contains("\"state\":\"queued\"") && status.contains("\"state\":\"cancelled\""));
    let jobs: Vec<Option<i64>> = t
        .sql()
        .prepare("SELECT job FROM audit ORDER BY seq")
        .unwrap()
        .query_map([], |r| r.get(0))
        .unwrap()
        .collect::<Result<_, _>>()
        .unwrap();
    assert_eq!(jobs, [Some(1), None]);
    // Ids are never reused: the sequence continues after the highest id ever issued.
    assert_eq!(
        String::from_utf8(t.run(&["job", "data.db", "new"]).stdout)
            .unwrap()
            .trim(),
        "3"
    );
}

#[test]
fn chain_from_schema_one_reaches_three_in_one_run() {
    let t = Temp::v1();
    assert!(t
        .run(&["store", "data.db", "migrate", "chain.db"])
        .status
        .success());
    assert_eq!(t.version(), 3);
    assert!(t.run(&["store", "data.db", "check"]).status.success());
}
