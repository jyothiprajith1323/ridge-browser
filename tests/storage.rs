use rusqlite::Connection;
use serde_json::{json, Value};
use std::{
    fs,
    io::Write,
    path::PathBuf,
    process::{Command, Output, Stdio},
    sync::atomic::{AtomicUsize, Ordering},
};

static NEXT: AtomicUsize = AtomicUsize::new(0);
struct Temp(PathBuf);
impl Temp {
    fn new() -> Self {
        let path = std::env::temp_dir().join(format!(
            "ridge-{}-{}",
            std::process::id(),
            NEXT.fetch_add(1, Ordering::Relaxed)
        ));
        fs::create_dir(&path).unwrap();
        Self(path)
    }
    fn run(&self, args: &[&str]) -> Output {
        Command::new(env!("CARGO_BIN_EXE_ridge"))
            .current_dir(&self.0)
            .args(args)
            .output()
            .unwrap()
    }
    fn ok(&self, args: &[&str]) -> String {
        let o = self.run(args);
        assert!(o.status.success(), "{:?}", o);
        String::from_utf8(o.stdout).unwrap()
    }
    fn init() -> Self {
        let t = Self::new();
        t.ok(&["store", "data.db", "init"]);
        t
    }
    fn db(&self) -> Connection {
        Connection::open(self.0.join("data.db")).unwrap()
    }
    fn session(&self, messages: &[Value]) -> Output {
        let mut p = Command::new(env!("CARGO_BIN_EXE_ridge"))
            .current_dir(&self.0)
            .args(["mcp", "--audit", "data.db"])
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped())
            .spawn()
            .unwrap();
        let mut input = p.stdin.take().unwrap();
        for m in messages {
            writeln!(input, "{m}").unwrap()
        }
        drop(input);
        p.wait_with_output().unwrap()
    }
}
impl Drop for Temp {
    fn drop(&mut self) {
        let _ = fs::remove_dir_all(&self.0);
    }
}

#[test]
fn workspace_survives_restart_and_is_profile_scoped() {
    let t = Temp::init();
    for profile in ["testing", "research"] {
        t.ok(&["store", "data.db", "add", profile, "Project α"]);
    }
    for (profile, label) in [
        ("testing", "Project α"),
        ("other", "Project"),
        ("testing", "bad\ntext"),
    ] {
        assert!(!t
            .run(&["store", "data.db", "add", profile, label])
            .status
            .success());
    }
    assert_eq!(t.ok(&["store", "data.db", "list"]).lines().count(), 2);
}
#[test]
fn existing_files_are_never_overwritten() {
    let t = Temp::init();
    fs::write(t.0.join("keep"), "original").unwrap();
    for op in ["backup", "restore"] {
        assert!(!t.run(&["store", "data.db", op, "keep"]).status.success());
    }
    assert!(!t.run(&["store", "keep", "init"]).status.success());
    assert_eq!(fs::read(t.0.join("keep")).unwrap(), b"original");
}
#[test]
fn backup_is_a_snapshot() {
    let t = Temp::init();
    t.ok(&["store", "data.db", "add", "testing", "First"]);
    t.ok(&["store", "data.db", "backup", "snapshot"]);
    t.ok(&["store", "data.db", "add", "testing", "Later"]);
    t.ok(&["store", "snapshot", "restore", "recovered"]);
    t.ok(&["store", "recovered", "check"]);
    let text = t.ok(&["store", "recovered", "list"]);
    assert!(text.contains("First") && !text.contains("Later"));
}
#[test]
fn uncommitted_rows_disappear_on_reopen() {
    let t = Temp::init();
    t.db()
        .execute_batch(
            "BEGIN IMMEDIATE; INSERT INTO workspace(profile,label) VALUES('research','staged');",
        )
        .unwrap();
    assert_eq!(t.ok(&["store", "data.db", "list"]), "");
}
#[test]
fn damaged_and_future_stores_fail_closed() {
    let t = Temp::init();
    t.db().execute_batch("PRAGMA user_version=999;").unwrap();
    assert!(!t.session(&[]).status.success());
    fs::write(t.0.join("data.db"), "damaged file").unwrap();
    assert!(!t.run(&["store", "data.db", "check"]).status.success());
    assert!(!t.session(&[]).status.success());
    assert_eq!(fs::read(t.0.join("data.db")).unwrap(), b"damaged file");
}
#[test]
fn audit_redacts_client_and_draft_and_denied_arguments() {
    let t = Temp::init();
    let secret = "FAKE-SENSITIVE-MARKER";
    let out=t.session(&[
 json!({"jsonrpc":"2.0","id":1,"method":"initialize","params":{"capabilities":{},"protocolVersion":"2025-11-25","clientInfo":{"name":secret,"version":"1"}}}),
 json!({"jsonrpc":"2.0","method":"notifications/initialized"}),
 json!({"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"draft.create","arguments":{"text":secret}}}),
 json!({"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":secret}})]);
    assert!(out.status.success());
    let audit = t.ok(&["store", "data.db", "audit"]);
    let events: Vec<Value> = audit
        .lines()
        .map(|l| serde_json::from_str(l).unwrap())
        .collect();
    assert_eq!(
        events
            .iter()
            .map(|v| v["event"].as_str().unwrap())
            .collect::<Vec<_>>(),
        [
            "session.started",
            "draft.created",
            "tool.denied",
            "session.closed"
        ]
    );
    assert!(events.iter().all(|e| e["session"] == events[0]["session"]));
    assert!(!audit.contains(secret));
    for file in fs::read_dir(&t.0).unwrap() {
        let bytes = fs::read(file.unwrap().path()).unwrap();
        assert!(!bytes.windows(secret.len()).any(|x| x == secret.as_bytes()));
    }
}
#[test]
fn retention_and_distinct_sessions() {
    let t = Temp::init();
    t.db().execute_batch("INSERT INTO audit(created,session,event) VALUES(0,lower(hex(randomblob(16))),'protocol.invalid');
 WITH RECURSIVE n(i) AS(VALUES(1) UNION ALL SELECT i+1 FROM n WHERE i<10001)
 INSERT INTO audit(session,event) SELECT lower(hex(randomblob(16))),'guide.read' FROM n;").unwrap();
    for _ in 0..2 {
        assert!(t.session(&[]).status.success());
    }
    let db = t.db();
    let counts:(i64,i64,i64)=db.query_row("SELECT count(*),min(created),count(distinct case when event='session.started' then session end) FROM audit",[],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?))).unwrap();
    assert_eq!(counts.0, 10000);
    assert!(counts.1 > 0);
    assert_eq!(counts.2, 2);
}
#[test]
fn unexpected_schema_is_rejected() {
    let t = Temp::init();
    t.db()
        .execute_batch("CREATE TABLE unexpected (id INTEGER);")
        .unwrap();
    assert!(!t.run(&["store", "data.db", "check"]).status.success());
    assert!(!t.session(&[]).status.success());
}
