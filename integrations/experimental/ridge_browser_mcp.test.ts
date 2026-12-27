import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { PassThrough } from "node:stream";
import { test } from "node:test";
import { JobError, type Request, type Result } from "../headless/headless.ts";
import { serve, type Options } from "./ridge_browser_mcp.ts";

const program = join(import.meta.dirname, "ridge_browser_mcp.ts");
const init = { id: 0, method: "initialize", params: { protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "secret-client", version: "1" } } };
const call = (id: number | string, fixture = "dashboard", name = "fixture.title") => ({ id, method: "tools/call", params: { name, arguments: { fixture } } });

/** A pretend browser that takes until it is told, or stopped. */
function slow() {
  const started: Request[] = [];
  const release: (() => void)[] = [];
  const runner = (request: Request) => new Promise<Result>((done, fail) => {
    started.push(request);
    release.push(() => done({ title: "Page", blocked: 0, milliseconds: 5 }));
    request.signal!.addEventListener("abort", () => fail(new JobError("cancelled")));
  });
  return { started, release, runner };
}
const quick = async () => ({ title: "Page", blocked: 0, milliseconds: 5 });
const tick = () => new Promise((r) => setTimeout(r, 5));

function client(options: Options) {
  const input = new PassThrough();
  const output = new PassThrough();
  const server = serve(input, output, options);
  let text = "";
  output.on("data", (d) => { text += d; });
  const send = (...messages: object[]) => { for (const m of messages) input.write(JSON.stringify({ jsonrpc: "2.0", ...m }) + "\n"); };
  const replies = () => text.split("\n").filter(Boolean).map((l) => JSON.parse(l));
  return { input, server, send, replies, of: (id: unknown) => replies().find((r) => r.id === id) };
}
async function ready(options: Options) {
  const c = client(options);
  c.send(init, { method: "notifications/initialized" });
  await tick();
  return c;
}
const code = (reply: any) => JSON.parse(reply.result.content[0].text).code;

test("it does not start unless both switches are on", () => {
  const start = (args: string[], value?: string) => spawnSync(process.execPath, [program, ...args], { input: "", encoding: "utf8", env: { ...process.env, RIDGE_EXPERIMENTAL_BROWSER: value } });
  for (const [args, value] of [[[], undefined], [["--enable-experimental"], undefined], [["--enable-experimental"], "true"], [[], "1"]] as const) {
    const out = start([...args], value);
    assert.equal(out.status, 3);
    assert.equal(out.stdout, "");
  }
  assert.equal(start(["--enable-experimental"], "1").status, 0);
  assert.equal(start(["--enable-experimental", "--url"], "1").status, 2);
});

test("tools are narrow and screenshots need their own switch", async () => {
  const names = async (options: Options) => {
    const c = await ready(options);
    c.send({ id: 1, method: "tools/list" });
    await tick();
    return c.of(1).result.tools.map((t: any) => t.name);
  };
  assert.deepEqual(await names({ runner: quick }), ["fixture.title"]);
  assert.deepEqual(await names({ runner: quick, screenshots: true }), ["fixture.title", "fixture.screenshot"]);
});

test("addresses, extra arguments and unknown tools are refused", async () => {
  const s = slow();
  const c = await ready({ runner: s.runner });
  c.send(call(1, "https://example.org"), call(2, "constructor"), call(3, "dashboard", "fixture.screenshot"), call(4, "dashboard", "page.evaluate"),
    { id: 5, method: "tools/call", params: { name: "fixture.title", arguments: { fixture: "dashboard", script: "1" } } },
    { id: 6, method: "tools/call", params: { name: "fixture.title" } }, { id: 7, method: "resources/list" });
  await tick();
  for (const id of [1, 2, 3, 4, 5, 6]) assert.equal(c.of(id).error.code, -32602, String(id));
  assert.equal(c.of(7).error.code, -32601);
  assert.equal(s.started.length, 0);
});

