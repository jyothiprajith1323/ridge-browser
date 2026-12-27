// No browser is needed here: small scripts stand in for one. check_headless.ts uses a real one.
import assert from "node:assert/strict";
import { spawn, spawnSync } from "node:child_process";
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, symlinkSync, utimesSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { FIXTURES, flags, JobError, MAX_JOBS, run, sweep, users } from "./headless.ts";
import { naming } from "./processes.ts";

const linux = { skip: process.platform !== "linux" || process.getuid!() === 0 };
const program = join(import.meta.dirname, "headless.ts");

async function scratch(body: (base: string, fake: (script: string) => string) => Promise<void>) {
  const base = mkdtempSync(join(tmpdir(), "headless-test-"));
  try {
    await body(base, (script) => {
      const path = join(base, "fake-browser");
      writeFileSync(path, `#!/bin/sh\n${script}\n`);
      chmodSync(path, 0o700);
      return path;
    });
  } finally {
    rmSync(base, { recursive: true, force: true });
  }
}
const jobs = (base: string) => readdirSync(base).filter((n) => n.startsWith("ridge-headless-"));
const code = (expected: string) => (error: unknown) => error instanceof JobError && error.code === expected;

test("every fixture exists", () => {
  for (const [name, paths] of Object.entries(FIXTURES)) for (const path of paths) assert.ok(existsSync(path), name);
});

test("the browser gets no port and keeps its sandbox", () => {
  const all = flags("/x");
  assert.ok(all.includes("--remote-debugging-pipe"));
  assert.ok(!all.some((f) => /remote-debugging-(port|address)|no-sandbox|disable-setuid|disable-web-security|load-extension/.test(f)));
});

test("unknown fixtures, actions and limits are refused before anything is made", linux, () => scratch(async (base, fake) => {
  const chromium = fake("exit 0");
  for (const bad of [
    { fixture: "https://example.org" }, { fixture: "../../etc/passwd" }, { fixture: "constructor" }, { fixture: "__proto__" },
    { fixture: "dashboard", action: "evaluate" }, { fixture: "dashboard", timeoutMs: 0 }, { fixture: "dashboard", timeoutMs: 120_001 },
    { fixture: "dashboard", timeoutMs: Number.NaN },
  ]) await assert.rejects(run({ action: "title", chromium, base, ...bad } as never), code("bad_request"));
  assert.deepEqual(jobs(base), []);
}));

test("a hung browser and its children end at the timeout", linux, () => scratch(async (base, fake) => {
  const chromium = fake("sleep 61 & sleep 62");
  const from = performance.now();
  await assert.rejects(run({ action: "title", fixture: "dashboard", timeoutMs: 400, chromium, base }), code("timeout"));
  assert.ok(performance.now() - from < 8000);
  assert.deepEqual(jobs(base), []);
  assert.deepEqual(naming(base), []);
}));

test("cancelling ends the job", linux, () => scratch(async (base, fake) => {
  const stop = new AbortController();
  const job = run({ action: "title", fixture: "dashboard", chromium: fake("sleep 63"), base, signal: stop.signal });
  setTimeout(() => stop.abort(), 200);
  await assert.rejects(job, code("cancelled"));
  await assert.rejects(run({ action: "title", fixture: "dashboard", chromium: "/bin/true", base, signal: stop.signal }), code("cancelled"));
  assert.deepEqual(jobs(base), []);
}));

test("a browser that ends early or is missing is reported", linux, () => scratch(async (base, fake) => {
  await assert.rejects(run({ action: "title", fixture: "dashboard", chromium: fake("exit 1"), base }), code("browser_failed"));
  await assert.rejects(run({ action: "title", fixture: "dashboard", chromium: "/nonexistent", base }), code("browser_failed"));
  assert.deepEqual(jobs(base), []);
}));

test("no more than the allowed number run at once", linux, () => scratch(async (base, fake) => {
  const stop = new AbortController();
  const chromium = fake("sleep 64");
  const request = { action: "title" as const, fixture: "dashboard", chromium, base, signal: stop.signal };
  const running = Array.from({ length: MAX_JOBS }, () => run(request).catch((e) => e.code));
  await assert.rejects(run(request), code("busy"));
  assert.equal(jobs(base).length, MAX_JOBS);
  stop.abort();
  assert.deepEqual(await Promise.all(running), Array(MAX_JOBS).fill("cancelled"));
}));

test("a sweep removes abandoned jobs only", linux, () => scratch(async (base) => {
  const make = (name: string, marker?: string) => {
    const folder = join(base, name);
    mkdirSync(folder);
    if (marker !== undefined) writeFileSync(join(folder, ".ridge-headless"), marker);
    return folder;
  };
  const old = make("ridge-headless-old", JSON.stringify({ pid: 1, started: "1", space: "elsewhere" }));
  utimesSync(join(old, ".ridge-headless"), new Date(0), new Date(0));
  const elsewhere = make("ridge-headless-elsewhere", JSON.stringify({ pid: 1, started: "1", space: "elsewhere" }));
  const unmarked = make("ridge-headless-unmarked");
  const other = make("someone-else", "{}");
  symlinkSync(other, join(base, "ridge-headless-link"));
  assert.equal(sweep(base), 1);
  assert.ok(!existsSync(old));
  for (const kept of [elsewhere, unmarked, other, join(base, "ridge-headless-link")]) assert.ok(existsSync(kept));
}));

test("a killed owner leaves a folder that the next sweep removes", linux, () => scratch(async (base, fake) => {
  const chromium = fake("sleep 65");
  const script = `import(${JSON.stringify(program)}).then(m => m.run({action:"title",fixture:"dashboard",chromium:${JSON.stringify(chromium)},base:${JSON.stringify(base)}}))`;
  const owner = spawn(process.execPath, ["-e", script], { stdio: "ignore" });
  for (let i = 0; i < 100 && users(join(base, jobs(base)[0] ?? "none")).length === 0; i++) await new Promise((r) => setTimeout(r, 50));
  assert.equal(jobs(base).length, 1);
  assert.equal(sweep(base), 0); // still running
  owner.kill("SIGKILL");
  await new Promise((r) => owner.on("exit", r));
  assert.equal(sweep(base), 1);
  assert.deepEqual(jobs(base), []);
}));

test("a program that only names a job's folder is left alone", linux, () => scratch(async (base) => {
  const folder = join(base, "ridge-headless-old");
  mkdirSync(folder);
  writeFileSync(join(folder, ".ridge-headless"), "{}");
  utimesSync(join(folder, ".ridge-headless"), new Date(0), new Date(0));
  const reader = spawn("tail", ["-f", join(folder, ".ridge-headless")], { stdio: "ignore", detached: true });
  await new Promise((r) => setTimeout(r, 200));
  assert.equal(sweep(base), 1);
  assert.equal(reader.exitCode ?? reader.signalCode, null);
  reader.kill();
}));

test("the command line reports in fixed words", linux, () => {
  const call = (...args: string[]) => spawnSync(process.execPath, [program, ...args], { encoding: "utf8", env: { ...process.env, RIDGE_CHROMIUM: "/nonexistent" } });
  assert.deepEqual(JSON.parse(call("title", "nope").stdout), { ok: false, code: "bad_request" });
  assert.deepEqual(JSON.parse(call("title", "dashboard").stdout), { ok: false, code: "no_browser" });
  assert.equal(call("title", "dashboard", "--url", "https://example.org").status, 2);
  assert.equal(call("evaluate", "dashboard").status, 2);
});
