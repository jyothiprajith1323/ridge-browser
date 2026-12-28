// The desk and the owner's program, against a stand-in for Ridge and pretend services. Nothing leaves this computer.
import assert from "node:assert/strict";
import { execFile, spawn } from "node:child_process";
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { after, test, type TestContext } from "node:test";
import { setTimeout as wait } from "node:timers/promises";
import { Refused, ridgeDesk } from "./desk.ts";
import { FetchError } from "./fetch.ts";
import { needsLinux, pretendServices, VISIBLE, type Step } from "./pretend.ts";
import type { Account } from "./service.ts";
import { deliver } from "./social.ts";

// The desk starts one program, so the stand-in gets a small one of its own.
const home = mkdtempSync(join(tmpdir(), "ridge-stand-in-"));
after(() => rmSync(home, { recursive: true, force: true }));
const RIDGE = join(home, "ridge");
writeFileSync(RIDGE, `#!/bin/sh\nexec "${process.execPath}" "${join(import.meta.dirname, "pretend_ridge.ts")}" "$@"\n`, { mode: 0o700 });
const PUBLISH = join(import.meta.dirname, "publish.ts");
const account: Account = { token: async () => "pretend-pass-55" };

function space(t: TestContext) {
  const folder = mkdtempSync(join(tmpdir(), "ridge-desk-"));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  const run = (program: string, args: string[]) => new Promise<{ code: unknown; out: string; err: string }>((done) => { execFile(program, args, (error, out, err) => done({ code: error ? error.code : 0, out: out.trim(), err: err.trim() })); });
  return {
    folder,
    prepare: async (destination: string) => Number((await run(RIDGE, ["assistant", "--workspace", folder, "prepare", destination])).out),
    publish: (...rest: string[]) => run(process.execPath, [PUBLISH, ...rest]),
    trick: (text: string) => writeFileSync(join(folder, "trick"), text),
    /** What the stand-in was asked after `prepare`. */
    log: () => readFileSync(join(folder, "log"), "utf8").trim().split("\n").filter((l) => !l.startsWith("prepare")),
    state: () => readdirSync(folder).filter((name) => /-\d+$/.test(name)).sort(),
  };
}
const fails = (word: string) => (error: unknown) => { assert.ok(error instanceof FetchError, String(error)); assert.equal(error.code, word); return true; };

test("the desk takes one exact answer, and only for the first claim", needsLinux, async (t) => {
  const s = space(t);
  const desk = ridgeDesk(RIDGE, s.folder);
  const id = await s.prepare("linkedin");
  const post = await desk.claim(id);
  assert.deepEqual([post.id, post.destination, post.title, post.text, post.details, post.digest.length], [1, "linkedin", "Review", "Hello", { account: "42" }, 64]);
  await assert.rejects(desk.claim(id), (error) => error instanceof Refused && error.word === "changed");
  assert.deepEqual([await desk.still(id), await desk.finish(id, "sent"), await desk.finish(id, "sent"), await desk.still(id)], [true, true, false, false]);
  assert.deepEqual(s.state(), ["sent-1"]);
});

test("a claim that is not clean publishes nothing", needsLinux, async (t) => {
  const good = { id: 1, destination: "linkedin", title: "", text: "Hello", details: { account: "42" }, digest: "a".repeat(64) };
  const bad = ["", "ok", "[]", "null", JSON.stringify({ ...good, id: 2 }), JSON.stringify({ ...good, id: "1" }), JSON.stringify({ ...good, extra: 1 }), JSON.stringify({ ...good, digest: "A".repeat(64) }), JSON.stringify({ ...good, details: [] }),
    JSON.stringify({ ...good, text: null }), JSON.stringify({ ...good, title: undefined }), `${JSON.stringify(good)}\n${JSON.stringify(good)}`];
  for (const answer of bad) {
    const s = space(t);
    await s.prepare("linkedin");
    s.trick(`claim ${answer.replaceAll(" ", "\t")}`);
    await assert.rejects(ridgeDesk(RIDGE, s.folder).claim(1), fails("bad_answer"), answer);
    assert.deepEqual(s.state(), ["failed-1"], "the claim was ours, so Ridge was told");
  }
  // No clean end: another publisher may hold the claim, so nothing is said about it.
  for (const how of ["crash", "hang"]) {
    const s = space(t);
    await s.prepare("linkedin");
    s.trick(`claim ${how}`);
    await assert.rejects(ridgeDesk(RIDGE, s.folder, 1500).claim(1), fails("doubtful"));
    assert.ok(!s.log().some((l) => l.startsWith("finish")));
  }
  await assert.rejects(ridgeDesk("/nowhere/ridge", tmpdir()).claim(1), fails("doubtful"));
  assert.equal(await ridgeDesk("/nowhere/ridge", tmpdir()).still(1), false);
});

test("two publishers for one approval publish once", needsLinux, async (t) => {
  const services = await pretendServices(t);
  for (const destination of ["linkedin", "instagram", "calendar"]) {
    const s = space(t);
    const id = await s.prepare(destination);
    services.seen.length = 0;
    const both = await Promise.allSettled([1, 2].map(() => deliver(ridgeDesk(RIDGE, s.folder), services.network, account, id, { pause: 5 })));
    assert.deepEqual(both.map((b) => (b.status === "fulfilled" ? b.value.outcome : (b.reason as Refused).word)).sort(), ["changed", "sent"]);
    assert.equal(services.steps().filter((step) => VISIBLE.includes(step)).length, 1, destination);
    assert.deepEqual(s.state(), ["sent-1"]);
  }
});

