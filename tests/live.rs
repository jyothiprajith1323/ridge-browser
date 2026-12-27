//! What the owner sees of the assistants and how a session ends, with real programs.
use ridge_policy::assistant::*;
use serde_json::{json, Value};
use std::io::{BufRead, BufReader, Write};
use std::path::PathBuf;
use std::process::{Child, ChildStdin, Command, Output, Stdio};
use std::sync::atomic::{AtomicU32, Ordering};
use std::sync::mpsc::{channel, Receiver};
use std::time::{Duration, Instant};

const ME: (&str, &str) = ("claude-code", "personal");

/// The file itself, as another program would open it. Ridge keeps the journal open, so on Windows it
/// can be emptied but not deleted.
fn raw(file: &std::path::Path) -> rusqlite::Connection {
    let db = rusqlite::Connection::open(file).unwrap();
    db.execute_batch("PRAGMA journal_mode=TRUNCATE").unwrap();
    db
}

struct Place(PathBuf);
impl Place {
    fn new() -> Self {
        static NEXT: AtomicU32 = AtomicU32::new(0);
        let n = NEXT.fetch_add(1, Ordering::Relaxed);
        let place =
            Self(std::env::temp_dir().join(format!("ridge-live-{}-{n}", std::process::id())));
        Workspace::create(&place.folder()).unwrap();
        place.owner().enroll(ME.0, ME.1).unwrap();
        place
    }
    fn folder(&self) -> PathBuf {
        self.0.join("w")
    }
    fn owner(&self) -> Workspace {
        Workspace::open(&self.folder()).unwrap()
    }
    fn session(&self) -> Session {
        self.owner().session(ME.0, ME.1).unwrap()
    }
    fn me(&self) -> Value {
        self.owner().page().unwrap()["assistants"][0].clone()
    }
    fn says(&self, args: &[&str]) -> Output {
        Command::new(env!("CARGO_BIN_EXE_ridge"))
            .args(["assistant", "--workspace"])
            .arg(self.folder())
            .args(args)
            .stdin(Stdio::null())
            .output()
            .unwrap()
    }
    fn start(&self) -> Client {
        let folder = self.folder();
        let mut args = vec!["mcp", "--workspace", folder.to_str().unwrap()];
        args.extend(["--as", ME.0, "--profile", ME.1]);
        Client::start(&args)
    }
}
impl Drop for Place {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

struct Client {
    child: Child,
    input: Option<ChildStdin>,
    lines: Receiver<String>,
}
impl Client {
    fn start(args: &[&str]) -> Self {
        let mut child = Command::new(env!("CARGO_BIN_EXE_ridge"))
            .args(args)
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::null())
            .spawn()
            .unwrap();
        let output = BufReader::new(child.stdout.take().unwrap());
        let (sender, lines) = channel();
        std::thread::spawn(move || {
            output
                .lines()
                .map_while(Result::ok)
                .try_for_each(|l| sender.send(l))
        });
        Self {
            input: child.stdin.take(),
            child,
            lines,
        }
    }
    fn tell(&mut self, message: Value) {
        writeln!(self.input.as_mut().unwrap(), "{message}").unwrap();
    }
    fn send(&mut self, id: Value, tool: &str, args: Value) {
        self.tell(
            json!({"jsonrpc":"2.0","id":id,"method":"tools/call","params":{
            "name":tool,"arguments":args,
            "_meta":{"io.modelcontextprotocol/protocolVersion":"2026-07-28",
                "io.modelcontextprotocol/clientCapabilities":{}}}}),
        );
    }
    fn answer(&self) -> Value {
        let line = self.lines.recv_timeout(Duration::from_secs(30)).unwrap();
        serde_json::from_str(&line).unwrap()
    }
    /// The text of a good answer, or the code of a refusal.
    fn call(&mut self, tool: &str, args: Value) -> String {
        self.send(json!(1), tool, args);
        let reply = self.answer();
        let text = reply["result"]["content"][0]["text"].as_str().unwrap();
        let value: Value = serde_json::from_str(text).unwrap_or_default();
        value["code"].as_str().unwrap_or(text).to_owned()
    }
    /// Whether it ends by itself. Its input stays open.
    fn ends(&mut self) -> bool {
        let limit = Instant::now() + Duration::from_secs(20);
        while Instant::now() < limit {
            if self.child.try_wait().unwrap().is_some() {
                return true;
            }
            std::thread::sleep(Duration::from_millis(20));
        }
        false
    }
}
impl Drop for Client {
    fn drop(&mut self) {
        let _ = self.child.kill();
        let _ = self.child.wait();
    }
}

fn sessions(me: &Value) -> usize {
    me["sessions"].as_array().unwrap().len()
}

