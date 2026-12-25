// The permission and packaging audit. Anything new must be argued for here first.
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { PAGES } from "../core.js";

const root = fileURLToPath(new URL("..", import.meta.url));
const read = (name) => readFileSync(root + name, "utf8");
const manifest = JSON.parse(read("manifest.json"));
const scripts = ["background.js", "core.js", "ui.js", "panel.js", "newtab.js"];
const htmlFiles = ["panel.html", "newtab.html", ...PAGES.map((p) => p.path)];

test("exactly two permissions and no other capability", () => {
  assert.deepEqual(manifest.permissions, ["storage", "sidePanel"]);
  assert.deepEqual(Object.keys(manifest).sort(), [
    "action", "background", "chrome_url_overrides", "commands", "content_security_policy",
    "description", "manifest_version", "minimum_chrome_version", "name", "permissions",
    "side_panel", "version",
  ]);
  assert.deepEqual(Object.keys(manifest.commands), ["open-sidebar"]);
  assert.match(manifest.content_security_policy.extension_pages, /connect-src 'none'/);
});

test("no script reaches the network, cookies, history or other pages", () => {
  const banned = [
    /\bfetch\s*\(/, /XMLHttpRequest/, /WebSocket/, /sendBeacon/, /EventSource/, /\beval\s*\(/,
    /innerHTML/, /chrome\.(history|cookies|scripting|sessions|debugger|webRequest|downloads|bookmarks)\b/,
    /nativeMessaging|connectNative|sendNativeMessage/, /onMessageExternal|onConnectExternal/,
    // Without the "tabs" permission these would be empty anyway. They are not even asked for.
    /tab\.(url|pendingUrl|favIconUrl)\b/, /https?:\/\/(?!www\.w3\.org\/2000\/svg)/,
  ];
  for (const name of scripts) {
    for (const pattern of banned) assert.doesNotMatch(read(name), pattern, `${name} ${pattern}`);
  }
});

test("pages load only bundled files, have no forms or frames, and match the search index", () => {
  for (const name of htmlFiles) {
    const html = read(name);
    assert.doesNotMatch(html, /https?:|<iframe|<form|<object|<embed|type="url"/i, name);
    assert.match(html, /<html lang="en">/, name);
  }
  for (const p of PAGES) {
    const html = read(p.path);
    assert.ok(html.includes(`<h1>${p.title}</h1>`) && html.includes(p.summary), p.ref);
  }
  assert.equal(readdirSync(root + "fixtures").length, PAGES.length);
});
