// Moving the reading list in and out as a file. Pure: no chrome.* calls, no network.
// An imported file is untrusted. It is taken whole or refused whole, and it can only add.
import { WORKSPACES } from "./core.js";
import { MAX_LINKS, addLink, cleanLabel, parseLink } from "./links.js";

export const FORMAT = "ridge-reading-list";
export const VERSION = 1;
// 200 entries of the longest allowed address fit comfortably.
export const MAX_BYTES = 1024 * 1024;

export const IMPORT_MESSAGES = {
  "too-big": "That file is larger than 1 MB, so it was not read.",
  encoding: "That file is not UTF-8 text.",
  json: "That file is not valid JSON.",
  format: "That is not a Ridge reading-list file.",
  version: "That file was made by a different version of the format.",
  fields: "That file has missing or unexpected fields.",
  entry: "That file has a name or address that cannot be saved.",
  count: "That file has too many links for a workspace.",
  full: "Adding these would pass 100 links in a workspace. Nothing was added.",
  "stale-preview": "The list changed since this preview. Check the new preview, then confirm again.",
};

const isObject = (v) => v !== null && typeof v === "object" && !Array.isArray(v);
const hasExactly = (v, keys) =>
  isObject(v) && Object.keys(v).length === keys.length && keys.every((k) => Object.hasOwn(v, k));

/** The file's contents: workspace, name and address. Nothing else leaves. */
export function exportData(links) {
  const workspaces = {};
  for (const { id } of WORKSPACES) {
    workspaces[id] = links.filter((l) => l.workspace === id).map(({ label, url }) => ({ label, url }));
  }
  return { format: FORMAT, version: VERSION, workspaces };
}

/** Check parsed file data. Returns `{ data }` or `{ error }`; an error never quotes the file. */
export function checkImport(value) {
  if (!isObject(value) || value.format !== FORMAT) return { error: "format" };
  if (value.version !== VERSION) return { error: "version" };
  if (!hasExactly(value, ["format", "version", "workspaces"])) return { error: "fields" };
  const ids = WORKSPACES.map((w) => w.id);
  if (!hasExactly(value.workspaces, ids)) return { error: "fields" };
  for (const id of ids) {
    const entries = value.workspaces[id];
    if (!Array.isArray(entries)) return { error: "fields" };
    if (entries.length > MAX_LINKS) return { error: "count" };
    for (const entry of entries) {
      if (!hasExactly(entry, ["label", "url"])) return { error: "fields" };
      const parsed = parseLink(entry.url);
      // The address must already be exactly what would be stored: nothing is quietly rewritten.
      if (cleanLabel(entry.label) !== entry.label || !parsed.ok || parsed.url !== entry.url) {
        return { error: "entry" };
      }
    }
  }
  return { data: value };
}

export function readFile(bytes) {
  if (bytes.byteLength > MAX_BYTES) return { error: "too-big" };
  let text;
  try {
    text = new TextDecoder("utf-8", { fatal: true }).decode(bytes);
  } catch {
    return { error: "encoding" };
  }
  let value;
  try {
    value = JSON.parse(text);
  } catch {
    return { error: "json" };
  }
  return checkImport(value);
}

/**
 * What merging `data` into `links` would do. An address already in a workspace is never changed:
 * it counts as a duplicate, or as a conflict when the file gives it another name.
 */
export function planImport(links, data) {
  const plan = { add: [], conflicts: [], duplicates: 0, full: false };
  for (const { id } of WORKSPACES) {
    const names = new Map(links.filter((l) => l.workspace === id).map((l) => [l.url, l.label]));
    for (const { label, url } of data.workspaces[id]) {
      if (!names.has(url)) {
        names.set(url, label);
        plan.add.push({ workspace: id, label, url, host: parseLink(url).host });
      } else if (names.get(url) === label) {
        plan.duplicates += 1;
      } else {
        plan.conflicts.push({ workspace: id, url, kept: names.get(url), offered: label });
      }
    }
    if (names.size > MAX_LINKS) plan.full = true;
  }
  return plan;
}

/** Two previews with the same fingerprint show the person the same outcome. */
export const fingerprint = (plan) => JSON.stringify(plan);

/**
 * Apply a previewed import to the current list, all of it or none. `expected` is the
 * fingerprint of the preview the person confirmed.
 */
export function mergeImport(links, value, expected, newId) {
  const checked = checkImport(value);
  if (checked.error) return { error: checked.error };
  const plan = planImport(links, checked.data);
  if (fingerprint(plan) !== expected) return { error: "stale-preview" };
  if (plan.full) return { error: "full" };
  let next = links;
  for (const entry of plan.add) {
    const result = addLink(next, entry, newId());
    if (result.error) return { error: result.error };
    next = result.links;
  }
  return { links: next, added: plan.add.length };
}
