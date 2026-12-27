// Publishing against a pretend LinkedIn and a pretend Instagram. Nothing leaves this computer.
import assert from "node:assert/strict";
import { test } from "node:test";
import { REAL_ACCOUNTS, realNetwork } from "./fetch.ts";
import { needsLinux, pretend } from "./pretend.ts";
import { mailTools, researchTools } from "./ridge_connect_mcp.ts";
import { noAccount, type Account } from "./service.ts";
import { deliver, LINKEDIN_VERSION, plainLinkedIn, type Approved, type Desk } from "./social.ts";

const account: Account = { token: async () => "pretend-pass-77" };
const LINKEDIN = { id: 1, destination: "linkedin", text: "Hello", details: { account: "42" } };
const INSTAGRAM = { id: 2, destination: "instagram", text: "Hello", details: { account: "43", picture: "https://pictures.example/a.jpg" } };

/** Plays Ridge: an approval can be claimed once. */
function desk(post: Approved, records = true): Desk & { log: string[] } {
  const log: string[] = [];
  let left = 1;
  return {
    log,
    claim: async (id) => { log.push(`claim ${id}`); if (left-- !== 1) throw new Error("changed"); return post; },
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
  const tools = [...researchTools(realNetwork(false), gate), ...mailTools(realNetwork(false), noAccount)];
  assert.ok(!tools.some((t) => /send|post|publish|approve/.test(t.name)));
});

test("special characters appear as they were approved", () => {
  assert.equal(plainLinkedIn("Hi @[X](urn:li:person:1) #tag a_b*c* {x|y} <z> ~ \\ ok. é"), "Hi \\@\\[X\\]\\(urn:li:person:1\\) \\#tag a\\_b\\*c\\* \\{x\\|y\\} \\<z\\> \\~ \\\\ ok. é");
});

test("an approved post is published once, and a doubt is never repeated", needsLinux, async (t) => {
  const log: { url: string; method: string; body: any; headers: any }[] = [];
  let mode = "";
  let polls = 0;
  const { network } = await pretend(t, ["api.linkedin.com", "graph.instagram.com"], (ask, answer) => {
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
    { ...INSTAGRAM, details: { account: "43", picture: "https://127.0.0.1/b.jpg" } }]) assert.deepEqual((await go(bad, "")).slice(0, 2), ["failed", "invalid"], JSON.stringify(bad).slice(0, 90));
  assert.equal(log.length, before, "refused before any request");

  mode = "";
  assert.deepEqual(await deliver(desk(LINKEDIN, false), network, account, 1), { outcome: "unknown", code: "not_recorded" });
});
