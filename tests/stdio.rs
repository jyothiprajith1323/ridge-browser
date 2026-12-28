use serde_json::{json, Value};
use std::{
    io::{BufRead, BufReader, Write},
    process::{Command, Output, Stdio},
    time::{Duration, Instant},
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
#[test]
fn instructions_and_hints_describe_the_limits() {
    let init = rpc(
        "initialize",
        json!({"clientInfo":{"name":"fixture","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}),
    );
    let out = run(format!("{init}\n").as_bytes());
    let reply: Value = serde_json::from_slice(&out.stdout).unwrap();
    let text = reply["result"]["instructions"].as_str().unwrap();
    // Codex advises that the first 512 characters stand alone, so all of it fits there.
    assert!(text.len() <= 512, "{}", text.len());
    assert!(text.contains("cannot open a browser"));

    let tools = exchange(vec![rpc("tools/list", json!({}))]);
    for tool in tools[0]["result"]["tools"].as_array().unwrap() {
        let reads = ["guide.read", "draft.list"].contains(&tool["name"].as_str().unwrap());
        assert_eq!(tool["annotations"]["readOnlyHint"], reads);
        assert_eq!(tool["annotations"]["openWorldHint"], false);
    }
}
/// A client may ask `server/discover` first. Without a version that is no valid request of the newer
/// protocol, and the client can still go on with `initialize`.
#[test]
fn a_probe_before_initialize_does_not_end_the_session() {
    let probe = rpc("server/discover", json!({}));
    let init = rpc(
        "initialize",
        json!({"clientInfo":{"name":"fixture","version":"1"},"protocolVersion":"2025-06-18","capabilities":{}}),
    );
    let out = run(format!("{probe}\n{init}\n").as_bytes());
    assert!(out.status.success());
    let replies: Vec<Value> = String::from_utf8(out.stdout)
        .unwrap()
        .lines()
        .map(|s| serde_json::from_str(s).unwrap())
        .collect();
    assert_eq!(replies[0]["error"]["code"], -32602);
    assert_eq!(replies[1]["result"]["protocolVersion"], "2025-11-25");
}
/// A cancellation that fits no waiting call gets no reply and does not disturb the session. One that
/// fits is in tests/live.rs.
#[test]
fn a_cancellation_is_silent_and_harmless() {
    let cancel = |id: Value| json!({"jsonrpc":"2.0","method":"notifications/cancelled","params":{"requestId":id,"reason":"test"}});
    let mut messages = vec![call("draft.create", json!({"text":"kept"}))];
    messages.push(call("draft.list", json!({})));
    let init = json!({"jsonrpc":"2.0","id":0,"method":"initialize","params":{"clientInfo":{"name":"fixture","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}});
    let ready = json!({"method":"notifications/initialized","jsonrpc":"2.0"});
    let input = [
        init,
        ready,
        messages[0].clone(),
        cancel(json!(99)),
        cancel(json!("unknown")),
        cancel(Value::Null),
        messages[1].clone(),
    ]
    .map(|m| m.to_string())
    .join("\n");
    let out = run(format!("{input}\n").as_bytes());
    assert!(out.status.success());
    let text = String::from_utf8(out.stdout).unwrap();
    assert_eq!(text.lines().count(), 3);
    assert!(text.contains(r#"[\"draft-1\"]"#));
}
#[test]
fn concurrent_sessions_share_nothing_and_stop_at_end_of_input() {
    let start = || {
        Command::new(env!("CARGO_BIN_EXE_ridge"))
            .arg("mcp")
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .spawn()
            .unwrap()
    };
    let mut sessions: Vec<_> = (0..4).map(|_| start()).collect();
    let mut pipes: Vec<_> = sessions
        .iter_mut()
        .map(|p| {
            (
                p.stdin.take().unwrap(),
                BufReader::new(p.stdout.take().unwrap()),
            )
        })
        .collect();
    let mut ask = |n: usize, message: Value, reply: bool| {
        let (input, output) = &mut pipes[n];
        writeln!(input, "{message}").unwrap();
        let mut line = String::new();
        if reply {
            output.read_line(&mut line).unwrap();
        }
        line
    };
    for n in 0..4 {
        ask(
            n,
            rpc(
                "initialize",
                json!({"clientInfo":{"name":"fixture","version":"1"},"protocolVersion":"2025-11-25","capabilities":{}}),
            ),
            true,
        );
        ask(
            n,
            json!({"method":"notifications/initialized","jsonrpc":"2.0"}),
            false,
        );
    }
    // Interleaved: session n creates n drafts, then every session sees only its own.
    for n in 0..4 {
        for _ in 0..n {
            ask(n, call("draft.create", json!({"text":"mine"})), true);
        }
    }
    for n in 0..4 {
        let reply: Value =
            serde_json::from_str(&ask(n, call("draft.list", json!({})), true)).unwrap();
        let ids: Vec<String> =
            serde_json::from_str(reply["result"]["content"][0]["text"].as_str().unwrap()).unwrap();
        assert_eq!(ids.len(), n);
    }
    drop(pipes);
    let limit = Instant::now() + Duration::from_secs(10);
    for p in &mut sessions {
        while p.try_wait().unwrap().is_none() {
            assert!(
                Instant::now() < limit,
                "still running after its input ended"
            );
            std::thread::sleep(Duration::from_millis(10));
        }
        assert!(p.wait().unwrap().success());
    }
}

/// A request of 2026-07-28, with what each of them must carry.
fn modern(id: Value, method: &str, mut params: Value) -> Value {
    params["_meta"] = json!({"io.modelcontextprotocol/protocolVersion":"2026-07-28",
        "io.modelcontextprotocol/clientCapabilities":{}});
    json!({"jsonrpc":"2.0","id":id,"method":method,"params":params})
}
fn answers(messages: &[Value]) -> Vec<Value> {
    let lines: Vec<String> = messages.iter().map(Value::to_string).collect();
    let out = run((lines.join("\n") + "\n").as_bytes());
    assert!(out.status.success() && out.stderr.is_empty());
    let text = String::from_utf8(out.stdout).unwrap();
    text.lines()
        .map(|line| serde_json::from_str(line).unwrap())
        .collect()
}

#[test]
fn the_newer_protocol_needs_no_start() {
    let create = json!({"name":"draft.create","arguments":{"text":"mine"}});
    let mut other = modern(json!(5), "tools/list", json!({}));
    other["params"]["_meta"]["io.modelcontextprotocol/protocolVersion"] = json!("2030-01-01");
    let mut bare = modern(json!(6), "tools/list", json!({}));
    bare["params"]["_meta"]
        .as_object_mut()
        .unwrap()
        .remove("io.modelcontextprotocol/clientCapabilities");
    let r = answers(&[
        modern(json!("a"), "server/discover", json!({})),
        modern(json!(2), "tools/list", json!({})),
        modern(json!(3), "tools/call", create),
        modern(json!(4), "tools/call", json!({"name":"draft.list"})),
        other,
        bare,
        modern(json!(7), "ping", json!({})),
        modern(json!(8), "subscriptions/listen", json!({})),
        modern(json!(9), "tools/call", json!({"name":"draft.approve"})),
        // Without its version it is not a request of either kind.
        rpc("server/discover", json!({})),
        // It has started nothing for the older protocol.
        rpc("tools/list", json!({})),
    ]);
    assert_eq!(r.len(), 11);
    assert_eq!(r[0]["id"], "a");
    assert_eq!(r[0]["result"]["supportedVersions"], json!(["2026-07-28"]));
    assert_eq!(r[0]["result"]["capabilities"], json!({"tools":{}}));
    for reply in &r[..4] {
        assert_eq!(reply["result"]["resultType"], "complete");
        let server = &reply["result"]["_meta"]["io.modelcontextprotocol/serverInfo"];
        assert_eq!(server["name"], "ridge-fixture");
    }
    for reply in &r[..2] {
        assert!(reply["result"]["ttlMs"].is_u64());
        assert_eq!(reply["result"]["cacheScope"], "public");
    }
    assert_eq!(r[1]["result"]["tools"].as_array().unwrap().len(), 4);
    assert_eq!(r[3]["result"]["content"][0]["text"], "[\"draft-1\"]");
    assert_eq!(r[4]["error"]["code"], -32022);
    let data = json!({"supported":["2026-07-28"],"requested":"2030-01-01"});
    assert_eq!(r[4]["error"]["data"], data);
    let codes: Vec<_> = r[5..].iter().map(|v| v["error"]["code"].clone()).collect();
    assert_eq!(codes, [-32602, -32601, -32601, -32602, -32602, -32002]);
}

#[test]
fn both_protocols_work_in_one_process() {
    let r = exchange(vec![
        call("draft.create", json!({"text":"mine"})),
        modern(json!(0), "tools/call", json!({"name":"draft.list"})),
        call("draft.list", json!({})),
    ]);
    let text = |v: &Value| v["result"]["content"][0]["text"].clone();
    assert_eq!(text(&r[1]), text(&r[2]));
    assert_eq!(r[1]["result"]["resultType"], "complete");
    assert!(r[2]["result"].get("resultType").is_none());
}

/// More messages than are read ahead, and the end of input before the first answer.
#[test]
fn nothing_is_lost_when_the_client_writes_all_at_once() {
    let many: Vec<_> = (0..200)
        .map(|n| modern(json!(n), "tools/call", json!({"name":"guide.read"})))
        .collect();
    let r = answers(&many);
    assert_eq!(r.len(), 200);
    assert!(r.iter().enumerate().all(|(n, v)| v["id"] == n));
}
