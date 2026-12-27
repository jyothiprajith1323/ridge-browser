// Creating and changing one approved event against a pretend calendar. Nothing leaves this computer.
import assert from "node:assert/strict";
import { test } from "node:test";
import { REAL_ACCOUNTS, realNetwork } from "./fetch.ts";
import { needsLinux, pretendServices, type Services, type Trick } from "./pretend.ts";
import { noAccount, type Account } from "./service.ts";
import { deliver, type Approved, type Desk } from "./social.ts";

const account: Account = { token: async () => "pretend-pass-99" };
const DIGEST = "0123456789abcdef".repeat(4);
const ID = `ridge${DIGEST}`;
const TIMES = { calendar: "primary", start: "2027-01-04T10:00:00+05:30", end: "2027-01-04T11:00:00+05:30" };
const NEW: Approved = { id: 5, destination: "calendar", title: "Review", text: "Bring the plan & notes", digest: DIGEST, details: { ...TIMES, place: "Room 1" } };
const old = () => ({ id: "old_20270104T043000Z", etag: '"v0"', status: "confirmed", summary: "Old", description: "Old notes", location: "Room 9", start: { dateTime: "2027-01-04T09:00:00Z", timeZone: "UTC" }, end: { dateTime: "2027-01-04T10:00:00Z", timeZone: "UTC" } });
const CHANGE: Approved = { ...NEW, id: 6, details: { ...NEW.details, change: { id: old().id, etag: '"v0"' } } };

const desk = (post: Approved, still = true): Desk & { log: string[] } => {
  const log: string[] = [];
  return { log, claim: async () => post, still: async () => { log.push("still"); return still; }, finish: async (_id, outcome) => { log.push(outcome); return true; } };
};
async function run(s: Services, post: Approved, trick: (step: string, time: number) => Trick = () => undefined, how: { signal?: AbortSignal; still?: boolean } = {}) {
  s.seen.length = 0;
  s.done.length = 0;
  s.trick = trick;
  const d = desk(post, how.still);
  const { outcome, code } = await deliver(d, s.network, account, post.id, how.signal ? { signal: how.signal } : {});
  assert.equal(d.log.at(-1), outcome, "Ridge was told");
  return [outcome, code];
}

test("an event that cannot appear as approved is refused before any request", async () => {
  const d = (details: object, rest = {}) => ({ ...NEW, ...rest, details: { ...NEW.details, ...details } }) as Approved;
  const bad = [d({ calendar: "other" }), d({ attendees: ["guest@partner.example"] }), d({ start: "2027-01-04" }), d({ start: "2027-01-04T10:00:00" }), d({ start: "2027-02-30T10:00:00Z" }), d({ start: "2027-01-04T24:00:00Z" }),
    d({ end: TIMES.start }), d({ start: "2027-01-05", end: "2027-01-05" }), d({ start: "2027-01-04T10:00:00.5Z" }), d({ start: undefined }), d({ place: 5 }), d({ place: "a\nb" }), d({ place: "x".repeat(1025) }),
    d({}, { title: " " }), d({}, { title: "a\nb" }), d({}, { title: "x".repeat(1025) }), d({}, { text: "x".repeat(8193) }), d({}, { digest: "../x" }),
    d({}, { text: '<a href="https://evil.example">here</a>' }), d({}, { text: "&#x3c;b&#x3e;" }), d({}, { text: "&lt;b" }), d({}, { text: "<!-- x -->" }),
    d({ change: null }), d({ change: { id: "abcde" } }), d({ change: { id: "../../x", etag: '"1"' } }), d({ change: { id: "abcde", etag: '"1"\r\nx: y' } }), d({ change: { id: "abcde", etag: "*" } }), d({ change: { id: "abcde", etag: '"1"', all: true } })];
  // Without a sign-in pass, anything that got past the check would say real_off.
  for (const post of bad) assert.deepEqual(await deliver(desk(post), realNetwork(REAL_ACCOUNTS), noAccount, 5), { outcome: "failed", code: "invalid" }, JSON.stringify(post).slice(0, 300));
  for (const post of [NEW, CHANGE, d({ place: undefined }), d({ start: "2027-01-04", end: "2027-01-06" }), d({}, { text: "a < b && c <3" })]) assert.deepEqual(await deliver(desk(post), realNetwork(REAL_ACCOUNTS), noAccount, 5), { outcome: "failed", code: "real_off" });
});

