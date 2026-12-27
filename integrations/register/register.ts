// Registers Ridge's restricted MCP server with Claude Code or Codex for this user, and removes it.
// Node 22.18 or later, no dependencies, Linux (WSL) or Windows.
//
//   node integrations/register/register.ts status    claude|codex
//   node integrations/register/register.ts install   claude|codex --binary /absolute/ridge [--dry-run]
//   node integrations/register/register.ts verify    claude|codex
//   node integrations/register/register.ts uninstall claude|codex
//
// It uses the client's own `mcp` commands, touches one entry called "ridge", and never prints a
// configuration file. Sign-in files are not opened. Run it once in each environment you choose: it
// does not look for others. CLAUDE_CONFIG_DIR, CODEX_HOME and RIDGE_HOME are honoured, for tests.
import { spawn, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { chmodSync, copyFileSync, existsSync, mkdirSync, readFileSync, renameSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, isAbsolute, join } from "node:path";

export const NAME = "ridge";
const TOOLS = ["draft.cancel", "draft.create", "draft.list", "guide.read"];
const windows = process.platform === "win32";

export class Stop extends Error {}

export type Client = "claude" | "codex";
interface Entry { command: string; args: string[] }

const digest = (data: string | Buffer) => createHash("sha256").update(data).digest("hex");

/** Where the server is copied, so that rebuilding or removing a checkout does not break a client. */
export function home(): string {
  return process.env.RIDGE_HOME ?? (windows ? join(process.env.LOCALAPPDATA ?? join(homedir(), "AppData", "Local"), "Ridge") : join(homedir(), ".local", "share", "ridge"));
}
export function configFile(client: Client): string {
  if (client === "claude") return join(process.env.CLAUDE_CONFIG_DIR ?? homedir(), ".claude.json");
  return join(process.env.CODEX_HOME ?? join(homedir(), ".codex"), "config.toml");
}

function client(name: Client, args: string[], timeout = 120_000) { // longer than the wait for its lock
  // Started directly, never through a shell, so no argument is parsed twice.
  const out = spawnSync(windows ? `${name}.exe` : name, args, {
    encoding: "utf8", timeout, cwd: homedir(), maxBuffer: 16 * 1024 * 1024,
    env: { ...process.env, CLAUDE_CODE_CONFIG_LOCK_WAIT_MS: "60000" },
  });
  if (out.error) throw new Stop(`${name} could not be started. Is it installed here as a program (not only a script)?`);
  return out;
}

/** Every server the client has for this user. Values can hold secrets: compare them, never print them. */
function servers(name: Client): Map<string, unknown> {
  if (name === "claude") {
    const file = configFile("claude");
    if (!existsSync(file)) return new Map();
    let config: any;
    try { config = JSON.parse(readFileSync(file, "utf8")); } catch { throw new Stop("Claude Code's configuration cannot be read. Nothing was changed."); }
    return new Map(Object.entries(config.mcpServers ?? {}));
  }
  const out = client("codex", ["mcp", "list", "--json"]);
  if (out.status !== 0) throw new Stop("Codex cannot read its configuration. Nothing was changed.");
  try { return new Map((JSON.parse(out.stdout) as any[]).map((s) => [s.name, s])); } catch { throw new Stop("Codex gave an answer this script does not understand."); }
}

function entry(all: Map<string, unknown>): Entry | undefined {
  const found = all.get(NAME) as any;
  if (!found) return undefined;
  const at = found.transport ?? found;
  return { command: String(at.command ?? ""), args: Array.isArray(at.args) ? at.args.map(String) : [] };
}
/** Exactly a place this script copies to: <home>/mcp/<16 hex digits>/ridge. */
const place16 = (folder: string) => join(home(), "mcp", folder, windows ? "ridge.exe" : "ridge");
const ours = (e: Entry) => {
  const folder = basename(dirname(e.command));
  return /^[0-9a-f]{16}$/.test(folder) && e.command === place16(folder) && e.args.join() === "mcp";
};
/** Codex prints the same settings with their keys in a different order from one call to the next. */
export const sorted = (value: unknown): unknown => Array.isArray(value) ? value.map(sorted)
  : value !== null && typeof value === "object"
    ? Object.entries(value).sort(([a], [b]) => (a < b ? -1 : 1)).map(([k, v]) => [k, sorted(v)]) : value;
const others = (all: Map<string, unknown>) => digest(JSON.stringify(sorted(Object.fromEntries([...all].filter(([n]) => n !== NAME)))));

const OUR_TABLE = /^\s*\[\s*mcp_servers\.(ridge|"ridge")\s*[\].]/;

/** Whether a person added something to our entry, such as an approval rule. An update would drop it. */
function customised(name: Client, all: Map<string, unknown>): boolean {
  if (name === "claude") {
    const { type, command, args, timeout, env, ...more } = all.get(NAME) as any;
    return Object.keys(more).length > 0 || timeout !== 10_000 || Object.keys(env ?? {}).length > 0;
  }
  let mine = false;
  const lines = readFileSync(configFile(name), "utf8").split("\n").filter((line) => {
    if (/^\s*\[/.test(line)) mine = OUR_TABLE.test(line);
    return mine && line.trim() !== "" && !/^\s*#/.test(line);
  }).map((line) => line.replace(/\s/g, "").split("=")[0]);
  return lines.join() !== "[mcp_servers.ridge],command,args"; // exactly what `codex mcp add` writes
}

/** What a person would miss besides servers: for Claude Code the settings file, which holds hooks, and the account. */
function rest(name: Client): string {
  const file = configFile(name);
  // No file yet counts as an empty one, so a first registration is not taken for a change.
  const text = existsSync(file) ? readFileSync(file, "utf8") : name === "claude" ? "{}" : "";
  if (name === "claude") {
    const c = JSON.parse(text);
    const settings = join(process.env.CLAUDE_CONFIG_DIR ?? join(homedir(), ".claude"), "settings.json");
    return digest(JSON.stringify([c.hooks, c.oauthAccount, c.primaryApiKey, c.customApiKeyResponses, existsSync(settings) ? digest(readFileSync(settings)) : ""]));
  }
  // Codex: every line outside our own tables, comments included.
  let mine = false;
  return digest(text.split("\n").filter((line) => {
    if (/^\s*\[/.test(line)) mine = OUR_TABLE.test(line);
    return line.trim() !== "" && (!mine || /^\s*#/.test(line)); // a comment there belongs to what follows
  }).join("\n"));
}

/** Talks to the server itself. It must offer exactly the four restricted tools and nothing else. */
export function handshake(binary: string): void {
  const say = (o: object) => JSON.stringify({ jsonrpc: "2.0", ...o }) + "\n";
  const out = spawnSync(binary, ["mcp"], {
    encoding: "utf8", timeout: 10_000,
    input: say({ id: 1, method: "initialize", params: { protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "ridge-register", version: "1" } } })
      + say({ method: "notifications/initialized" }) + say({ id: 2, method: "tools/list" }),
  });
  let names: string[] = [];
  try {
    const [first, second] = out.stdout.trim().split("\n").map((l) => JSON.parse(l));
    if (first.result.serverInfo.name === "ridge-fixture") names = second.result.tools.map((t: any) => t.name).sort();
  } catch { /* reported below */ }
  if (out.status !== 0 || names.join() !== TOOLS.join()) throw new Stop("That program is not Ridge's restricted MCP server, so it was not registered.");
}

function place(binary: string, dry: boolean): string {
  if (!isAbsolute(binary) || !existsSync(binary) || !statSync(binary).isFile()) throw new Stop("Give --binary the absolute path of a built ridge program.");
  handshake(binary);
  // One folder per build: a session that is running keeps its own copy during an update.
  const target = place16(digest(readFileSync(binary)).slice(0, 16));
  const folder = dirname(target);
  if (!dry && !existsSync(target)) {
    mkdirSync(folder, { recursive: true, mode: 0o700 });
    const partial = `${target}.${process.pid}.new`;
    copyFileSync(binary, partial);
    if (!windows) chmodSync(partial, 0o700);
    renameSync(partial, target);
  }
  if (!dry) handshake(target);
  return target;
}

function backup(name: Client): string | undefined {
  const file = configFile(name);
  if (!existsSync(file)) return undefined;
  const folder = join(home(), "backups");
  mkdirSync(folder, { recursive: true, mode: 0o700 });
  const copy = join(folder, `${name}-${new Date().toISOString().replace(/[:.]/g, "-")}${name === "claude" ? ".json" : ".toml"}`);
  copyFileSync(file, copy);
  if (!windows) chmodSync(copy, 0o600); // it can hold tokens for other servers
  return copy;
}

function add(name: Client, target: string): boolean {
  const out = name === "claude"
    ? client("claude", ["mcp", "add-json", NAME, JSON.stringify({ type: "stdio", command: target, args: ["mcp"], timeout: 10_000 }), "--scope", "user"])
    : client("codex", ["mcp", "add", NAME, "--", target, "mcp"]);
  return out.status === 0;
}
function remove(name: Client): boolean {
  return client(name, ["mcp", "remove", NAME, ...name === "claude" ? ["--scope", "user"] : []]).status === 0;
}

/**
 * Undoes our part only. The whole file is not restored: a running session may have written to it
 * since, and that would be lost. Says what is really there afterwards.
 */
function putBack(name: Client, old: Entry | undefined): string {
  try {
    let is = entry(servers(name));
    if (is && ours(is) && is.command !== old?.command) { remove(name); is = entry(servers(name)); }
    if (old && !is) { add(name, old.command); is = entry(servers(name)); }
    if (is?.command === old?.command) return old ? "The earlier registration is in place." : "Ridge's entry was taken back.";
  } catch { /* said below */ }
  return `The entry called "${NAME}" could not be put back as it was. Check it with "${name} mcp get ${NAME}".`;
}

export function install(name: Client, binary: string, dry = false): string {
  const before = servers(name);
  const now = entry(before);
  if (now && !ours(now)) throw new Stop(`${name} already has a server called "${NAME}" that this script did not add. Nothing was changed.`);
  const target = place(binary, dry);
  if (now?.command === target) return "Already registered with this build. Nothing was changed.";
  if (now && customised(name, before)) {
    throw new Stop(`The entry "${NAME}" has settings that were added by hand, and an update would drop them. Nothing was changed. Note them, run uninstall and install, then add them again.`);
  }
  if (dry) return `Would register "${NAME}" with ${name}, running ${target} mcp.`;
  const was = { others: others(before), rest: rest(name) };
  const copy = backup(name);
  let problem = "";
  try {
    // Claude Code refuses to add over an existing entry, so an older one of ours goes first.
    if (now && !remove(name)) problem = "The older entry could not be replaced.";
    else if (!add(name, target)) problem = "The client did not save the entry.";
    else {
      const after = servers(name);
      if (entry(after)?.command !== target) problem = "The client did not save the entry.";
      else if (others(after) !== was.others || rest(name) !== was.rest) problem = "Something else in the configuration changed at the same time.";
    }
  } catch (error) {
    problem = error instanceof Stop ? error.message : "The configuration could not be checked.";
  }
  if (problem) throw new Stop(`${problem} ${putBack(name, now)}${copy ? ` Backup: ${copy}` : ""}`);
  return `Registered. ${copy ? `Backup: ${copy}` : "There was no configuration before."}\nStart a new ${name} session to see it.`;
}

export function uninstall(name: Client): string {
  const before = servers(name);
  const now = entry(before);
  if (!now) return "Not registered. Nothing was changed.";
  if (!ours(now)) throw new Stop(`The server called "${NAME}" was not added by this script. Nothing was changed.`);
  backup(name);
  if (!remove(name) || entry(servers(name))) throw new Stop("The client did not remove the entry.");
  if (others(servers(name)) !== others(before)) throw new Stop("Removed, but another server changed at the same time. Compare with the backup.");
  return "Removed. The copied program and the backups are kept.";
}

/** Asks the client itself to connect. No model is called. */
export async function verify(name: Client): Promise<string> {
  const now = entry(servers(name));
  if (!now) throw new Stop("Not registered.");
  if (!ours(now)) throw new Stop(`The server called "${NAME}" was not added by this script, so it was not started.`);
  handshake(now.command);
  if (name === "claude") {
    const out = client("claude", ["mcp", "get", NAME]).stdout;
    if (/not trusted|not checked/i.test(out)) return "Registered, and the server answers. Claude Code did not try it, because this folder is not trusted yet.";
    if (!/Status:.*Connected/i.test(out)) throw new Stop("Claude Code could not connect to it.");
    return "Claude Code connected to it.";
  }
  // `codex mcp list` never starts a server, so ask Codex's app server for its status.
  const child = spawn(windows ? "codex.exe" : "codex", ["app-server"], { stdio: ["pipe", "pipe", "ignore"], cwd: homedir() });
  let timer: NodeJS.Timeout | undefined;
  try {
    return await new Promise<string>((done, fail) => {
      timer = setTimeout(() => fail(new Stop("Codex did not answer in time.")), 60_000);
      child.on("error", () => fail(new Stop("codex could not be started.")));
      child.on("exit", () => fail(new Stop("Codex ended before it answered.")));
      const say = (o: object) => child.stdin.write(JSON.stringify(o) + "\n");
      let text = "";
      child.stdout.on("data", (chunk) => {
        text += chunk;
        for (let at = text.indexOf("\n"); at !== -1; at = text.indexOf("\n")) {
          let reply: any;
          try { reply = JSON.parse(text.slice(0, at)); } catch { reply = {}; }
          text = text.slice(at + 1);
          if (reply.id === 1) { say({ method: "initialized" }); say({ id: 2, method: "mcpServerStatus/list", params: { serverName: NAME, detail: "toolsAndAuthOnly" } }); }
          if (reply.id !== 2) continue;
          const mine = (reply.result?.data ?? []).find((s: any) => s.name === NAME);
          const names = Object.values(mine?.tools ?? {}).map((t: any) => t.name).sort().join();
          if (names === TOOLS.join()) done("Codex connected to it and lists the four tools.");
          else fail(new Stop("Codex could not connect to it."));
        }
      });
      say({ id: 1, method: "initialize", params: { clientInfo: { name: "ridge-register", version: "1" } } });
    });
  } finally {
    clearTimeout(timer);
    child.removeAllListeners("exit");
    child.stdin.end();
    child.kill();
  }
}

if (process.argv[1] && basename(process.argv[1]) === "register.ts") {
  const [action, name, ...options] = process.argv.slice(2);
  const at = options.indexOf("--binary");
  const binary = at === -1 ? "" : options[at + 1] ?? "";
  const extra = options.filter((o, i) => o !== "--dry-run" && o !== "--binary" && !(at !== -1 && i === at + 1));
  try {
    if ((name !== "claude" && name !== "codex") || extra.length || !["status", "install", "verify", "uninstall"].includes(action)) {
      console.error("usage: register.ts status|install|verify|uninstall claude|codex [--binary /absolute/ridge] [--dry-run]");
      process.exitCode = 2;
    } else if (action === "status") {
      const all = servers(name);
      const now = entry(all);
      console.log(!now ? "Not registered." : ours(now) ? "Registered by this script." : `A different server is called "${NAME}".`);
      console.log(`Other servers for this user: ${all.size - (now ? 1 : 0)}`);
    } else if (action === "install") console.log(install(name, binary, options.includes("--dry-run")));
    else if (action === "uninstall") console.log(uninstall(name));
    else console.log(await verify(name));
  } catch (error) {
    console.error(error instanceof Stop ? error.message : "Stopped by an unexpected problem.");
    process.exitCode = 1;
  }
}
