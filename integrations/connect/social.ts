// Publishes one text that the owner has approved, once. No tool of an assistant reaches this.
//
// Shapes: https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/posts-api
//         https://learn.microsoft.com/en-us/linkedin/marketing/community-management/shares/little-text-format
//         https://developers.facebook.com/docs/instagram-platform/content-publishing/
import { setTimeout as wait } from "node:timers/promises";
import { FetchError, isHost, type Network } from "./fetch.ts";
import { json, service, string, type Account } from "./service.ts";

/** LinkedIn ends each version after about a year. Check this before the first real use. */
export const LINKEDIN_VERSION = "202611";
/** Not stated on the pages above. Texts over these are refused before anything is sent. */
const LONGEST = { linkedin: 3000, instagram: 2200 } as const;

/** Ridge gives up on a claimed approval after 300 seconds. Nothing may be published near or after that. */
export const WITHIN = 240_000;

/** What Ridge hands over when the owner's approval is used. */
export interface Approved { id: number; destination: string; text: string; details: { account?: string; picture?: string } }
/** The two questions to Ridge. `claim` works once for each approval. */
export interface Desk { claim(id: number): Promise<Approved>; finish(id: number, outcome: "sent" | "failed" | "unknown"): Promise<boolean> }
export type Outcome = "sent" | "failed" | "unknown";

/** Every character with a meaning in LinkedIn's format gets a backslash, so the text appears as approved. */
export const plainLinkedIn = (text: string) => text.replace(/[|{}@[\]()<>#\\*_~]/g, "\\$&");

/** Throws `invalid` before the first request if the post cannot appear as approved. */
function check(post: Approved): void {
  const { destination, text, details } = post;
  const known = destination === "linkedin" || destination === "instagram";
  if (!known || !text.trim() || Array.from(text).length > LONGEST[destination] || !/^[0-9]{1,30}$/.test(details.account ?? "")) throw new FetchError("invalid");
  if (destination === "linkedin") { if (details.picture !== undefined) throw new FetchError("invalid"); return; }
  let url: URL;
  try { url = new URL(details.picture ?? ""); } catch { throw new FetchError("invalid"); }
  if (url.protocol !== "https:" || url.port || url.username || url.password || !isHost(url.hostname) || url.href.length > 1000) throw new FetchError("invalid");
}

async function linkedin(network: Network, account: Account, { text, details }: Approved, signal: AbortSignal): Promise<void> {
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

async function instagram(network: Network, account: Account, { text, details }: Approved, signal: AbortSignal, pause: number, late: () => boolean): Promise<void> {
  const base = "https://graph.instagram.com";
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
  if (late()) throw new FetchError("timeout");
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
  let outcome: Outcome = "sent";
  let code = "ok";
  try {
    check(post);
    if (late()) throw new FetchError("timeout");
    if (post.destination === "linkedin") await linkedin(network, account, post, end);
    else await instagram(network, account, post, end, pause, late);
  } catch (error) {
    code = error instanceof FetchError ? error.code : "failed";
    // An error nobody foresaw is a doubt as well, not a plain no.
    outcome = error instanceof FetchError && !error.doubtful ? "failed" : "unknown";
  }
  if (!await desk.finish(post.id, outcome)) return { outcome: "unknown", code: "not_recorded" };
  return { outcome, code };
}