test("an approved event is made once, with nobody invited", needsLinux, async (t) => {
  const s = await pretendServices(t);
  assert.deepEqual(await run(s, NEW), ["sent", "ok"]);
  assert.deepEqual(s.steps(), ["insert"]);
  const url = new URL(`https://${s.seen[0].url}`);
  assert.deepEqual([url.pathname, url.searchParams.get("sendUpdates")], ["/calendar/v3/calendars/primary/events", "none"]);
  assert.deepEqual(s.seen[0].body, { id: ID, summary: "Review", description: "Bring the plan & notes", location: "Room 1", start: { dateTime: TIMES.start }, end: { dateTime: TIMES.end } });
  assert.match(ID, /^[a-v0-9]{5,1024}$/);

  // The same approval again, whatever let it through: Google refuses the ID, and the event there is the approved one.
  assert.deepEqual(await run(s, NEW), ["sent", "ok"]);
  assert.deepEqual([s.steps(), s.events.size], [["insert", "look"], 1]);
  s.events.get(ID).location = "Elsewhere";
  assert.deepEqual(await run(s, NEW), ["unknown", "doubtful"]);

  s.events.clear();
  assert.deepEqual(await run(s, { ...NEW, details: { calendar: "primary", start: "2027-01-04", end: "2027-01-06" } }), ["sent", "ok"]);
  assert.deepEqual([s.seen[0].body.start, s.seen[0].body.end, "location" in s.seen[0].body], [{ date: "2027-01-04" }, { date: "2027-01-06" }, false]);
});

test("after an unclear answer one look settles it, and only the exact event counts", needsLinux, async (t) => {
  const s = await pretendServices(t);
  const good = { id: ID, status: "confirmed", summary: "Review", description: NEW.text, location: "Room 1", start: { dateTime: "2027-01-04T04:30:00Z" }, end: { dateTime: "2027-01-04T05:30:00Z" } };
  const say = (body: unknown, status = 200): Trick => ({ status, body: typeof body === "string" ? body : JSON.stringify(body) });
  const fresh = async (insert: Trick, look?: Trick) => { s.events.clear(); const got = await run(s, NEW, (step) => (step === "insert" ? insert : look)); assert.deepEqual(s.steps(), ["insert", "look"], "one write, one look"); return got; };

  // It was done and the answer was lost.
  for (const insert of ["lost", say("{"), say({}), say("no", 500)] as Trick[]) assert.deepEqual(await fresh(insert, say(good)), ["sent", "ok"]);
  assert.deepEqual(await fresh("lost"), ["sent", "ok"], "found by itself");
  // It was not done, or nobody can tell. A missing event may still come.
  assert.deepEqual(await fresh("cut"), ["unknown", "doubtful"]);
  for (const look of ["cut", say("{"), say([]), say("", 500), say("", 401), { status: 302, headers: { location: "https://evil.example/" } }] as Trick[]) assert.deepEqual(await fresh("lost", look), ["unknown", "doubtful"]);
  for (const other of [{ id: "ridge0" }, { status: "cancelled" }, { summary: "Review " }, { description: undefined }, { location: "Room 2" }, { start: { dateTime: "2027-01-04T04:31:00Z" } }, { start: { date: "2027-01-04" } },
    { end: undefined }, { attendees: [{ email: "guest@partner.example" }] }]) assert.deepEqual(await fresh("lost", say({ ...good, ...other })), ["unknown", "doubtful"], JSON.stringify(other));

  for (const [status, word] of [[400, "http_error"], [401, "signed_out"], [403, "signed_out"], [404, "not_found"], [429, "http_error"]] as const) {
    assert.deepEqual(await run(s, NEW, () => ({ status })), ["failed", word]);
    assert.deepEqual(s.steps(), ["insert"], "a clear no is not looked at");
  }
});

