import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { mkdirSync, mkdtempSync, readFileSync, realpathSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { PassThrough } from "node:stream";
import { test } from "node:test";
import { JobError, type Request, type Result } from "../headless/headless.ts";
import { Site } from "../headless/site.ts";
import { ridgeGate, serve, type Options } from "./ridge_browser_mcp.ts";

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
  c.send({ id: 2, method: "tools/list" }, { id: 1.5, method: "ping" }, { id: 3, method: "ping" });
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

const pageCall = (id: number | string, name = "page.check") => ({ id, method: "tools/call", params: { name, arguments: name === "page.list" ? {} : { page: "a.html" } } });
/** A pretend Ridge that answers when it is told to. */
function owner(allowed = () => true) {
  const seen: string[] = [];
  const word = async (tool: string) => { seen.push(tool); await tick(); return allowed() ? "ok" : "switched_off"; };
  return { seen, gate: { offered: async () => (allowed() ? ["page.list", "page.check", "page.screenshot"] : []), permit: word, result: async (outcome: string) => { seen.push(outcome); return true; } } };
}

test("the owner's stop reaches the calls that wait", async (t) => {
  const folder = mkdtempSync(join(tmpdir(), "ridge-pages-"));
  t.after(() => rmSync(folder, { recursive: true }));
  let on = true;
  const s = slow();
  const o = owner(() => on);
  const c = await ready({ runner: s.runner, pages: { site: new Site(realpathSync(folder)), gate: o.gate } });
  c.send(...[1, 2, 3, 4, 5, 6].map((id) => pageCall(id)), pageCall("list", "page.list"), pageCall("bad", "page.open"));
  await tick(); await tick();
  assert.equal(code(c.of(6)), "queue_full");
  assert.equal(c.of("list").result.isError, false);
  assert.equal(c.of("bad").error.code, -32602);
  assert.deepEqual(o.seen.sort(), ["check", "list", "unknown"], "the others are not asked about before their turn");
  c.send({ method: "notifications/cancelled", params: { requestId: 3 } });
  on = false;
  s.release[0]();
  for (let i = 0; i < 20; i++) await tick();
  assert.ok(c.of(1).result.isError === false);
  for (const id of [2, 4, 5]) assert.equal(code(c.of(id)), "switched_off");
  assert.equal(c.of(3), undefined);
  assert.equal(s.started.length, 1);
  c.send({ id: 9, method: "tools/list" });
  await tick();
  assert.deepEqual(c.of(9).result.tools, []);
});

test("a slow answer from Ridge holds up neither a ping nor a cancellation nor the end", async (t) => {
  const folder = mkdtempSync(join(tmpdir(), "ridge-pages-"));
  t.after(() => rmSync(folder, { recursive: true }));
  const s = slow();
  const never = (signal: AbortSignal) => new Promise<string>((done) => signal.addEventListener("abort", () => done("unavailable")));
  const gate = { offered: async () => [], permit: (_: string, signal: AbortSignal) => never(signal), result: async () => true };
  const c = await ready({ runner: s.runner, pages: { site: new Site(realpathSync(folder)), gate } });
  c.send(pageCall(1), pageCall(2, "page.list"), { id: 3, method: "ping" });
  await tick();
  assert.deepEqual(c.of(3).result, {});
  c.send({ method: "notifications/cancelled", params: { requestId: 1 } });
  await tick();
  assert.equal(c.of(1), undefined);
  c.input.end();
  assert.equal(await c.server.done, 0);
  assert.equal(s.started.length, 0);
});

// Needs the built program: RIDGE_BINARY=/absolute/ridge.
test("it understands the real program", { skip: !process.env.RIDGE_BINARY }, async (t) => {
  const base = mkdtempSync(join(tmpdir(), "ridge-gate-"));
  t.after(() => rmSync(base, { recursive: true }));
  const [ridge, space] = [process.env.RIDGE_BINARY!, join(base, "w")];
  assert.equal(spawnSync(ridge, ["assistant", "--workspace", space, "enroll", "claude-code", "personal"]).status, 0);
  const gate = ridgeGate(ridge, space, "claude-code", "personal");
  const { signal } = new AbortController();
  assert.deepEqual((await gate.offered(signal)).filter((n) => n.startsWith("page.")), []);
  assert.equal(await gate.permit("check", signal), "not_allowed");
  assert.equal(await gate.permit("nonsense", signal), "invalid");
  assert.equal(await gate.result("ok"), true);
  assert.equal(await gate.result("nonsense"), false);
  const gone = ridgeGate(ridge, join(base, "none"), "claude-code", "personal");
  assert.equal(await gone.permit("check", signal), "unavailable");
});

test("the newer version of the protocol needs no start", async () => {
  const meta = { "io.modelcontextprotocol/protocolVersion": "2026-07-28", "io.modelcontextprotocol/clientCapabilities": {} };
  const c = client({ runner: quick });
  const newer = (id: number, method: string, params: object = {}, more: object = {}) => ({ id, method, params: { ...params, _meta: { ...meta, ...more } } });
  c.send(newer(1, "server/discover"), newer(2, "tools/list"), newer(3, "tools/call", { name: "fixture.title", arguments: { fixture: "dashboard" } }),
    newer(4, "tools/list", {}, { "io.modelcontextprotocol/protocolVersion": "2030-01-01" }), { id: 5, method: "server/discover" }, newer(6, "initialize"), { id: 7, method: "tools/list" });
  await tick();
  assert.deepEqual(c.of(1).result.supportedVersions, ["2026-07-28"]);
  assert.deepEqual([c.of(2).result.ttlMs, c.of(2).result.cacheScope, c.of(2).result.tools.length], [0, "private", 1]);
  assert.equal(c.of(3).result.resultType, "complete");
  assert.equal(c.of(3).result._meta["io.modelcontextprotocol/serverInfo"].name, "ridge-browser-experimental");
  assert.deepEqual([4, 5, 6, 7].map((id) => c.of(id).error.code), [-32022, -32602, -32601, -32002]);
});

const real = process.env.RIDGE_BINARY;
test("the owner sees both programs and can end them", { skip: !real }, async (t) => {
  const base = realpathSync(mkdtempSync(join(tmpdir(), "ridge-attend-")));
  t.after(() => rmSync(base, { recursive: true, force: true }));
  const space = join(base, "w");
  mkdirSync(join(base, "site"));
  const owner = (...args: string[]) => spawnSync(real!, ["assistant", "--workspace", space, ...args], { encoding: "utf8" }).stdout;
  owner("enroll", "claude-code", "personal");
  const who = ["--ridge", real!, "--workspace", space, "--as", "claude-code", "--profile", "personal"];
  const children = [spawn(process.execPath, [program, "--enable-experimental", "--pages", join(base, "site"), ...who]),
    spawn(process.execPath, [join(import.meta.dirname, "../connect/ridge_connect_mcp.ts"), ...who])];
  // Also when a check below fails: what is left running would keep the whole test run waiting.
  t.after(() => { for (const child of children) child.kill("SIGKILL"); });
  const ended = children.map((c) => new Promise<number | null>((done) => c.on("exit", done)));
  const kinds = () => JSON.parse(owner("page")).assistants[0].sessions.map((s: any) => s.kind).sort();
  for (let i = 0; i < 200 && kinds().length < 2; i++) await new Promise((r) => setTimeout(r, 50));
  assert.deepEqual(kinds(), ["connect", "pages"]);
  owner("stop");
  assert.deepEqual(await Promise.all(ended), [0, 0]);
  assert.deepEqual(kinds(), []);
});

test("both programs answer a client that closes its side at once", { skip: !real }, (t) => {
  const base = realpathSync(mkdtempSync(join(tmpdir(), "ridge-short-")));
  t.after(() => rmSync(base, { recursive: true, force: true }));
  const space = join(base, "w");
  mkdirSync(join(base, "site"));
  assert.equal(spawnSync(real!, ["assistant", "--workspace", space, "enroll", "claude-code", "personal"]).status, 0);
  const who = ["--ridge", real!, "--workspace", space, "--as", "claude-code", "--profile", "personal"];
  const input = [{ id: 1, method: "initialize", params: { protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "t", version: "1" } } }, { method: "notifications/initialized" }, { id: 2, method: "tools/list" }]
    .map((m) => JSON.stringify({ jsonrpc: "2.0", ...m }) + "\n").join("");
  for (const args of [[program, "--enable-experimental", "--pages", join(base, "site"), ...who], [join(import.meta.dirname, "../connect/ridge_connect_mcp.ts"), ...who]]) {
    const out = spawnSync(process.execPath, args, { encoding: "utf8", input, timeout: 60_000 });
    assert.equal(out.status, 0, out.stderr);
    assert.deepEqual(JSON.parse(out.stdout.trim().split("\n")[1]).result.tools, [], "nothing is allowed yet, and that is an answer");
  }
});
