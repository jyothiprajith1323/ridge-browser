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
    // Without the workspace nobody could end it. Windows does not remove a file that is in use.
    #[cfg(unix)]
    {
        let mut alone = attend("connect");
        alone.lines.recv_timeout(Duration::from_secs(30)).unwrap();
        std::fs::remove_dir_all(folder).unwrap();
        assert!(alone.ends());
        assert_eq!(alone.child.wait().unwrap().code(), Some(3));
    }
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
    // The page is asked for meanwhile, and gets its answer although they write.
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

/// Waits until so many programs stand in the queue.
fn queued(place: &Place, wanted: usize) {
    let since = Instant::now();
    loop {
        let all = std::fs::read_dir(place.folder().join("queue")).unwrap();
        let names = all.flatten().map(|e| e.file_name());
        let now = names
            .filter(|n| !n.to_str().unwrap().starts_with("00"))
            .count();
        if now == wanted {
            return;
        }
        assert!(since.elapsed() < Duration::from_secs(8), "{now} wait");
        std::thread::sleep(Duration::from_millis(5));
    }
}

/// Who asked first writes first, and what a crash left in the queue holds nobody up.
#[test]
fn writers_have_their_turn_in_order() {
    let place = Place::new();
    place.session().create("note", "", "first").unwrap();
    queued(&place, 0);
    let left = place.folder().join("queue/00000000000000000001-1-0");
    std::fs::write(&left, "").unwrap();
    let mut all: Vec<_> = (0..6).map(|_| place.session()).collect();
    let db = raw(&place.folder().join("assistant.db"));
    db.execute_batch("BEGIN IMMEDIATE").unwrap();
    std::thread::scope(|scope| {
        for (n, s) in all.iter_mut().enumerate() {
            scope.spawn(move || s.create("note", "", &n.to_string()).unwrap());
            queued(&place, n + 1);
        }
        db.execute_batch("COMMIT").unwrap();
    });
    let drafts = place.owner().drafts().unwrap();
    let texts: Vec<_> = drafts.iter().map(|d| d.text.as_str()).collect();
    assert_eq!(texts, ["first", "0", "1", "2", "3", "4", "5"]);
    queued(&place, 0);
    assert!(!left.exists());
}

/// Its caller has gone, so nothing may be written for it, and the next one moves up.
#[test]
fn a_program_killed_while_it_is_first_in_the_queue_holds_nobody_up() {
    let place = Place::new();
    let mut first = place.start();
    first.call("help.list", json!({}));
    let mut second = place.session();
    let db = raw(&place.folder().join("assistant.db"));
    db.execute_batch("BEGIN IMMEDIATE").unwrap();
    std::thread::scope(|scope| {
        first.send(json!(2), "draft.create", json!({"text":"killed"}));
        queued(&place, 1);
        let next = scope.spawn(move || second.create("note", "", "next"));
        queued(&place, 2);
        first.child.kill().unwrap();
        first.child.wait().unwrap();
        db.execute_batch("COMMIT").unwrap();
        let since = Instant::now();
        next.join().unwrap().unwrap();
        assert!(since.elapsed() < Duration::from_secs(5));
    });
    let drafts = place.owner().drafts().unwrap();
    assert_eq!(drafts.len(), 1);
    assert_eq!(drafts[0].text, "next");
}

/// A program answers before its caller gives up (45 seconds), and after "unavailable" it writes nothing.
#[test]
fn a_wait_that_is_too_long_ends_and_leaves_nothing() {
    let place = Place::new();
    let (mut one, mut two) = (place.session(), place.session());
    one.create("note", "", "before").unwrap();
    let db = raw(&place.folder().join("assistant.db"));
    db.execute_batch("BEGIN IMMEDIATE").unwrap();
    let since = Instant::now();
    std::thread::scope(|scope| {
        let one = scope.spawn(move || one.create("note", "", "late").err());
        let two = scope.spawn(move || two.create("note", "", "late").err());
        assert_eq!(one.join().unwrap(), Some(Refusal::Unavailable));
        assert_eq!(two.join().unwrap(), Some(Refusal::Unavailable));
    });
    assert!(since.elapsed() < Duration::from_secs(40));
    db.execute_batch("COMMIT").unwrap();
    queued(&place, 0);
    assert_eq!(place.owner().drafts().unwrap().len(), 1);
    place.session().create("note", "", "after").unwrap();
}

/// A workspace that an earlier Ridge set up, in version 2.
fn earlier(place: &Place) -> PathBuf {
    let file = place.folder().join("assistant.db");
    std::fs::remove_file(&file).unwrap();
    raw(&file)
        .execute_batch(&format!(
            "{} INSERT INTO client(name, profile) VALUES ('claude-code', 'personal');
             INSERT INTO draft(name, profile, kind, title, text, updated)
                 VALUES ('claude-code', 'personal', 'note', '', 'old', 1);
             PRAGMA application_id = 1380533313;
             PRAGMA user_version = 2;",
            include_str!("../src/sql/assistant.sql")
        ))
        .unwrap();
    file
}