test("a stop by the owner after the claim keeps it back, at the last step", needsLinux, async (t) => {
  const services = await pretendServices(t);
  for (const [destination, before] of [["linkedin", []], ["instagram", ["picture", "container", "state", "picture"]], ["calendar", []]] as [string, Step[]][]) {
    const s = space(t);
    const id = await s.prepare(destination);
    services.seen.length = 0;
    const desk = ridgeDesk(RIDGE, s.folder);
    // Switched off right after the claim, or while Instagram works on the container.
    if (destination === "instagram") services.trick = (step) => { if (step === "state") writeFileSync(join(s.folder, "stopped"), ""); return undefined; };
    const { claim } = desk;
    desk.claim = async (n) => { const post = await claim(n); if (destination !== "instagram") writeFileSync(join(s.folder, "stopped"), ""); return post; };
    assert.deepEqual(await deliver(desk, services.network, account, id, { pause: 5 }), { outcome: "failed", code: "stopped" });
    assert.deepEqual([services.steps(), s.state()], [before, ["failed-1"]]);
  }
  // Anything but a clear ok is a no.
  const s = space(t);
  await s.prepare("linkedin");
  s.trick("still okay");
  services.seen.length = 0;
  assert.deepEqual(await deliver(ridgeDesk(RIDGE, s.folder), services.network, account, 1), { outcome: "failed", code: "stopped" });
  assert.deepEqual(services.steps(), []);
});

test("the owner's program ends without a network while real accounts are off", needsLinux, async (t) => {
  for (const destination of ["linkedin", "instagram", "calendar"]) {
    const s = space(t);
    const id = String(await s.prepare(destination));
    assert.deepEqual(await s.publish("--ridge", RIDGE, "--workspace", s.folder, id), { code: 1, out: "failed real_off", err: "" });
    assert.deepEqual(s.state(), ["failed-1"]);
    assert.deepEqual(await s.publish("--ridge", RIDGE, "--workspace", s.folder, id), { code: 3, out: "refused changed", err: "" });
  }
  const s = space(t);
  await s.prepare("linkedin");
  for (const args of [[], ["--ridge", RIDGE, "--workspace", s.folder], ["--ridge", "ridge", "--workspace", s.folder, "1"], ["--ridge", RIDGE, "--workspace", s.folder, "0"], ["--ridge", RIDGE, "--workspace", s.folder, "1; ls"], ["--ridge", RIDGE, "--workspace", s.folder, "1", "2"]]) assert.equal((await s.publish(...args)).code, 2);
  assert.deepEqual(s.state(), ["approved-1"]);
  s.trick("finish no");
  assert.deepEqual(await s.publish("--ridge", RIDGE, "--workspace", s.folder, "1"), { code: 4, out: "unknown not_recorded", err: "" });
  s.trick("claim crash");
  assert.deepEqual(await s.publish("--ridge", RIDGE, "--workspace", s.folder, "1"), { code: 4, out: "unknown not_claimed", err: "" });
});

test("a publisher killed after the claim leaves the request claimed, and nobody repeats it", needsLinux, async (t) => {
  const services = await pretendServices(t);
  services.trick = (step) => (step === "post" ? "slow" : undefined);
  const s = space(t);
  await s.prepare("linkedin");
  // The same steps as publish.ts, in a program of its own, with the pretend network that publish.ts cannot be given.
  const port = services.network.dial("").port;
  const child = spawn(process.execPath, ["--input-type=module", "-e", `
    import { readFileSync } from "node:fs";
    const [folder, ridge, port, here] = process.argv.slice(1);
    const { ridgeDesk } = await import(here + "/desk.ts");
    const { deliver } = await import(here + "/social.ts");
    const network = { resolve: async () => ["93.184.215.14"], dial: () => ({ address: "127.0.0.1", port: Number(port) }), ca: readFileSync(folder + "/ca.pem", "utf8") };
    await deliver(ridgeDesk(ridge, folder), network, { token: async () => "pretend-pass-55" }, 1);`, s.folder, RIDGE, String(port), import.meta.dirname], { stdio: "inherit" });
  t.after(() => child.kill("SIGKILL"));
  writeFileSync(join(s.folder, "ca.pem"), services.network.ca as string);
  for (let i = 0; i < 200 && services.seen.length === 0; i++) await wait(50);
  assert.deepEqual(services.steps(), ["post"]);
  const gone = new Promise((r) => child.on("exit", r));
  child.kill("SIGKILL");
  await gone;
  assert.deepEqual([s.state(), s.log()], [["claimed-1"], ["claim 1", "still 1"]], "nothing was reported");
  assert.ok(existsSync(join(s.folder, "claimed-1")));
  assert.equal((await s.publish("--ridge", RIDGE, "--workspace", s.folder, "1")).out, "refused changed");
  await assert.rejects(deliver(ridgeDesk(RIDGE, s.folder), services.network, account, 1), Refused);
  assert.deepEqual(services.steps(), ["post"], "nothing went out again");
});
