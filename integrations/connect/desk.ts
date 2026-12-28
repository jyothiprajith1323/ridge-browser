// What a publisher asks Ridge: the one claim of an approval, whether it may still go out, and what became of it.
import { execFile } from "node:child_process";
import { FetchError } from "./fetch.ts";
import type { Approved, Desk } from "./social.ts";

/** Ridge said no, with one of its own fixed words. Nothing was claimed. */
export class Refused extends Error {
  readonly word: string;
  constructor(word: string) { super(word); this.word = word; }
}
/** With the 240 seconds of `deliver` this stays inside the 300 after which Ridge gives up. */
const TIMEOUT = 45_000;
const object = (value: unknown): value is Record<string, unknown> => typeof value === "object" && value !== null && !Array.isArray(value);

/** Exactly one line of JSON with exactly the agreed fields. What they say is checked before publishing. */
function parse(out: string, id: number): Approved | undefined {
  let value: unknown;
  if (!/^[^\r\n]+\r?\n?$/.test(out)) return undefined;
  try { value = JSON.parse(out); } catch { return undefined; }
  if (!object(value) || Object.keys(value).sort().join() !== "destination,details,digest,id,text,title" || value.id !== id || !object(value.details)) return undefined;
  if (![value.destination, value.title, value.text].every((v) => typeof v === "string") || typeof value.digest !== "string" || !/^[0-9a-f]{64}$/.test(value.digest)) return undefined;
  return value as unknown as Approved;
}

export function ridgeDesk(ridge: string, workspace: string, timeout = TIMEOUT): Desk {
  /** `code` is undefined if the program did not end by itself in time. */
  const ask = (...rest: string[]) => new Promise<{ code: number | undefined; out: string }>((done) => {
    execFile(ridge, ["assistant", "--workspace", workspace, ...rest], { timeout, killSignal: "SIGKILL", maxBuffer: 1024 * 1024, windowsHide: true },
      (error, out) => done({ code: error ? (typeof error.code === "number" ? error.code : undefined) : 0, out }));
  });
  const ok = async (...rest: string[]) => { const a = await ask(...rest); return a.code === 0 && a.out.trim() === "ok"; };
  return {
    still: (id) => ok("still", String(id)),
    finish: (id, outcome) => ok("finish", String(id), outcome),
    async claim(id) {
      const { code, out } = await ask("claim", String(id));
      if (code === 3 && /^[a-z_]{2,20}\r?\n?$/.test(out)) throw new Refused(out.trim());
      // Another publisher may hold the claim, so nothing is reported. If it was this one, Ridge makes it `unknown`.
      if (code !== 0) throw new FetchError("doubtful", true);
      const post = parse(out, id);
      if (post) return post;
      // The claim is ours and nothing was sent.
      await ok("finish", String(id), "failed");
      throw new FetchError("bad_answer");
    },
  };
}
