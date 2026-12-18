use serde_json::{json, Value};
use std::{
    io::Write,
    process::{Command, Output, Stdio},
};

fn run(data: &[u8]) -> Output {
    let mut p = Command::new(env!("CARGO_BIN_EXE_ridge"))
        .arg("mcp")
        .stdin(Stdio::piped())
        .stdout(Stdio::piped())
        .stderr(Stdio::piped())
        .spawn()
        .unwrap();
    p.stdin.take().unwrap().write_all(data).unwrap();
    p.wait_with_output().unwrap()
}
fn rpc(method: &str, params: Value) -> Value {
    json!({"jsonrpc":"2.0","id":1,"method":method,"params":params})
}
fn call(name: &str, args: Value) -> Value {
    rpc("tools/call", json!({"name":name,"arguments":args}))
}
fn exchange(messages: Vec<Value>) -> Vec<Value> {
    let init = rpc(
        "initialize",
        json!({"clientInfo":{"name":"fixture","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}),
    );
    let ready = json!({"method":"notifications/initialized","jsonrpc":"2.0"});
    let mut input = String::new();
    for (i, mut v) in [init, ready].into_iter().chain(messages).enumerate() {
        if v.get("id").is_some() {
            v["id"] = json!(i);
        }
        input.push_str(&v.to_string());
        input.push('\n');
    }
    let out = run(input.as_bytes());
    assert!(out.status.success());
    assert!(out.stderr.is_empty());
    let mut replies: Vec<Value> = String::from_utf8(out.stdout)
        .unwrap()
        .lines()
        .map(|s| serde_json::from_str(s).unwrap())
        .collect();
    assert_eq!(replies.remove(0)["result"]["protocolVersion"], "2025-11-25");
    for (n, v) in replies.iter().enumerate() {
        assert_eq!(v["id"], n + 2)
    }
    replies
}
#[test]
fn tools_are_narrow() {
    let rs = exchange(vec![
        rpc("tools/list", json!({})),
        call("guide.read", json!({})),
        call("draft.approve", json!({})),
        call("guide.read", json!({"url":"https://example.org"})),
        call("draft.create", json!({"text":"short","role":"reviewer"})),
    ]);
    assert_eq!(rs[0]["result"]["tools"].as_array().unwrap().len(), 4);
    assert_eq!(rs[1]["result"]["content"][0]["text"], "Ridge fixture guide");
    for r in &rs[2..] {
        assert_eq!(r["error"]["code"], -32602)
    }
}
#[test]
fn draft_lifecycle_and_isolation() {
    let draft = call("draft.create", json!({"text":"temporary"}));
    let list = call("draft.list", json!({}));
    let rs = exchange(vec![
        draft.clone(),
        list.clone(),
        call("draft.cancel", json!({"id":"draft-1"})),
        list.clone(),
        draft,
    ]);
    assert_eq!(rs[0]["result"]["content"][0]["text"], "draft-1");
    assert_eq!(rs[1]["result"]["content"][0]["text"], r#"["draft-1"]"#);
    assert_eq!(rs[3]["result"]["content"][0]["text"], "[]");
    assert_eq!(
        exchange(vec![list])[0]["result"]["content"][0]["text"],
        "[]"
    );
}
#[test]
fn malformed_and_early_requests() {
    let o = run(b"junk\n{\"jsonrpc\":\"2.0\",\"method\":\"tools/list\",\"id\":1}\n");
    let msgs: Vec<Value> = String::from_utf8(o.stdout)
        .unwrap()
        .lines()
        .map(|s| serde_json::from_str(s).unwrap())
        .collect();
    assert_eq!(msgs[0]["error"]["code"], -32700);
    assert_eq!(msgs[1]["error"]["code"], -32002);
}
#[test]
fn oversized_is_fatal() {
    let out = run(&vec![b'x'; 65537]);
    assert!(!out.status.success());
    assert!(out.stdout.is_empty());
}
