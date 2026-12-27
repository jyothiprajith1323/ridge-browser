// The folder reader and the page tools, without a browser.
import assert from "node:assert/strict";
import { mkdirSync, mkdtempSync, realpathSync, rmSync, symlinkSync, writeFileSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { join } from "node:path";
import { PassThrough } from "node:stream";
import { test, type TestContext } from "node:test";
import { ridgeGate, serve, type Gate } from "../experimental/ridge_browser_mcp.ts";
import { JobError, type Request } from "./headless.ts";
import { ORIGIN, plain, Site } from "./site.ts";

const posix = { skip: process.platform === "win32" && "links and folders differ on Windows; the page tools run on Linux only" };

function folder(t: TestContext): { base: string; pages: string } {
  const base = realpathSync(mkdtempSync(join(tmpdir(), "ridge-site-")));
  t.after(() => rmSync(base, { recursive: true, force: true }));
  const pages = join(base, "pages");
  mkdirSync(join(pages, "sub"), { recursive: true });
  mkdirSync(join(pages, ".git"));
  writeFileSync(join(pages, "index.html"), "<title>Home</title>");
  writeFileSync(join(pages, "sub", "a b.html"), "<title>Sub</title>");
  writeFileSync(join(pages, "style.css"), "p{}");
  writeFileSync(join(pages, ".env"), "SECRET");
  writeFileSync(join(pages, ".git", "x.html"), "SECRET");
  writeFileSync(join(pages, "notes.sqlite"), "SECRET");
  writeFileSync(join(pages, "big.png"), Buffer.alloc(5 * 1024 * 1024 + 1));
  writeFileSync(join(base, "outside.html"), "SECRET");
  symlinkSync(join(base, "outside.html"), join(pages, "link.html"));
  symlinkSync(base, join(pages, "up"));
  return { base, pages };
}

test("only plain files of the folder are served", posix, (t) => {
  const { pages } = folder(t);
  const site = new Site(pages);
  assert.deepEqual(site.pages(), ["index.html", "sub/a b.html"]);
  assert.equal(site.file(`${ORIGIN}/`)?.type, "text/html; charset=utf-8");
  assert.equal(site.file(`${ORIGIN}/sub/a%20b.html?x=1`)?.data.toString(), "<title>Sub</title>");
  assert.equal(site.file(`${ORIGIN}/style.css`)?.type, "text/css; charset=utf-8");
  for (const path of ["link.html", "up/outside.html", ".env", ".git/x.html", "notes.sqlite", "big.png", "sub", "none.html",
    "../outside.html", "%2e%2e/outside.html", "sub/..%2f..%2foutside.html", "..%5coutside.html", "sub//a%20b.html", "index.html%00.css", "%", "/etc/passwd.txt"]) {
    assert.equal(site.file(`${ORIGIN}/${path}`), undefined, path);
  }
  for (const url of ["http://page.invalid/index.html", "https://page.invalid:444/index.html", "https://a@page.invalid/index.html", `file://${pages}/index.html`, "https://page.invalid.example/index.html"]) {
    assert.equal(site.file(url), undefined, url);
  }
  assert.equal(site.read("../outside.html"), undefined);
});

test("unsuitable folders are refused", posix, (t) => {
  const { base, pages } = folder(t);
  for (const bad of ["/", "/tmp", homedir(), join(homedir(), ".."), "relative", join(pages, ".git"), join(pages, "up"), join(pages, "index.html"), join(base, "none"), `${pages}/../pages`]) {
    assert.throws(() => new Site(bad), undefined, bad);
  }
  assert.equal(new Site(`${pages}/`).folder, pages);
});

test("text from a page is made plain", () => {
  assert.equal(plain("a\u001b[31m\n\u202eb"), "a [31m b");
  assert.equal(plain("\u{1f600}".repeat(500)).length, 400);
});

async function talk(t: TestContext, gate: Gate, runner: (r: Request) => Promise<any>, calls: object[]): Promise<any[]> {
  const input = new PassThrough();
  const output = new PassThrough();
  const server = serve(input, output, { pages: { site: new Site(folder(t).pages), gate }, runner });
  const say = (o: object) => input.write(JSON.stringify({ jsonrpc: "2.0", ...o }) + "\n");
  say({ id: 0, method: "initialize", params: { protocolVersion: "2025-11-25", clientInfo: { name: "t", version: "1" }, capabilities: {} } });
  say({ method: "notifications/initialized" });
  calls.forEach((c, i) => say({ id: i + 1, ...c }));
  let text = "";
  const answers = new Promise<any[]>((done) => output.on("data", (d) => {
    text += d;
    const lines = text.split("\n").slice(0, -1);
    if (lines.length === calls.length + 1) done(lines.map((l) => JSON.parse(l)).sort((a, b) => a.id - b.id));
  }));
  const all = await answers;
  input.end();
  assert.equal(await server.done, 0);
  return all;
}
const call = (name: string, args: object = {}) => ({ method: "tools/call", params: { name, arguments: args } });

test("each page call asks first, and its outcome is recorded", posix, async (t) => {
  const asked: string[] = [];
  const gate: Gate = { offered: async () => ["page.list", "page.check", "page.screenshot"], permit: async (tool) => { asked.push(tool); return tool === "unknown" ? "invalid" : "ok"; }, result: async (o) => { asked.push(`= ${o}`); return true; } };
  const runner = async (r: Request) => {
    assert.ok(r.site);
    if (r.fixture === "none.html") throw new JobError("not_found");
    return { title: "T", blocked: 0, milliseconds: 1, page: { errors: [], errorCount: 0, missing: [], triedToLeave: false, address: "/" } };
  };
  const all = await talk(t, gate, runner, [
    { method: "tools/list" }, call("page.list"), call("page.check", { page: "index.html", width: 390 }), call("page.check", { page: "none.html" }),
    call("page.check", { page: "index.html", width: 391 }), call("page.check", { page: "index.html", script: "1" }), call("fixture.title", { fixture: "dashboard" }),
  ]);
  assert.equal(all[0].result.serverInfo.name, "ridge-pages");
  assert.deepEqual(all[1].result.tools.map((x: any) => x.name), ["page.list", "page.check", "page.screenshot"]);
  assert.deepEqual(JSON.parse(all[2].result.content[0].text), ["index.html", "sub/a b.html"]);
  assert.equal(JSON.parse(all[3].result.content[0].text).title, "T");
  assert.equal(JSON.parse(all[4].result.content[0].text).code, "not_found");
  for (const n of [5, 6, 7]) assert.equal(all[n].error.code, -32602);
  assert.deepEqual(asked.filter((a) => a === "unknown").length, 3);
  assert.deepEqual(asked.filter((a) => a.startsWith("=")), ["= ok", "= not_found"]);
});

test("without permission no page tool is listed or runs", posix, async (t) => {
  const gate: Gate = { offered: async () => ["draft.list"], permit: async () => "not_allowed", result: async () => true };
  const all = await talk(t, gate, async () => assert.fail("a browser was started"), [{ method: "tools/list" }, call("page.check", { page: "index.html" }), call("page.list")]);
  assert.deepEqual(all[1].result.tools, []);
  for (const n of [2, 3]) assert.equal(JSON.parse(all[n].result.content[0].text).code, "not_allowed");
});

test("a missing or odd Ridge program counts as a refusal", posix, async () => {
  const { signal } = new AbortController();
  assert.equal(await ridgeGate("/nonexistent/ridge", "/w", "a", "personal").permit("check", signal), "unavailable");
  assert.equal(await ridgeGate("/bin/true", "/w", "a", "personal").permit("check", signal), "unavailable");
  assert.ok(!(await ridgeGate("/bin/echo", "/w", "a", "personal").offered(signal)).includes("page.check"));
});
