// Publishes one text or calendar event that the owner has approved, once. No tool of an assistant reaches this.
//
// Shapes: https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/posts-api
//         https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/little-text-format
//         https://developers.facebook.com/docs/instagram-platform/content-publishing/
import { createHash } from "node:crypto";
import { setTimeout as wait } from "node:timers/promises";
import { calendar, checkEvent } from "./calendar.ts";
import { ask, FetchError, isHost, type Network } from "./fetch.ts";
import { json, service, string, TIMEOUT, type Account } from "./service.ts";

/** LinkedIn ends each version after about a year. Check this before the first real use. */
export const LINKEDIN_VERSION = "202611";
/** Not stated on the pages above. Texts over these are refused before anything is sent. */
const LONGEST = { linkedin: 3000, instagram: 2200 } as const;

/** Ridge gives up on a claimed approval after 300 seconds. Nothing may be published near or after that. */
export const WITHIN = 240_000;

/** What Ridge hands over when the owner's approval is used. */
export interface Approved {
  id: number; destination: string; title: string; text: string; digest: string;
  details: { account?: string; picture?: string; picture_sha256?: string; calendar?: string; start?: string; end?: string; place?: string; change?: { id: string; etag: string } };
}
export type Outcome = "sent" | "failed" | "unknown";
/** The questions to Ridge. `claim` works once for each approval. */
export interface Desk {
  claim(id: number): Promise<Approved>;
  /** Whether the claimed request may still go out. The owner may have stopped the assistant since the claim. */
  still(id: number): Promise<boolean>;
  finish(id: number, outcome: Outcome): Promise<boolean>;
}

