// Publishing against a pretend LinkedIn and a pretend Instagram. Nothing leaves this computer.
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { test } from "node:test";
import { REAL_ACCOUNTS, realNetwork } from "./fetch.ts";
import { needsLinux, PICTURE, PICTURE_AT, pretend, pretendServices, type Trick } from "./pretend.ts";
import { googleTools, mailTools, researchTools } from "./ridge_connect_mcp.ts";
import { noAccount, type Account } from "./service.ts";
import { deliver, LINKEDIN_VERSION, plainLinkedIn, type Approved, type Desk } from "./social.ts";

const account: Account = { token: async () => "pretend-pass-77" };
const sha256 = (data: Buffer) => createHash("sha256").update(data).digest("hex");
const LINKEDIN = { id: 1, destination: "linkedin", title: "", text: "Hello", digest: "a".repeat(64), details: { account: "42" } };
const INSTAGRAM = { id: 2, destination: "instagram", title: "", text: "Hello", digest: "b".repeat(64), details: { account: "43", picture: PICTURE_AT, picture_sha256: sha256(PICTURE) } };

/** Plays Ridge: an approval can be claimed once. */
function desk(post: Approved, records = true): Desk & { log: string[] } {
  const log: string[] = [];
  let left = 1;
  return {
    log,
    claim: async (id) => { log.push(`claim ${id}`); if (left-- !== 1) throw new Error("changed"); return post; },
    still: async () => true,
    finish: async (id, outcome) => { log.push(`${outcome} ${id}`); return records; },
  };
}

test("no real account can be reached", async () => {
  const d = desk(LINKEDIN);
  assert.deepEqual(await deliver(d, realNetwork(REAL_ACCOUNTS), noAccount, 1), { outcome: "failed", code: "real_off" });
  assert.deepEqual(d.log, ["claim 1", "failed 1"]);
});

test("no tool of an assistant publishes", () => {
  const gate = { allowed: async () => true, permit: async () => "ok", result: async () => true, choices: async () => [] };
  const tools = [...researchTools(realNetwork(false), gate), ...mailTools(realNetwork(false), noAccount), ...googleTools(realNetwork(false), noAccount, gate)];
  assert.ok(!tools.some((t) => /send|post|publish|approve|create|change|claim/.test(t.name)));
  assert.deepEqual(tools.filter((t) => !t.readOnly).map((t) => t.name), ["mail.draft"]);
});

test("special characters appear as they were approved", () => {
  assert.equal(plainLinkedIn("Hi @[X](urn:li:person:1) #tag a_b*c* {x|y} <z> ~ \\ ok. é"), "Hi \\@\\[X\\]\\(urn:li:person:1\\) \\#tag a\\_b\\*c\\* \\{x\\|y\\} \\<z\\> \\~ \\\\ ok. é");
});

