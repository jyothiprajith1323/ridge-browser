// Registers Ridge's restricted MCP server with Claude Code or Codex for this user, and removes it.
// Node 22.18 or later, no dependencies, Linux (WSL) or Windows.
//
//   node integrations/register/register.ts status    claude|codex
//   node integrations/register/register.ts install   claude|codex --binary /absolute/ridge [--dry-run]
//   node integrations/register/register.ts verify    claude|codex
//   node integrations/register/register.ts uninstall claude|codex
//
// With `--profile personal|development|research|company` install registers the assistant workspace,
// which keeps drafts. Without it, an entry that is there keeps its profile, and a new one gets the four
// tools that keep nothing. To go back to those four, uninstall first. Usually setup.ts calls this.
//
// It uses the client's own `mcp` commands, touches the entry called "ridge" (and "ridge-pages" for setup.ts), and never prints a
// configuration file. Sign-in files are not opened. Run it once in each environment you choose: it
// does not look for others. CLAUDE_CONFIG_DIR, CODEX_HOME and RIDGE_HOME are honoured, for tests.
import { spawn, spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { chmodSync, copyFileSync, existsSync, mkdirSync, readFileSync, renameSync, statSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, isAbsolute, join } from "node:path";

export const NAME = "ridge";
export const PAGES = "ridge-pages";
type Server = typeof NAME | typeof PAGES;
const TOOLS = ["draft.cancel", "draft.create", "draft.list", "guide.read"];
/** The most each server may offer. What the owner allows can be less. */
const MOST: Record<string, string[]> = {
  "ridge-fixture": TOOLS,
  "ridge-workspace": ["draft.cancel", "draft.create", "draft.list", "draft.read", "draft.update", "help.list", "help.read", "request.cancel", "request.create", "request.list", "task.done", "task.due"],
  "ridge-pages": ["page.check", "page.list", "page.screenshot"],
};
export const PROFILES = ["personal", "development", "research", "company"];
/** How long Claude Code waits for a call: longer than Ridge waits for its file, so that a call it gives up on is not done later. */
const TIMEOUT: Record<Server, number> = { [NAME]: 45_000, [PAGES]: 180_000 };
/** What earlier versions of this script wrote. They do not count as settings of the owner. */
const EARLIER: Record<Server, number> = { [NAME]: 10_000, [PAGES]: 60_000 };
const windows = process.platform === "win32";

export class Stop extends Error {}

export type Client = "claude" | "codex";
export interface Entry { command: string; args: string[] }
/** The name an assistant has in the workspace. Fixed here, not taken from what a client says. */
export const AS: Record<Client, string> = { claude: "claude-code", codex: "codex" };

const digest = (data: string | Buffer) => createHash("sha256").update(data).digest("hex");

/** Where the server is copied, so that rebuilding or removing a checkout does not break a client. */
export function home(): string {
  return process.env.RIDGE_HOME ?? (windows ? join(process.env.LOCALAPPDATA ?? join(homedir(), "AppData", "Local"), "Ridge") : join(homedir(), ".local", "share", "ridge"));
}
export const workspace = () => join(home(), "assistant");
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

/** The entry under one of our names, whoever wrote it. */
export const current = (name: Client, server: Server) => entry(servers(name), server);
/** Our entry as it is now, or nothing. */
export function registered(name: Client, server: Server): Entry | undefined {
  const now = current(name, server);
  return now && ours(server, now) ? now : undefined;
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

function entry(all: Map<string, unknown>, server: Server): Entry | undefined {
  const found = all.get(server) as any;
  if (!found) return undefined;
  const at = found.transport ?? found;
  return { command: String(at.command ?? ""), args: Array.isArray(at.args) ? at.args.map(String) : [] };
}
/** Exactly a place this script copies to: <home>/mcp/<16 hex digits>/ridge. */
const place16 = (folder: string) => join(home(), "mcp", folder, windows ? "ridge.exe" : "ridge");
/** The page tools are scripts: <home>/pages/<16 hex digits>/integrations/... */
export const pageScript = (folder: string) => join(home(), "pages", folder, "integrations", "experimental", "ridge_browser_mcp.ts");
const HEX = /^[0-9a-f]{16}$/;
const inWorkspace = (args: string[]) => args.length === 6 && args[0] === "--workspace" && isAbsolute(args[1])
  && args[2] === "--as" && Object.values(AS).includes(args[3]) && args[4] === "--profile" && PROFILES.includes(args[5]);
/** Exactly an entry this script writes, now or in its first version. */
const ours = (server: Server, e: Entry) => {
  const [first, ...rest] = e.args;
  if (server === PAGES) {
    const folder = basename(dirname(dirname(dirname(first ?? ""))));
    return isAbsolute(e.command) && HEX.test(folder) && first === pageScript(folder) && rest[0] === "--enable-experimental"
      && rest[1] === "--pages" && rest[3] === "--ridge" && inWorkspace(rest.slice(5));
  }
  const folder = basename(dirname(e.command));
  return HEX.test(folder) && e.command === place16(folder) && first === "mcp" && (rest.length === 0 || inWorkspace(rest));
};
const same = (a: Entry | undefined, b: Entry | undefined) => JSON.stringify(a && [a.command, a.args]) === JSON.stringify(b && [b.command, b.args]);
/** Codex prints the same settings with their keys in a different order from one call to the next. */
export const sorted = (value: unknown): unknown => Array.isArray(value) ? value.map(sorted)
  : value !== null && typeof value === "object"
    ? Object.entries(value).sort(([a], [b]) => (a < b ? -1 : 1)).map(([k, v]) => [k, sorted(v)]) : value;
const others = (all: Map<string, unknown>, server: Server) => digest(JSON.stringify(sorted(Object.fromEntries([...all].filter(([n]) => n !== server)))));

const table = (server: Server) => new RegExp(`^\\s*\\[\\s*mcp_servers\\.(${server}|"${server}")\\s*[\\].]`);

/** Whether a person added something to our entry, such as an approval rule. An update would drop it. */
function customised(name: Client, all: Map<string, unknown>, server: Server): boolean {
  if (name === "claude") {
    const { type, command, args, timeout, env, ...more } = all.get(server) as any;
    return Object.keys(more).length > 0 || ![TIMEOUT[server], EARLIER[server]].includes(timeout) || Object.keys(env ?? {}).length > 0;
  }
  let mine = false;
  const lines = readFileSync(configFile(name), "utf8").split("\n").filter((line) => {
    if (/^\s*\[/.test(line)) mine = table(server).test(line);
    return mine && line.trim() !== "" && !/^\s*#/.test(line);
  }).map((line) => line.replace(/\s/g, "").split("=")[0]);
  return lines.join() !== `[mcp_servers.${server}],command,args`; // exactly what `codex mcp add` writes
}

/** What a person would miss besides servers: for Claude Code the settings file, which holds hooks, and the account. */
function rest(name: Client, server: Server): string {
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
    if (/^\s*\[/.test(line)) mine = table(server).test(line);
    return line.trim() !== "" && (!mine || /^\s*#/.test(line)); // a comment there belongs to what follows
  }).join("\n"));
}

/** Talks to the server itself and returns its tools. More than the list above is refused. */
export function handshake(command: string, args: string[]): string[] {
  const say = (o: object) => JSON.stringify({ jsonrpc: "2.0", ...o }) + "\n";
  const out = spawnSync(command, args, {
    encoding: "utf8", timeout: 60_000,
    input: say({ id: 1, method: "initialize", params: { protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "ridge-register", version: "1" } } })
      + say({ method: "notifications/initialized" }) + say({ id: 2, method: "tools/list" }),
  });
  try {
    const [first, second] = out.stdout.trim().split("\n").map((l) => JSON.parse(l));
    const server = first.result.serverInfo.name;
    const names: string[] = second.result.tools.map((t: any) => t.name).sort();
    const expected = args.length === 1 ? "ridge-fixture" : args[0] === "mcp" ? "ridge-workspace" : "ridge-pages";
    const fits = server === expected && names.every((n) => MOST[server].includes(n)) && (server !== "ridge-fixture" || names.join() === TOOLS.join());
    if (out.status === 0 && fits) return names;
  } catch { /* said below */ }
  throw new Stop("That program is not one of Ridge's restricted MCP servers, so it was not registered.");
}

export function place(binary: string, dry: boolean): string {
  if (!isAbsolute(binary) || !existsSync(binary) || !statSync(binary).isFile()) throw new Stop("Give --binary the absolute path of a built ridge program.");
  handshake(binary, ["mcp"]);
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
  if (!dry) handshake(target, ["mcp"]);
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

function add(name: Client, server: Server, { command, args }: Entry): boolean {
  const out = name === "claude"
    ? client("claude", ["mcp", "add-json", server, JSON.stringify({ type: "stdio", command, args, timeout: TIMEOUT[server] }), "--scope", "user"])
    : client("codex", ["mcp", "add", server, "--", command, ...args]);
  return out.status === 0;
}
function remove(name: Client, server: Server): boolean {
  return client(name, ["mcp", "remove", server, ...name === "claude" ? ["--scope", "user"] : []]).status === 0;
}

/**
 * Undoes our part only. The whole file is not restored: a running session may have written to it
 * since, and that would be lost. Says what is really there afterwards.
 */
function putBack(name: Client, server: Server, old: Entry | undefined): string {
  try {
    let is = entry(servers(name), server);
    if (is && ours(server, is) && !same(is, old)) { remove(name, server); is = entry(servers(name), server); }
    if (old && !is) { add(name, server, old); is = entry(servers(name), server); }
    if (same(is, old)) return old ? "The earlier registration is in place." : "Ridge's entry was taken back.";
  } catch { /* said below */ }
  return `The entry called "${server}" could not be put back as it was. Check it with "${name} mcp get ${server}".`;
}

/** Stops if an update of our entry would drop something that a person added. */
export function adjustable(name: Client, server: Server): void {
  if (!customised(name, servers(name), server)) return;
  throw new Stop(`The entry "${server}" of ${name} has settings that were added by hand, and an update would drop them. Nothing was changed. Note them, run uninstall and install, then add them again.`);
}

/**
 * Puts one entry of ours in place, or leaves everything as it was. `make(true)` only says what the
 * entry would be. `make(false)` also prepares it, and runs once nothing stands in the way.
 */
export function put(name: Client, server: Server, make: (dry: boolean) => Entry, dry = false): string {
  const before = servers(name);
  const now = entry(before, server);
  if (now && !ours(server, now)) throw new Stop(`${name} already has a server called "${server}" that this script did not add. Nothing was changed.`);
  let wanted = make(true);
  if (same(now, wanted)) return "Already registered with this build. Nothing was changed.";
  if (now) adjustable(name, server);
  if (!dry) wanted = make(false);
  if (dry) return `Would register "${server}" with ${name}, running ${wanted.command} ${wanted.args.join(" ")}.`;
  if (!ours(server, wanted)) throw new Stop("The entry would not be recognised later, so it was not added.");
  const was = { others: others(before, server), rest: rest(name, server) };
  const copy = backup(name);
  let problem = "";
  try {
    // Claude Code refuses to add over an existing entry, so an older one of ours goes first.
    if (now && !remove(name, server)) problem = "The older entry could not be replaced.";
    else if (!add(name, server, wanted)) problem = "The client did not save the entry.";
    else {
      const after = servers(name);
      if (!same(entry(after, server), wanted)) problem = "The client did not save the entry.";
      else if (others(after, server) !== was.others || rest(name, server) !== was.rest) problem = "Something else in the configuration changed at the same time.";
    }
  } catch (error) {
    problem = error instanceof Stop ? error.message : "The configuration could not be checked.";
  }
  if (problem) throw new Stop(`${problem} ${putBack(name, server, now)}${copy ? ` Backup: ${copy}` : ""}`);
  return `Registered. ${copy ? `Backup: ${copy}` : "There was no configuration before."}\nStart a new ${name} session to see it.`;
}

/** The version of the workspace's file, from SQLite's own header. 0: there is none. */
export function form(): number {
  const file = join(workspace(), "assistant.db");
  return existsSync(file) ? readFileSync(file).readUInt32BE(60) : 0;
}
/** One command of the owner's program, and its first line. */
export const ask = (ridge: string, ...args: string[]) =>
  (spawnSync(ridge, ["assistant", "--workspace", workspace(), ...args], { encoding: "utf8", timeout: 60_000, stdio: ["ignore", "pipe", "ignore"] }).stdout ?? "").split(/\r?\n/)[0];
/** The same after the program has opened the file, which finishes or undoes a change that was cut short. */
export function settled(ridge: string): number {
  if (form() > 0) ask(ridge, "status");
  return form();
}
/** Whether any entry of ours, of either client, works with the workspace now. One that cannot be read counts. */
const shared = () => (["claude", "codex"] as const).some((client) => {
  try { return ([NAME, PAGES] as const).some((server) => registered(client, server)?.args.includes("--workspace")); } catch {
    return existsSync(configFile(client)) && readFileSync(configFile(client), "utf8").includes("--workspace");
  }
});

/** Makes the workspace if there is none, and this assistant's place in it. Existing drafts and permissions stay. */
export function enroll(ridge: string, name: Client, profile: string): string[] {
  if (!PROFILES.includes(profile)) throw new Stop(`The profile must be one of: ${PROFILES.join(", ")}.`);
  const out = spawnSync(ridge, ["assistant", "--workspace", workspace(), "enroll", AS[name], profile], { encoding: "utf8", timeout: 60_000 });
  if (out.status !== 0) throw new Stop("The assistant workspace could not be prepared, so nothing was registered.");
  return ["--workspace", workspace(), "--as", AS[name], "--profile", profile];
}

/** The profile an entry of ours has now, or nothing. */
export function profileOf(name: Client): string {
  const now = entry(servers(name), NAME);
  return now && ours(NAME, now) && now.args.includes("--profile") ? now.args.at(-1)! : "";
}

export function install(name: Client, binary: string, dry = false, given = ""): string {
  const profile = given || profileOf(name);
  if (profile && !PROFILES.includes(profile)) throw new Stop(`The profile must be one of: ${PROFILES.join(", ")}.`);
  return put(name, NAME, (only) => {
    const command = place(binary, only);
    if (!profile) return { command, args: ["mcp"] };
    if (only) return { command, args: ["mcp", "--workspace", workspace(), "--as", AS[name], "--profile", profile] };
    if (form() > 0 && ask(command, "status") === "older" && shared()) {
      throw new Stop("Another entry of Ridge's still needs the drafts in their earlier form. Use upgrade.ts, which moves all of them together. Nothing was changed.");
    }
    const args = ["mcp", ...enroll(command, name, profile)];
    handshake(command, args);
    return { command, args };
  }, dry);
}

export function uninstall(name: Client, server: Server = NAME): string {
  const before = servers(name);
  const now = entry(before, server);
  if (!now) return "Not registered. Nothing was changed.";
  if (!ours(server, now)) throw new Stop(`The server called "${server}" was not added by this script. Nothing was changed.`);
  backup(name);
  if (!remove(name, server) || entry(servers(name), server)) throw new Stop("The client did not remove the entry.");
  if (others(servers(name), server) !== others(before, server)) throw new Stop("Removed, but another server changed at the same time. Compare with the backup.");
  return "Removed. The copied program and the backups are kept.";
}

/** Asks the client itself to connect. No model is called. */
export async function verify(name: Client, server: Server = NAME): Promise<string> {
  const now = entry(servers(name), server);
  if (!now) throw new Stop("Not registered.");
  if (!ours(server, now)) throw new Stop(`The server called "${server}" was not added by this script, so it was not started.`);
  const tools = handshake(now.command, now.args);
  if (name === "claude") {
    const out = client("claude", ["mcp", "get", server]).stdout;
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
          if (reply.id === 1) { say({ method: "initialized" }); say({ id: 2, method: "mcpServerStatus/list", params: { serverName: server, detail: "toolsAndAuthOnly" } }); }
          if (reply.id !== 2) continue;
          const mine = (reply.result?.data ?? []).find((s: any) => s.name === server);
          const names = Object.values(mine?.tools ?? {}).map((t: any) => t.name).sort().join();
          if (mine && names === tools.join()) done(`Codex connected to it and lists ${tools.length} tools.`);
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

/** What is registered under a name, for a person to read. */
export function status(name: Client, server: Server = NAME): string {
  const now = entry(servers(name), server);
  if (!now) return "Not registered.";
  if (!ours(server, now)) return `A different server is called "${server}".`;
  return now.args.includes("--profile") ? `Registered by this script, for the profile ${now.args.at(-1)}.` : "Registered by this script.";
}

if (process.argv[1] && basename(process.argv[1]) === "register.ts") {
  const [action, name, ...options] = process.argv.slice(2);
  const take = (option: string) => {
    const at = options.indexOf(option);
    return at === -1 ? "" : options.splice(at, 2)[1] ?? "";
  };
  const binary = take("--binary");
  const profile = take("--profile");
  const dry = options.includes("--dry-run");
  const extra = options.filter((o) => o !== "--dry-run");
  try {
    if ((name !== "claude" && name !== "codex") || extra.length || !["status", "install", "verify", "uninstall"].includes(action)) {
      console.error("usage: register.ts status|install|verify|uninstall claude|codex [--binary /absolute/ridge] [--profile PROFILE] [--dry-run]");
      process.exitCode = 2;
    } else if (action === "status") {
      const all = servers(name);
      console.log(status(name));
      console.log(`Other servers for this user: ${all.size - (all.has(NAME) ? 1 : 0)}`);
    } else if (action === "install") console.log(install(name, binary, dry, profile));
    else if (action === "uninstall") console.log(uninstall(name));
    else console.log(await verify(name));
  } catch (error) {
    console.error(error instanceof Stop ? error.message : "Stopped by an unexpected problem.");
    process.exitCode = 1;
  }
}
