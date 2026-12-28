//! Bounded, local MCP stdio adapter. A process owns one session. Without a workspace it serves the
//! four fixture tools and keeps nothing.
//!
//! Two versions of the protocol are served beside each other. A request that names its version in
//! `_meta` is of 2026-07-28 and stands alone. All others follow 2025-11-25, which starts with
//! `initialize`.
pub mod space;
use ridge_policy::assistant::Session;
use ridge_policy::store::{Audit, Event};
use ridge_policy::{Agent, Broker, Handle, Resource, Role};
use serde_json::{json, Value};
use std::collections::BTreeMap;
use std::io::{self, BufRead, Read, Write};
use std::sync::mpsc::{sync_channel, RecvTimeoutError, SyncSender};
use std::sync::{Arc, Mutex, PoisonError};
use std::time::Duration;

const VERSION: &str = "2025-11-25";
const MODERN: &str = "2026-07-28";
const MAX_FRAME: u64 = 65536;
/// How many messages are read ahead. After that the client waits.
const MAX_AHEAD: usize = 16;
/// How often an idle server looks whether the owner has ended it.
const LOOK: Duration = Duration::from_secs(1);
const META_VERSION: &str = "io.modelcontextprotocol/protocolVersion";
const META_CLIENT: &str = "io.modelcontextprotocol/clientCapabilities";
const META_SERVER: &str = "io.modelcontextprotocol/serverInfo";
/// Read by assistants when they decide whether this server fits a task. It is advice to a model, not
/// a control: what the server cannot do is decided by the tools it does not have.
const INSTRUCTIONS: &str = "Ridge local fixture tools. Use them only for synthetic Ridge tasks: \
reading the built-in guide, or staging, listing and cancelling short test drafts for a person to \
look at. Drafts live in this process and are lost when it ends. This server cannot open a browser \
or a web page, use an account, approve or publish a draft, run commands or read files. For ordinary \
coding or web tasks use other tools.";

