// Do two Ridge profiles, and an agent session, really keep a browser's data apart? Ridge's own
// profile library makes the folders and a real Chromium uses them, with synthetic values only.
// WebView2 is a different build of the same engine, so this supports the Windows claim but does not prove it.
//
//   node integrations/headless/check_profiles.ts /path/to/dotnet /path/to/ridge-profiles.dll
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { mkdtempSync, readdirSync, readFileSync, rmSync } from "node:fs";
import { createServer } from "node:http";
import { tmpdir } from "node:os";
import { join } from "node:path";
import type { Readable, Writable } from "node:stream";
import { findChromium, Pipe } from "./headless.ts";

const [dotnet, tool] = process.argv.slice(2);
const root = mkdtempSync(join(tmpdir(), "ridge-separation-"));
const ridge = (...args: string[]) => {
  const out = spawnSync(dotnet, [tool, "--root", root, ...args], { encoding: "utf8" });
  return { status: out.status, text: out.stdout.trim(), error: out.stderr.trim() };
};
/** Keeps a profile open, as a window would. */
async function hold(...args: string[]) {
  const child = spawn(dotnet, [tool, "--root", root, ...args], { stdio: ["pipe", "pipe", "inherit"] });
  const folder = await new Promise<string>((done, fail) => {
    child.stdout.once("data", (d) => done(String(d).trim()));
    child.once("exit", () => fail(new Error("the profile was not opened")));
  });
  return { folder, close: () => new Promise<number | null>((done) => { child.once("exit", done); child.stdin.end(); }) };
}
/** Opens the synthetic site with this data folder, runs the test's own script there, and quits. */
async function use(folder: string, expression: string): Promise<string> {
  const child = spawn(findChromium(), ["--headless", "--remote-debugging-pipe", `--user-data-dir=${folder}`, "--no-first-run",
    "--disable-sync", "--disable-background-networking", "--disable-component-update", "--disable-breakpad", "--password-store=basic", "about:blank"],
  { stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"] });
  const ended = new Promise((done) => child.once("exit", done));
  const pipe = new Pipe(child.stdio[3] as Writable, child.stdio[4] as Readable);
  const { targetId } = await pipe.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await pipe.send("Target.attachToTarget", { targetId, flatten: true });
  const loaded = new Promise<void>((done) => { pipe.on = (m) => { if (m.method === "Page.loadEventFired") done(); }; });
  await pipe.send("Page.enable", {}, sessionId);
  await pipe.send("Page.navigate", { url: site }, sessionId);
  await loaded;
  const { result } = await pipe.send("Runtime.evaluate", { expression, awaitPromise: true }, sessionId);
  await pipe.send("Browser.close");
  await ended;
  return String(result.value);
}
const contains = (folder: string, text: string): boolean => readdirSync(folder, { withFileTypes: true, recursive: true })
  .some((e) => e.isFile() && readFileSync(join(e.parentPath, e.name)).includes(text));

const server = createServer((_, reply) => { reply.setHeader("content-type", "text/html"); reply.end("<title>Synthetic</title>"); });
await new Promise<void>((done) => server.listen(0, "127.0.0.1", done));
const site = `http://127.0.0.1:${(server.address() as { port: number }).port}/`;
const READ = "document.cookie + '|' + localStorage.getItem('who')";
const write = (who: string) => `(document.cookie = 'who=${who}; max-age=3600', localStorage.setItem('who', '${who}'), ${READ})`;

try {
  const a = ridge("create", "Synthetic personal", "personal").text;
  const b = ridge("create", "Synthetic company", "company").text;
  const one = await hold("hold", a), two = await hold("hold", b), agent = await hold("hold-agent"), guest = await hold("hold-guest");
  assert.equal(new Set([one, two, agent, guest].map((h) => h.folder)).size, 4);
  assert.match(ridge("hold", a).error, /^InUse/);
  assert.match(ridge("delete", a, "Synthetic personal").error, /^InUse/);
  console.log("PASS four sessions have four folders, and an open profile is refused elsewhere");

  assert.equal(await use(one.folder, write("canary-personal")), "who=canary-personal|canary-personal");
  for (const other of [two, agent, guest]) assert.equal(await use(other.folder, READ), "|null");
  assert.equal(await use(two.folder, write("canary-company")), "who=canary-company|canary-company");
  assert.equal(await use(one.folder, READ), "who=canary-personal|canary-personal");
  for (const other of [two, agent, guest]) assert.ok(!contains(other.folder, "canary-personal"));
  assert.ok(!contains(one.folder, "canary-company"));
  console.log("PASS a cookie and stored value set in one profile are absent from the others, also in their files");

  for (const h of [one, two, agent, guest]) assert.equal(await h.close(), 0);
  const again = await hold("hold", a), fresh = await hold("hold-agent");
  assert.equal(await use(again.folder, READ), "who=canary-personal|canary-personal");
  assert.equal(await use(fresh.folder, READ), "|null");
  await again.close(); await fresh.close();
  assert.deepEqual([readdirSync(join(root, "agents")), readdirSync(join(root, "guests"))], [[], []]);
  console.log("PASS a profile keeps its data after a restart; agent and guest sessions leave nothing");

  assert.equal(ridge("delete", a, "Synthetic personal").status, 0);
  assert.ok(!contains(root, "canary-personal") && contains(root, "canary-company"));
  console.log("PASS deleting one profile removes its data and leaves the other");
} finally {
  server.close();
  rmSync(root, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
}
