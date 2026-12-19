import assert from "node:assert/strict";
import { test } from "node:test";
import {
  MAX_LABEL, MAX_LINKS, MAX_URL, addLink, cleanLabel, moveLink, parseLink, readLinks,
  removeLink, renameLink, restoreLink, writeLinks,
} from "../links.js";
import { search, sanitize } from "../core.js";

const one = (url = "https://example.org/a", extra = {}) =>
  addLink([], { url, label: "A page", workspace: "build", ...extra }, "id1").links;

test("only absolute https is accepted, and query and fragment are not kept", () => {
  assert.deepEqual(parseLink("  HTTPS://Example.ORG:443/a/../b%20c?token=SECRET#part "), {
    ok: true, url: "https://example.org/b%20c", host: "example.org", dropped: ["query", "fragment"],
  });
  assert.equal(parseLink("https://example.org").url, "https://example.org/");
  assert.equal(parseLink("https://example.test:8443/x").host, "example.test:8443");
  // A look-alike name is shown in the form the browser will really contact.
  assert.equal(parseLink("https://ex\u0430mple.org/").host, "xn--exmple-4nf.org");
});

test("unsafe, malformed and unsupported input is refused with a code, never echoed", () => {
  const cases = {
    "": "empty", "   ": "empty",
    "http://example.org/": "scheme", "javascript:alert(1)": "scheme", "data:text/html,x": "scheme",
    "file:///etc/passwd": "scheme", "chrome://settings": "scheme", "//example.org": "scheme",
    "example.org": "scheme", "https:example.org": "scheme",
    "https://": "malformed", "https:///path": "malformed", "https://exa%00mple.org/": "malformed",
    "https://[::1": "malformed",
    "https://user:pw@example.org/": "credentials", "https://@example.org/": "credentials",
    "https://example.org\\@evil.example/": "characters", "https://exa mple.org/": "characters",
    "https://example.org/a\nb": "characters", "https://example.org/\tb": "characters",
    "https://example.org/\u202Egpj.exe": "characters", "https://exam\u200Bple.org/": "characters",
  };
  for (const [input, error] of Object.entries(cases)) {
    assert.deepEqual(parseLink(input), { ok: false, error }, JSON.stringify(input));
  }
  assert.equal(parseLink(`https://example.org/${"a".repeat(MAX_URL)}`).error, "too-long");
  assert.equal(parseLink(null).error, "malformed");
});

test("labels are bounded, visible text, and markup stays text", () => {
  assert.equal(cleanLabel("  <img src=x onerror=1> "), "<img src=x onerror=1>");
  for (const bad of ["", "  ", "a".repeat(MAX_LABEL + 1), "a\u202Eb", "a\nb", "a\u200Bb", 7]) {
    assert.equal(cleanLabel(bad), null, JSON.stringify(bad));
  }
});

test("duplicates are per workspace and each workspace is bounded", () => {
  const links = one();
  const again = { url: "https://example.org/a?other", label: "B", workspace: "build" };
  assert.deepEqual(addLink(links, again, "id2"), { error: "duplicate" });
  const both = addLink(links, { ...again, workspace: "research" }, "id2").links;
  assert.equal(both.length, 2);
  assert.deepEqual(moveLink(both, { id: "id2", rev: 1, workspace: "build" }), { error: "duplicate" });
  let full = [];
  for (let i = 0; i < MAX_LINKS; i++) {
    full = addLink(full, { url: `https://example.org/${i}`, label: "x", workspace: "build" }, `f${i}`).links;
  }
  assert.deepEqual(addLink(full, { url: "https://example.org/more", label: "x", workspace: "build" }, "m"), { error: "full" });
});

test("a change made from an out-of-date view is refused", () => {
  const links = renameLink(one(), { id: "id1", rev: 1, label: "New" }).links;
  assert.equal(links[0].rev, 2);
  for (const change of [renameLink, moveLink, removeLink]) {
    assert.deepEqual(change(links, { id: "id1", rev: 1, label: "x", workspace: "research" }), { error: "stale" });
    assert.deepEqual(change(links, { id: "gone", rev: 2, label: "x", workspace: "research" }), { error: "stale" });
  }
});

test("remove and undo put the entry back where it was, once", () => {
  const links = addLink(one(), { url: "https://example.org/b", label: "B", workspace: "build" }, "id2").links;
  const { links: without, removed } = removeLink(links, { id: "id1", rev: 1 });
  assert.deepEqual(restoreLink(without, removed).links, links);
  assert.deepEqual(restoreLink(links, removed), { error: "stale" });
  assert.deepEqual(restoreLink(without, null), { error: "stale" });
  const readded = addLink(without, { url: "https://example.org/a", label: "Again", workspace: "build" }, "id3").links;
  assert.deepEqual(restoreLink(readded, removed), { error: "duplicate" });
});

test("corrupt entries are kept untouched and never shown; a corrupt list is not written over", () => {
  const good = writeLinks(one(), [])[0];
  const bad = [
    null, "text", { ...good, id: "" }, { ...good, id: "j", url: "javascript:alert(1)" },
    { ...good, id: "q", url: "https://example.org/a?kept=1" }, { ...good, id: "w", workspace: "other" },
    { ...good }, // a second entry with the same id
  ];
  const read = readLinks([good, ...bad]);
  assert.deepEqual([read.links.length, read.unreadable], [1, bad]);
  assert.deepEqual(writeLinks(read.links, read.unreadable), [good, ...bad]);
  assert.equal("host" in writeLinks(read.links, [])[0], false);
  for (const value of [{}, "x", 3, null]) assert.equal(readLinks(value).broken, true);
  assert.equal(readLinks(undefined).broken, false);
});

test("saved links are searched by name, host and path", () => {
  const links = one("https://docs.example.org/guide", { label: "Binding notes" });
  for (const query of ["binding", "docs.example", "guide build"]) {
    const [result] = search(query, sanitize({}), links);
    assert.deepEqual([result.kind, result.id], ["link", "id1"], query);
    assert.match(result.detail, /^docs\.example\.org · saved in Build · opens a new tab$/);
  }
  assert.deepEqual(search("zebra", sanitize({}), links), []);
});