#[derive(PartialEq)]
enum Phase {
    New,
    Negotiated,
    Ready,
}
struct Server {
    phase: Phase,
    agent: Agent,
    drafts: BTreeMap<String, Handle>,
    next: u64,
    event: Option<Event>,
    space: Option<Session>,
}
fn failure(code: i32, message: &str) -> Value {
    json!({"code":code,"message":message})
}
fn invalid() -> Value {
    failure(-32602, "Invalid parameters")
}
fn tools() -> Value {
    let empty = json!({"type":"object","properties":{},"additionalProperties":false});
    let id = json!({"type":"object","required":["id"],"properties":{"id":{"type":"string"}},"additionalProperties":false});
    // Hints for the client's own approval prompts. Nothing here reaches outside this process.
    let read = json!({"readOnlyHint":true,"openWorldHint":false});
    let add = json!({"readOnlyHint":false,"destructiveHint":false,"openWorldHint":false});
    let drop = json!({"readOnlyHint":false,"destructiveHint":true,"openWorldHint":false});
    json!({"tools":[
    {"name":"guide.read","annotations":read,"description":"Read the built-in Ridge fixture guide. Takes no arguments and opens no browser.","inputSchema":empty},
    {"name":"draft.create","annotations":add,"description":"Stage one synthetic single-line Ridge draft in memory, for this session only. It is never published or approved. At most 32 are held.","inputSchema":{"type":"object","required":["text"],"properties":{"text":{"type":"string","maxLength":4096}},"additionalProperties":false}},
    {"name":"draft.list","annotations":read,"description":"List the IDs of this session's pending Ridge drafts, not their text.","inputSchema":empty},
    {"name":"draft.cancel","annotations":drop,"description":"Delete one pending Ridge draft of this session by its ID, such as draft-1.","inputSchema":id}
    ]})
}
impl Server {
    fn new(space: Option<Session>) -> Self {
        let (broker, _) = Broker::new();
        Self {
            phase: Phase::New,
            agent: broker.session(Role::Editor),
            drafts: BTreeMap::new(),
            next: 0,
            event: None,
            space,
        }
    }
    fn call(&mut self, p: &Value) -> Result<Value, Value> {
        self.event = Some(Event::Denied);
        let name = p["name"].as_str().ok_or_else(invalid)?;
        let empty = json!({});
        let args = p
            .get("arguments")
            .unwrap_or(&empty)
            .as_object()
            .ok_or_else(invalid)?;
        let input = |key: &str| args.get(key).and_then(Value::as_str).ok_or_else(invalid);
        let result = match (name, args.len()) {
            ("guide.read", 0) => self.agent.read(Resource::PublicGuide).map(str::to_owned),
            ("draft.list", 0) => Ok(json!(self.drafts.keys().collect::<Vec<_>>()).to_string()),
            ("draft.create", 1) => {
                let text = input("text")?;
                self.next = self.next.checked_add(1).ok_or_else(invalid)?;
                self.agent.propose(text).map(|h| {
                    let key = format!("draft-{}", self.next);
                    self.drafts.insert(key.clone(), h);
                    key
                })
            }
            ("draft.cancel", 1) => {
                let key = input("id")?;
                let h = self.drafts.get(key).ok_or_else(invalid)?;
                self.agent.cancel(h).map(|()| {
                    self.drafts.remove(key);
                    "cancelled".to_owned()
                })
            }
            _ => return Err(invalid()),
        };
        if result.is_ok() {
            self.event = Some(match name {
                "guide.read" => Event::Read,
                "draft.create" => Event::Create,
                "draft.list" => Event::List,
                "draft.cancel" => Event::Cancel,
                _ => Event::Denied,
            });
        }
        let (text, error) = match result {
            Ok(text) => (text, false),
            Err(_) => ("Request denied or queue full".into(), true),
        };
        Ok(json!({"content":[{"type":"text","text":text}],"isError":error}))
    }
    fn request(&mut self, method: &str, p: &Value) -> Result<Value, Value> {
        if !p.is_object() {
            return Err(invalid());
        }
        match method {
            "initialize" if self.phase == Phase::New => {
                if !p["protocolVersion"].is_string()
                    || !p["capabilities"].is_object()
                    || !p["clientInfo"]["name"].is_string()
                    || !p["clientInfo"]["version"].is_string()
                {
                    return Err(invalid());
                }
                self.phase = Phase::Negotiated;
                let (info, instructions) = self.about();
                Ok(
                    json!({"protocolVersion":VERSION,"capabilities":{"tools":{}},"serverInfo":info,"instructions":instructions}),
                )
            }
            "ping" => Ok(json!({})),
            _ if self.phase != Phase::Ready => Err(failure(-32002, "Not initialized")),
            _ => self.tools(method, p),
        }
    }
    fn about(&self) -> (Value, &'static str) {
        let (name, instructions) = match self.space {
            None => ("ridge-fixture", INSTRUCTIONS),
            Some(_) => ("ridge-workspace", space::INSTRUCTIONS),
        };
        (
            json!({"name":name,"version":env!("CARGO_PKG_VERSION")}),
            instructions,
        )
    }
    /// What both versions of the protocol share.
    fn tools(&mut self, method: &str, p: &Value) -> Result<Value, Value> {
        match method {
            "tools/list" => Ok(self.space.as_ref().map_or_else(tools, space::tools)),
            "tools/call" => match &mut self.space {
                None => self.call(p),
                Some(session) => space::call(session, p),
            },
            _ => Err(failure(-32601, "Method not found")),
        }
    }
    /// One request of 2026-07-28. It depends on no earlier one and changes nothing for later ones.
    fn modern(&mut self, method: &str, p: &Value) -> Result<Value, Value> {
        let meta = &p["_meta"];
        let version = meta[META_VERSION].as_str().ok_or_else(invalid)?;
        if version != MODERN {
            let mut error = failure(-32022, "Unsupported protocol version");
            error["data"] = json!({"supported":[MODERN],"requested":version});
            return Err(error);
        }
        if !meta[META_CLIENT].is_object() {
            return Err(invalid());
        }
        let (info, instructions) = self.about();
        let mut result = match method {
            "server/discover" => {
                json!({"supportedVersions":[MODERN],"capabilities":{"tools":{}},"instructions":instructions})
            }
            _ => self.tools(method, p)?,
        };
        if method != "tools/call" {
            // The owner can change what a workspace offers at any moment.
            let (time, scope) = match self.space {
                None => (3_600_000, "public"),
                Some(_) => (0, "private"),
            };
            result["ttlMs"] = json!(time);
            result["cacheScope"] = json!(scope);
        }
        result["resultType"] = json!("complete");
        result["_meta"] = json!({ META_SERVER: info });
        Ok(result)
    }
    fn frame(&mut self, v: &Value) -> Option<Value> {
        let reject = |code, msg| Some(json!({"jsonrpc":"2.0","id":null,"error":failure(code,msg)}));
        // What could not be read arrives as null.
        if v.is_null() {
            return reject(-32700, "Parse error");
        }
        let Some(method) = v["method"].as_str() else {
            return reject(-32600, "Invalid request");
        };
        if v["jsonrpc"] != "2.0" {
            return reject(-32600, "Invalid request");
        }
        let Some(id) = v.get("id") else {
            if method == "notifications/initialized" && self.phase == Phase::Negotiated {
                self.phase = Phase::Ready
            }
            return None;
        };
        if !(id.is_string() || id.is_i64() || id.is_u64()) {
            return reject(-32600, "Invalid request");
        }
        let mut response = json!({"jsonrpc":"2.0","id":id});
        let empty = json!({});
        let p = v.get("params").unwrap_or(&empty);
        let modern = method == "server/discover" || p["_meta"].get(META_VERSION).is_some();
        let result = if modern {
            self.modern(method, p)
        } else {
            self.request(method, p)
        };
        match result {
            Ok(result) => response["result"] = result,
            Err(error) => response["error"] = error,
        }
        Some(response)
    }
}
/// The requests that wait for an answer, and whether the client has taken each back.
type Waiting = Arc<Mutex<Vec<(Value, bool)>>>;
fn locked(waiting: &Waiting) -> std::sync::MutexGuard<'_, Vec<(Value, bool)>> {
    waiting.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Reads ahead, so that a cancellation is seen while another call is being answered.
