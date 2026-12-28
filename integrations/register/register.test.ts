// Registration against throwaway configuration folders. The default run uses a small stand-in for
// Claude Code. With RIDGE_REAL_CLIENTS=1 and RIDGE_BINARY set, the installed clients are used too,
// still with throwaway folders and without signing in or calling a model.
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { chmodSync, existsSync, mkdirSync, mkdtempSync, readFileSync, readdirSync, rmSync, statSync, writeFileSync } from "node:fs";
import { homedir, tmpdir } from "node:os";
import { delimiter, join } from "node:path";
import { test } from "node:test";
import { sorted } from "./register.ts";

const program = join(import.meta.dirname, "register.ts");
const posix = { skip: process.platform === "win32" }; // the stand-ins are scripts, which Windows cannot start directly
const real = { skip: process.env.RIDGE_REAL_CLIENTS !== "1" };

const SERVER = `#!${process.execPath}
const FORM = 2, fs = require("node:fs"), at = process.argv.indexOf("--workspace");
const space = at !== -1, file = space && process.argv[at + 1] + "/assistant.db";
// The workspace is only its version number, where SQLite has it.
const form = () => (file && fs.existsSync(file) ? fs.readFileSync(file).readUInt32BE(60) : 0);
const write = (n) => { fs.mkdirSync(process.argv[at + 1], { recursive: true }); const b = Buffer.alloc(64); b.writeUInt32BE(n, 60); fs.writeFileSync(file, b); };
if (process.argv[2] === "assistant") {
  const [command, value] = process.argv.slice(at + 2);
  if (process.env.FAKE_NO_SPACE) process.exit(1);
  if (command === "enroll") { if (form() > FORM) process.exit(1); write(FORM); if (process.env.FAKE_KILL) process.kill(process.ppid, "SIGKILL"); }
  if (command === "status" && form() < FORM) { console.log("older"); process.exit(3); }
  if (command === "step-back") { if (process.env.FAKE_BUSY) { console.log("connected"); process.exit(3); } write(Number(value)); console.log("ok"); }
  process.exit(0);
}
if (space && form() !== FORM) process.exit(1);
const tools = space ? ["help.list", "help.read", ...process.env.FAKE_EXTRA ? ["shell.run"] : []] : (process.env.FAKE_TOOLS ?? "draft.cancel,draft.create,draft.list,guide.read").split(",");
require("node:readline").createInterface({ input: process.stdin }).on("line", (line) => {
  const m = JSON.parse(line);
  if (m.method === "server/discover") return console.log(JSON.stringify(process.env.FAKE_OLD ? { id: 1, error: {} } : { id: 1, result: { supportedVersions: ["2026-07-28"] } }));
  if (m.id === 1) console.log(JSON.stringify({ id: 1, result: { serverInfo: { name: space ? "ridge-workspace" : "ridge-fixture" } } }));
  if (m.id === 2) console.log(JSON.stringify({ id: 2, result: { tools: tools.map((name) => ({ name })) } }));
});
`;
const CLAUDE = `#!${process.execPath}
const fs = require("node:fs"), file = process.env.CLAUDE_CONFIG_DIR + "/.claude.json";
const [first, action, name, json] = process.argv.slice(2);
if (first === "--version") process.exit(0);
// Breaks from the first add on, as if the client had been removed or hung half way through.
if (process.env.FAKE_BREAK && action === "add-json" && !fs.existsSync(process.env.FAKE_BREAK)) { fs.writeFileSync(process.env.FAKE_BREAK, ""); process.exit(1); }
const c = fs.existsSync(file) ? JSON.parse(fs.readFileSync(file)) : {};
c.mcpServers ??= {};
if (action === "add-json") {
  if (c.mcpServers[name] || process.env.FAKE_FAIL) process.exit(1);
  c.mcpServers[name] = JSON.parse(json);
  if (process.env.FAKE_MEDDLE) c.mcpServers.other = { command: "changed" };
} else if (action === "remove") { if (!c.mcpServers[name]) process.exit(1); delete c.mcpServers[name]; }
else if (action === "get") { console.log("Status: Connected"); process.exit(0); }
fs.writeFileSync(file, JSON.stringify(c));
`;

