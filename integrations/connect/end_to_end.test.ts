// The whole path with a real Ridge program and pretend services. Nothing leaves this computer.
//
// RIDGE_PRETEND names a program that is asked like Ridge, always in this form:
//   PROGRAM assistant --workspace FOLDER prepare linkedin|instagram|calendar     prints the ID of a freshly approved request
//   PROGRAM assistant --workspace FOLDER claim ID | still ID | finish ID OUTCOME
// FOLDER is new and empty at first, and the same for all requests of one test. The Instagram request must
// have the account 43, the address PICTURE_AT and the SHA-256 of PICTURE from pretend.ts, because this test
// serves that picture. The calendar request is a new event.
import assert from "node:assert/strict";
import { execFileSync } from "node:child_process";
import { mkdtempSync, rmSync } from "node:fs";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { test } from "node:test";
import { Refused, ridgeDesk } from "./desk.ts";
import { needsLinux, pretendServices, VISIBLE, type Trick } from "./pretend.ts";
import { deliver } from "./social.ts";

const program = process.env.RIDGE_PRETEND;
const skip = needsLinux.skip || !program && "RIDGE_PRETEND names no program";

test("from the approval to the service and back", { skip }, async (t) => {
  const folder = mkdtempSync(join(tmpdir(), "ridge-whole-"));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  const services = await pretendServices(t);
  const desk = ridgeDesk(program!, folder);
  const go = async (destination: string, trick: Trick) => {
    const id = Number(execFileSync(program!, ["assistant", "--workspace", folder, "prepare", destination], { encoding: "utf8", timeout: 30_000 }).trim());
    assert.ok(Number.isSafeInteger(id) && id > 0, "prepare printed an ID");
    services.seen.length = 0;
    services.trick = (step) => (VISIBLE.includes(step) ? trick : undefined);
    const { outcome } = await deliver(desk, services.network, { token: async () => "pretend-pass-11" }, id, { pause: 5 });
    const count = services.seen.length;
    await assert.rejects(deliver(desk, services.network, { token: async () => "pretend-pass-11" }, id), Refused);
    assert.equal(services.seen.length, count, "the second try reached nobody");
    assert.equal(services.steps().filter((step) => VISIBLE.includes(step)).length, 1, "one visible step");
    return outcome;
  };
  for (const destination of ["linkedin", "instagram", "calendar"]) {
    assert.equal(await go(destination, undefined), "sent", destination);
    assert.equal(await go(destination, { status: 400 }), "failed", destination);
    assert.equal(await go(destination, "cut"), "unknown", destination);
  }
  assert.equal(await go("calendar", "lost"), "sent", "the event was found again");
});
