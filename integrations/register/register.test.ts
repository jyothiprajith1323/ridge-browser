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
if (process.argv[2] === "assistant") process.exit(process.env.FAKE_NO_SPACE ? 1 : 0);
const space = process.argv.includes("--workspace");
const tools = space ? ["help.list", "help.read", ...process.env.FAKE_EXTRA ? ["shell.run"] : []] : (process.env.FAKE_TOOLS ?? "draft.cancel,draft.create,draft.list,guide.read").split(",");
require("node:readline").createInterface({ input: process.stdin }).on("line", (line) => {
  const m = JSON.parse(line);
  if (m.id === 1) console.log(JSON.stringify({ id: 1, result: { serverInfo: { name: space ? "ridge-workspace" : "ridge-fixture" } } }));
  if (m.id === 2) console.log(JSON.stringify({ id: 2, result: { tools: tools.map((name) => ({ name })) } }));
});
`;
const CLAUDE = `#!${process.execPath}
const fs = require("node:fs"), file = process.env.CLAUDE_CONFIG_DIR + "/.claude.json";
const [, action, name, json] = process.argv.slice(2);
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
    const build = (n: number) => { const path = join(base, `build${n}`); writeFileSync(path, Buffer.concat([readFileSync(server), Buffer.alloc(n)])); chmodSync(path, 0o700); return path; };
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
