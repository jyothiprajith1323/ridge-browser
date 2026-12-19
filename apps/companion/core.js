// Pure data and decisions for the companion. No chrome.* calls, so Node can test it.

export const WORKSPACES = [
  { id: "build", name: "Build" },
  { id: "research", name: "Research" },
];

// Every destination is a bundled page. There is no way to add a URL.
export const PAGES = [
  ["build/overview", "Overview", "What the Build workspace is for, using synthetic notes."],
  ["build/setup", "Local setup", "Compile the broker offline with two Cargo jobs."],
  ["build/testing", "Test guard", "Every expected case must run and pass on each platform."],
  ["research/overview", "Overview", "What the Research workspace collects, all of it made up."],
  ["research/reading", "Reading list", "Specifications to read about approval and binding."],
  ["research/glossary", "Glossary", "Presence, verification, binding and trusted display."],
].map(([ref, title, summary]) => ({
  ref,
  title,
  summary,
  workspace: ref.split("/")[0],
  path: `fixtures/${ref.replace("/", "-")}.html`,
}));

export const MAX_NOTE = 12000;
export const MAX_RECENT = 10;

export const pageFor = (ref) => PAGES.find((p) => p.ref === ref) ?? null;
const isWorkspace = (id) => WORKSPACES.some((w) => w.id === id);

/** The bundled page a document URL shows, or null. `base` is the extension's own root URL. */
export function refFromUrl(url, base) {
  if (typeof url !== "string" || !url.startsWith(base)) return null;
  const path = url.slice(base.length).split(/[?#]/)[0];
  return PAGES.find((p) => p.path === path)?.ref ?? null;
}

/** Turn whatever was stored into a valid state. Anything unknown is dropped. */
export function sanitize(stored) {
  const s = stored && typeof stored === "object" ? stored : {};
  const refs = (v) =>
    Array.isArray(v) ? [...new Set(v.filter((r) => pageFor(r)))] : [];
  const notes = {};
  for (const { id } of WORKSPACES) {
    const note = s.notes?.[id];
    notes[id] = typeof note === "string" ? note.slice(0, MAX_NOTE) : "";
  }
  return {
    selected: isWorkspace(s.selected) ? s.selected : WORKSPACES[0].id,
    open: refs(s.open),
    recent: refs(s.recent).slice(-MAX_RECENT),
    notes,
  };
}

export const withOpen = (state, ref) => ({
  ...state,
  open: state.open.includes(ref) ? state.open : [...state.open, ref],
  recent: state.recent.filter((r) => r !== ref),
});

/** `remember` is true when the person closed it, so that it can be restored. */
export const withClosed = (state, ref, remember) => ({
  ...state,
  open: state.open.filter((r) => r !== ref),
  recent: remember
    ? [...state.recent.filter((r) => r !== ref), ref].slice(-MAX_RECENT)
    : state.recent,
});

/**
 * The tabs Ridge may act on: ones it created (`created` maps tab id to ref) that are showing a
 * bundled page right now (`contexts`), in `windowId` when given.
 */
export function managed(created, contexts, base, windowId) {
  const out = [];
  for (const c of contexts) {
    const ref = refFromUrl(c.documentUrl, base);
    if (!ref || !Object.hasOwn(created, c.tabId)) continue;
    if (windowId !== undefined && c.windowId !== windowId) continue;
    out.push({ id: c.tabId, ref, windowId: c.windowId });
  }
  // Tab ids only grow, so this is the order the tabs were made in. getContexts() has none.
  return out.sort((a, b) => a.id - b.id);
}

/**
 * Open refs that need a tab. A ref is present when a managed tab shows it, or when a tab made
 * for it is still loading, so that running this twice never makes a second tab.
 */
export function missing(state, live, created, loading) {
  const present = new Set(live.map((t) => t.ref));
  for (const id of loading) if (created[id]) present.add(created[id]);
  return state.open.filter((ref) => !present.has(ref));
}

/** Local search over bundled pages and this profile's notes. Nothing leaves the browser. */
export function search(query, state, links = []) {
  const words = String(query).toLowerCase().split(/\s+/).filter(Boolean);
  if (!words.length) return [];
  const match = (text) => words.every((w) => text.toLowerCase().includes(w));
  const results = [];
  // The person's own links come first, so bundled pages cannot crowd them out.
  for (const link of links) {
    const workspace = WORKSPACES.find((w) => w.id === link.workspace).name;
    if (match(`${link.label} ${link.url} ${workspace}`)) {
      results.push({
        kind: "link", id: link.id, title: link.label,
        detail: `${link.host} · saved in ${workspace} · opens a new tab`,
      });
    }
  }
  for (const p of PAGES) {
    const workspace = WORKSPACES.find((w) => w.id === p.workspace).name;
    if (match(`${p.title} ${p.summary} ${workspace}`)) {
      results.push({ kind: "page", ref: p.ref, title: p.title, detail: `${workspace} · ${p.summary}` });
    }
  }
  for (const w of WORKSPACES) {
    if (match(`${w.name} workspace`)) {
      results.push({ kind: "workspace", workspace: w.id, title: `${w.name} workspace`, detail: "Switch workspace" });
    }
    for (const line of state.notes[w.id].split("\n")) {
      if (line.trim() && match(line)) {
        results.push({ kind: "note", workspace: w.id, title: line.trim().slice(0, 80), detail: `Note in ${w.name}` });
      }
    }
  }
  return results.slice(0, 12);
}
