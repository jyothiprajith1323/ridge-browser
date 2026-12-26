// The service worker against a small stand-in for the extension API. Synthetic data only.
import assert from "node:assert/strict";
import { test } from "node:test";

const listeners = {};
const event = (name) => ({ addListener: (f) => { listeners[name] = f; } });
const area = () => {
  const data = {};
  return {
    data, writes: [],
    async get(key) { return key in data ? { [key]: structuredClone(data[key]) } : {}; },
    async set(values) { this.writes.push(...Object.keys(values)); Object.assign(data, structuredClone(values)); },
    async remove(key) { delete data[key]; },
  };
};
const local = area();
const session = area();
session.data.restored = true; // the start-up restore has already run
let contexts = async () => [];

globalThis.chrome = {
  runtime: {
    id: "ridge", getURL: (path) => `chrome-extension://ridge/${path}`, getContexts: () => contexts(),
    onMessage: event("message"), onStartup: event("startup"), onInstalled: event("installed"),
  },
  storage: { local, session },
  tabs: {
    get: async (id) => ({ id, status: "complete" }),
    onRemoved: event("removed"), onUpdated: event("updated"), onActivated: event("activated"),
  },
  commands: { onCommand: event("command") },
  sidePanel: { setPanelBehavior: async () => {} },
};
await import("../background.js");

const STATE = {
  selected: "build", open: ["build/setup"], recent: ["build/testing"],
  notes: { build: "synthetic note", research: "" },
};
/** A tab finished loading; resolves once the worker has dealt with it. */
const loaded = async () => {
  const before = session.data.revision ?? 0;
  listeners.updated(1, { status: "complete" });
  while ((session.data.revision ?? 0) === before) await new Promise((r) => setImmediate(r));
};

test("a tab load that changes nothing does not write the saved state back", async () => {
  // Stored while the worker is between reading the state and finishing, as a check that seeds does.
  contexts = async () => { await local.set({ state: STATE }); return []; };
  local.writes.length = 0;
  await loaded();
  assert.deepEqual(local.data.state, STATE);
  assert.deepEqual(local.writes, ["state"], "only the seed was written");
});

test("a tab that left the bundled pages is still saved as closed", async () => {
  contexts = async () => [];
  local.data.state = structuredClone(STATE);
  session.data.created = { 7: "build/setup" };
  await loaded();
  assert.deepEqual(local.data.state.open, []);
  assert.equal(session.data.created[7], "");
});
