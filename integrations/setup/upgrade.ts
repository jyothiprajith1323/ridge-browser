// Brings the entries that are registered now to a new build of Ridge, and takes them back again.
// Node 22.18 or later, no dependencies, Linux (WSL) or Windows. It downloads nothing.
//
//   node integrations/setup/upgrade.ts --check --binary PROGRAM      says what would happen
//   node integrations/setup/upgrade.ts --binary PROGRAM              does it
//   node integrations/setup/upgrade.ts --rollback                    takes the last upgrade back
//
// An entry stays what it is: one that keeps nothing goes on keeping nothing. Only
// `--keep-drafts PROFILE` moves it to the workspace, which keeps drafts on this computer.
//
// All entries of ours for Claude Code and Codex go together, because a newer Ridge brings the shared
// workspace to its own form and an older one then refuses it. If one step fails, all are taken back.
// Taking it back keeps the drafts and tasks as they are at that moment.
import { spawnSync } from "node:child_process";
import { createHash } from "node:crypto";
import { existsSync, mkdirSync, readdirSync, readFileSync, renameSync, writeFileSync } from "node:fs";
import { basename, dirname, isAbsolute, join, resolve } from "node:path";
import { MODERN } from "../mcp.ts";
import {
  adjustable, AS, ask, current, enroll, form, handshake, home, NAME, PAGES, place, PROFILES, put, registered, settled, Stop, uninstall, verify, workspace, type Client, type Entry,
} from "../register/register.ts";
import { found, ownerCopy, pageTools } from "./setup.ts";

type Server = typeof NAME | typeof PAGES;
/** Without `old` it was added after the upgrade, and a rollback removes it. */
interface Step { client: Client; server: Server; old?: Entry; next: Entry }
interface Upgrade { version: 1; program: string; owner: string; form: number; steps: Step[]; state: "started" | "done" | "back" }

const folder = () => join(home(), "upgrades");
const same = (a: Entry | undefined, b: Entry | undefined) => JSON.stringify(a && [a.command, a.args]) === JSON.stringify(b && [b.command, b.args]);
const short = (file: string) => createHash("sha256").update(readFileSync(file)).digest("hex").slice(0, 16);
const mode = (e: Entry) => (e.args.includes("--profile") ? `keeps drafts, profile ${e.args.at(-1)}` : "keeps nothing");

function record(file: string, upgrade: Upgrade): void {
  mkdirSync(dirname(file), { recursive: true, mode: 0o700 });
  writeFileSync(`${file}.new`, JSON.stringify(upgrade, null, 1), { mode: 0o600 });
  renameSync(`${file}.new`, file);
}
/** The program of an entry, which must still be the one that was registered: it is what a rollback goes back to. */
function intact(e: Entry): void {
  const program = e.args.includes("--ridge") ? e.args[e.args.indexOf("--ridge") + 1] : e.command;
  if (!existsSync(program) || short(program) !== basename(dirname(program))) throw new Stop("The program that is registered now is missing or was changed, so there would be no way back. Run setup.ts instead. Nothing was changed.");
}
/** The newer version of the protocol, asked of the program itself. */
function modern(command: string, args: string[]): void {
  const meta = { "io.modelcontextprotocol/protocolVersion": MODERN, "io.modelcontextprotocol/clientCapabilities": {} };
  const out = spawnSync(command, args, { encoding: "utf8", timeout: 60_000, input: JSON.stringify({ jsonrpc: "2.0", id: 1, method: "server/discover", params: { _meta: meta } }) + "\n" });
  try {
    if (JSON.parse(out.stdout.trim()).result.supportedVersions.includes(MODERN)) return;
  } catch { /* said below */ }
  throw new Stop(`The new program does not answer in version ${MODERN} of the protocol.`);
}
/** What is registered and what it would become. */
function plan(program: string, keep: string): Required<Step>[] {
  const steps: Required<Step>[] = [];
  let script = "";
  for (const client of found()) {
    for (const server of [NAME, PAGES] as const) {
      const old = registered(client, server);
      if (!old) continue;
      let args = old.args;
      if (server === PAGES) {
        script ||= pageTools();
        args = [script, ...old.args.slice(1)];
        args[args.indexOf("--ridge") + 1] = program;
      }
      if (keep) args = [...server === PAGES ? args.slice(0, args.indexOf("--workspace")) : ["mcp"], "--workspace", workspace(), "--as", AS[client], "--profile", keep];
      steps.push({ client, server, old, next: { command: server === PAGES ? old.command : program, args } });
    }
  }
  if (steps.length === 0) throw new Stop("No entry of Ridge's was found here, so there is nothing to upgrade. Run setup.ts to add one.");
  return steps;
}

