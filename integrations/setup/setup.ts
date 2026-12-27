// Sets Ridge up for the coding assistants on this computer, or updates it after a new build.
// Node 22.18 or later, no dependencies, Linux (WSL) or Windows. It downloads nothing.
//
//   node integrations/setup/setup.ts [--profile PROFILE] [--binary PROGRAM] [--pages FOLDER]
//   node integrations/setup/setup.ts --check
//   node integrations/setup/setup.ts --remove
//   node integrations/setup/setup.ts --pack NEWFOLDER --binary PROGRAM   a folder to take to Windows
//
// The registration itself, with its backup and comparison, is in ../register/register.ts.
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { chmodSync, copyFileSync, existsSync, mkdirSync, readFileSync, renameSync } from "node:fs";
import { homedir } from "node:os";
import { basename, dirname, isAbsolute, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { Site } from "../headless/site.ts";
import {
  AS, enroll, home, install, NAME, PAGES, pageScript, place, profileOf, PROFILES, put, registered, status, Stop, uninstall, verify, workspace, type Client,
} from "../register/register.ts";
import { apply, follow } from "./upgrade.ts";

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), "../..");
const windows = process.platform === "win32";
const PROGRAM = windows ? "ridge.exe" : "ridge";
/** What the page tools need, relative to the checkout. */
const PAGE_FILES = ["integrations/package.json", "integrations/mcp.ts", "integrations/headless/headless.ts", "integrations/headless/site.ts", "integrations/experimental/ridge_browser_mcp.ts"];
const PACK_FILES = [...PAGE_FILES, "integrations/register/register.ts", "integrations/setup/setup.ts", "integrations/setup/upgrade.ts"];

export function found(): Client[] {
  return (["claude", "codex"] as const).filter((name) =>
    spawnSync(windows ? `${name}.exe` : name, ["--version"], { encoding: "utf8", timeout: 60_000, cwd: homedir() }).status === 0);
}

/** The program given, the one packed beside these scripts, or a new build of this checkout. */
function program(given: string): string {
  if (given) return resolve(given);
  const packed = join(ROOT, PROGRAM);
  if (existsSync(packed)) return packed;
  const build = existsSync(join(ROOT, "Cargo.toml"))
    && spawnSync("cargo", ["build", "--release", "--locked"], { cwd: ROOT, stdio: ["ignore", "inherit", "inherit"] }).status === 0;
  if (!build) throw new Stop(`Ridge's program is missing and cannot be built here. Put ${PROGRAM} beside setup, or give it with --binary.`);
  return join(ROOT, "target", "release", PROGRAM);
}

/** One place that does not change with each build, for the owner's own commands. */
export function ownerCopy(ridge: string): string {
  const target = join(home(), "bin", PROGRAM);
  const same = existsSync(target) && readFileSync(target).equals(readFileSync(ridge));
  if (!same) {
    mkdirSync(dirname(target), { recursive: true, mode: 0o700 });
    const partial = `${target}.${process.pid}.new`;
    copyFileSync(ridge, partial);
    if (!windows) chmodSync(partial, 0o700);
    renameSync(partial, target);
  }
  return target;
}

/** Copies the page tools under a name made from their content, so a running session keeps its own. `dry` only says where. */
export function pageTools(dry = false): string {
  const hash = createHash("sha256");
  for (const file of PAGE_FILES) hash.update(readFileSync(join(ROOT, file)));
  const script = pageScript(hash.digest("hex").slice(0, 16));
  const folder = resolve(dirname(script), "../..");
  if (dry) return script;
  for (const file of PAGE_FILES) {
    const target = join(folder, file);
    mkdirSync(dirname(target), { recursive: true, mode: 0o700 });
    copyFileSync(join(ROOT, file), target);
  }
  return script;
}

function pack(folder: string, binary: string): void {
  if (!folder || existsSync(folder)) throw new Stop("Give --pack a new folder.");
  if (!binary || !existsSync(binary)) throw new Stop("Give the program to pack with --binary.");
  for (const file of PACK_FILES) {
    mkdirSync(dirname(join(folder, file)), { recursive: true });
    copyFileSync(join(ROOT, file), join(folder, file));
  }
  copyFileSync(binary, join(folder, basename(binary).endsWith(".exe") ? "ridge.exe" : "ridge"));
  copyFileSync(join(ROOT, "integrations/setup/setup.cmd"), join(folder, "setup.cmd"));
  console.log(`Packed into ${folder}. On Windows, copy it to a local folder and open setup.cmd.`);
}

