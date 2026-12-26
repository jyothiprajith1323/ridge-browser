// The only code that touches tabs. It acts solely on tabs it created that are showing a bundled
// page, and it never reads the URL or title of anything else: it has no "tabs" permission.
import {
  PAGES, managed, missing, pageFor, sanitize, withClosed, withOpen, MAX_NOTE, WORKSPACES,
} from "./core.js";
import { addLink, moveLink, readLinks, removeLink, renameLink, restoreLink, writeLinks } from "./links.js";
import { mergeImport } from "./portable.js";

const base = chrome.runtime.getURL("");

// One operation at a time, so that rapid input cannot interleave reads and writes.
let tail = Promise.resolve();
const serial = (task) => {
  const next = tail.then(task);
  tail = next.catch(() => console.error("Ridge: an operation failed"));
  return next;
};

const loadState = async () => sanitize((await chrome.storage.local.get("state")).state);
const saveState = (state) => chrome.storage.local.set({ state });
// Session storage outlives the service worker but not the browser, like tab ids.
const session = async (key, fallback) =>
  (await chrome.storage.session.get(key))[key] ?? fallback;
const createdTabs = () => session("created", {});
const saveCreated = (created) => chrome.storage.session.set({ created });
const changed = async () =>
  chrome.storage.session.set({ revision: (await session("revision", 0)) + 1 });

const contexts = () => chrome.runtime.getContexts({ contextTypes: ["TAB"] });
const tabOrNull = (id) => chrome.tabs.get(id).catch(() => null);

async function live(windowId) {
  return managed(await createdTabs(), await contexts(), base, windowId);
}

/** Forget tabs that are gone. Note which of ours left the bundled pages. */
async function reconcile() {
  let state = await loadState();
  const before = JSON.stringify(state);
  const created = await createdTabs();
  const shown = managed(created, await contexts(), base);
  const showing = new Map(shown.map((t) => [t.id, t.ref]));
  for (const [key, ref] of Object.entries(created)) {
    const id = Number(key);
    const tab = await tabOrNull(id);
    if (showing.has(id)) {
      const now = showing.get(id);
      if (ref && ref !== now) state = withClosed(state, ref, false);
      created[key] = now;
      state = withOpen(state, now);
    } else if (!tab) {
      delete created[key];
    } else if (tab.status === "complete" && ref) {
      // Navigated elsewhere. The tab is left alone and is no longer Ridge's while it is away.
      state = withClosed(state, ref, false);
      created[key] = "";
    }
  }
  await saveCreated(created);
  // Every tab load comes through here. Writing back an unchanged state could only undo a newer one.
  if (JSON.stringify(state) !== before) await saveState(state);
}

/** Show `ref`: focus its tab if it has one in this window, otherwise make exactly one. */
async function open(ref, windowId, reuseTabId) {
  const page = pageFor(ref);
  if (!page) return;
  // Record the intent first, so that an interruption is repaired by the next restore.
  await saveState(withOpen(await loadState(), ref));
  const existing = (await live(windowId)).find((t) => t.ref === ref);
  if (existing) {
    await chrome.tabs.update(existing.id, { active: true });
    return;
  }
  const url = chrome.runtime.getURL(page.path);
  const tab = reuseTabId
    ? await chrome.tabs.update(reuseTabId, { url })
    : await chrome.tabs.create({ windowId, url });
  const created = await createdTabs();
  created[tab.id] = ref;
  await saveCreated(created);
}

/** After a browser start, make the tabs that were open, once each. */
async function restoreSession() {
  if (await session("restored", false)) return;
  const window = await chrome.windows.getLastFocused().catch(() => null);
  if (!window) return;
  const created = await createdTabs();
  const loading = [];
  for (const id of Object.keys(created).map(Number)) {
    if ((await tabOrNull(id))?.status === "loading") loading.push(id);
  }
  for (const ref of missing(await loadState(), await live(), created, loading)) {
    const tab = await chrome.tabs.create({ windowId: window.id, url: chrome.runtime.getURL(pageFor(ref).path), active: false });
    const now = await createdTabs();
    now[tab.id] = ref;
    await saveCreated(now);
  }
  // Show the Ridge page in a tab of its own. No existing tab is rewritten.
  await chrome.tabs.create({ windowId: window.id, url: chrome.runtime.getURL("newtab.html"), active: true });
  await chrome.storage.session.set({ restored: true });
}

// The reading list has its own storage key, so it never disturbs what 0.8 stored.
const loadLinks = async () => readLinks((await chrome.storage.local.get("links")).links);
const undoable = () => session("removed", null);

/** Read, change and write in one queued step. Nothing is written when the change is refused. */
async function editLinks(change) {
  const { links, unreadable, broken } = await loadLinks();
  if (broken) return { error: "unreadable" };
  const result = change(links);
  if (result.error) return { error: result.error };
  try {
    await chrome.storage.local.set({ links: writeLinks(result.links, unreadable) });
  } catch {
    return { error: "storage" };
  }
  return result;
}

