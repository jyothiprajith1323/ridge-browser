//! `ridge mcp --workspace` and `ridge assistant` as real programs.
use serde_json::{json, Value};
use std::io::{BufRead, BufReader, Write};
use std::path::PathBuf;
use std::process::{Child, ChildStdin, ChildStdout, Command, Output, Stdio};

const MARK: &str = "canary-51c9";

struct Place(PathBuf);
impl Place {
    fn new(name: &str) -> Self {
        let base = std::env::temp_dir().join(format!("ridge-space-{}-{name}", std::process::id()));
        std::fs::create_dir_all(&base).unwrap();
        let place = Self(base);
        assert!(place
            .owner(&["enroll", "claude-code", "personal"])
            .status
            .success());
        place
    }
    fn folder(&self) -> String {
        self.0.join("w").to_str().unwrap().to_owned()
    }
    /// Allows requests through the library, and has the assistant ask for one.
    fn request(&self) {
        use ridge_policy::assistant::{Group, Workspace};
        let mut space = Workspace::open(self.folder().as_ref()).unwrap();
        let (name, profile) = ("claude-code", "personal");
        space.allow(name, profile, Group::Requests, true).unwrap();
        let mut c = self.start();
        let text = json!({"text":"Hello all","kind":"post","title":"News"});
        let id = c.good("draft.create", text)["id"].clone();
        let asked = json!({"draft":id,"revision":1,"destination":"practice"});
        let made = c.good("request.create", asked.clone());
        assert_eq!(made["state"], "waiting");
        assert_eq!(c.code("request.create", asked), "already_requested");
        assert_eq!(c.good("request.list", json!({}))[0]["id"], made["id"]);
        assert!(!c.tools().iter().any(|t| t.contains("approve")));
        c.end();
    }
    /// Without a terminal, as any program would run it.
    fn owner(&self, args: &[&str]) -> Output {
        Command::new(env!("CARGO_BIN_EXE_ridge"))
            .args(["assistant", "--workspace", &self.folder()])
            .args(args)
            .stdin(Stdio::null())
            .output()
            .unwrap()
    }
    fn says(&self, args: &[&str]) -> String {
        let out = self.owner(args);
        assert!(out.status.success(), "{args:?}");
        String::from_utf8(out.stdout).unwrap()
    }
    fn start(&self) -> Client {
        let mut child = Command::new(env!("CARGO_BIN_EXE_ridge"))
            .args(["mcp", "--workspace", &self.folder(), "--as", "claude-code"])
            .args(["--profile", "personal"])
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .spawn()
            .unwrap();
        let mut client = Client {
            input: child.stdin.take(),
            output: BufReader::new(child.stdout.take().unwrap()),
            child,
        };
        let hello = client.ask(
            "initialize",
            // The name a client gives itself is not used for anything.
            json!({"clientInfo":{"name":"codex","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}),
        );
        assert_eq!(hello["result"]["serverInfo"]["name"], "ridge-workspace");
        assert!(hello["result"]["instructions"].as_str().unwrap().len() <= 512);
        client.tell(json!({"jsonrpc":"2.0","method":"notifications/initialized"}));
        client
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
    output: BufReader<ChildStdout>,
}
impl Client {
    fn tell(&mut self, message: Value) {
        writeln!(self.input.as_mut().unwrap(), "{message}").unwrap();
    }
    fn ask(&mut self, method: &str, params: Value) -> Value {
        self.tell(json!({"jsonrpc":"2.0","id":1,"method":method,"params":params}));
        let mut line = String::new();
        self.output.read_line(&mut line).unwrap();
        serde_json::from_str(&line).unwrap()
    }
    fn call(&mut self, name: &str, args: Value) -> Value {
        self.ask("tools/call", json!({"name":name,"arguments":args}))
    }
    /// The answer of a call that worked, read as JSON where it is JSON.
    fn good(&mut self, name: &str, args: Value) -> Value {
        let reply = self.call(name, args);
        assert_eq!(reply["result"]["isError"], false, "{reply}");
        let text = reply["result"]["content"][0]["text"].as_str().unwrap();
        serde_json::from_str(text).unwrap_or_else(|_| json!(text))
    }
    fn code(&mut self, name: &str, args: Value) -> String {
        let reply = self.call(name, args);
        assert_eq!(reply["result"]["isError"], true, "{reply}");
        let text = reply["result"]["content"][0]["text"].as_str().unwrap();
        let value: Value = serde_json::from_str(text).unwrap();
        value["code"].as_str().unwrap().to_owned()
    }
    fn tools(&mut self) -> Vec<String> {
        let reply = self.ask("tools/list", json!({}));
        let tools = reply["result"]["tools"].as_array().unwrap();
        tools
            .iter()
            .map(|t| t["name"].as_str().unwrap().to_owned())
            .collect()
    }
    fn end(mut self) {
        drop(self.input.take());
        assert!(self.child.wait().unwrap().success());
    }
}

const ALL: [&str; 9] = [
    "help.list",
    "help.read",
    "draft.create",
    "draft.list",
    "draft.read",
    "draft.update",
    "draft.cancel",
    "task.due",
    "task.done",
];

#[test]
fn drafts_outlive_the_program() {
    let place = Place::new("keep");
    let mut first = place.start();
    assert_eq!(first.tools(), ALL);
    let made = first.good(
        "draft.create",
        json!({"text":"Line one\nLine two","kind":"post","title":"News"}),
    );
    assert_eq!((&made["id"], &made["revision"]), (&json!(1), &json!(1)));
    first.end();
    let mut second = place.start();
    assert_eq!(second.good("draft.list", json!({}))[0]["title"], "News");
    assert_eq!(
        second.good("draft.read", json!({"id":1}))["text"],
        "Line one\nLine two"
    );
    second.good("draft.update", json!({"id":1,"revision":1,"text":"New"}));
    let late = json!({"id":1,"revision":1,"text":"Late"});
    assert_eq!(second.code("draft.update", late), "changed");
    second.end();
    let shown = place.says(&["show", "1"]);
    assert!(shown.contains("New") && shown.contains("revision 2"));
    assert!(place.says(&["drafts"]).contains("News"));
    assert_eq!(place.says(&["delete", "1"]).trim(), "Deleted 1.");
}

#[test]
fn wrong_calls_are_refused_and_leave_no_words() {
    let place = Place::new("wrong");
    let mut c = place.start();
    for (name, args) in [
        ("draft.approve", json!({"id":1})),
        ("assistant.allow", json!({})),
        (MARK, json!({})),
        ("draft.create", json!({})),
        ("draft.create", json!({"text":1})),
        ("draft.create", json!({"text":"x","kind":null})),
        ("draft.create", json!({"text":"x","profile":"company"})),
        ("draft.create", json!({"text":"x", MARK: MARK})),
        ("draft.read", json!({"id":"1"})),
        ("draft.read", json!({"id":1.5})),
        ("help.read", json!({"topic":"../SECURITY"})),
        ("task.done", json!({"id":1})),
    ] {
        assert_eq!(c.call(name, args)["error"]["code"], -32602, "{name}");
    }
    assert_eq!(c.ask("tools/call", json!([]))["error"]["code"], -32602);
    assert_eq!(
        c.ask("tools/call", json!({"name":"draft.list","arguments":[]}))["error"]["code"],
        -32602
    );
    c.end();
    let history = place.says(&["history"]);
    assert_eq!(history.matches("unknown").count(), 13);
    assert!(!history.contains(MARK));
}

#[test]
fn help_is_built_in_and_keeps_the_owner_commands_out() {
    let place = Place::new("help");
    let mut c = place.start();
    let topics = c.good("help.list", json!({}));
    assert!(topics.as_array().unwrap().len() >= 6);
    for topic in topics.as_array().unwrap() {
        let reply = c.call("help.read", json!({"topic":topic["topic"]}));
        assert!(reply.to_string().len() < 65_536);
        let text = reply["result"]["content"][0]["text"].as_str().unwrap();
        assert!(text.len() > 200);
        for widening in ["allow", "on", "limit", "task add"] {
            assert!(
                !text.contains(&format!("ridge assistant {widening}")),
                "{topic}"
            );
        }
    }
    c.end();
}

#[test]
fn the_owner_can_stop_an_open_session() {
    let place = Place::new("stop");
    let mut c = place.start();
    c.good("draft.list", json!({}));
    place.says(&["deny", "claude-code", "personal", "tasks"]);
    assert_eq!(c.code("task.due", json!({})), "not_allowed");
    assert!(!c.tools().iter().any(|t| t.starts_with("task.")));
    place.says(&["off"]);
    assert_eq!(c.code("draft.list", json!({})), "switched_off");
    assert!(place.says(&["status"]).contains("Assistants: OFF"));
    c.end();
}

/// Everything that widens access asks a person at a terminal, and a program has none.
#[test]
fn widening_needs_a_terminal() {
    let place = Place::new("widen");
    let me = ["claude-code", "personal"];
    place.request();
    // Not approved, so there is nothing to send.
    assert_eq!(place.owner(&["send", "1"]).status.code(), Some(3));
    for args in [
        &["review", "1"][..],
        &["allow", me[0], me[1], "requests"],
        &["on"],
        &["on", me[0]],
        &["allow", me[0], me[1], "pages"],
        &["limit", me[0], me[1], "calls", "1001"],
        &["task", "add", me[0], me[1], "daily", "09:00", "T", "Do it"],
        &["delete", "all"],
        &["site", "add", me[1], "docs.example"],
        &["tree", "add", me[1], "folder-1"],
        &["read-only", me[0], me[1], "off"],
        &["tool", me[0], me[1], "draft.create", "on"],
    ] {
        let out = place.owner(args);
        assert_eq!(out.status.code(), Some(1), "{args:?}");
        assert!(String::from_utf8_lossy(&out.stderr).contains("Nothing was changed"));
    }
    place.says(&["limit", me[0], me[1], "calls", "300"]);
    assert_eq!(place.owner(&["off", "claude"]).status.code(), Some(3));
    assert_eq!(place.owner(&["nonsense"]).status.code(), Some(2));
    // The page tools ask in the same way as a person, and get one fixed word.
    let out = place.owner(&["permit", me[0], me[1], "check"]);
    assert_eq!(
        (out.status.code(), out.stdout.trim_ascii()),
        (Some(3), &b"not_allowed"[..])
    );
    assert_eq!(place.says(&["pages", me[0], me[1]]).trim(), "no");
    assert_eq!(
        place.says(&["allowed", me[0], me[1], "requests"]).trim(),
        "yes"
    );
    assert_eq!(place.says(&["choices", me[0], me[1], "site"]), "");
}

#[test]
fn it_does_not_start_without_a_workspace_or_a_known_name() {
    let place = Place::new("none");
    let folder = place.folder();
    let start = |args: &[&str]| {
        let out = Command::new(env!("CARGO_BIN_EXE_ridge"))
            .arg("mcp")
            .args(args)
            .stdin(Stdio::null())
            .output()
            .unwrap();
        assert!(out.stdout.is_empty());
        out.status.code()
    };
    let missing = place.0.join("other").to_str().unwrap().to_owned();
    assert_eq!(
        start(&[
            "--workspace",
            &folder,
            "--as",
            "codex",
            "--profile",
            "personal"
        ]),
        Some(1)
    );
    assert_eq!(
        start(&[
            "--workspace",
            &missing,
            "--as",
            "claude-code",
            "--profile",
            "personal"
        ]),
        Some(1)
    );
    assert_eq!(start(&["--workspace", &folder]), Some(2));
    assert!(
        !place.0.join("other").exists(),
        "never made by an assistant"
    );
}