#[test]
fn the_page_shows_who_is_connected() {
    let place = Place::new();
    assert_eq!(place.me()["state"], "idle");
    let mut one = place.start();
    let mut two = place.start();
    one.call(
        "draft.create",
        json!({"text":"canary-text","title":"canary-title"}),
    );
    two.call("help.list", json!({}));
    let me = place.me();
    assert_eq!((&me["state"], sessions(&me)), (&json!("connected"), 2));
    assert_eq!(me["limits"][0], json!({"id":"calls","used":2,"most":1000}));
    assert!(me["last_used_unix"].is_i64());
    // Killed, not closed. The system lets go of the lock.
    drop(one);
    drop(two.input.take());
    assert!(two.ends());
    let me = place.me();
    assert_eq!((&me["state"], sessions(&me)), (&json!("idle"), 0));
    let page = place.says(&["page"]);
    let history = place.says(&["page", "history", ME.0]);
    for out in [page, history] {
        assert!(out.status.success());
        let text = String::from_utf8(out.stdout).unwrap();
        assert!(serde_json::from_str::<Value>(&text).unwrap()["version"] == 1);
        assert!(!text.contains("canary") && !text.contains("ridge-live"));
    }
}

#[test]
fn the_owner_ends_running_sessions() {
    let place = Place::new();
    let mut one = place.start();
    let mut two = place.start();
    for client in [&mut one, &mut two] {
        client.call("draft.create", json!({"text":"kept"}));
    }
    let first = place.me()["sessions"][0]["id"].as_i64().unwrap();
    let out = place.says(&["disconnect", &first.to_string()]);
    assert!(out.status.success());
    assert_eq!(sessions(&place.me()), 1);
    let (mut gone, mut stays) = match one.ends() {
        true => (one, two),
        false => (two, one),
    };
    assert!(gone.ends());
    assert_ne!(stays.call("draft.list", json!({})), "disconnected");
    assert_eq!(place.owner().drafts().unwrap().len(), 2);
    // A new one may start, until the owner stops everything.
    let mut next = place.start();
    next.call("draft.list", json!({}));
    assert!(place.says(&["stop"]).status.success());
    assert!(stays.ends() && next.ends());
    assert_eq!(place.me()["state"], "off");
    let mut late = place.start();
    assert_eq!(late.call("draft.list", json!({})), "switched_off");
    let mut owner = place.owner();
    assert_eq!(owner.disconnect(99), Err(Refusal::NotFound));
    assert_eq!(
        owner.disconnect_all("codex", "company"),
        Err(Refusal::NotFound)
    );
}

/// A call that was already on its way when the owner ended the session does nothing.
#[test]
fn an_ended_session_does_no_more_work() {
    let place = Place::new();
    let mut s = place.session();
    let id = s.join("workspace").unwrap();
    s.create("note", "", "one").unwrap();
    place.owner().disconnect(id).unwrap();
    assert!(s.ended());
    assert_eq!(s.create("note", "", "two"), Err(Refusal::Ended));
    assert_eq!(place.owner().drafts().unwrap().len(), 1);
    assert_eq!(place.session().list().unwrap().len(), 1);
}

#[test]
fn a_file_left_by_a_crash_does_not_keep_anyone_out() {
    let place = Place::new();
    let live = place.folder().join("live");
    std::fs::create_dir(&live).unwrap();
    for n in 1..5 {
        std::fs::write(live.join(n.to_string()), "").unwrap();
    }
    let mut one = place.session();
    let mut two = place.session();
    assert_eq!((one.join("workspace"), two.join("pages")), (Ok(1), Ok(2)));
    assert_eq!(sessions(&place.me()), 2);
    assert_eq!(one.join("else"), Err(Refusal::Invalid));
    drop(two);
    assert_eq!(sessions(&place.me()), 1);
}

#[test]
fn separate_programs_attend() {
    let place = Place::new();
    let folder = place.folder();
    let folder = folder.to_str().unwrap();
    let attend = |kind| {
        let args = [
            "assistant",
            "--workspace",
            folder,
            "attend",
            ME.0,
            ME.1,
            kind,
        ];
        Client::start(&args)
    };
    let mut pages = attend("pages");
    let mut connect = attend("connect");
    for client in [&pages, &connect] {
        let id = client.lines.recv_timeout(Duration::from_secs(30)).unwrap();
        assert!(id.parse::<i64>().is_ok());
    }
    assert_eq!(sessions(&place.me()), 2);
    drop(pages.input.take());
    assert!(pages.ends());
    assert!(place.says(&["disconnect", ME.0, ME.1]).status.success());
    assert!(connect.ends());
    assert_eq!(connect.child.wait().unwrap().code(), Some(3));
}