fn read(sender: SyncSender<io::Result<Value>>, waiting: Waiting) {
    let mut input = io::stdin().lock();
    let mut frame = Vec::new();
    loop {
        frame.clear();
        let got = input
            .by_ref()
            .take(MAX_FRAME + 1)
            .read_until(b'\n', &mut frame);
        let message = match got {
            Ok(0) => return,
            Ok(_) if frame.len() as u64 > MAX_FRAME => Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "oversized frame",
            )),
            Ok(_) => Ok(serde_json::from_slice::<Value>(&frame).unwrap_or(Value::Null)),
            Err(error) => Err(error),
        };
        if let Ok(v) = &message {
            if v["method"] == "notifications/cancelled" && v.get("id").is_none() {
                let id = &v["params"]["requestId"];
                // Only one that still waits. A later request may use the same ID again.
                if let Some(entry) = locked(&waiting).iter_mut().find(|e| e.0 == *id && !e.1) {
                    entry.1 = true;
                }
                continue;
            }
            // `initialize` cannot be taken back.
            if v.get("id").is_some() && v["method"] != "initialize" {
                locked(&waiting).push((v["id"].clone(), false));
            }
        }
        let last = message.is_err();
        if sender.send(message).is_err() || last {
            return;
        }
    }
}

/// Answers until the client closes its side or the owner ends the session. The reading thread may
/// still wait for input then; it ends with the program.
pub fn serve(mut audit: Option<&mut Audit>, mut space: Option<Session>) -> io::Result<()> {
    if let Some(session) = &mut space {
        session
            .join("workspace")
            .map_err(|refusal| io::Error::other(refusal.to_string()))?;
    }
    let mut server = Server::new(space);
    let mut out = io::stdout().lock();
    let waiting = Waiting::default();
    let (sender, messages) = sync_channel(MAX_AHEAD);
    let seen = waiting.clone();
    std::thread::spawn(move || read(sender, seen));
    let ended = |server: &Server| server.space.as_ref().is_some_and(Session::ended);
    loop {
        let message = match messages.recv_timeout(LOOK) {
            Ok(message) => message?,
            Err(RecvTimeoutError::Timeout) if ended(&server) => return Ok(()),
            Err(RecvTimeoutError::Timeout) => continue,
            Err(RecvTimeoutError::Disconnected) => return Ok(()),
        };
        let tracked = message.get("id").is_some() && message["method"] != "initialize";
        // Entries are in the order of the messages, so the first is this one.
        if tracked && locked(&waiting).first().is_some_and(|e| e.1) {
            locked(&waiting).remove(0);
            continue;
        }
        server.event = None;
        let response = server.frame(&message);
        let cancelled = tracked && locked(&waiting).remove(0).1;
        if let Some(response) = response {
            let event = server.event.or_else(|| {
                response.get("error").map(|e| match e["code"].as_i64() {
                    Some(-32700 | -32600) => Event::Malformed,
                    _ => Event::Rejected,
                })
            });
            if let (Some(sink), Some(kind)) = (audit.as_deref_mut(), event) {
                sink.record(kind)
                    .map_err(|_| io::Error::other("Audit write failed"))?;
            }
            // Work that was done before the cancellation stays done, but nobody waits for the answer.
            if !cancelled {
                writeln!(out, "{response}")?;
                out.flush()?;
            }
        }
        if ended(&server) {
            return Ok(());
        }
    }
}
