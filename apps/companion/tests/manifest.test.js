import { spawnSync } from "node:child_process";
// The permission and packaging audit. Anything new must be argued for here first.
import assert from "node:assert/strict";
import { readFileSync, readdirSync } from "node:fs";
import { test } from "node:test";
import { fileURLToPath } from "node:url";
import { PAGES } from "../core.js";

const root = fileURLToPath(new URL("..", import.meta.url));
// A Windows checkout may have CRLF line endings.
const read = (name) => readFileSync(root + name, "utf8").replace(/\r\n/g, "\n");
const manifest = JSON.parse(read("manifest.json"));
const scripts = ["background.js", "core.js", "links.js", "portable.js", "reading.js", "transfer.js", "ui.js", "panel.js", "newtab.js"];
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
    /tab\.(url|pendingUrl|favIconUrl)\b/, // No address of a real host is written into any script. example.org is the field's placeholder.
    /https?:\/\/(?!www\.w3\.org\/2000\/svg|example\.org\/page")[a-z0-9]/i,
    /console\.\w+\([^"]/, // logs carry fixed text only, never a value someone typed
  ];
  for (const name of scripts) {
    for (const pattern of banned) assert.doesNotMatch(read(name), pattern, `${name} ${pattern}`);
  }
});

test("an outside address is opened in exactly one place, from storage, and never by a message", () => {
  const creates = scripts.flatMap((name) =>
    [...read(name).matchAll(/chrome\.tabs\.(create|update)\(([^\n]*)/g)].map((m) => `${name}: ${m[2]}`));
  assert.deepEqual(creates.filter((c) => c.startsWith("reading.js")), ["reading.js: { url: link.url });"]);
  for (const name of scripts) {
    if (name !== "reading.js") assert.doesNotMatch(read(name), /url: (link|message)\b|window\.open|location\s*=|location\.(href|assign|replace)/, name);
  }
  assert.doesNotMatch(read("background.js"), /openSaved|reading\.js|navigator\./);
  for (const name of scripts) assert.doesNotMatch(read(name), /clipboard|execCommand/, name);
});

test("every script parses", () => {
  for (const name of scripts) {
    const file = fileURLToPath(new URL(`../${name}`, import.meta.url));
    assert.equal(spawnSync(process.execPath, ["--check", file]).status, 0, name);
  }
});

test("no property key handler, whose false return would swallow Tab and Enter", () => {
  for (const name of scripts) assert.doesNotMatch(read(name), /\.onkey\w+\s*=/, name);
});

test("text colours and field borders are readable on their backgrounds", () => {
  const css = read("style.css");
  const colour = (name) => css.match(new RegExp(`--${name}: (#[0-9a-f]{6})`))[1];
  const light = (hex) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map((c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4))
    .reduce((sum, c, i) => sum + c * [0.2126, 0.7152, 0.0722][i], 0);
  const ratio = (a, b) => {
    const [hi, lo] = [light(colour(a)), light(colour(b))].sort((x, y) => y - x);
    return (hi + 0.05) / (lo + 0.05);
  };
  for (const background of ["bg", "surface", "raised"]) {
    for (const text of ["text", "muted", "red-text"]) {
      assert.ok(ratio(text, background) >= 4.5, `${text} on ${background}: ${ratio(text, background)}`);
    }
  }
  for (const background of ["bg", "surface"]) {
    assert.ok(ratio("field", background) >= 3, `field on ${background}: ${ratio("field", background)}`);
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