test("an approved post is published once, and a doubt is never repeated", needsLinux, async (t) => {
  const log: { url: string; method: string; body: any; headers: any }[] = [];
  let mode = "";
  let polls = 0;
  const { network } = await pretend(t, ["api.linkedin.com", "graph.instagram.com", "pictures.example"], (ask, answer) => {
    if (ask.url === "/a.jpg") return void answer.end(PICTURE); // its own test is below
    let text = "";
    ask.on("data", (d) => { text += d; });
    ask.on("end", () => {
      const url = `${ask.headers.host!.split(":")[0]}${ask.url}`;
      log.push({ url, method: ask.method!, body: text ? JSON.parse(text) : undefined, headers: ask.headers });
      const say = (status: number, value: unknown = {}, headers = {}) => { answer.writeHead(status, { "content-type": "application/json", ...headers }); answer.end(typeof value === "string" ? value : JSON.stringify(value)); };
      const last = url.endsWith("/rest/posts") || url.endsWith("/media_publish");
      if (last && mode === "cut") return void ask.socket.destroy();
      if (last && mode === "slow") return;
      if (last && mode === "5xx") return say(500);
      if (last && mode === "4xx") return say(422, { message: "no" });
      if (last && mode === "401") return say(401);
      if (last && mode === "vague") return say(200, "{");
      if (last && mode === "away") { answer.writeHead(307, { location: "https://evil.example/" }); return void answer.end(); }
      if (url.endsWith("/rest/posts")) return say(201, "", { "x-restli-id": "urn:li:share:7" });
      if (url.endsWith("/43/media")) return mode === "container" ? void ask.socket.destroy() : say(200, { id: "900" });
      if (url.includes("/900?")) return say(200, { status_code: mode === "error" ? "ERROR" : mode === "stuck" || ++polls < 2 ? "IN_PROGRESS" : "FINISHED" });
      return say(200, { id: "901" });
    });
  });
  const go = async (post: Approved, how = mode) => { mode = how; const d = desk(post); const got = await deliver(d, network, account, post.id, { pause: 5, ...how === "slow" ? { signal: AbortSignal.timeout(300) } : {} }); return [got.outcome, got.code, d.log.at(-1)]; };

  const first = desk({ ...LINKEDIN, text: "We are hiring #now" });
  assert.deepEqual(await deliver(first, network, account, 1), { outcome: "sent", code: "ok" });
  assert.deepEqual(log[0].body, { author: "urn:li:organization:42", commentary: "We are hiring \\#now", visibility: "PUBLIC",
    distribution: { feedDistribution: "MAIN_FEED", targetEntities: [], thirdPartyDistributionChannels: [] }, lifecycleState: "PUBLISHED", isReshareDisabledByAuthor: false });
  assert.deepEqual([log[0].headers["linkedin-version"], log[0].headers["x-restli-protocol-version"]], [LINKEDIN_VERSION, "2.0.0"]);
  await assert.rejects(deliver(first, network, account, 1), /changed/);
  assert.equal(log.length, 1, "the second try reached nobody");

  assert.deepEqual(await go(INSTAGRAM, ""), ["sent", "ok", "sent 2"]);
  assert.deepEqual(log.slice(1).map((l) => `${l.method} ${l.url}`), ["POST graph.instagram.com/43/media", "GET graph.instagram.com/900?fields=status_code", "GET graph.instagram.com/900?fields=status_code", "POST graph.instagram.com/43/media_publish"]);
  assert.deepEqual([log[1].body, log[4].body], [{ image_url: "https://pictures.example/a.jpg", caption: "Hello" }, { creation_id: "900" }]);
  assert.ok(log.every((l) => l.headers.authorization === "Bearer pretend-pass-77" && !l.url.includes("pretend-pass")));

  for (const post of [LINKEDIN, INSTAGRAM]) {
    for (const [how, outcome, code] of [["cut", "unknown", "doubtful"], ["slow", "unknown", "doubtful"], ["5xx", "unknown", "doubtful"], ["vague", "unknown", "doubtful"],
      ["4xx", "failed", "http_error"], ["401", "failed", "signed_out"], ["away", "failed", "http_error"]]) {
      const before = log.length;
      assert.deepEqual(await go(post, how), [outcome, code, `${outcome} ${post.id}`], `${post.destination} ${how}`);
      assert.equal(log.slice(before).filter((l) => l.url.endsWith("/rest/posts") || l.url.endsWith("/media_publish")).length, 1, "tried once");
    }
  }
  for (const how of ["container", "error", "stuck"]) {
    const before = log.length;
    assert.equal((await go(INSTAGRAM, how))[0], "failed", how);
    assert.ok(!log.slice(before).some((l) => l.url.endsWith("/media_publish")), "nothing was published");
  }

  // Too late for Ridge: nothing is published, also when the service is ready in the end.
  mode = "stuck";
  const from = log.length;
  assert.deepEqual(await deliver(desk(INSTAGRAM), network, account, 2, { pause: 60_000, within: 200 }), { outcome: "failed", code: "timeout" });
  mode = "";
  const slow = desk(LINKEDIN);
  const claim = slow.claim;
  slow.claim = async (id) => { await new Promise((r) => setTimeout(r, 80)); return claim(id); };
  assert.deepEqual(await deliver(slow, network, account, 1, { within: 40 }), { outcome: "failed", code: "timeout" });
  assert.ok(log.length > from && !log.slice(from).some((l) => l.url.endsWith("/media_publish") || l.url.endsWith("/rest/posts")));

  const before = log.length;
  for (const bad of [{ ...LINKEDIN, text: " " }, { ...LINKEDIN, text: "x".repeat(3001) }, { ...LINKEDIN, details: {} }, { ...LINKEDIN, details: { account: "42/../43" } }, { ...LINKEDIN, details: { account: "42", picture: "https://a.example/b.jpg" } },
    { ...LINKEDIN, destination: "practice" }, { ...INSTAGRAM, text: "x".repeat(2201) }, { ...INSTAGRAM, details: { account: "43" } }, { ...INSTAGRAM, details: { account: "43", picture: "http://a.example/b.jpg" } },
    { ...INSTAGRAM, details: { ...INSTAGRAM.details, picture: "https://127.0.0.1/b.jpg" } }, { ...INSTAGRAM, details: { account: "43", picture: PICTURE_AT } }, { ...INSTAGRAM, details: { ...INSTAGRAM.details, picture_sha256: "0" } },
    { ...INSTAGRAM, details: { ...INSTAGRAM.details, alt: "x" } }, { ...LINKEDIN, details: { account: "42", visibility: "x" } }]) assert.deepEqual((await go(bad, "")).slice(0, 2), ["failed", "invalid"], JSON.stringify(bad).slice(0, 90));
  assert.equal(log.length, before, "refused before any request");

  mode = "";
  assert.deepEqual(await deliver(desk(LINKEDIN, false), network, account, 1), { outcome: "unknown", code: "not_recorded" });
  const broken = desk(LINKEDIN);
  broken.finish = async () => { throw new Error("gone"); };
  assert.deepEqual(await deliver(broken, network, account, 1), { outcome: "unknown", code: "not_recorded" });
});