#[test]
fn read_only_and_single_tools() {
    let place = Place::new();
    let mut owner = place.owner();
    for group in Group::ALL {
        owner.allow(ME.0, ME.1, group, true).unwrap();
    }
    let mut s = place.session();
    let draft = s.create("note", "", "x").unwrap();
    assert_eq!(s.offered().unwrap().len(), CATALOGUE.len());
    owner.set_read_only(ME.0, ME.1, true).unwrap();
    for (id, _, writes) in CATALOGUE {
        assert_eq!(s.offered().unwrap().contains(&id), !writes, "{id}");
    }
    assert_eq!(s.cancel(draft.id), Err(Refusal::ReadOnly));
    assert_eq!(s.done(1, "skipped"), Err(Refusal::ReadOnly));
    assert_eq!(s.permit("mail.draft"), Err(Refusal::ReadOnly));
    s.read(draft.id).unwrap();
    s.permit("mail.search").unwrap();
    s.help().unwrap();
    owner.set_tool(ME.0, ME.1, "draft.read", false).unwrap();
    assert_eq!(s.read(draft.id), Err(Refusal::NotAllowed));
    s.list().unwrap();
    owner.set_read_only(ME.0, ME.1, false).unwrap();
    s.create("note", "", "y").unwrap();
    for wrong in ["help.list", "draft.*", ""] {
        let no = owner.set_tool(ME.0, ME.1, wrong, true);
        assert_eq!(no, Err(Refusal::Invalid));
    }
    let me = place.me();
    let tool = |id: &str| {
        let all = me["tools"].as_array().unwrap();
        all.iter().find(|t| t["id"] == id).unwrap().clone()
    };
    assert_eq!(tool("draft.read")["on"], false);
    assert_eq!(tool("draft.list")["usable"], true);
    // Another assistant is not touched.
    owner.enroll("codex", "personal").unwrap();
    let other = place.owner().session("codex", "personal").unwrap();
    assert!(other.offered().unwrap().contains(&"draft.read"));
}

/// Each separate tool asks with a word that the owner can switch.
#[test]
fn every_tool_can_be_switched() {
    let place = Place::new();
    let mut owner = place.owner();
    for group in Group::ALL {
        owner.allow(ME.0, ME.1, group, true).unwrap();
    }
    for (id, _, _) in CATALOGUE {
        owner.set_tool(ME.0, ME.1, id, false).unwrap();
    }
    let mut s = place.session();
    for tool in [
        "list",
        "check",
        "screenshot",
        "research.sites",
        "research.read",
        "mail.search",
        "mail.read",
        "mail.draft",
        "calendar.list",
        "files.search",
        "files.read",
    ] {
        assert_eq!(s.permit(tool), Err(Refusal::NotAllowed), "{tool}");
    }
    assert!(s.offered().unwrap().is_empty());
    s.help().unwrap();
}

/// A cancelled call that has not begun is not done, and neither kind is answered.
#[test]
fn a_cancelled_call_is_not_answered() {
    let place = Place::new();
    let mut c = place.start();
    c.call("help.list", json!({}));
    let db = raw(&place.folder().join("assistant.db"));
    db.execute_batch("BEGIN IMMEDIATE").unwrap();
    // The first waits for the file, the others wait for the first.
    c.send(json!(1), "draft.create", json!({"text":"begun"}));
    std::thread::sleep(Duration::from_millis(300));
    c.send(json!("1"), "draft.create", json!({"text":"kept"}));
    c.send(json!(2), "draft.create", json!({"text":"never"}));
    for id in [json!(1), json!(2), json!(77)] {
        let params = json!({"requestId":id,"reason":"canary"});
        c.tell(json!({"jsonrpc":"2.0","method":"notifications/cancelled","params":params}));
    }
    std::thread::sleep(Duration::from_millis(300));
    db.execute_batch("ROLLBACK").unwrap();
    assert_eq!(c.answer()["id"], "1");
    // The same ID may be used again.
    c.send(json!(2), "draft.list", json!({}));
    let reply = c.answer();
    assert_eq!(reply["id"], 2);
    let texts: Vec<_> = place.owner().drafts().unwrap();
    let texts: Vec<_> = texts.iter().map(|d| d.text.as_str()).collect();
    assert_eq!(texts, ["begun", "kept"]);
}