test("a change needs the approved version of the event", needsLinux, async (t) => {
  const s = await pretendServices(t);
  const fresh = (event: any, post = CHANGE, trick?: (step: string, time: number) => Trick) => { s.events.clear(); s.events.set(old().id, event); return run(s, post, trick); };
  assert.deepEqual(await fresh(old()), ["sent", "ok"]);
  assert.deepEqual(s.steps(), ["look", "patch"]);
  assert.equal(s.seen[1].headers["if-match"], '"v0"');
  assert.ok(s.seen[1].url.includes("sendUpdates=none") && !("attendees" in s.seen[1].body) && !("id" in s.seen[1].body));

  // From a time to whole days: the old time must go, or the event would have both.
  assert.deepEqual(await fresh(old(), { ...CHANGE, details: { ...CHANGE.details, start: "2027-01-04", end: "2027-01-05" } }), ["sent", "ok"]);
  assert.deepEqual(s.events.get(old().id).start, { date: "2027-01-04" });
  assert.deepEqual(await fresh({ ...old(), start: { date: "2027-01-04" }, end: { date: "2027-01-05" } }), ["sent", "ok"]);
  assert.deepEqual(s.events.get(old().id).start, { dateTime: TIMES.start });
  // Without a place in the approval the old one stays. An empty one removes it.
  const placed = (place?: string) => ({ ...CHANGE, details: { ...CHANGE.details, place } });
  assert.deepEqual([await fresh(old(), placed()), s.events.get(old().id).location], [["sent", "ok"], "Room 9"]);
  assert.deepEqual([await fresh(old(), placed("")), s.events.get(old().id).location], [["sent", "ok"], ""]);

  for (const [event, word] of [[{ ...old(), etag: '"v9"' }, "changed"], [{ ...old(), status: "cancelled" }, "changed"], [{ ...old(), attendees: [{ email: "guest@partner.example" }] }, "shared_event"], [{ ...old(), recurrence: ["RRULE:FREQ=DAILY"] }, "shared_event"]] as const) {
    assert.deepEqual(await fresh(event), ["failed", word]);
    assert.deepEqual(s.steps(), ["look"], "nothing was written");
  }
  // Changed between the look and the write: Google's own check catches it.
  assert.deepEqual(await fresh(old(), CHANGE, (step) => { if (step === "patch") s.events.get(old().id).etag = '"v9"'; return undefined; }), ["failed", "changed"]);
  assert.equal(s.events.get(old().id).summary, "Old");

  assert.deepEqual(await fresh(old(), CHANGE, (step) => (step === "patch" ? "lost" : undefined)), ["sent", "ok"]);
  assert.deepEqual(s.steps(), ["look", "patch", "look"]);
  assert.deepEqual(await fresh(old(), CHANGE, (step) => (step === "patch" ? "cut" : undefined)), ["unknown", "doubtful"]);
  for (const trick of ["cut", { status: 404 }, { status: 200, body: "{" }] as Trick[]) { assert.equal((await fresh(old(), CHANGE, () => trick))[0], "failed"); assert.deepEqual(s.steps(), ["look"]); }
});

test("a stop by the owner or by the clock before the write leaves the calendar alone", needsLinux, async (t) => {
  const s = await pretendServices(t);
  for (const post of [NEW, CHANGE]) {
    const reset = () => { s.events.clear(); s.events.set(old().id, old()); };
    reset();
    assert.deepEqual(await run(s, post, undefined, { still: false }), ["failed", "stopped"]);
    assert.deepEqual(s.done.filter((step) => step !== "look"), []);
    // No answer in time: before the write a plain failure, at the write a doubt.
    assert.deepEqual(await run(s, post, (step) => (step === (post === NEW ? "insert" : "patch") ? "slow" : undefined), { signal: AbortSignal.timeout(400) }), ["unknown", "doubtful"]);
  }
  s.events.set(old().id, old());
  assert.deepEqual(await run(s, CHANGE, () => "slow", { signal: AbortSignal.timeout(400) }), ["failed", "timeout"]);
  assert.deepEqual(s.steps(), ["look"]);
});
