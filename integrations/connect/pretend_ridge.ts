// For tests only: plays the commands of `ridge assistant` that a publisher uses, with files in the workspace.
//
//   node pretend_ridge.ts assistant --workspace FOLDER prepare linkedin|instagram|calendar
//   node pretend_ridge.ts assistant --workspace FOLDER claim ID | still ID | finish ID OUTCOME
//
// A file `trick` in the workspace makes one command misbehave, such as `claim hang`. A file `stopped` is an
// owner who has switched the assistant off.
import { createHash } from "node:crypto";
import { appendFileSync, existsSync, readFileSync, readdirSync, renameSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { PICTURE, PICTURE_AT } from "./pretend.ts";

const [, , folder, command, value, outcome] = process.argv.slice(2);
const at = (name: string) => join(folder, name);
const end = (text: string, code = 0) => { process.stdout.write(`${text}\n`); process.exit(code); };
/** Works for one process only, also when several try at once. */
const move = (from: string, to: string) => { try { renameSync(at(from), at(to)); return true; } catch { return false; } };

appendFileSync(at("log"), `${[command, value, outcome].filter(Boolean).join(" ")}\n`);
const [who, how] = existsSync(at("trick")) ? readFileSync(at("trick"), "utf8").split(" ") : [];
if (command === "prepare") {
  const details = {
    linkedin: { account: "42" },
    instagram: { account: "43", picture: PICTURE_AT, picture_sha256: createHash("sha256").update(PICTURE).digest("hex") },
    calendar: { calendar: "primary", start: "2027-01-04T10:00:00+05:30", end: "2027-01-04T11:00:00+05:30", place: "Room 1" },
  }[value];
  const id = readdirSync(folder).filter((name) => /-\d+$/.test(name)).length + 1;
  const digest = createHash("sha256").update(`${folder} ${id}`).digest("hex");
  writeFileSync(at(`approved-${id}`), JSON.stringify({ id, destination: value, title: "Review", text: "Hello", details, digest }));
  end(String(id));
}
if (command === "claim") {
  if (who === "claim" && how === "crash") end("", 1);
  if (!move(`approved-${value}`, `claimed-${value}`)) end("changed", 3);
  if (who === "claim" && how === "hang") setInterval(() => {}, 1000);
  else end(who === "claim" ? how : readFileSync(at(`claimed-${value}`), "utf8"));
}
if (command === "still") {
  if (who === "still") end(how);
  else if (existsSync(at("stopped"))) end("switched_off", 3);
  else end(existsSync(at(`claimed-${value}`)) ? "ok" : "changed", existsSync(at(`claimed-${value}`)) ? 0 : 3);
}
if (command === "finish") {
  if (who === "finish") end(how, 3);
  else if (move(`claimed-${value}`, `${outcome}-${value}`)) end("ok");
  else end("changed", 3);
}
