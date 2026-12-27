// The headless runner with a real Chromium:  node integrations/headless/check_headless.ts
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { mkdtempSync, readdirSync, readFileSync, readlinkSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { FIXTURES, findChromium, JobError, run, sweep, users } from "./headless.ts";
import { naming } from "./processes.ts";

const base = mkdtempSync(join(tmpdir(), "headless-check-"));
const jobs = () => readdirSync(base).filter((n) => n.startsWith("ridge-headless-")).map((n) => join(base, n));
const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));
const pass = (what: string) => console.log(`PASS ${what}`);

/** Listening TCP sockets held by these processes, found by inode. */
function listening(pids: number[]): string[] {
  const inodes = new Set(["tcp", "tcp6"].flatMap((f) => readFileSync(`/proc/net/${f}`, "utf8").trim().split("\n").slice(1)
    .map((line) => line.trim().split(/\s+/)).filter((c) => c[3] === "0A").map((c) => `socket:[${c[9]}]`)));
  return pids.flatMap((pid) => {
    try {
      return readdirSync(`/proc/${pid}/fd`).map((fd) => { try { return readlinkSync(`/proc/${pid}/fd/${fd}`); } catch { return ""; } })
        .filter((link) => inodes.has(link));
    } catch { return []; }
  });
}

try {
  console.log(`browser: ${findChromium().split("/").slice(-3).join("/")}`);
  for (const fixture of Object.keys(FIXTURES)) {
    const result = await run({ action: "title", fixture, base });
    assert.ok(result.title.length > 0, fixture);
    assert.equal(result.blocked, 0, `${fixture} asked for something outside its folder`);
    console.log(`     ${fixture}: "${result.title}" in ${result.milliseconds} ms`);
  }
  pass("every fixture opens offline with nothing refused");

  const shot = await run({ action: "screenshot", fixture: "dashboard", base });
  assert.equal(shot.png!.subarray(1, 4).toString(), "PNG");
  assert.deepEqual([shot.png!.readUInt32BE(16), shot.png!.readUInt32BE(20)], [1366, 768]);
  pass(`screenshot, ${shot.png!.length} bytes`);

  // Look at two live jobs from outside.
  let most = 0, ports = 0, flagged = 0;
  const renderers = new Map<number, string>(); // the last seccomp mode seen; 2 is a filter
  const seen = new Set<string>();
  const pair = Promise.all([1, 2].map(() => run({ action: "screenshot", fixture: "dashboard", base })));
  let busy = true;
  pair.finally(() => { busy = false; }).catch(() => {});
  while (busy) {
    for (const folder of jobs()) {
      const pids = users(folder);
      if (pids.length) seen.add(folder);
      most = Math.max(most, pids.length);
      ports += listening(pids).length;
      for (const pid of pids) {
        try {
          // Chromium rewrites its children's titles, so their arguments are not split by NUL.
          const args = readFileSync(`/proc/${pid}/cmdline`, "utf8");
          if (/--(remote-debugging-port|no-sandbox)/.test(args)) flagged++;
          if (args.includes("--type=renderer")) renderers.set(pid, /^Seccomp:\s*(\d)$/m.exec(readFileSync(`/proc/${pid}/status`, "utf8"))![1]);
        } catch { /* ended */ }
      }
    }
    await pause(20);
  }
  await pair;
  assert.equal(seen.size, 2, "two separate profile folders");
  assert.ok(most >= 2, "the browser's processes were seen");
  assert.equal(ports, 0, "no listening port");
  assert.equal(flagged, 0);
  assert.ok(renderers.size >= 2, "both renderers were seen");
  assert.deepEqual([...new Set(renderers.values())], ["2"], "every renderer ran under seccomp");
  pass(`two jobs at once: separate profiles, no listening port, sandboxed renderers (up to ${most} processes each)`);

  await assert.rejects(run({ action: "title", fixture: "dashboard", timeoutMs: 60, base }), (e) => e instanceof JobError && e.code === "timeout");
  const stop = new AbortController();
  const job = run({ action: "title", fixture: "dashboard", base, signal: stop.signal });
  while (users(jobs()[0] ?? "/none").length === 0) await pause(5);
  stop.abort();
  await assert.rejects(job, (e) => e instanceof JobError && e.code === "cancelled");
  assert.deepEqual([jobs(), naming(base)], [[], []]);
  pass("timeout and cancellation end every process and remove the folder");

  const code = `import(${JSON.stringify(join(import.meta.dirname, "headless.ts"))}).then(async m => { for (;;) await m.run({action:"title",fixture:"dashboard",base:${JSON.stringify(base)}}) })`;
  const owner = spawn(process.execPath, ["-e", code], { stdio: "ignore" });
  while (users(jobs()[0] ?? "/none").length < 2) await pause(5);
  owner.kill("SIGKILL");
  for (let i = 0; i < 100 && naming(base).length; i++) await pause(50);
  assert.deepEqual(naming(base), [], "the browser ended with its owner");
  assert.equal(sweep(base), 1);
  assert.deepEqual(jobs(), []);
  pass("a killed owner takes its browser with it, and a sweep removes the folder");
} finally {
  rmSync(base, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
}