/// Several programs, each with its own connection, writing at the same time.
#[test]
fn programs_at_the_same_time_lose_nothing() {
    const EACH: usize = 25;
    let place = Place::new();
    place.owner().limit(ME.0, ME.1, "drafts", 1000).unwrap();
    let mut clients: Vec<_> = (0..6).map(|_| place.start()).collect();
    // The first answer comes after a program has joined.
    for client in &mut clients {
        client.call("help.list", json!({}));
    }
    for client in &mut clients {
        for n in 0..EACH {
            client.send(json!(n), "draft.create", json!({"text":"x"}));
        }
    }
    // The page is asked for meanwhile, and does not wait for them.
    let mut slowest = Duration::ZERO;
    for _ in 0..10 {
        let start = Instant::now();
        assert_eq!(sessions(&place.me()), 6);
        slowest = slowest.max(start.elapsed());
    }
    for client in &clients {
        for n in 0..EACH {
            let reply = client.answer();
            assert_eq!(reply["id"], n);
            assert_eq!(reply["result"]["isError"], false, "{reply}");
        }
    }
    assert_eq!(place.owner().drafts().unwrap().len(), 6 * EACH);
    assert!(slowest < Duration::from_secs(10), "{slowest:?}");
}

#[test]
fn a_copy_can_be_put_back() {
    let place = Place::new();
    let copy = place.0.join("copy.db");
    let copy = copy.to_str().unwrap();
    let mut s = place.session();
    s.create("note", "", "before").unwrap();
    assert!(place.says(&["copy", copy]).status.success());
    assert!(
        !place.says(&["copy", copy]).status.success(),
        "never replaced"
    );
    s.join("workspace").unwrap();
    let path = std::path::Path::new(copy);
    assert_eq!(place.owner().drafts_since(path), Ok(0));
    assert_eq!(
        Workspace::put_back(&place.folder(), path),
        Err(Refusal::Busy)
    );
    s.create("note", "", "after").unwrap();
    drop(s);
    // Something would be lost, so a person is asked.
    assert_eq!(place.owner().drafts_since(path), Ok(1));
    assert_eq!(place.says(&["put-back", copy]).status.code(), Some(1));
    Workspace::put_back(&place.folder(), path).unwrap();
    let left = place.owner().drafts().unwrap();
    assert_eq!((left.len(), left[0].text.as_str()), (1, "before"));
    // Its numbers begin again where the copy was, and a leftover lock file does not matter.
    place.session().join("workspace").unwrap();
    let wrong = place.0.join("wrong.db");
    std::fs::write(&wrong, "not a database").unwrap();
    assert!(Workspace::put_back(&place.folder(), &wrong).is_err());
    assert_eq!(place.owner().drafts().unwrap().len(), 1);
}

/// The file of version 2 is copied as it is and works again after the way back.
#[test]
fn the_copy_of_an_older_workspace_stays_old() {
    let place = Place::new();
    let file = place.folder().join("assistant.db");
    std::fs::remove_file(&file).unwrap();
    let db = raw(&file);
    db.execute_batch(include_str!("../src/sql/assistant.sql"))
        .unwrap();
    db.execute_batch(
        "INSERT INTO client(name, profile) VALUES ('claude-code', 'personal');
         INSERT INTO draft(name, profile, kind, title, text, updated)
             VALUES ('claude-code', 'personal', 'note', '', 'old', 1);
         PRAGMA application_id = 1380533313;
         PRAGMA user_version = 2;",
    )
    .unwrap();
    drop(db);
    let version = || -> i64 {
        let db = raw(&file);
        db.pragma_query_value(None, "user_version", |r| r.get(0))
            .unwrap()
    };
    let copy = place.0.join("old.db");
    Workspace::copy(&place.folder(), &copy).unwrap();
    assert_eq!(version(), 2);
    assert_eq!(place.session().list().unwrap()[0].text, "old");
    assert_eq!(version(), 3);
    Workspace::put_back(&place.folder(), &copy).unwrap();
    assert_eq!(version(), 2);
    assert_eq!(place.session().list().unwrap()[0].text, "old");
}

/// A program that is ended in the middle of its writes leaves a good file, with all it had confirmed.
#[test]
fn a_killed_program_loses_nothing_it_confirmed() {
    let place = Place::new();
    for round in 1..=3 {
        let mut client = place.start();
        for n in 0..30 {
            client.send(json!(n), "draft.create", json!({"text":"x"}));
        }
        let mut confirmed = Vec::new();
        for _ in 0..round * 5 {
            let reply = client.answer();
            let text = reply["result"]["content"][0]["text"].as_str().unwrap();
            let draft: Value = serde_json::from_str(text).unwrap();
            confirmed.push(draft["id"].as_i64().unwrap());
        }
        client.child.kill().unwrap();
        client.child.wait().unwrap();
        // Opening it checks the whole file.
        let mut owner = place.owner();
        let kept: Vec<_> = owner.drafts().unwrap().iter().map(|d| d.id).collect();
        assert!(confirmed.iter().all(|id| kept.contains(id)));
        for id in kept {
            owner.delete(Some(id)).unwrap();
        }
    }
}