async function view(windowId) {
  const state = await loadState();
  const [active] = await chrome.tabs.query({ active: true, windowId });
  const tabs = (await live(windowId)).map((t) => ({
    ...t,
    title: pageFor(t.ref).title,
    workspace: pageFor(t.ref).workspace,
    active: t.id === active?.id,
  }));
  const { links, unreadable, broken } = await loadLinks();
  const removed = await undoable();
  return {
    state, tabs, links, broken,
    unreadable: unreadable.length,
    removed: removed ? { label: removed.link.label } : null,
  };
}

/** A tab id from the page is only a request. It must still be ours, here and now. */
const ours = async (tabId, windowId) => (await live(windowId)).find((t) => t.id === tabId);

const only = ({ error }) => ({ error });

// There is deliberately no message that opens an address. Pages open a saved link themselves.
const actions = {
  addLink: async ({ url, label, workspace }) =>
    only(await editLinks((links) => addLink(links, { url, label, workspace }, crypto.randomUUID()))),
  renameLink: async (message) => only(await editLinks((links) => renameLink(links, message))),
  moveLink: async (message) => only(await editLinks((links) => moveLink(links, message))),
  importLinks: async ({ data, expected }) => {
    // Checked and planned again here, against the list as it is now. One write, or none.
    const result = await editLinks((links) => mergeImport(links, data, expected, () => crypto.randomUUID()));
    return result.error ? only(result) : { added: result.added };
  },
  removeLink: async (message) => {
    const result = await editLinks((links) => removeLink(links, message));
    // Undo lasts until the browser closes, so that removed addresses are not kept on disk.
    if (!result.error) await chrome.storage.session.set({ removed: result.removed });
    return only(result);
  },
  undoRemove: async () => {
    const removed = await undoable();
    const result = await editLinks((links) => restoreLink(links, removed));
    if (!result.error) await chrome.storage.session.remove("removed");
    return only(result);
  },
  view: ({ windowId }) => view(windowId),
  open: ({ ref, windowId, reuse }, sender) =>
    open(ref, windowId, reuse ? sender.tab?.id : undefined),
  select: async ({ tabId, windowId }) => {
    if (await ours(tabId, windowId)) await chrome.tabs.update(tabId, { active: true });
  },
  close: async ({ tabId, windowId }) => {
    if (await ours(tabId, windowId)) await chrome.tabs.remove(tabId);
  },
  newTab: ({ windowId }) => chrome.tabs.create({ windowId }),
  restore: async ({ windowId }) => {
    const state = await loadState();
    const ref = state.recent.findLast((r) => pageFor(r).workspace === state.selected);
    if (ref) await open(ref, windowId);
  },
  workspace: async ({ id, windowId, focus }) => {
    if (!WORKSPACES.some((w) => w.id === id)) return;
    await saveState({ ...(await loadState()), selected: id });
    // Chromium cannot hide tabs, so switching filters the lists. From the sidebar it also focuses
    // a tab of the workspace, if there is one. Nothing is closed.
    if (focus !== true) return;
    const tab = (await live(windowId)).filter((t) => pageFor(t.ref).workspace === id).pop();
    if (tab) await chrome.tabs.update(tab.id, { active: true });
  },
  note: async ({ id, text }) => {
    const state = await loadState();
    if (!Object.hasOwn(state.notes, id) || typeof text !== "string") return;
    state.notes[id] = text.slice(0, MAX_NOTE);
    await saveState(state);
  },
};

chrome.runtime.onMessage.addListener((message, sender, reply) => {
  // Only this extension's own pages. Web pages cannot reach here, other extensions are refused.
  if (sender.id !== chrome.runtime.id || !Object.hasOwn(actions, message?.type)) return false;
  serial(async () => {
    const result = await actions[message.type](message, sender);
    if (message.type !== "view") await changed();
    return result;
  }).then(
    (result) => reply({ ok: true, result: result ?? null }),
    () => reply({ ok: false }),
  );
  return true;
});

chrome.tabs.onRemoved.addListener((tabId, info) => {
  serial(async () => {
    const created = await createdTabs();
    if (!Object.hasOwn(created, tabId)) return;
    const ref = created[tabId];
    delete created[tabId];
    await saveCreated(created);
    // A closing window is a shutdown: keep the reference so that relaunch restores it.
    if (ref && !info.isWindowClosing) await saveState(withClosed(await loadState(), ref, true));
    await changed();
  });
});
chrome.tabs.onUpdated.addListener((_id, info) => {
  if (info.status === "complete") serial(async () => { await reconcile(); await changed(); });
});
chrome.tabs.onActivated.addListener(() => serial(changed));

// Opening needs a user gesture, so it must happen directly in the event, not queued.
chrome.commands.onCommand.addListener((command, tab) => {
  if (command === "open-sidebar" && tab) {
    chrome.sidePanel.open({ windowId: tab.windowId }).catch(console.error);
  }
});
chrome.sidePanel.setPanelBehavior({ openPanelOnActionClick: true }).catch(console.error);
// The listeners make the worker start with the browser. Restoring runs once per browser session.
chrome.runtime.onStartup.addListener(() => serial(restoreSession));
chrome.runtime.onInstalled.addListener(() => serial(restoreSession));
serial(restoreSession);
