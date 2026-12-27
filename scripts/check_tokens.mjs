// Fails when a surface uses a colour that is not a design token, or a token pair loses contrast.
// No dependencies:  node scripts/check_tokens.mjs
import { existsSync, readFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("..", import.meta.url));
const read = (path) => readFileSync(root + path, "utf8");
const tokens = JSON.parse(read("design/tokens.json"));
const failures = [];
const fail = (message) => failures.push(message);

// WCAG 2.x relative luminance and contrast.
const channel = (c) => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4);
const luminance = (hex) => {
  const [r, g, b] = [1, 3, 5].map((i) => channel(parseInt(hex.slice(i, i + 2), 16) / 255));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
export const contrast = (a, b) => {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
};

const color = tokens.color;
for (const [name, value] of Object.entries(color)) {
  if (!/^#[0-9A-F]{6}$/.test(value)) fail(`token ${name} is not #RRGGBB in capitals: ${value}`);
}
let pairs = 0;
for (const rule of tokens.contrast) {
  for (const background of rule.on) {
    const ratio = contrast(color[rule.fg], color[background]);
    pairs++;
    if (!(ratio >= rule.min)) fail(`${rule.fg} on ${background} is ${ratio.toFixed(2)}:1, needs ${rule.min} (${rule.why})`);
  }
}

// Every colour written in a surface must be one of the tokens.
const allowed = new Set(Object.values(color).map((v) => v.toUpperCase()));
const surfaces = [
  "apps/companion/style.css",
  "apps/dashboard/style.css",
  "apps/native-shell/src/Ridge.Shell/ShellWindow.xaml",
  "apps/native-shell/src/Ridge.Presentation/BrowserShell.xaml",
  "apps/native-shell/src/Ridge.Presentation/Theme/Controls.xaml",
  "apps/native-shell/src/Ridge.Presentation/Theme/Lists.xaml",
  "apps/native-shell/src/Ridge.Presentation/Theme/Tokens.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/HomeView.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/LibraryView.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/Overlays.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/SettingsView.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/Sidebar.xaml",
  "apps/native-shell/src/Ridge.Presentation/Views/TopBar.xaml",
  "apps/native-shell/src/Ridge.Presentation/logo.svg",
];
// The native shell is not on every branch. A surface may be absent only when its whole app is
// (apps/<name>); then it is named and not counted. A missing file inside a present app fails.
const checked = surfaces.filter((path) => existsSync(root + path));
for (const path of surfaces.filter((p) => !checked.includes(p))) {
  const app = path.split("/").slice(0, 2).join("/");
  if (existsSync(root + app)) fail(`${path} is missing, but ${app} is here`);
  else console.log(`not in this checkout: ${path}`);
}
for (const path of checked) {
  const text = read(path);
  // In CSS only declarations hold colours; `#add {` is a selector. Innermost braces are declarations.
  const regions = path.endsWith(".css")
    ? [...text.matchAll(/\{([^{}]*)\}/g)].map((m) => [m.index + 1, m[1]])
    : [[0, text]];
  for (const [offset, region] of regions) {
    // #RRGGBBAA counts by its colour; the alpha is free.
    for (const match of region.matchAll(/#[0-9A-Fa-f]{8}\b|#[0-9A-Fa-f]{6}\b|#[0-9A-Fa-f]{3}\b/g)) {
      if (!allowed.has(match[0].slice(0, 7).toUpperCase()) || match[0].length === 4) {
        const line = text.slice(0, offset + match.index).split("\n").length;
        fail(`${path}:${line} uses ${match[0]}, which is not a token`);
      }
    }
  }
}

// The companion's names, so that a swapped variable (red text where a border belongs) is caught.
const companion = read("apps/companion/style.css");
const names = {
  "--bg": "bg", "--surface": "surface", "--raised": "surface-2", "--hover": "hover", "--border": "divider",
  "--field": "control-border", "--text": "text", "--muted": "text-muted", "--red": "accent",
  "--red-text": "accent-text", "--on-red": "on-accent",
};
for (const [variable, token] of Object.entries(names)) {
  const found = companion.match(new RegExp(`${variable}:\\s*(#[0-9A-Fa-f]{6})`));
  if (!found) fail(`apps/companion/style.css does not define ${variable}`);
  else if (found[1].toUpperCase() !== color[token]) fail(`${variable} is ${found[1]}, token ${token} is ${color[token]}`);
}

if (failures.length) {
  for (const message of failures) console.log(`FAIL ${message}`);
  process.exit(1);
}
console.log(`PASS ${Object.keys(color).length} colour tokens, ${pairs} contrast pairs, ${checked.length} surfaces use tokens only`);
