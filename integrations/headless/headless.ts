// One disposable headless browser job: open a packaged page, read its title or take a picture, and
// remove everything. Linux only, no dependencies, Node 22.18 or later.
//
//   node integrations/headless/headless.ts title dashboard
//   node integrations/headless/headless.ts screenshot dashboard --out /absolute/new.png
//   node integrations/headless/headless.ts sweep
//
// Chromium is driven through a pipe that only this process holds, so no debugging port exists and
// the browser ends when this process does. Its sandbox is never turned off. There is no way to pass
// an address, a script, an input or a profile folder. A program can also give a Site: one folder of
// the owner's own pages, handed over file by file.
import { spawn, type ChildProcess } from "node:child_process";
import {
  existsSync, lstatSync, mkdirSync, mkdtempSync, readdirSync, readFileSync, readlinkSync, rmSync,
  statSync, writeFileSync,
} from "node:fs";
import { homedir, tmpdir } from "node:os";
import { basename, dirname, isAbsolute, join, resolve } from "node:path";
import type { Readable, Writable } from "node:stream";
import { fileURLToPath, pathToFileURL } from "node:url";
import { ORIGIN, plain, type Site } from "./site.ts";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const PREFIX = "ridge-headless-";
const MARKER = ".ridge-headless";

export const MAX_JOBS = 2;
export const DEFAULT_TIMEOUT = 30_000;
export const MAX_TIMEOUT = 120_000;
export const MAX_MEMORY = 1536 * 1024 * 1024;
const MAX_REPLY = 32 * 1024 * 1024;
/** Longer than any job can live, so an older folder is abandoned whoever made it. */
const ABANDONED = 10 * 60_000;

/** Each page, first, with the only files it may load. */
const files = (...paths: string[]) => Object.freeze(paths.map((path) => join(ROOT, "apps", path)));
const companion = (name: string) => files(`companion/fixtures/${name}.html`, "companion/style.css");
export const FIXTURES: Readonly<Record<string, readonly string[]>> = Object.freeze({
  dashboard: files("dashboard/index.html", "dashboard/style.css", "dashboard/app.js", "dashboard/wordmark.svg", "dashboard/ridge.svg"),
  "build-overview": companion("build-overview"),
  "build-setup": companion("build-setup"),
  "build-testing": companion("build-testing"),
  "research-overview": companion("research-overview"),
  "research-reading": companion("research-reading"),
  "research-glossary": companion("research-glossary"),
});

export type Code =
  | "bad_request" | "busy" | "timeout" | "cancelled" | "memory" | "browser_failed" | "no_browser" | "unsupported"
  | "not_found" | "left_page";

export class JobError extends Error {
  readonly code: Code;
  constructor(code: Code) {
    super(code);
    this.code = code;
  }
}

export interface Request {
  action: "title" | "screenshot";
  /** A packaged page, or with `site` a page of that folder. */
  fixture: string;
  site?: Site;
  width?: number;
  timeoutMs?: number;
  signal?: AbortSignal;
  /** An absolute path to a trusted Chromium. Never taken from an agent. */
  chromium?: string;
  /** For tests. Where job folders are made. */
  base?: string;
}
export interface Result {
  title: string; blocked: number; milliseconds: number; png?: Buffer;
  /** Only for a site. Written by the page, so untrusted. */
  page?: { errors: string[]; errorCount: number; missing: string[]; triedToLeave: boolean; address: string };
}
export const WIDTHS = [390, 768, 1366];
/** How long a page may still report errors after it has loaded. */
const SETTLE = 400;

// ---- Job folders ---------------------------------------------------------------------------

interface Owner { pid: number; started: string; space: string }

/** A PID alone can be reused, and means nothing in another PID namespace (a container, a sandbox). */
function identify(pid: number): Owner | undefined {
  try {
    const stat = readFileSync(`/proc/${pid}/stat`, "utf8");
    const started = stat.slice(stat.lastIndexOf(")") + 2).split(" ")[19];
    const boot = readFileSync("/proc/sys/kernel/random/boot_id", "utf8").trim();
    return { pid, started, space: `${boot} ${readlinkSync("/proc/self/ns/pid")}` };
  } catch {
    return undefined;
  }
}

function jobFolders(base: string): string[] {
  return readdirSync(base).filter((name) => name.startsWith(PREFIX)).map((name) => join(base, name)).filter((folder) => {
    try {
      const info = lstatSync(folder);
      return info.isDirectory() && info.uid === process.getuid!() && lstatSync(join(folder, MARKER)).isFile();
    } catch {
      return false;
    }
  });
}