test("only the approved picture is published, checked before the container and again before publishing", needsLinux, async (t) => {
  const s = await pretendServices(t);
  const run = async (trick: typeof s.trick, post: Approved = INSTAGRAM, signal?: AbortSignal) => {
    s.seen.length = 0;
    s.trick = trick;
    const { outcome, code } = await deliver(desk(post), s.network, account, post.id, { pause: 5, ...signal ? { signal } : {} });
    return [outcome, code, s.steps().join(" ")];
  };
  const picture = (time: number, trick: Trick) => (step: string, n: number) => (step === "picture" && n === time ? trick : undefined);
  assert.deepEqual(await run(() => undefined), ["sent", "ok", "picture container state picture publish"]);
  assert.ok(s.seen.filter((x) => x.step === "picture").every((x) => x.headers.authorization === undefined), "the sign-in pass stays away from the picture's host");

  const other = Buffer.from(PICTURE);
  other[other.length - 3] ^= 1;
  const png = Buffer.from("89504e470d0a1a0a", "hex");
  for (const [time, steps] of [[1, "picture"], [2, "picture container state picture"]] as const) {
    for (const [trick, word] of [[{ status: 200, body: other }, "picture_changed"], [{ status: 200, body: Buffer.concat([PICTURE, Buffer.from([0])]) }, "picture_changed"], [{ status: 200, body: png }, "not_jpeg"], [{ status: 200, body: "" }, "not_jpeg"],
      [{ status: 200, body: Buffer.concat([PICTURE, Buffer.alloc(8 * 1024 * 1024)]) }, "too_large"], [{ status: 302, headers: { location: "https://evil.example/a.jpg" } }, "http_error"], [{ status: 302, headers: { location: PICTURE_AT } }, "http_error"],
      [{ status: 404 }, "http_error"], [{ status: 206, body: PICTURE }, "http_error"], ["cut", "network"]] as [Trick, string][]) assert.deepEqual(await run(picture(time, trick)), ["failed", word, steps], word);
    assert.deepEqual(await run(picture(time, "slow"), INSTAGRAM, AbortSignal.timeout(500)), ["failed", "timeout", steps]);
  }
  // An approved file that is no JPEG does not go out either, although it is the same file.
  assert.deepEqual(await run(picture(1, { status: 200, body: png }), { ...INSTAGRAM, details: { ...INSTAGRAM.details, picture_sha256: sha256(png) } }), ["failed", "not_jpeg", "picture"]);
  s.seen.length = 0;
  assert.deepEqual(await deliver(desk(INSTAGRAM), { ...s.network, resolve: async () => ["93.184.215.14", "10.0.0.1"] }, account, 2), { outcome: "failed", code: "private_address" });
  assert.equal(s.seen.length, 0);
});

test("a lost or missing answer at each step of Instagram is a doubt only at the last one", needsLinux, async (t) => {
  const s = await pretendServices(t);
  for (const step of ["container", "state", "publish"]) {
    for (const trick of ["cut", "lost", "slow", { status: 503 }] as Trick[]) {
      s.seen.length = 0;
      s.done.length = 0;
      s.trick = (now) => (now === step ? trick : undefined);
      const { outcome } = await deliver(desk(INSTAGRAM), s.network, account, 2, { pause: 5, ...trick === "slow" ? { signal: AbortSignal.timeout(600) } : {} });
      assert.equal(outcome, step === "publish" ? "unknown" : "failed", `${step} ${JSON.stringify(trick)}`);
      assert.equal(s.steps().filter((now) => now === step).length, 1, "asked once");
      assert.equal(s.steps().includes("publish"), step === "publish");
    }
  }
});

test("a computer that slept past the time publishes nothing, also when the timer did not notice", needsLinux, async (t) => {
  const s = await pretendServices(t);
  for (const post of [LINKEDIN, INSTAGRAM]) {
    s.seen.length = 0;
    const d = desk(post);
    const real = Date.now;
    // The clock jumps while Ridge answers for the last time.
    d.still = async () => { t.mock.method(Date, "now", () => real() + 240_000); return true; };
    assert.deepEqual(await deliver(d, s.network, account, post.id, { pause: 5 }), { outcome: "failed", code: "timeout" });
    t.mock.restoreAll();
    assert.ok(!s.steps().some((step) => step === "post" || step === "publish"));
  }
});