/** Every character with a meaning in LinkedIn's format gets a backslash, so the text appears as approved. */
export const plainLinkedIn = (text: string) => text.replace(/[|{}@[\]()<>#\\*_~]/g, "\\$&");

/** Throws `invalid` before the first request if the post cannot appear as approved. */
function check(post: Approved): void {
  const { destination, text, details } = post;
  if (destination === "calendar") return checkEvent(post);
  const known = destination === "linkedin" || destination === "instagram";
  if (!known || !text.trim() || Array.from(text).length > LONGEST[destination] || !/^[0-9]{1,30}$/.test(details.account ?? "")) throw new FetchError("invalid");
  if (Object.keys(details).sort().join() !== (destination === "linkedin" ? "account" : "account,picture,picture_sha256")) throw new FetchError("invalid");
  if (destination === "linkedin") return;
  let url: URL;
  try { url = new URL(details.picture ?? ""); } catch { throw new FetchError("invalid"); }
  if (url.protocol !== "https:" || url.port || url.username || url.password || !isHost(url.hostname) || url.href.length > 1000
    || !/^[0-9a-f]{64}$/.test(details.picture_sha256 ?? "")) throw new FetchError("invalid");
}

async function linkedin(network: Network, account: Account, { text, details }: Approved, signal: AbortSignal, ready: () => Promise<void>): Promise<void> {
  await ready();
  const reply = await service(network, account, "https://api.linkedin.com/rest/posts", {
    signal, headers: { "linkedin-version": LINKEDIN_VERSION, "x-restli-protocol-version": "2.0.0" },
    body: {
      author: `urn:li:organization:${details.account}`, commentary: plainLinkedIn(text), visibility: "PUBLIC",
      distribution: { feedDistribution: "MAIN_FEED", targetEntities: [], thirdPartyDistributionChannels: [] }, lifecycleState: "PUBLISHED", isReshareDisabledByAuthor: false,
    },
  });
  // 201 with the number of the post is the only clear yes.
  if (reply.status !== 201 || !/^urn:li:(share|ugcPost):\d+$/.test(reply.headers["x-restli-id"] ?? "")) throw new FetchError("doubtful", true);
}

const PICTURE = 8 * 1024 * 1024; // the most Instagram takes
/**
 * The address must give exactly the approved picture, by itself and without a redirect.
 *
 * A gap is left. Instagram takes only an address, loads the picture itself at a moment it does not
 * state, and never says what it got. So this shows what the address gave to this computer before and
 * after that. A host that answers Instagram differently, or that swaps the picture and puts it back in
 * between, is not noticed. Only a host the owner controls closes that.
 */
async function samePicture(network: Network, { details }: Approved, stop: AbortSignal): Promise<void> {
  const url = new URL(details.picture!);
  const signal = AbortSignal.any([stop, AbortSignal.timeout(TIMEOUT)]);
  // Not through service(): the sign-in pass is not for this host.
  const { status, data } = await ask(network, url, [url.hostname], { most: PICTURE, signal, headers: { accept: "image/jpeg" } });
  if (status !== 200) throw new FetchError("http_error");
  if (!data.subarray(0, 3).equals(Buffer.from([0xff, 0xd8, 0xff]))) throw new FetchError("not_jpeg");
  if (createHash("sha256").update(data).digest("hex") !== details.picture_sha256) throw new FetchError("picture_changed");
}

async function instagram(network: Network, account: Account, post: Approved, signal: AbortSignal, ready: () => Promise<void>, pause: number): Promise<void> {
  const { text, details } = post;
  const base = "https://graph.instagram.com";
  await samePicture(network, post, signal);
  let container: string;
  try {
    container = string(json(await service(network, account, `${base}/${details.account}/media`, { signal, body: { image_url: details.picture, caption: text } })).id);
  } catch (error) {
    // A container that nobody publishes is never seen, so a doubt here is a plain failure.
    throw error instanceof FetchError && error.doubtful ? new FetchError("http_error") : error;
  }
  if (!/^\d{1,30}$/.test(container)) throw new FetchError("bad_answer");
  for (let tries = 0; ; tries++) {
    const state = string(json(await service(network, account, `${base}/${container}?fields=status_code`, { signal })).status_code);
    if (state === "FINISHED") break;
    if (state !== "IN_PROGRESS" || tries >= 4) throw new FetchError("http_error");
    await wait(pause, undefined, { signal }).catch(() => { throw new FetchError("timeout"); });
  }
  await samePicture(network, post, signal);
  await ready();
  const reply = await service(network, account, `${base}/${details.account}/media_publish`, { signal, body: { creation_id: container } });
  let made = "";
  try { made = string(json(reply).id); } catch { /* accepted, but not clearly */ }
  if (!/^\d{1,30}$/.test(made)) throw new FetchError("doubtful", true);
}

/** Uses one approval. Whatever happens, it is reported to Ridge, and nothing is tried twice. */
export async function deliver(desk: Desk, network: Network, account: Account, id: number, { signal = new AbortController().signal, pause = 45_000, within = WITHIN } = {}): Promise<{ outcome: Outcome; code: string }> {
  // Measured from before the claim, and by the clock too, because a sleeping computer stops timers.
  const start = Date.now();
  const end = AbortSignal.any([signal, AbortSignal.timeout(within)]);
  const late = () => end.aborted || Date.now() - start >= within;
  const post = await desk.claim(id);
  // Asked right before the one step that others can see. Ridge holds no lock after its answer, so a stop
  // by the owner between that answer and the request is too late.
  const ready = async () => {
    if (!await desk.still(id).catch(() => false)) throw new FetchError("stopped");
    if (late()) throw new FetchError("timeout");
  };
  let outcome: Outcome = "sent";
  let code = "ok";
  try {
    check(post);
    if (late()) throw new FetchError("timeout");
    if (post.destination === "linkedin") await linkedin(network, account, post, end, ready);
    else if (post.destination === "calendar") await calendar(network, account, post, end, ready);
    else await instagram(network, account, post, end, ready, pause);
  } catch (error) {
    code = error instanceof FetchError ? error.code : "failed";
    // An error nobody foresaw is a doubt as well, not a plain no.
    outcome = error instanceof FetchError && !error.doubtful ? "failed" : "unknown";
  }
  if (!await desk.finish(id, outcome).catch(() => false)) return { outcome: "unknown", code: "not_recorded" };
  return { outcome, code };
}