// A config.toml in the form that Codex writes, its three commands and its app server.
const CODEX = `#!${process.execPath}
const fs = require("node:fs"), file = process.env.CODEX_HOME + "/config.toml";
const a = process.argv.slice(2);
if (a[0] === "--version") process.exit(0);
if (process.env.CODEX_BROKEN) process.exit(1);
const read = () => { const all = {}; let n; for (const l of (fs.existsSync(file) ? fs.readFileSync(file, "utf8") : "").split("\\n")) { const h = /^\\[mcp_servers\\.(.+)\\]/.exec(l); if (h) all[n = h[1]] = {}; else if (l.includes("=")) all[n][l.split(" = ")[0]] = JSON.parse(l.split(" = ").slice(1).join(" = ")); } return all; };
const save = (all) => fs.writeFileSync(file, Object.entries(all).map(([n, e]) => "[mcp_servers." + n + "]\\ncommand = " + JSON.stringify(e.command) + "\\nargs = " + JSON.stringify(e.args) + "\\n").join("\\n"));
if (a[0] === "mcp") { const all = read(); if (process.env.CODEX_FAIL && a[1] === "add") process.exit(1);
  if (a[1] === "list") console.log(JSON.stringify(Object.entries(all).map(([name, e]) => ({ name, transport: { type: "stdio", ...e } }))));
  if (a[1] === "add") { all[a[2]] = { command: a[4], args: a.slice(5) }; save(all); }
  if (a[1] === "remove") { delete all[a[2]]; save(all); }
  process.exit(0); }
require("node:readline").createInterface({ input: process.stdin }).on("line", (l) => { const m = JSON.parse(l); if (m.id === 1) console.log(JSON.stringify({ id: 1, result: {} })); if (m.id === 2) console.log(JSON.stringify({ id: 2, result: { data: [{ name: m.params.serverName, tools: { a: { name: "help.list" }, b: { name: "help.read" } } }] } })); });
`;