/** Undoes what the record says, whatever part of it was done. An entry that someone else has changed since is left alone. */
function back(file: string, upgrade: Upgrade): string[] {
  // What the owner has removed since a finished upgrade stays removed. In one that was cut short, a
  // missing entry was lost on the way.
  const steps = upgrade.state === "done" ? upgrade.steps.filter((s) => current(s.client, s.server)) : upgrade.steps;
  for (const s of steps) {
    const now = current(s.client, s.server);
    if (now && !same(now, s.old) && !same(now, s.next)) throw new Stop(`The entry of ${s.client} was changed after the upgrade. Nothing was changed.`);
    if (now && !same(now, s.old)) adjustable(s.client, s.server);
    if (s.old) intact(s.old);
  }
  const said: string[] = [];
  if (upgrade.form > 0 && settled(upgrade.program) > upgrade.form) {
    for (const client of found()) for (const server of [NAME, PAGES] as const) {
      if (steps.some((s) => s.client === client && s.server === server) || !registered(client, server)?.args.includes("--workspace")) continue;
      throw new Stop(`The entry "${server}" of ${client} was added after the upgrade and would stop working. Run "register.ts uninstall ${client}" (or "setup.ts --remove" for page checks) first. Nothing was changed.`);
    }
    // From here on it is an unfinished one, which the next run takes back completely.
    record(file, { ...upgrade, steps, state: "started" });
    const answer = ask(upgrade.program, "step-back", String(upgrade.form));
    if (answer !== "ok") record(file, upgrade);
    if (answer === "connected") throw new Stop("An assistant is still connected. End its session, or use \"ridge assistant stop\", and try again. Nothing was changed.");
    if (answer !== "ok") throw new Stop("The drafts could not be brought back to their earlier form. Nothing was changed.");
    said.push("Your drafts and tasks were kept as they are now. If you had used read-only or switched single tools off, everything is switched off: see \"ridge assistant status\".");
    if (upgrade.form === 1) said.push("What the earlier Ridge does not know is gone: requests, also those with an unknown result, the websites and folders you listed, and newer permissions and limits.");
  }
  for (const s of steps) {
    const { client, server, old } = s;
    if (old) put(client, server, () => old);
    else if (current(client, server)) uninstall(client, server);
    said.push(`${client}, ${server}: ${old ? `the earlier build is registered again (${mode(old)})` : "removed, because it was added after the upgrade"}.`);
  }
  if (upgrade.owner) ownerCopy(upgrade.owner);
  record(file, { ...upgrade, steps, state: "back" });
  return said;
}
/** Setup changed an entry after the upgrade to this program. The record follows, so that the way back stays open. */
export function follow(client: Client, server: Server, before: Entry | undefined, program: string): void {
  const [file, upgrade] = records().find(([, u]) => u.state !== "back") ?? [];
  const now = registered(client, server);
  if (!file || !upgrade || upgrade.state !== "done" || upgrade.program !== program || !now) return;
  const step = upgrade.steps.find((s) => s.client === client && s.server === server);
  if (step) step.next = now;
  else if (before && (before.command === program || before.args.includes(program))) return;
  else upgrade.steps.push({ client, server, ...before ? { old: before } : {}, next: now });
  record(file, upgrade);
}