/// Only setup brings a file to this version. Looking does not, and the emergency stop works on both.
#[test]
fn an_earlier_workspace_is_not_changed_by_looking() {
    let place = Place::new();
    let file = earlier(&place);
    let before = std::fs::read(&file).unwrap();
    for args in [&["page"][..], &["status"], &["off"], &["drafts"]] {
        let out = place.says(args);
        assert_eq!(out.status.code(), Some(3), "{args:?}");
        assert_eq!(String::from_utf8_lossy(&out.stdout).trim(), "older");
    }
    assert_eq!(std::fs::read(&file).unwrap(), before);
    assert!(place.says(&["stop"]).status.success());
    let db = raw(&file);
    let off = |db: &rusqlite::Connection| -> (i64, bool) {
        let sql = "SELECT (SELECT user_version FROM pragma_user_version), off FROM switch";
        db.query_row(sql, [], |r| Ok((r.get(0)?, r.get(1)?)))
            .unwrap()
    };
    assert_eq!(off(&db), (2, true));
    assert!(!place.says(&["enroll", "NOT A NAME", ME.1]).status.success());
    assert_eq!(off(&db), (2, true));
    drop(db);
    assert!(place.says(&["enroll", ME.0, ME.1]).status.success());
    assert_eq!(off(&raw(&file)), (3, true));
    assert_eq!(place.owner().drafts().unwrap()[0].text, "old");
}

/// A rollback keeps today's drafts and tasks, and gives no assistant more than the owner left it.
#[test]
fn stepping_back_keeps_drafts_and_widens_nothing() {
    for target in [2, 1] {
        let place = Place::new();
        let mut owner = place.owner();
        owner.enroll("codex", "company").unwrap();
        owner.allow(ME.0, ME.1, Group::Tasks, false).unwrap();
        owner.limit(ME.0, ME.1, "drafts", 7).unwrap();
        owner.switch(Some("codex"), true).unwrap();
        owner
            .add_task(("codex", "company"), "daily", "09:00", "T", "Do it")
            .unwrap();
        let mut s = place.session();
        for text in ["one", "two", "three"] {
            s.create("note", "", text).unwrap();
        }
        let edit = Edit {
            text: Some("changed"),
            ..Edit::default()
        };
        s.update(1, 1, edit).unwrap();
        owner.delete(Some(3)).unwrap();
        owner.allow(ME.0, ME.1, Group::Requests, true).unwrap();
        s.request(2, 1, "practice", None).unwrap();
        let id = s.join("workspace").unwrap();
        assert!(id > 0);
        let back = || Workspace::step_back(&place.folder(), target);
        assert_eq!(back(), Err(Refusal::Busy));
        drop(s);
        assert_eq!(back(), Ok(false));
        assert_eq!(back(), Ok(false), "a second time changes nothing");
        assert_eq!(Workspace::open(&place.folder()).err(), Some(Refusal::Older));
        // Up again shows what was kept.
        Workspace::create(&place.folder()).unwrap();
        let mut owner = place.owner();
        let drafts = owner.drafts().unwrap();
        let texts: Vec<_> = drafts
            .iter()
            .map(|d| (d.id, d.revision, d.text.as_str()))
            .collect();
        assert_eq!(texts, [(1, 2, "changed"), (2, 1, "two")]);
        assert_eq!(owner.tasks().unwrap()[0].instruction, "Do it");
        let all = owner.clients().unwrap();
        assert!(!all[0].allowed.contains(&Group::Tasks) && all[1].off);
        assert_eq!(all[0].count("drafts"), Ok((3, 7)));
        assert!(owner.requests().unwrap().iter().all(|r| r.text.is_empty()));
        // The number of a deleted draft is not given again.
        let mut s = place.session();
        assert_eq!(s.create("note", "", "new").unwrap().id, 4);
        place
            .owner()
            .allow(ME.0, ME.1, Group::Requests, true)
            .unwrap();
        assert_eq!(s.request(4, 1, "practice", None).unwrap().id, 2);
        drop(s);
        // An earlier Ridge does not know read-only, so there nothing may run.
        place.owner().set_read_only(ME.0, ME.1, true).unwrap();
        assert_eq!(back(), Ok(true));
        Workspace::create(&place.folder()).unwrap();
        assert_eq!(place.session().list(), Err(Refusal::Off));
    }
    let place = Place::new();
    for wrong in [0, 4] {
        let back = Workspace::step_back(&place.folder(), wrong);
        assert_eq!(back, Err(Refusal::Invalid));
    }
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
