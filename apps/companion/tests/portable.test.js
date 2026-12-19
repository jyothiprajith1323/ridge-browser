import assert from "node:assert/strict";
import { test } from "node:test";
import { MAX_LINKS, addLink } from "../links.js";
import {
  MAX_BYTES, checkImport, exportData, fingerprint, mergeImport, planImport, readFile,
} from "../portable.js";

let n = 0;
const id = () => `id${++n}`;
const add = (links, url, label, workspace = "build") => addLink(links, { url, label, workspace }, id()).links;
const bytes = (value) => new TextEncoder().encode(typeof value === "string" ? value : JSON.stringify(value));
const file = (build = [], research = []) => ({ format: "ridge-reading-list", version: 1, workspaces: { build, research } });
const entry = (path, label = path) => ({ label, url: `https://docs.example.org/${path}` });
const merge = (links, data) => mergeImport(links, data, fingerprint(planImport(links, data)), id);

test("an export holds names and addresses by workspace and nothing else", () => {
  let links = add([], "https://docs.example.org/a?secret=1", "A");
  links = add(links, "https://docs.example.org/b", "B", "research");
  const data = exportData(links.map((l) => ({ ...l, extra: "no", rev: 9 })));
  assert.deepEqual(data, file([entry("a", "A")], [entry("b", "B")]));
  assert.doesNotMatch(JSON.stringify(data), /secret|"id"|"rev"|host|extra|notes|selected|tab/);
});

test("a round trip rebuilds the same list, and importing it again adds nothing", () => {
  const data = file([entry("a"), entry("b")], [entry("a")]);
  const first = merge([], data);
  assert.equal(first.added, 3);
  assert.deepEqual(exportData(first.links), data);
  const again = planImport(first.links, data);
  assert.deepEqual([again.add.length, again.duplicates, again.conflicts.length], [0, 3, 0]);
});

test("an existing entry is never overwritten, and repeats inside a file count once", () => {
  const links = add([], "https://docs.example.org/a", "Mine");
  const data = file([entry("a", "Theirs"), entry("c"), entry("c"), entry("c", "Other")]);
  const plan = planImport(links, data);
  assert.deepEqual([plan.add.length, plan.duplicates, plan.conflicts.map((c) => c.kept)], [1, 1, ["Mine", "c"]]);
  assert.equal(merge(links, data).links[0].label, "Mine");
});

test("anything unexpected refuses the whole file, without quoting it", () => {
  const good = file([entry("ok")]);
  const cases = [
    ["not json", "json"], ["[]", "format"], ['{"format":"other"}', "format"],
    [{ ...good, version: 2 }, "version"], [{ ...good, version: "1" }, "version"],
    [{ ...good, notes: "x" }, "fields"], [{ ...good, workspaces: { build: [] } }, "fields"],
    [{ ...good, workspaces: { build: [], research: [], other: [] } }, "fields"],
    [file([{ ...entry("a"), id: "1" }]), "fields"], [file([{ label: "a" }]), "fields"], [file("x"), "fields"],
    ['{"format":"ridge-reading-list","version":1,"workspaces":{"build":[],"research":[]},"__proto__":{}}', "fields"],
    [file([entry("fine"), { label: "x", url: "javascript:alert(1)" }]), "entry"],
    [file([{ label: "x", url: "http://docs.example.org/" }]), "entry"],
    [file([{ label: "x", url: "https://user:pw@docs.example.org/" }]), "entry"],
    [file([{ label: "x", url: "https://docs.example.org/a?q=1" }]), "entry"],
    [file([{ label: "x", url: "https://DOCS.example.org/a" }]), "entry"],
    [file([entry("a", "evil\u202Egpj.exe")]), "entry"], [file([entry("a", " padded ")]), "entry"],
    [file([entry("a", 7)]), "entry"],
    [file([...Array(MAX_LINKS + 1)].map((_, i) => entry(`p${i}`))), "count"],
  ];
  for (const [value, error] of cases) {
    assert.deepEqual(readFile(bytes(value)), { error }, typeof value === "string" ? value : JSON.stringify(value).slice(0, 90));
  }
  assert.deepEqual(readFile(new Uint8Array([0x7b, 0xff, 0x7d])), { error: "encoding" });
  assert.deepEqual(readFile(new Uint8Array(MAX_BYTES + 1)), { error: "too-big" });
  assert.deepEqual(checkImport(null), { error: "format" });
});

test("a merge is refused when the preview is out of date or a workspace would overflow", () => {
  const data = file([entry("a")]);
  const expected = fingerprint(planImport([], data));
  const changed = add([], "https://docs.example.org/a", "Added meanwhile");
  assert.deepEqual(mergeImport(changed, data, expected, id), { error: "stale-preview" });
  assert.deepEqual(mergeImport([], data, "", id), { error: "stale-preview" });
  // A change that does not alter the outcome does not spoil the preview.
  assert.equal(mergeImport(add([], "https://other.example.org/", "x"), data, expected, id).added, 1);
  let full = [];
  for (let i = 0; i < MAX_LINKS; i++) full = add(full, `https://full.example.org/${i}`, "x");
  assert.equal(planImport(full, data).full, true);
  assert.deepEqual(merge(full, data), { error: "full" });
});