export async function apply(source: string, keep: string): Promise<string[]> {
  const program = place(source, false);
  modern(program, ["mcp"]);
  // One that was cut short is taken back first, so that there is always one way back.
  const [begun, cut] = records().find(([, u]) => u.state !== "back") ?? [];
  if (begun && cut?.state === "started") back(begun, cut);
  const steps = plan(program, keep).filter((s) => !same(s.old, s.next));
  if (steps.length === 0) return ["Already at this build. Nothing was changed."];
  for (const s of steps) { intact(s.old); adjustable(s.client, s.server); }
  const file = join(folder(), `${new Date().toISOString().replace(/[:.]/g, "-")}.json`);
  const mine = join(home(), "bin", process.platform === "win32" ? "ridge.exe" : "ridge");
  // Named like any other build, so a rollback can bring the owner's own command back too.
  const upgrade: Upgrade = { version: 1, program, owner: existsSync(mine) ? place(mine, false) : "", form: form() && settled(program), steps, state: "started" };
  // Written before the first change, so that an interrupted upgrade can be taken back as well.
  record(file, upgrade);
  try {
    // First, because it can stop everything in either form of the file, and the earlier one cannot.
    ownerCopy(program);
    for (const s of steps) {
      if (s.next.args.includes("--profile")) enroll(program, s.client, s.next.args.at(-1)!);
      handshake(s.next.command, s.next.args);
      put(s.client, s.server, () => s.next);
      await verify(s.client, s.server);
    }
  } catch (error) {
    const why = error instanceof Stop ? error.message : "An unexpected problem.";
    let result = "Everything was taken back.";
    try { back(file, upgrade); } catch (e) { result = `${e instanceof Stop ? e.message : "Not everything could be taken back."} Run it with --rollback.`; }
    throw new Stop(`${why} ${result}`);
  }
  record(file, { ...upgrade, state: "done" });
  return [...steps.map((s) => `${s.client}, ${s.server}: upgraded, and ${s.client} connected to it (${mode(s.next)}).`),
    "End the assistants' open sessions and start new ones: an open one keeps the earlier program, which does not know read-only, single tools or disconnect. If it kept drafts, its calls may fail until then.",
    "To go back: upgrade.ts --rollback"];
}

/** Newest first. */
function records(): [string, Upgrade][] {
  const names = existsSync(folder()) ? readdirSync(folder()).filter((n) => n.endsWith(".json")).sort().reverse() : [];
  return names.map((name) => [join(folder(), name), JSON.parse(readFileSync(join(folder(), name), "utf8"))]);
}
function last(): [string, Upgrade] {
  const found = records().find(([, upgrade]) => upgrade.state !== "back");
  if (!found) throw new Stop("There is no upgrade to take back.");
  return found;
}

async function main(args: string[]): Promise<number> {
  const take = (option: string) => { const at = args.indexOf(option); return at === -1 ? "" : args.splice(at, 2)[1] ?? "?"; };
  const flag = (option: string) => { const at = args.indexOf(option); return at !== -1 && args.splice(at, 1).length === 1; };
  const [binary, keep, check, rollback] = [take("--binary"), take("--keep-drafts"), flag("--check"), flag("--rollback")];
  if (args.length || (rollback ? binary || keep || check : !binary) || (keep && !PROFILES.includes(keep))) {
    console.error(`usage: upgrade.ts [--check] --binary PROGRAM [--keep-drafts ${PROFILES.join("|")}] | --rollback`);
    return 2;
  }
  if (rollback) { const [file, upgrade] = last(); for (const line of back(file, upgrade)) console.log(line); return 0; }
  const source = resolve(binary);
  if (!isAbsolute(source) || !existsSync(source)) throw new Stop("The program was not found.");
  if (check) {
    const next = place(source, true);
    modern(source, ["mcp"]);
    for (const client of found()) for (const server of [NAME, PAGES] as const) {
      const old = registered(client, server);
      if (!old) { console.log(`${client}, ${server}: no entry of Ridge's. It would be left alone.`); continue; }
      intact(old);
      const current = old.command === next || old.args.includes(next);
      const moved = keep && !old.args.join(" ").endsWith(`--profile ${keep}`);
      console.log(`${client}, ${server}: ${mode(old)}. ${current && !moved ? "Already at this build." : `It would get the new build${moved ? ` and keep drafts in the profile ${keep}` : ""}.`}`);
    }
    return 0;
  }
  for (const line of await apply(source, keep)) console.log(line);
  return 0;
}

if (process.argv[1] && basename(process.argv[1]) === "upgrade.ts") {
  try { process.exitCode = await main(process.argv.slice(2)); } catch (error) {
    console.error(error instanceof Stop ? error.message : "Stopped by an unexpected problem.");
    process.exitCode = 1;
  }
}
