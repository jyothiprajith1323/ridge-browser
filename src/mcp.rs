//! Bounded, local, fixture-only MCP stdio adapter. A process owns one session.
use ridge_policy::store::{Audit, Event};
use ridge_policy::{Agent, Broker, Handle, Resource, Role};
use serde_json::{json, Value};
use std::collections::BTreeMap;
use std::io::{self, BufRead, Read, Write};

const VERSION: &str = "2025-11-25";
const MAX_FRAME: u64 = 65536;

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
    json!({"tools":[
    {"name":"guide.read","description":"Read the built-in public fixture guide.","inputSchema":empty},
    {"name":"draft.create","description":"Stage a synthetic edit in memory for this process only. No publication.","inputSchema":{"type":"object","required":["text"],"properties":{"text":{"type":"string","maxLength":4096}},"additionalProperties":false}},
    {"name":"draft.list","description":"List this session's pending draft IDs.","inputSchema":empty},
    {"name":"draft.cancel","description":"Delete one pending draft in this session.","inputSchema":id}
    ]})
}
impl Server {
    fn new() -> Self {
        let (broker, _) = Broker::new();
        Self {
            phase: Phase::New,
            agent: broker.session(Role::Editor),
            drafts: BTreeMap::new(),
            next: 0,
            event: None,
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
                Ok(
                    json!({"protocolVersion":VERSION,"capabilities":{"tools":{}},"serverInfo":{"name":"ridge-fixture","version":env!("CARGO_PKG_VERSION")}}),
                )
            }
            "ping" => Ok(json!({})),
            _ if self.phase != Phase::Ready => Err(failure(-32002, "Not initialized")),
            "tools/list" => Ok(tools()),
            "tools/call" => self.call(p),
            _ => Err(failure(-32601, "Method not found")),
        }
    }
    fn frame(&mut self, line: &[u8]) -> Option<Value> {
        let reject = |code, msg| Some(json!({"jsonrpc":"2.0","id":null,"error":failure(code,msg)}));
        let Ok(v) = serde_json::from_slice::<Value>(line) else {
            return reject(-32700, "Parse error");
        };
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
        match self.request(method, v.get("params").unwrap_or(&json!({}))) {
            Ok(result) => response["result"] = result,
            Err(error) => response["error"] = error,
        }
        Some(response)
    }
}
pub fn serve(mut audit: Option<&mut Audit>) -> io::Result<()> {
    let mut server = Server::new();
    let mut input = io::stdin().lock();
    let mut out = io::stdout().lock();
    let mut frame = Vec::new();
    loop {
        frame.clear();
        if input
            .by_ref()
            .take(MAX_FRAME + 1)
            .read_until(b'\n', &mut frame)?
            == 0
        {
            return Ok(());
        }
        if frame.len() as u64 > MAX_FRAME {
            return Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "oversized frame",
            ));
        }
        server.event = None;
        if let Some(response) = server.frame(&frame) {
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
            writeln!(out, "{response}")?;
            out.flush()?;
        }
    }
}
