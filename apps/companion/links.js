// The personal reading list: validation and pure changes to it. No chrome.* calls.
// Errors are short codes. A submitted value is never put into an error or a log.
import { WORKSPACES } from "./core.js";

export const MAX_LINKS = 100; // per workspace
export const MAX_LABEL = 80;
export const MAX_URL = 2048;

export const MESSAGES = {
  empty: "Enter a link.",
  "too-long": "That link is too long.",
  characters: "A link cannot contain spaces, backslashes or control characters.",
  scheme: "Only links that start with https:// can be saved.",
  malformed: "That is not a valid link.",
  credentials: "Links with a user name or password are not saved.",
  label: "Give it a name of up to 80 characters, without control characters.",
  workspace: "Choose a workspace.",
  duplicate: "That link is already in this workspace.",
  full: "This workspace is full. Remove a link first.",
  stale: "That link was changed or removed elsewhere. The list is up to date now.",
  unreadable: "The saved list cannot be read, so nothing will be changed.",
  storage: "Could not save. Nothing was changed.",
  outdated: "An older background script is still running. Close the browser and start the preview again.",
};

// Controls, invisible characters and direction overrides, which can disguise a name.
const HIDDEN = /[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/u;
const isWorkspace = (id) => WORKSPACES.some((w) => w.id === id);

/**
 * What would be stored for `input`: `{ ok, url, host, dropped }` or `{ ok: false, error }`.
 * `url` has no query and no fragment. `host` is the ASCII (punycode) form the browser will use.
 */
export function parseLink(input) {
  const fail = (error) => ({ ok: false, error });
  if (typeof input !== "string") return fail("malformed");
  const text = input.replace(/^ +| +$/g, "");
  if (!text) return fail("empty");
  if (text.length > MAX_URL) return fail("too-long");
  // The URL parser silently repairs these, so they are refused before it sees them.
  if (HIDDEN.test(text) || /[\s\\]/.test(text)) return fail("characters");
  if (!/^https:\/\//i.test(text)) return fail("scheme");
  const authority = text.slice(8).split(/[/?#]/)[0];
  if (!authority) return fail("malformed");
  if (authority.includes("@")) return fail("credentials");
  let parsed;
  try {
    parsed = new URL(text);
  } catch {
    return fail("malformed");
  }
  if (parsed.protocol !== "https:" || !parsed.hostname) return fail("malformed");
  if (parsed.username || parsed.password) return fail("credentials");
  const url = `https://${parsed.host}${parsed.pathname}`;
  if (url.length > MAX_URL) return fail("too-long");
  const dropped = [text.includes("?") && "query", text.includes("#") && "fragment"].filter(Boolean);
  return { ok: true, url, host: parsed.host, dropped };
}

export function cleanLabel(label) {
  if (typeof label !== "string") return null;
  const text = label.trim();
  return text && text.length <= MAX_LABEL && !HIDDEN.test(text) ? text : null;
}

/** A stored entry, or null. A stored address must already be exactly what would be stored now. */
function readEntry(entry) {
  if (!entry || typeof entry !== "object") return null;
  const { id, rev, workspace, label, url } = entry;
  const parsed = parseLink(url);
  if (typeof id !== "string" || !id || !Number.isInteger(rev) || !isWorkspace(workspace)) return null;
  if (cleanLabel(label) !== label || !parsed.ok || parsed.url !== url) return null;
  return { id, rev, workspace, label, url, host: parsed.host };
}

/**
 * Split the stored value into usable links and entries that cannot be read. Unreadable entries
 * are kept and written back untouched. `broken` means the whole value is unusable.
 */
export function readLinks(stored) {
  if (stored === undefined) return { links: [], unreadable: [], broken: false };
  if (!Array.isArray(stored)) return { links: [], unreadable: [], broken: true };
  const links = [];
  const unreadable = [];
  const ids = new Set();
  for (const raw of stored) {
    const entry = readEntry(raw);
    if (entry && !ids.has(entry.id)) {
      ids.add(entry.id);
      links.push(entry);
    } else {
      unreadable.push(raw);
    }
  }
  return { links, unreadable, broken: false };
}

/** The form written to storage. `host` is derived, so it is not stored. */
export const writeLinks = (links, unreadable) => [
  ...links.map(({ id, rev, workspace, label, url }) => ({ id, rev, workspace, label, url })),
  ...unreadable,
];

const room = (links, workspace, url, exceptId) => {
  const there = links.filter((l) => l.workspace === workspace && l.id !== exceptId);
  if (there.some((l) => l.url === url)) return "duplicate";
  return there.length >= MAX_LINKS ? "full" : null;
};

/** Each change returns `{ links }` or `{ error }` and leaves its input alone. */
export function addLink(links, { url, label, workspace }, id) {
  const parsed = parseLink(url);
  if (!parsed.ok) return { error: parsed.error };
  const name = cleanLabel(label);
  if (!name) return { error: "label" };
  if (!isWorkspace(workspace)) return { error: "workspace" };
  const error = room(links, workspace, parsed.url);
  if (error) return { error };
  return { links: [...links, { id, rev: 1, workspace, label: name, url: parsed.url, host: parsed.host }] };
}

/** The entry a view is acting on, only if it has not changed since the view drew it. */
const current = (links, id, rev) => links.find((l) => l.id === id && l.rev === rev);

export function renameLink(links, { id, rev, label }) {
  const link = current(links, id, rev);
  if (!link) return { error: "stale" };
  const name = cleanLabel(label);
  if (!name) return { error: "label" };
  return { links: links.map((l) => (l === link ? { ...l, label: name, rev: rev + 1 } : l)) };
}

export function moveLink(links, { id, rev, workspace }) {
  const link = current(links, id, rev);
  if (!link) return { error: "stale" };
  if (!isWorkspace(workspace) || workspace === link.workspace) return { error: "workspace" };
  const error = room(links, workspace, link.url, id);
  if (error) return { error };
  return { links: links.map((l) => (l === link ? { ...l, workspace, rev: rev + 1 } : l)) };
}

export function removeLink(links, { id, rev }) {
  const link = current(links, id, rev);
  if (!link) return { error: "stale" };
  return { links: links.filter((l) => l !== link), removed: { link, index: links.indexOf(link) } };
}

export function restoreLink(links, removed) {
  const entry = readEntry(removed?.link);
  if (!entry || links.some((l) => l.id === entry.id)) return { error: "stale" };
  const error = room(links, entry.workspace, entry.url);
  if (error) return { error };
  const next = [...links];
  next.splice(Math.min(Math.max(removed.index, 0), next.length), 0, entry);
  return { links: next };
}
