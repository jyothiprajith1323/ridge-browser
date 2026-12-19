import assert from "node:assert/strict";
import { test } from "node:test";
import {
  MAX_NOTE, MAX_RECENT, PAGES, WORKSPACES, managed, missing, refFromUrl, sanitize, search,
  withClosed, withOpen,
} from "../core.js";

const BASE = "chrome-extension://abc/";
const url = (ref) => BASE + PAGES.find((p) => p.ref === ref).path;
const context = (tabId, documentUrl, windowId = 1) => ({ tabId, documentUrl, windowId });

test("two workspaces with their own pages, and duplicate titles stay distinct", () => {
  assert.deepEqual(WORKSPACES.map((w) => w.id), ["build", "research"]);
  assert.equal(new Set(PAGES.map((p) => p.ref)).size, PAGES.length);
  const overviews = PAGES.filter((p) => p.title === "Overview");
  assert.deepEqual(overviews.map((p) => p.ref), ["build/overview", "research/overview"]);
});

test("only bundled pages are recognised", () => {
  assert.equal(refFromUrl(url("build/setup"), BASE), "build/setup");
  assert.equal(refFromUrl(`${url("build/setup")}?x#y`, BASE), "build/setup");
  for (const other of [
    "https://example.org/fixtures/build-setup.html",
    "chrome-extension://other/fixtures/build-setup.html",
    `${BASE}newtab.html`, `${BASE}fixtures/nope.html`, "about:blank", undefined,
  ]) {
    assert.equal(refFromUrl(other, BASE), null, String(other));
  }
});

test("stored state is cleaned: unknown, duplicate and oversized values are dropped", () => {
  const state = sanitize({
    selected: "elsewhere",
    open: ["build/setup", "build/setup", "https://example.org/", 7],
    recent: [...Array(30)].map(() => "build/testing"),
    notes: { build: "x".repeat(MAX_NOTE + 5), research: 9, extra: "y" },
  });
  assert.equal(state.selected, "build");
  assert.deepEqual(state.open, ["build/setup"]);
  assert.equal(state.recent.length, 1);
  assert.equal(state.notes.build.length, MAX_NOTE);
  assert.deepEqual(Object.keys(state.notes), ["build", "research"]);
  assert.equal(state.notes.research, "");
  assert.deepEqual(sanitize(null), sanitize("garbage"));
});

test("opening and closing keep one reference and a bounded recent list", () => {
  let state = sanitize({});
  state = withOpen(withOpen(state, "build/setup"), "build/setup");
  assert.deepEqual(state.open, ["build/setup"]);
  state = withClosed(state, "build/setup", true);
  assert.deepEqual([state.open, state.recent], [[], ["build/setup"]]);
  state = withOpen(state, "build/setup");
  assert.deepEqual(state.recent, []);
  assert.deepEqual(withClosed(state, "build/setup", false).recent, []);
  for (const p of [...PAGES, ...PAGES]) state = withClosed(state, p.ref, true);
  assert.ok(state.recent.length <= MAX_RECENT);
});

test("a tab is ours only if we made it and it shows a bundled page now", () => {
  const created = { 1: "build/setup", 2: "build/testing", 4: "research/reading", 9: "build/overview" };
  const contexts = [
    context(1, url("build/setup")),
    context(2, `${BASE}newtab.html`), // navigated away from the page
    context(3, url("build/overview")), // same page, but not made by Ridge
    context(4, url("research/reading"), 2), // another window
  ];
  assert.deepEqual(managed(created, contexts, BASE).map((t) => t.id), [1, 4]);
  assert.deepEqual(managed(created, contexts, BASE, 1).map((t) => t.id), [1]);
  // Tab 9 is a stale id: it has no page, so nothing may be done to it.
});

test("restoring never duplicates, including while a tab is still loading", () => {
  const state = sanitize({ open: ["build/setup", "build/testing", "research/reading"] });
  const created = { 1: "build/setup", 2: "build/testing" };
  const live = [{ id: 1, ref: "build/setup" }];
  assert.deepEqual(missing(state, live, created, [2]), ["research/reading"]);
  assert.deepEqual(missing(state, live, created, []), ["build/testing", "research/reading"]);
});

test("search is local, matches pages, workspaces and notes, and needs every word", () => {
  const state = sanitize({ notes: { research: "compare binding digests\nsecond line" } });
  assert.deepEqual(search("", state), []);
  assert.deepEqual(search("overview build", state).map((r) => r.ref), ["build/overview"]);
  assert.equal(search("digests", state)[0].kind, "note");
  assert.equal(search("research workspace", state).at(-1).kind, "workspace");
  assert.deepEqual(search("overview zebra", state), []);
  assert.ok(search("e", state).length <= 12);
});