async function main(args: string[]): Promise<number> {
  const take = (option: string): string | undefined => {
    const at = args.indexOf(option);
    if (at === -1) return undefined;
    const value = args.splice(at, 2)[1];
    if (!value || value.startsWith("--")) throw new Stop(`${option} needs a value.`);
    return value;
  };
  const flag = (option: string) => { const at = args.indexOf(option); return at !== -1 && args.splice(at, 1).length === 1; };
  const [binary, profile, pages, packed] = [take("--binary") ?? "", take("--profile") ?? "", take("--pages"), take("--pack")];
  const [check, remove] = [flag("--check"), flag("--remove")];
  if (args.length || (check && remove) || (profile && !PROFILES.includes(profile))) {
    console.error(`usage: setup.ts [--profile ${PROFILES.join("|")}] [--binary PROGRAM] [--pages FOLDER] | --check | --remove | --pack NEWFOLDER --binary PROGRAM`);
    return 2;
  }
  if (packed !== undefined) { pack(packed, binary); return 0; }

  const clients = found();
  if (clients.length === 0) throw new Stop("Neither Claude Code nor Codex was found here as a program. Nothing was changed.");
  if (check) {
    for (const name of clients) console.log(`${name}: ${status(name)} Page checks: ${status(name, PAGES)}`);
    console.log(`Drafts and tasks: ${existsSync(join(workspace(), "assistant.db")) ? workspace() : "no workspace yet"}`);
    return 0;
  }
  let failures = 0;
  const step = async (label: string, work: () => string | Promise<string>) => {
    try { console.log(`${label}: ${(await work()).split("\n")[0]}`); } catch (error) {
      failures++;
      console.log(`${label}: FAILED. ${error instanceof Stop ? error.message : "An unexpected problem."}`);
    }
  };
  if (remove) {
    for (const name of clients) {
      await step(`${name}, page checks`, () => uninstall(name, PAGES));
      await step(name, () => uninstall(name, NAME));
    }
    console.log(`Drafts, tasks and backups are kept in ${home()}.`);
    return failures ? 1 : 0;
  }
  if (pages !== undefined && process.platform !== "linux") throw new Stop("Page checks run on Linux and WSL only. Nothing was changed.");
  let folder = "";
  if (pages !== undefined) {
    try { folder = new Site(pages).folder; } catch (error) { throw new Stop(`${(error as Error).message} Nothing was changed.`); }
  }
  const source = program(binary);
  if (!isAbsolute(source) || !existsSync(source)) throw new Stop("The program was not found.");
  // What is registered already moves together first, because the entries share one workspace.
  if (clients.some((name) => { try { return [NAME, PAGES].some((server) => registered(name, server as typeof NAME)); } catch { return false; } })) {
    for (const line of await apply(source, "")) console.log(line);
  }
  const mine = ownerCopy(place(source, false));
  const chosen = new Map<Client, string>();
  for (const name of clients) {
    // An update keeps the profile that is registered. Only `--profile` changes it.
    let use = profile;
    if (!use) {
      const before = failures;
      await step(name, () => { use = profileOf(name) || "personal"; return "Its registration was read."; });
      if (failures > before) continue; // a guess could move it to another profile
    }
    chosen.set(name, use);
    // One step with the change, so that a rollback knows what is there now.
    const followed = (server: typeof NAME | typeof PAGES, change: () => string) => () => {
      const before = registered(name, server);
      const said = change();
      follow(name, server, before, place(source, true));
      return said;
    };
    await step(name, followed(NAME, () => install(name, source, false, use)));
    await step(`${name}, connection`, () => verify(name));
    if (!folder) continue;
    await step(`${name}, page checks`, followed(PAGES, () => put(name, PAGES, (only) => {
      const ridge = place(source, only);
      const who = only ? ["--workspace", workspace(), "--as", AS[name], "--profile", use] : enroll(ridge, name, use);
      return { command: process.execPath, args: [pageTools(only), "--enable-experimental", "--pages", folder, "--ridge", ridge, ...who] };
    })));
  }
  const say = windows ? `& "${mine}"` : `"${mine}"`;
  console.log(`\nStart a new session to see the tools.\nYour own command:  ${say} assistant status`);
  if (folder) for (const name of chosen.keys()) console.log(`To allow page checks:  ${say} assistant allow ${AS[name]} ${chosen.get(name)} pages`);
  return failures ? 1 : 0;
}

if (process.argv[1] && basename(process.argv[1]) === "setup.ts") {
  try { process.exitCode = await main(process.argv.slice(2)); } catch (error) {
    console.error(error instanceof Stop ? error.message : "Stopped by an unexpected problem.");
    process.exitCode = 1;
  }
}