test("order and form are checked", async () => {
  const c = client({ runner: quick });
  c.input.write("junk\n[]\nnull\n{\"jsonrpc\":\"1.0\",\"id\":1,\"method\":\"ping\"}\n");
  c.send({ id: 2, method: "server/discover" }, { id: 1.5, method: "ping" }, { id: 3, method: "ping" });
  await tick();
  const r = c.replies();
  assert.deepEqual(r.slice(0, 4).map((x) => x.error.code), [-32700, -32600, -32600, -32600]);
  assert.equal(c.of(2).error.code, -32002);
  assert.deepEqual(c.of(3).result, {});
});

test("an oversized frame ends the session", async () => {
  const c = await ready({ runner: quick });
  c.input.write("x".repeat(70_000));
  assert.equal(await c.server.done, 1);
});

test("ping answers and cancelling works while a page is open", async () => {
  const s = slow();
  const c = await ready({ runner: s.runner });
  c.send(call("a"), call("b"), call("c"));
  await tick();
  c.send({ id: 9, method: "ping" });
  await tick();
  assert.ok(c.of(9));
  assert.equal(s.started.length, 1, "one at a time");
  c.send({ method: "notifications/cancelled", params: { requestId: "b" } }, { method: "notifications/cancelled", params: { requestId: "a" } });
  await tick();
  assert.equal(s.started.length, 2, "b never started, c did");
  s.release[1]();
  await tick();
  assert.equal(c.of("a"), undefined);
  assert.equal(c.of("b"), undefined);
  assert.equal(JSON.parse(c.of("c").result.content[0].text).title, "Page");
});

test("the queue and the session are bounded", async () => {
  const s = slow();
  const c = await ready({ runner: s.runner, maxCalls: 6 });
  c.send(...[1, 2, 3, 4, 5, 6, 7].map((id) => call(id)));
  await tick();
  assert.equal(code(c.of(6)), "queue_full");
  assert.equal(code(c.of(7)), "session_limit");
});

test("failures are reported in fixed words", async () => {
  const c = await ready({ runner: async () => { throw new Error("/home/someone/secret"); } });
  c.send(call(1));
  await tick();
  assert.equal(code(c.of(1)), "browser_failed");
  const t = await ready({ runner: async (r) => { assert.equal(r.timeoutMs, 7); throw new JobError("timeout"); }, timeoutMs: 7 });
  t.send(call(1));
  await tick();
  assert.equal(code(t.of(1)), "timeout");
  const big = await ready({ screenshots: true, runner: async () => ({ title: "", blocked: 0, milliseconds: 1, png: Buffer.alloc(1024 * 1024 + 1) }) });
  big.send(call(1, "dashboard", "fixture.screenshot"));
  await tick();
  assert.equal(code(big.of(1)), "too_large");
});

test("end of input and a stop signal both end the running job", async () => {
  for (const how of ["end", "stop"] as const) {
    const s = slow();
    const c = await ready({ runner: s.runner });
    c.send(call(1), call(2));
    await tick();
    if (how === "end") c.input.end(); else c.server.stop();
    assert.equal(await c.server.done, 0);
    assert.ok(s.started[0].signal!.aborted);
    assert.equal(s.started.length, 1);
  }
});

test("the audit holds fixed words only", async (t) => {
  const folder = mkdtempSync(join(tmpdir(), "ridge-audit-"));
  t.after(() => rmSync(folder, { recursive: true }));
  const audit = join(folder, "audit.jsonl");
  const c = await ready({ runner: quick, audit });
  c.send(call("secret-id"), call(2, "https://secret.example"), { id: 3, method: "secret-method" });
  await tick();
  c.input.end();
  assert.equal(await c.server.done, 0);
  const text = readFileSync(audit, "utf8");
  assert.ok(!text.includes("secret") && !text.includes(folder));
  assert.deepEqual(text.trim().split("\n").map((l) => JSON.parse(l).event).sort(), ["call", "rejected", "rejected", "start", "stop"]);
  symlinkSync(audit, join(folder, "link"));
  if (process.platform !== "win32") assert.throws(() => serve(new PassThrough(), new PassThrough(), { audit: join(folder, "link") }));
  writeFileSync(join(folder, "full"), "x".repeat(1024 * 1024), { mode: 0o600 });
  const full = client({ runner: quick, audit: join(folder, "full") });
  assert.equal(await full.server.done, 1, "it stops when it cannot record");
});