function alive(folder: string): boolean {
  try {
    const marker = join(folder, MARKER);
    if (Date.now() - statSync(marker).mtimeMs > ABANDONED) return false;
    const owner = JSON.parse(readFileSync(marker, "utf8")) as Owner;
    const here = identify(process.pid);
    if (owner.space !== here?.space) return true; // cannot tell yet, so wait until it is old
    return identify(owner.pid)?.started === owner.started;
  } catch {
    return true;
  }
}

/** Removes job folders whose owner has gone. Anything without the marker is not looked into. */
export function sweep(base = tmpdir()): number {
  const gone = jobFolders(base).filter((folder) => !alive(folder));
  for (const folder of gone) {
    killUsers(folder);
    rmSync(folder, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
  }
  return gone.length;
}

function createFolder(base: string): string {
  const folder = mkdtempSync(join(base, PREFIX)); // private to this user (0700)
  writeFileSync(join(folder, MARKER), JSON.stringify(identify(process.pid)), { flag: "wx", mode: 0o600 });
  // Counted after joining, so two that start together may both be refused but never both run over.
  if (jobFolders(base).filter(alive).length > MAX_JOBS) {
    rmSync(folder, { recursive: true, force: true });
    throw new JobError("busy");
  }
  return folder;
}

// ---- Processes -----------------------------------------------------------------------------

/**
 * This job's processes: the group given, or the group led by a browser started with exactly this
 * job's profile. A program that merely names the folder, such as an editor, is not one of them.
 */
export function users(folder: string, group = 0): number[] {
  const all: { pid: number; group: number }[] = [];
  const groups = new Set(group > 0 ? [group] : []);
  for (const name of readdirSync("/proc")) {
    if (!/^\d+$/.test(name) || Number(name) === process.pid) continue;
    try {
      const stat = readFileSync(`/proc/${name}/stat`, "utf8");
      const fields = stat.slice(stat.lastIndexOf(")") + 2).split(" ");
      if (fields[0] === "Z") continue;
      const pid = Number(name);
      all.push({ pid, group: Number(fields[2]) });
      const leads = Number(fields[2]) === pid
        && readFileSync(`/proc/${name}/cmdline`, "utf8").split("\0").includes(`--user-data-dir=${join(folder, "profile")}`);
      if (leads) groups.add(pid);
    } catch {
      // It ended while we looked.
    }
  }
  return all.filter((p) => groups.has(p.group)).map((p) => p.pid);
}

function killUsers(folder: string, group = 0): void {
  for (const pid of users(folder, group)) {
    try { process.kill(pid, "SIGKILL"); } catch { /* already gone */ }
  }
}

function memory(pids: number[]): number {
  let pages = 0;
  for (const pid of pids) {
    try { pages += Number(readFileSync(`/proc/${pid}/statm`, "utf8").split(" ")[1]); } catch { /* gone */ }
  }
  return pages * 4096;
}

const pause = (ms: number) => new Promise((done) => setTimeout(done, ms));

async function stop(folder: string, child: ChildProcess | undefined): Promise<void> {
  const group = child?.pid ?? 0;
  for (let i = 0; i < 100; i++) {
    if (group) try { process.kill(-group, "SIGKILL"); } catch { /* the group is empty */ }
    killUsers(folder, group);
    if (users(folder, group).length === 0) break;
    await pause(50);
  }
  rmSync(folder, { recursive: true, force: true, maxRetries: 10, retryDelay: 100 });
}

export function findChromium(): string {
  const chosen = process.env.RIDGE_CHROMIUM;
  if (chosen) {
    if (!isAbsolute(chosen) || !existsSync(chosen)) throw new JobError("no_browser");
    return chosen;
  }
  // The headless builds Playwright installs. A daily browser is never searched for.
  const cache = join(homedir(), ".cache/ms-playwright");
  const builds = existsSync(cache) ? readdirSync(cache) : [];
  const newest = (prefix: string) =>
    builds.filter((b) => b.startsWith(prefix)).sort((a, b) => Number(b.slice(prefix.length)) - Number(a.slice(prefix.length)));
  for (const build of [...newest("chromium_headless_shell-"), ...newest("chromium-")]) {
    for (const file of ["chrome-headless-shell-linux64/chrome-headless-shell", "chrome-linux64/chrome", "chrome-linux/headless_shell", "chrome-linux/chrome"]) {
      const path = join(cache, build, file);
      if (existsSync(join(cache, build, "INSTALLATION_COMPLETE")) && existsSync(path)) return path;
    }
  }
  throw new JobError("no_browser");
}

export function flags(folder: string): string[] {
  return [
    "--headless", "--remote-debugging-pipe", `--user-data-dir=${join(folder, "profile")}`,
    "--no-first-run", "--no-default-browser-check", "--disable-sync", "--disable-extensions",
    "--disable-background-networking", "--disable-component-update", "--disable-breakpad",
    "--disable-crash-reporter", "--deny-permission-prompts", "--mute-audio", "--hide-scrollbars",
    "--renderer-process-limit=1", "--window-size=1366,768",
    // No name resolves and the only proxy does not exist, so nothing leaves even if a rule below fails.
    "--host-resolver-rules=MAP * ~NOTFOUND", "--proxy-server=127.0.0.1:9", "--proxy-bypass-list=<-loopback>",
    // WebRTC can send UDP without the proxy, and a new window would not have the rules of this one.
    "--force-webrtc-ip-handling-policy=disable_non_proxied_udp", "--block-new-web-contents",
    "about:blank",
  ];
}

// ---- The browser's pipe --------------------------------------------------------------------

type Message = { id?: number; method?: string; params?: any; result?: any; error?: unknown; sessionId?: string };

export class Pipe {
  private next = 1;
  private waiting = new Map<number, { done: (value: any) => void; fail: (error: Error) => void }>();
  private parts: Buffer[] = [];
  private size = 0;
  private readonly output: Writable;
  on: (message: Message) => void = () => {};

  constructor(output: Writable, input: Readable) {
    this.output = output;
    output.on("error", () => this.end());
    input.on("error", () => this.end());
    input.on("close", () => this.end());
    input.on("data", (chunk: Buffer) => this.read(chunk));
  }

  private read(chunk: Buffer): void {
    let from = 0;
    for (let at = chunk.indexOf(0); at !== -1; at = chunk.indexOf(0, from)) {
      this.parts.push(chunk.subarray(from, at));
      const message = JSON.parse(Buffer.concat(this.parts).toString("utf8")) as Message;
      this.parts = [];
      this.size = 0;
      from = at + 1;
      const waiter = message.id === undefined ? undefined : this.waiting.get(message.id);
      if (waiter) {
        this.waiting.delete(message.id!);
        if (message.error) waiter.fail(new JobError("browser_failed"));
        else waiter.done(message.result);
      } else if (message.method) this.on(message);
    }
    this.parts.push(chunk.subarray(from));
    this.size += chunk.length - from;
    if (this.size > MAX_REPLY) this.end();
  }

  private end(): void {
    for (const waiter of this.waiting.values()) waiter.fail(new JobError("browser_failed"));
    this.waiting.clear();
  }

  send(method: string, params: object = {}, sessionId?: string): Promise<any> {
    return new Promise((done, fail) => {
      const id = this.next++;
      this.waiting.set(id, { done, fail });
      this.output.write(JSON.stringify({ id, method, params, sessionId }) + "\0", (error) => error && this.end());
    });
  }
}

async function visit(pipe: Pipe, request: Request): Promise<Omit<Result, "milliseconds">> {
  const allowed = FIXTURES[request.fixture].map((path) => pathToFileURL(path).href);
  const start = allowed[0];
  let blocked = 0;
  await pipe.send("Browser.setDownloadBehavior", { behavior: "deny" });
  const { targetId } = await pipe.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await pipe.send("Target.attachToTarget", { targetId, flatten: true });
  const loaded = new Promise<void>((done) => {
    pipe.on = ({ method, params, sessionId: from }) => {
      if (from !== sessionId) return;
      if (method === "Page.loadEventFired") done();
      if (method !== "Fetch.requestPaused") return;
      // Compared as whole strings. Everything else, any scheme, is refused and counted.
      const known = allowed.includes(params.request.url);
      if (!known) blocked++;
      const reply = known
        ? pipe.send("Fetch.continueRequest", { requestId: params.requestId }, sessionId)
        : pipe.send("Fetch.failRequest", { requestId: params.requestId, errorReason: "BlockedByClient" }, sessionId);
      reply.catch(() => {}); // the job itself reports a lost browser
    };
  });
  await pipe.send("Fetch.enable", { patterns: [{ urlPattern: "*" }] }, sessionId);
  await pipe.send("Page.enable", {}, sessionId);
  const { errorText } = await pipe.send("Page.navigate", { url: start }, sessionId);
  if (errorText) throw new JobError("browser_failed");
  await loaded;
  // The title comes from the browser's own list of pages. No script is run in the page to get it.
  const { targetInfo } = await pipe.send("Target.getTargetInfo", { targetId });
  if (targetInfo.url !== start) throw new JobError("browser_failed");
  const result: Omit<Result, "milliseconds"> = { title: String(targetInfo.title).slice(0, 200), blocked };
  if (request.action === "screenshot") {
    const { data } = await pipe.send("Page.captureScreenshot", { format: "png" }, sessionId);
    result.png = Buffer.from(data, "base64");
  }
  result.blocked = blocked;
  return result;
}

/** Opens one page of the owner's folder. Nothing but that folder answers. */
async function visitSite(pipe: Pipe, request: Request, site: Site): Promise<Omit<Result, "milliseconds">> {
  const start = `${ORIGIN}/${request.fixture.split("/").map(encodeURIComponent).join("/")}`;
  if (!/\.html?$/i.test(request.fixture) || !site.file(start)) throw new JobError("not_found");
  const page = { errors: [] as string[], errorCount: 0, missing: [] as string[], triedToLeave: false, address: "" };
  let blocked = 0;
  const problem = (text: unknown) => {
    page.errorCount++;
    if (page.errors.length < 10) page.errors.push(plain(text));
  };
  await pipe.send("Browser.setDownloadBehavior", { behavior: "deny" });
  const { targetId } = await pipe.send("Target.createTarget", { url: "about:blank" });
  const { sessionId } = await pipe.send("Target.attachToTarget", { targetId, flatten: true });
  const answer = (method: string, params: object) => { pipe.send(method, params, sessionId).catch(() => {}); };
  let served = false;
  let loaded = () => {};
  const load = new Promise<void>((done) => { loaded = done; });
  pipe.on = ({ method, params, sessionId: from }) => {
    if (from !== sessionId) return;
    // A page that is stopped while it tries to leave has no load event, but it does stop loading.
    if (method === "Page.loadEventFired" || (served && method === "Page.frameStoppedLoading" && params.frameId === targetId)) loaded();
    // A message box would hold the page for ever.
    if (method === "Page.javascriptDialogOpening") answer("Page.handleJavaScriptDialog", { accept: false });
    if (method === "Runtime.exceptionThrown") {
      const { text, exception } = params.exceptionDetails;
      problem(exception?.description?.split("\n")[0] ?? text);
    }
    if (method === "Runtime.consoleAPICalled" && params.type === "error") problem(params.args.map((a: any) => a.value ?? a.description ?? "").join(" "));
    if (method !== "Fetch.requestPaused") return;
    const { requestId, request: { url, method: verb }, resourceType, frameId } = params;
    const inside = url.startsWith(`${ORIGIN}/`);
    if (!inside || verb !== "GET") {
      blocked++;
      const leaves = resourceType === "Document" && frameId === targetId;
      if (leaves) page.triedToLeave = true;
      // Aborted leaves the page where it is. The other reason would replace it with an error page.
      return answer("Fetch.failRequest", { requestId, errorReason: leaves ? "Aborted" : "BlockedByClient" });
    }
    const file = site.file(url);
    if (url === start) served = true;
    if (!file) {
      // A browser may ask for one file several times. Each is listed once, so that it hides no other.
      const name = plain(new URL(url).pathname);
      if (page.missing.length < 10 && !page.missing.includes(name)) page.missing.push(name);
    }
    answer("Fetch.fulfillRequest", {
      requestId, responseCode: file ? 200 : 404, body: (file?.data ?? Buffer.alloc(0)).toString("base64"),
      responseHeaders: [
        { name: "Content-Type", value: file?.type ?? "text/plain" }, { name: "Cache-Control", value: "no-store" },
        { name: "X-Content-Type-Options", value: "nosniff" },
      ],
    });
  };
  await pipe.send("Fetch.enable", { patterns: [{ urlPattern: "*" }] }, sessionId);
  await pipe.send("Page.enable", {}, sessionId);
  await pipe.send("Runtime.enable", {}, sessionId);
  const width = request.width ?? 1366;
  await pipe.send("Emulation.setDeviceMetricsOverride", { width, height: 768, deviceScaleFactor: 1, mobile: width < 600 }, sessionId);
  const { errorText } = await pipe.send("Page.navigate", { url: start }, sessionId);
  if (errorText && !page.triedToLeave) throw new JobError("browser_failed");
  await load;
  await pause(SETTLE);
  let png: Buffer | undefined;
  if (request.action === "screenshot") png = Buffer.from((await pipe.send("Page.captureScreenshot", { format: "png" }, sessionId)).data, "base64");
  const { targetInfo } = await pipe.send("Target.getTargetInfo", { targetId });
  if (!targetInfo.url.startsWith(`${ORIGIN}/`)) throw new JobError("left_page");
  page.address = plain(new URL(targetInfo.url).pathname);
  return { title: plain(targetInfo.title), blocked, page, png };
}

/** Runs one job. Resolves or rejects only after its processes have ended and its folder is gone. */
export async function run(request: Request): Promise<Result> {
  if (process.platform !== "linux" || process.getuid!() === 0) throw new JobError("unsupported");
  const timeout = request.timeoutMs ?? DEFAULT_TIMEOUT;
  if (!(request.site ? WIDTHS.includes(request.width ?? 1366) : Object.hasOwn(FIXTURES, request.fixture)) || !["title", "screenshot"].includes(request.action)
    || !Number.isInteger(timeout) || timeout < 1 || timeout > MAX_TIMEOUT) throw new JobError("bad_request");
  if (request.signal?.aborted) throw new JobError("cancelled");
  const chromium = request.chromium ?? findChromium();
  const base = request.base ?? tmpdir();
  sweep(base);
  const started = performance.now();
  const folder = createFolder(base);
  let child: ChildProcess | undefined;
  const timers: NodeJS.Timeout[] = [];
  let abort = () => {};
  try {
    for (const name of ["profile", "home", "tmp"]) mkdirSync(join(folder, name), { mode: 0o700 });
    const stopped = new Promise<never>((_, fail) => {
      timers.push(setTimeout(() => fail(new JobError("timeout")), timeout));
      timers.push(setInterval(() => {
        if (memory(users(folder, child?.pid)) > MAX_MEMORY) fail(new JobError("memory"));
      }, 1000));
      abort = () => fail(new JobError("cancelled"));
      request.signal?.addEventListener("abort", abort);
      child = spawn(chromium, flags(folder), {
        detached: true, // its own group, so all of it can be ended at once
        stdio: ["ignore", "ignore", "ignore", "pipe", "pipe"],
        cwd: folder,
        // Nothing from the caller's environment: no display, session bus, proxy or token.
        env: { PATH: "/usr/bin:/bin", HOME: join(folder, "home"), TMPDIR: join(folder, "tmp"), LANG: "C.UTF-8" },
      });
      child.on("error", () => fail(new JobError("browser_failed")));
      child.on("exit", () => fail(new JobError("browser_failed")));
    });
    const pipe = new Pipe(child!.stdio[3] as Writable, child!.stdio[4] as Readable);
    const work = request.site ? visitSite(pipe, request, request.site) : visit(pipe, request);
    work.catch(() => {}); // reported by the race, or replaced by the reason the job was stopped
    const result = await Promise.race([work, stopped]);
    return { ...result, milliseconds: Math.round(performance.now() - started) };
  } finally {
    timers.forEach(clearTimeout);
    request.signal?.removeEventListener("abort", abort);
    await stop(folder, child);
  }
}

async function main(args: string[]): Promise<number> {
  const usage = `usage: headless.ts title|screenshot FIXTURE [--out NEW.png] [--timeout SECONDS] | sweep\nfixtures: ${Object.keys(FIXTURES).join(", ")}`;
  if (args.length === 1 && args[0] === "sweep") {
    console.log(JSON.stringify({ ok: true, removed: sweep() }));
    return 0;
  }
  const [action, fixture, ...rest] = args;
  const options = new Map<string, string>();
  for (let i = 0; i < rest.length; i += 2) options.set(rest[i], rest[i + 1] ?? "");
  const out = options.get("--out");
  if ((action !== "title" && action !== "screenshot") || !fixture || (action === "screenshot") !== (out !== undefined)
    || [...options.keys()].some((key) => key !== "--out" && key !== "--timeout")) {
    console.error(usage);
    return 2;
  }
  const stopping = new AbortController();
  for (const name of ["SIGINT", "SIGTERM", "SIGHUP"] as const) process.on(name, () => stopping.abort());
  try {
    if (out !== undefined && (!isAbsolute(out) || existsSync(out))) throw new JobError("bad_request");
    const timeoutMs = options.has("--timeout") ? Number(options.get("--timeout")) * 1000 : undefined;
    const { png, ...result } = await run({ action, fixture, timeoutMs, signal: stopping.signal });
    if (png) writeFileSync(out!, png, { flag: "wx", mode: 0o600 });
    console.log(JSON.stringify({ ok: true, fixture, ...result }));
    return 0;
  } catch (error) {
    console.log(JSON.stringify({ ok: false, code: error instanceof JobError ? error.code : "browser_failed" }));
    return 1;
  }
}

if (process.argv[1] && basename(process.argv[1]) === "headless.ts") process.exitCode = await main(process.argv.slice(2));
