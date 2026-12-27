// Reads files for a page check from one folder that the owner chose. The browser never opens the
// folder: it asks for https://page.invalid/..., and this decides what bytes it gets.
import { closeSync, constants, fstatSync, lstatSync, openSync, readdirSync, readSync, realpathSync } from "node:fs";
import { homedir } from "node:os";
import { dirname, extname, isAbsolute, join, sep } from "node:path";

export const ORIGIN = "https://page.invalid";
const MAX_FILE = 5 * 1024 * 1024;
const MAX_SEEN = 500;
const MAX_DEPTH = 8;

const TYPES: Readonly<Record<string, string>> = Object.freeze({
  ".html": "text/html; charset=utf-8", ".htm": "text/html; charset=utf-8", ".css": "text/css; charset=utf-8",
  ".js": "text/javascript; charset=utf-8", ".mjs": "text/javascript; charset=utf-8", ".json": "application/json",
  ".txt": "text/plain; charset=utf-8", ".svg": "image/svg+xml", ".png": "image/png", ".jpg": "image/jpeg",
  ".jpeg": "image/jpeg", ".gif": "image/gif", ".webp": "image/webp", ".avif": "image/avif", ".ico": "image/x-icon",
  ".woff": "font/woff", ".woff2": "font/woff2", ".wasm": "application/wasm",
});

export interface File { type: string; data: Buffer }

/** Text a page wrote, made short and plain. It stays untrusted. */
export function plain(text: unknown, most = 200): string {
  const line = String(text).replace(/[\p{Cc}\u202a-\u202e\u2066-\u2069\u2028\u2029]+/gu, " ").trim();
  return Array.from(line.slice(0, most * 2)).slice(0, most).join("");
}

const hidden = (name: string) => name.startsWith(".");

export class Site {
  readonly folder: string;

  /** Throws unless this is a plain folder: no links, nothing hidden, not the home folder or above it, nor a Windows one seen from WSL. */
  constructor(folder: string) {
    const bad = () => new Error("This folder cannot be used for page checks.");
    if (!isAbsolute(folder)) throw bad();
    let real: string;
    try { real = realpathSync(folder); } catch { throw bad(); }
    const home = realpathSync(homedir());
    const parts = real.split(sep).filter(Boolean);
    if (real !== folder.replace(/(.)[/\\]+$/, "$1") || parts.length < 2 || parts.some(hidden)
      || real === home || home.startsWith(real + sep) || real === dirname(home) || /^\/mnt\/[a-z](\/users(\/[^/]+)?)?$/i.test(real) || !lstatSync(real).isDirectory()) throw bad();
    this.folder = real;
  }

  /** The HTML files, as paths relative to the folder. */
  pages(): string[] {
    const found: string[] = [];
    let seen = 0;
    const walk = (path: string, depth: number): void => {
      let entries;
      try { entries = readdirSync(join(this.folder, path), { withFileTypes: true }); } catch { return; }
      for (const entry of entries.sort((a, b) => (a.name < b.name ? -1 : 1))) {
        if (++seen > MAX_SEEN) return;
        if (hidden(entry.name) || entry.name === "node_modules") continue;
        const child = path ? `${path}/${entry.name}` : entry.name;
        if (entry.isDirectory() && depth < MAX_DEPTH) walk(child, depth + 1);
        else if (entry.isFile() && /\.html?$/i.test(entry.name) && plain(child, 500) === child) found.push(child);
      }
    };
    walk("", 0);
    return found;
  }

  /** The file for an address, or nothing. Never follows a link, at any level. */
  file(address: string): File | undefined {
    let path: string;
    try {
      const url = new URL(address);
      if (url.origin !== ORIGIN || url.username || url.password) return undefined;
      path = decodeURIComponent(url.pathname);
    } catch {
      return undefined;
    }
    if (path.endsWith("/")) path += "index.html";
    return this.read(path.slice(1));
  }

  read(path: string): File | undefined {
    const parts = path.split("/");
    // An encoded slash or dot has been decoded by now, so it meets the same rules.
    if (parts.length > MAX_DEPTH + 1 || parts.some((p) => p === "" || hidden(p) || /[\\:\0]/.test(p))) return undefined;
    const type = TYPES[extname(path).toLowerCase()];
    if (!type) return undefined;
    let file: number | undefined;
    try {
      let at = this.folder;
      for (const [i, part] of parts.entries()) {
        at = join(at, part);
        const info = lstatSync(at);
        if (i < parts.length - 1 ? !info.isDirectory() : !info.isFile()) return undefined;
      }
      file = openSync(at, constants.O_RDONLY | (constants.O_NOFOLLOW ?? 0) | (constants.O_NONBLOCK ?? 0));
      // Checked after opening: a folder swapped for a link meanwhile leads somewhere else.
      if (realpathSync(at) !== at) return undefined;
      const info = fstatSync(file);
      const now = lstatSync(at);
      if (!info.isFile() || info.ino !== now.ino || info.dev !== now.dev || info.size > MAX_FILE) return undefined;
      const data = Buffer.alloc(info.size);
      const size = readSync(file, data, 0, data.length, 0);
      return { type, data: data.subarray(0, size) };
    } catch {
      return undefined;
    } finally {
      if (file !== undefined) closeSync(file);
    }
  }
}