function setup(t: { after: (f: () => void) => void }, binary?: string) {
  const base = mkdtempSync(join(tmpdir(), "ridge-register-"));
  t.after(() => rmSync(base, { recursive: true, force: true }));
  const write = (path: string, text: string) => { writeFileSync(join(base, path), text); chmodSync(join(base, path), 0o700); };
  for (const folder of ["bin", "claude", "codex"]) mkdirSync(join(base, folder));
  write("ridge", SERVER);
  if (!binary) write("bin/claude", CLAUDE);
  const call = (args: string[], env: Record<string, string> = {}) => spawnSync(process.execPath, [program, ...args], {
    encoding: "utf8",
    env: { ...process.env, PATH: binary ? process.env.PATH : join(base, "bin") + delimiter + process.env.PATH, RIDGE_HOME: join(base, "home"),
      CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex"), ...env },
  });
  return { base, call, server: binary ?? join(base, "ridge"), config: join(base, "claude", ".claude.json") };
}
const seed = JSON.stringify({ hooks: { Stop: [1] }, oauthAccount: { id: "account-canary" }, mcpServers: { other: { type: "stdio", command: "other", args: [], env: { TOKEN: "token-canary" } } } });

test("add, repeat, update and remove leave everything else alone", posix, (t) => {
  const { base, call, server, config } = setup(t);
  writeFileSync(config, seed);
  const install = ["install", "claude", "--binary", server];
  assert.match(call([...install, "--dry-run"]).stdout, /Would register/);
  assert.equal(readFileSync(config, "utf8"), seed);
  assert.ok(!existsSync(join(base, "home")));

  const first = call(install);
  assert.match(first.stdout, /^Registered\./, first.stderr);
  const once = readFileSync(config, "utf8");
  const { ridge, ...rest } = JSON.parse(once).mcpServers;
  assert.ok(ridge.command.startsWith(join(base, "home", "mcp")));
  assert.deepEqual(rest, JSON.parse(seed).mcpServers);
  assert.match(call(install).stdout, /Already registered/);
  assert.equal(readFileSync(config, "utf8"), once);
  assert.match(call(["verify", "claude"]).stdout, /connected/);

  writeFileSync(server, SERVER + "// a newer build\n");
  assert.match(call(install).stdout, /^Registered\./);
  assert.notEqual(JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge.command, ridge.command);
  assert.ok(existsSync(ridge.command), "a running session keeps its copy");

  assert.match(call(["uninstall", "claude"]).stdout, /^Removed/);
  assert.deepEqual(JSON.parse(readFileSync(config, "utf8")), JSON.parse(seed));
  assert.match(call(["uninstall", "claude"]).stdout, /Not registered/);
  for (const name of readdirSync(join(base, "home", "backups"))) assert.equal(statSync(join(base, "home", "backups", name)).mode & 0o777, 0o600);
});

test("a first registration works where there was no configuration", posix, (t) => {
  const { call, server, config } = setup(t);
  assert.match(call(["install", "claude", "--binary", server]).stdout, /no configuration before/);
  assert.equal(Object.keys(JSON.parse(readFileSync(config, "utf8")).mcpServers).join(), "ridge");
});

test("a failed update keeps the earlier registration", posix, (t) => {
  const { base, call, server, config } = setup(t);
  writeFileSync(config, seed);
  call(["install", "claude", "--binary", server]);
  const before = readFileSync(config, "utf8");
  writeFileSync(server, SERVER + "// a newer build\n");
  const out = call(["install", "claude", "--binary", server], { FAKE_BREAK: join(base, "broken") });
  assert.equal(out.status, 1);
  assert.match(out.stderr, /earlier registration is in place/);
  assert.deepEqual(JSON.parse(readFileSync(config, "utf8")), JSON.parse(before));
});

test("an update does not drop settings added by hand", posix, (t) => {
  const { call, server, config } = setup(t);
  call(["install", "claude", "--binary", server]);
  const mine = JSON.parse(readFileSync(config, "utf8"));
  mine.mcpServers.ridge.alwaysLoad = true;
  writeFileSync(config, JSON.stringify(mine));
  writeFileSync(server, SERVER + "// a newer build\n");
  const out = call(["install", "claude", "--binary", server]);
  assert.equal(out.status, 1);
  assert.match(out.stderr, /added by hand/);
  assert.deepEqual(JSON.parse(readFileSync(config, "utf8")), mine);
});

test("the first version's entry becomes a workspace entry, and a failure puts the old one back", posix, (t) => {
  const { base, call, server, config } = setup(t);
  writeFileSync(config, seed);
  call(["install", "claude", "--binary", server]);
  const old = readFileSync(config, "utf8");
  const install = ["install", "claude", "--binary", server, "--profile", "company"];
  for (const env of [{ FAKE_BREAK: join(base, "broken") }, { FAKE_NO_SPACE: "1" }, { FAKE_EXTRA: "1" }]) {
    assert.equal(call(install, env as Record<string, string>).status, 1);
    assert.deepEqual(JSON.parse(readFileSync(config, "utf8")), JSON.parse(old));
  }
  assert.match(call(install).stdout, /^Registered\./);
  const { ridge } = JSON.parse(readFileSync(config, "utf8")).mcpServers;
  assert.deepEqual(ridge.args, ["mcp", "--workspace", join(base, "home", "assistant"), "--as", "claude-code", "--profile", "company"]);
  assert.match(call(install).stdout, /Already registered/);
  assert.match(call(["status", "claude"]).stdout, /for the profile company/);
  // An update without a profile keeps it, and an entry of an earlier version is not taken for one made by hand.
  const older = JSON.parse(readFileSync(config, "utf8"));
  older.mcpServers.ridge.timeout = 10_000;
  writeFileSync(config, JSON.stringify(older));
  writeFileSync(server, SERVER + "// a newer build\n");
  assert.match(call(["install", "claude", "--binary", server]).stdout, /^Registered\./);
  const updated = JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge;
  assert.deepEqual(updated.args, ridge.args);
  assert.ok(updated.command !== ridge.command && updated.timeout > 30_000);
  assert.match(call(["verify", "claude"]).stdout, /connected/);
  assert.match(call(["install", "claude", "--binary", server, "--profile", "other"]).stderr, /must be one of/);
  // Something close to our entry is not ours.
  const c = JSON.parse(readFileSync(config, "utf8"));
  c.mcpServers.ridge.args[4] = "somebody";
  writeFileSync(config, JSON.stringify(c));
  assert.match(call(["uninstall", "claude"]).stderr, /not added by this script/);
});

const setupProgram = join(import.meta.dirname, "../setup/setup.ts");
test("setup registers what it finds, repeats without a change, and removes only its own", posix, (t) => {
  const { base, server, config } = setup(t);
  // Only the stand-in is on the path, so an installed Codex is not found.
  const run = (...args: string[]) => spawnSync(process.execPath, [setupProgram, ...args], { encoding: "utf8", env: {
    PATH: join(base, "bin"), HOME: base, RIDGE_HOME: join(base, "home"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex") } });
  writeFileSync(config, seed);
  assert.match(run("--check").stdout, /Not registered/);
  assert.equal(readFileSync(config, "utf8"), seed);
  const first = run("--binary", server);
  assert.equal(first.status, 0, first.stdout + first.stderr);
  assert.match(first.stdout, /claude: Registered\.[\s\S]*connected[\s\S]*assistant status/);
  assert.ok(existsSync(join(base, "home", "bin", "ridge")));
  const once = readFileSync(config, "utf8");
  assert.match(run("--binary", server).stdout, /Already registered/);
  assert.equal(readFileSync(config, "utf8"), once);
  const profile = () => JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge.args.at(-1);
  assert.equal(profile(), "personal");
  assert.equal(run("--binary", server, "--profile", "company").status, 0);
  assert.equal(run("--binary", server).status, 0);
  assert.equal(profile(), "company", "running it again does not move it");
  const good = readFileSync(config, "utf8");
  writeFileSync(config, "{ broken");
  assert.match(run("--binary", server).stdout, /claude: FAILED\. Claude Code's configuration cannot be read/);
  writeFileSync(config, good);
  mkdirSync(join(base, "site"));
  if (process.platform === "linux") {
    const pages = run("--binary", server, "--pages", join(base, "site"));
    assert.equal(pages.status, 0, pages.stdout + pages.stderr);
    const entry = JSON.parse(readFileSync(config, "utf8")).mcpServers["ridge-pages"];
    assert.ok(existsSync(entry.args[0]) && entry.args.includes(join(base, "site")));
    assert.match(run("--check").stdout, /Page checks: Registered/);
    assert.equal(run("--binary", server, "--pages", base + "/none").status, 1);
  }
  assert.equal(run("--remove").status, 0);
  assert.deepEqual(JSON.parse(readFileSync(config, "utf8")), JSON.parse(seed));
  assert.equal(run("--nonsense").status, 2);
  const packed = join(base, "packed");
  assert.equal(run("--pack", packed, "--binary", server).status, 0);
  assert.ok(existsSync(join(packed, "setup.cmd")) && existsSync(join(packed, "ridge")));
  const out = spawnSync(process.execPath, [join(packed, "integrations/setup/setup.ts")], { encoding: "utf8", env: {
    PATH: join(base, "bin"), HOME: base, RIDGE_HOME: join(base, "home2"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex") } });
  assert.equal(out.status, 0, out.stdout + out.stderr);
});

const upgradeProgram = join(import.meta.dirname, "../setup/upgrade.ts");
test("an upgrade keeps what an entry is, can be repeated, and can be taken back", posix, (t) => {
  const { base, call, server, config } = setup(t);
  const run = (args: string[], env = {}) => spawnSync(process.execPath, [upgradeProgram, ...args], { encoding: "utf8", env: {
    PATH: join(base, "bin"), HOME: base, RIDGE_HOME: join(base, "home"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex"), ...env } });
  const read = () => JSON.parse(readFileSync(config, "utf8"));
  writeFileSync(config, seed);
  assert.match(run(["--binary", server]).stderr, /nothing to upgrade/);
  call(["install", "claude", "--binary", server]);
  const old = read();
  const newer = join(base, "newer");
  writeFileSync(newer, SERVER + "// a newer build\n", { mode: 0o700 });

  assert.match(run(["--check", "--binary", newer]).stdout, /claude, ridge: keeps nothing\. It would get the new build\./);
  assert.match(run(["--binary", newer], { FAKE_OLD: "1" }).stderr, /does not answer in version/);
  assert.match(run(["--rollback"]).stderr, /no upgrade to take back/);
  assert.deepEqual(read(), old);

  // The client breaks half way: the old entry is back.
  const broken = run(["--binary", newer], { FAKE_BREAK: join(base, "broken") });
  assert.equal(broken.status, 1);
  assert.match(broken.stderr, /Everything was taken back/);
  assert.deepEqual(read(), old);

  const done = run(["--binary", newer]);
  assert.equal(done.status, 0, done.stderr);
  assert.match(done.stdout, /upgraded, and claude connected to it \(keeps nothing\)/);
  const now = read();
  assert.notEqual(now.mcpServers.ridge.command, old.mcpServers.ridge.command);
  assert.deepEqual(now.mcpServers.ridge.args, ["mcp"], "drafts are not kept without being asked");
  assert.match(run(["--binary", newer]).stdout, /Already at this build/);
  assert.deepEqual(read(), now);

  assert.match(run(["--rollback"]).stdout, /earlier build is registered again/);
  assert.deepEqual(read(), old);
  assert.equal(run(["--rollback"]).status, 1);

  // Keeping drafts is a choice of its own, and goes back too.
  assert.equal(run(["--binary", newer, "--keep-drafts", "company"]).status, 0);
  assert.equal(read().mcpServers.ridge.args.at(-1), "company");
  assert.deepEqual(read().mcpServers.other, old.mcpServers.other);
  // An entry that someone changed since is not overwritten.
  for (const [at, value] of [[6, "research"], [4, "somebody"]] as const) {
    const changed = read();
    changed.mcpServers.ridge.args[at] = value;
    writeFileSync(config, JSON.stringify(changed));
    assert.match(run(["--rollback"]).stderr, /changed after the upgrade/);
    assert.deepEqual(read(), changed);
  }
  // A program that was altered is no way back, so nothing starts.
  writeFileSync(config, JSON.stringify(old));
  writeFileSync(old.mcpServers.ridge.command, SERVER + "// altered\n");
  assert.match(run(["--binary", newer]).stderr, /missing or was changed/);
  assert.deepEqual(read(), old);
  assert.equal(run(["--binary", newer, "--keep-drafts", "other"]).status, 2);
});

test("an upgrade of the shared workspace is never left half done", posix, (t) => {
  const { base, call, server, config } = setup(t);
  const run = (args: string[], env = {}, script = upgradeProgram) => spawnSync(process.execPath, [script, ...args], { encoding: "utf8", env: {
    PATH: join(base, "bin"), HOME: base, RIDGE_HOME: join(base, "home"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex"), ...env } });
  const entry = () => JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge;
  const form = () => readFileSync(join(base, "home", "assistant", "assistant.db")).readUInt32BE(60);
  const works = () => assert.match(call(["verify", "claude"]).stdout, /connected/);
  writeFileSync(config, seed);
  call(["install", "claude", "--binary", server, "--profile", "company"]);
  const old = entry();
  assert.equal(form(), 2);
  const newer = join(base, "newer");
  writeFileSync(newer, SERVER.replace("FORM = 2", "FORM = 3"), { mode: 0o700 });

  // A setting added by hand stops every way in before anything is touched.
  const add = (more: object) => { const c = JSON.parse(readFileSync(config, "utf8")); c.mcpServers.ridge = { ...c.mcpServers.ridge, ...more }; writeFileSync(config, JSON.stringify(c)); };
  add({ alwaysLoad: true });
  for (const out of [run(["--binary", newer]), run(["--binary", newer], {}, setupProgram), call(["install", "claude", "--binary", newer])]) {
    assert.equal(out.status, 1);
    assert.match(out.stderr, /added by hand/);
    assert.equal(form(), 2);
  }
  add({ alwaysLoad: undefined });
  assert.deepEqual(entry(), old);
  // The single step would leave another entry behind, so it refuses too.
  assert.match(call(["install", "claude", "--binary", newer]).stderr, /Use upgrade\.ts/);
  works();

  // Cut short after the workspace has moved, then done again, then taken back.
  assert.equal(run(["--binary", newer], { FAKE_KILL: "1" }).signal, "SIGKILL");
  assert.equal(form(), 3);
  const again = run(["--binary", newer]);
  assert.equal(again.status, 0, again.stderr);
  assert.equal(form(), 3);
  works();
  // Refused as a whole while an assistant is connected, or after a change by hand.
  const upgraded = entry();
  assert.match(run(["--rollback"], { FAKE_BUSY: "1" }).stderr, /still connected/);
  add({ alwaysLoad: true });
  assert.match(run(["--rollback"]).stderr, /added by hand/);
  add({ alwaysLoad: undefined });
  assert.deepEqual([entry(), form()], [upgraded, 3]);
  assert.equal(run(["--rollback"]).status, 0);
  assert.deepEqual([entry(), form()], [old, 2]);
  works();
  assert.match(run(["--rollback"]).stderr, /no upgrade to take back/);

  // Setup takes the same way.
  const setUp = run(["--binary", newer], {}, setupProgram);
  assert.equal(setUp.status, 0, setUp.stdout + setUp.stderr);
  assert.deepEqual([form(), entry().args.at(-1)], [3, "company"]);
  assert.equal(run(["--rollback"]).status, 0);
  works();
});

test("a rollback knows what the owner and setup did since the upgrade", posix, (t) => {
  const { base, call, server, config } = setup(t);
  const later = () => { writeFileSync(join(base, "bin", "codex"), CODEX, { mode: 0o700 }); };
  const run = (args: string[], env = {}, script = upgradeProgram) => spawnSync(process.execPath, [script, ...args], { encoding: "utf8", env: {
    PATH: join(base, "bin"), HOME: base, RIDGE_HOME: join(base, "home"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex"), ...env } });
  const register = (args: string[], env = {}) => run(args, env, program);
  const good = (out: { status: number | null; stdout: string; stderr: string }) => { assert.equal(out.status, 0, out.stdout + out.stderr); return out.stdout; };
  const claude = () => JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge;
  const toml = join(base, "codex", "config.toml");
  const codex = () => (existsSync(toml) ? readFileSync(toml, "utf8") : "");
  const form = () => readFileSync(join(base, "home", "assistant", "assistant.db")).readUInt32BE(60);
  const newer = join(base, "newer");
  writeFileSync(newer, SERVER.replace("FORM = 2", "FORM = 3"), { mode: 0o700 });
  writeFileSync(config, seed);
  call(["install", "claude", "--binary", server, "--profile", "company"]);
  const old = claude();

  // Setup upgrades one, adds the other and changes the profile. All of it goes back.
  later();
  good(run(["--binary", newer, "--profile", "personal"], {}, setupProgram));
  assert.equal(claude().args.at(-1), "personal");
  assert.match(codex(), /mcp_servers\.ridge\]/);
  assert.match(good(run(["--rollback"])), /codex, ridge: removed/);
  assert.deepEqual([claude(), codex().includes("ridge"), form()], [old, false, 2]);

  // One that the owner removed stays removed.
  good(register(["install", "codex", "--binary", server, "--profile", "company"]));
  const before = codex();
  good(run(["--binary", newer]));
  good(register(["uninstall", "codex"]));
  good(run(["--rollback"]));
  assert.deepEqual([claude(), codex().includes("ridge"), form()], [old, false, 2]);

  // One that was added by itself is named, and nothing moves.
  good(run(["--binary", newer]));
  good(register(["install", "codex", "--binary", newer, "--profile", "company"]));
  assert.match(run(["--rollback"]).stderr, /of codex was added after the upgrade/);
  assert.equal(form(), 3);
  good(register(["uninstall", "codex"]));
  good(run(["--rollback"]));

  // A client that cannot be read counts as one that needs the earlier form.
  good(register(["install", "codex", "--binary", server, "--profile", "company"]));
  assert.equal(codex(), before);
  assert.match(register(["install", "claude", "--binary", newer], { CODEX_BROKEN: "1" }).stderr, /Use upgrade\.ts/);
  assert.equal(form(), 2);

  // A rollback that a client stopped half way is finished by the next run.
  good(run(["--binary", newer]));
  assert.equal(run(["--rollback"], { CODEX_FAIL: "1" }).status, 1);
  assert.equal(form(), 2);
  good(run(["--binary", newer]));
  assert.equal(form(), 3);
  for (const name of ["claude", "codex"]) assert.match(good(register(["verify", name])), /connected/);
  good(run(["--rollback"]));
  assert.deepEqual([claude(), codex(), form()], [old, before, 2]);
});

test("key order is not a change, and a value or list order is", () => {
  const text = (v: unknown) => JSON.stringify(sorted(v));
  assert.equal(text({ a: { x: "1", y: "2" }, b: [1, 2] }), text({ b: [1, 2], a: { y: "2", x: "1" } }));
  for (const other of [{ a: { x: "1", y: "3" }, b: [1, 2] }, { a: { x: "1", y: "2" }, b: [2, 1] }, { a: { x: "1" }, b: [1, 2] }])
    assert.notEqual(text({ a: { x: "1", y: "2" }, b: [1, 2] }), text(other));
});

test("nothing secret is printed", posix, (t) => {
  const { call, server, config } = setup(t);
  writeFileSync(config, seed);
  for (const args of [["status", "claude"], ["install", "claude", "--binary", server], ["status", "claude"], ["verify", "claude"], ["uninstall", "claude"]]) {
    const out = call(args);
    assert.ok(!(out.stdout + out.stderr).includes("canary"));
  }
});

test("another program, another entry and an unreadable file are refused", posix, (t) => {
  const { base, call, server, config } = setup(t);
  const refused = (args: string[], env = {}) => { const out = call(args, env); assert.equal(out.status, 1, out.stdout); return out.stderr; };
  const install = ["install", "claude", "--binary", server];
  assert.match(refused(install, { FAKE_TOOLS: "draft.cancel,draft.create,draft.list,guide.read,shell.run" }), /not one of Ridge's restricted/);
  assert.match(refused(install, { FAKE_TOOLS: "guide.read" }), /not one of Ridge's restricted/);
  refused(["install", "claude", "--binary", "relative"]);
  refused(["install", "claude", "--binary", join(base, "absent")]);
  assert.ok(!existsSync(config));
  const foreign = JSON.stringify({ mcpServers: { ridge: { command: "/usr/bin/other", args: ["mcp"] } } });
  writeFileSync(config, foreign);
  assert.match(refused(install), /did not add/);
  assert.match(refused(["uninstall", "claude"]), /not added by this script/);
  assert.equal(readFileSync(config, "utf8"), foreign);
  for (const command of [join(base, "home", "mcp-mine", "tool"), join(base, "home", "mcp", "tool"), join(base, "home", "mcp", "0123456789abcdef", "..", "x")]) {
    const near = JSON.stringify({ mcpServers: { ridge: { command, args: ["mcp"] } } });
    writeFileSync(config, near);
    for (const args of [install, ["uninstall", "claude"], ["verify", "claude"]]) refused(args);
    assert.equal(readFileSync(config, "utf8"), near);
  }
  writeFileSync(config, "{ broken");
  assert.match(refused(install), /cannot be read/);
  assert.equal(readFileSync(config, "utf8"), "{ broken");
  assert.equal(call(["install", "gemini"]).status, 2);
});

test("a failed or disturbed add takes back only its own entry", posix, (t) => {
  const { call, server, config } = setup(t);
  writeFileSync(config, seed);
  const install = ["install", "claude", "--binary", server];
  assert.equal(call(install, { FAKE_FAIL: "1" }).status, 1);
  assert.equal(readFileSync(config, "utf8"), seed);
  const out = call(install, { FAKE_MEDDLE: "1" });
  assert.match(out.stderr, /changed at the same time/);
  const after = JSON.parse(readFileSync(config, "utf8"));
  assert.equal(after.mcpServers.ridge, undefined);
  assert.equal(after.mcpServers.other.command, "changed", "the other writer's change is kept");
});

for (const name of ["claude", "codex"] as const) {
  test(`the installed ${name} accepts a first registration`, real, (t) => {
    const { call, server } = setup(t, process.env.RIDGE_BINARY);
    const out = call(["install", name, "--binary", server]);
    assert.match(out.stdout, /no configuration before/, out.stderr);
    assert.match(call(["uninstall", name]).stdout, /^Removed/);
  });
  test(`an update of the installed ${name} works, and stops at settings added by hand`, real, (t) => {
    const { base, call, server, config } = setup(t, process.env.RIDGE_BINARY);
    const file = name === "claude" ? config : join(base, "codex", "config.toml");
    // The same program with a byte added at the end counts as another build and still runs.
    const build = (n: number) => { const path = join(base, `build${n}${process.platform === "win32" ? ".exe" : ""}`); writeFileSync(path, Buffer.concat([readFileSync(server), Buffer.alloc(n)])); chmodSync(path, 0o700); return path; };
    call(["install", name, "--binary", server]);
    const update = call(["install", name, "--binary", build(1)]);
    assert.match(update.stdout, /^Registered\./, update.stderr);
    if (name === "claude") {
      const c = JSON.parse(readFileSync(file, "utf8"));
      c.mcpServers.ridge.alwaysLoad = true;
      writeFileSync(file, JSON.stringify(c));
    } else writeFileSync(file, readFileSync(file, "utf8") + '\n[mcp_servers.ridge.tools."draft.create"]\napproval_mode = "prompt"\n');
    const before = readFileSync(file, "utf8");
    assert.match(call(["install", name, "--binary", build(2)]).stderr, /added by hand/);
    assert.equal(readFileSync(file, "utf8"), before);
  });
  test(`the installed ${name} connects to the workspace, and the real one is not touched`, real, (t) => {
    const { base, call, server } = setup(t, process.env.RIDGE_BINARY);
    const mine = join(homedir(), ".local/share/ridge/assistant/assistant.db");
    const state = () => (existsSync(mine) ? readFileSync(mine).toString("base64") : "none");
    const before = state();
    assert.match(call(["install", name, "--binary", server, "--profile", "development"]).stdout, /^Registered\./);
    assert.match(call(["verify", name]).stdout, name === "claude" ? /connected|answers/ : /lists 9 tools/);
    assert.ok(existsSync(join(base, "home", "assistant", "assistant.db")));
    assert.equal(state(), before);
    assert.match(call(["uninstall", name]).stdout, /^Removed/);
  });
  test(`the installed ${name} accepts, connects and lets go`, real, (t) => {
    const { base, call, server, config } = setup(t, process.env.RIDGE_BINARY);
    const toml = join(base, "codex", "config.toml");
    const before = '# a comment to keep\nmodel = "x"\n\n[mcp_servers.other]\ncommand = "other"\n\n[mcp_servers.other.env]\nTOKEN = "token-canary"\nA = "1"\nB = "2"\nC = "3"\nD = "4"\nE = "5"\n';
    if (name === "claude") writeFileSync(config, seed); else writeFileSync(toml, before);
    const step = (args: string[], expected: RegExp) => { const out = call(args); assert.match(out.stdout, expected, out.stderr); assert.ok(!out.stdout.includes("canary")); t.diagnostic(out.stdout.split("\n")[0]); };
    step(["install", name, "--binary", server], /^Registered\./);
    step(["install", name, "--binary", server], /Already registered/);
    step(["verify", name], name === "claude" ? /connected|answers/ : /lists 4 tools/);
    step(["uninstall", name], /^Removed/);
    if (name === "claude") {
      const now = JSON.parse(readFileSync(config, "utf8"));
      assert.deepEqual([now.mcpServers, now.hooks, now.oauthAccount], [JSON.parse(seed).mcpServers, JSON.parse(seed).hooks, JSON.parse(seed).oauthAccount]);
    } else assert.equal(readFileSync(toml, "utf8").trim(), before.trim());
  });
}

// With the installed clients, an earlier Ridge in RIDGE_OLD_BINARY and this one in RIDGE_BINARY.
test("the installed clients go from the earlier Ridge to this one and back, with their drafts", { skip: real.skip || !process.env.RIDGE_OLD_BINARY }, (t) => {
  const [older, newer] = [process.env.RIDGE_OLD_BINARY!, process.env.RIDGE_BINARY!];
  const { base, call, config } = setup(t, newer);
  const run = (...args: string[]) => {
    const out = spawnSync(process.execPath, [upgradeProgram, ...args], { encoding: "utf8", env: { ...process.env, RIDGE_HOME: join(base, "home"), CLAUDE_CONFIG_DIR: join(base, "claude"), CODEX_HOME: join(base, "codex") } });
    assert.equal(out.status, 0, out.stdout + out.stderr);
    out.stdout.trim().split("\n").forEach((line) => t.diagnostic(line));
    return out.stdout;
  };
  const toml = join(base, "codex", "config.toml");
  writeFileSync(config, seed);
  writeFileSync(toml, '# mine\nmodel = "x"\n\n[mcp_servers.other]\ncommand = "other"\n');
  for (const name of ["claude", "codex"]) assert.match(call(["install", name, "--binary", older, "--profile", "company"]).stdout, /^Registered/);
  const space = join(base, "home", "assistant");
  const talk = (program: string, name: string, args: object) => {
    const say = (o: object) => JSON.stringify({ jsonrpc: "2.0", ...o }) + "\n";
    const out = spawnSync(program, ["mcp", "--workspace", space, "--as", "claude-code", "--profile", "company"], { encoding: "utf8", input:
      say({ id: 1, method: "initialize", params: { protocolVersion: "2025-11-25", capabilities: {}, clientInfo: { name: "t", version: "1" } } })
      + say({ method: "notifications/initialized" }) + say({ id: 2, method: "tools/call", params: { name, arguments: args } }) });
    return out.stdout.trim().split("\n").at(-1)!;
  };
  assert.match(talk(older, "draft.create", { text: "kept across" }), /"isError":false/);
  const before = [JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge.command, readFileSync(toml, "utf8")];
  assert.match(run("--binary", newer), /claude connected[\s\S]*codex connected/);
  assert.match(talk(newer, "draft.read", { id: 1 }), /kept across/);
  assert.match(run("--binary", newer), /Already at this build/);
  assert.match(run("--rollback"), /earlier build is registered again/);
  assert.match(talk(older, "draft.read", { id: 1 }), /kept across/);
  assert.equal(JSON.parse(readFileSync(config, "utf8")).mcpServers.ridge.command, before[0]);
  assert.equal(readFileSync(toml, "utf8").trim(), before[1].trim());
  assert.deepEqual(JSON.parse(readFileSync(config, "utf8")).mcpServers.other, JSON.parse(seed).mcpServers.other);
  for (const name of ["claude", "codex"]) assert.match(call(["verify", name]).stdout, /connected|answers/);
});
