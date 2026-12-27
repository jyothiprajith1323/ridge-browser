// Creates or changes one event that the owner has approved, in the owner's own calendar. Only `deliver`
// in social.ts uses this, and nobody is ever invited.
//
// Shapes: https://developers.google.com/workspace/calendar/api/v3/reference/events/insert
//         https://developers.google.com/workspace/calendar/api/v3/reference/events/patch
//         https://developers.google.com/workspace/calendar/api/guides/version-resources (If-Match)
//         https://developers.google.com/workspace/calendar/api/guides/performance (null removes a field)
import { FetchError, type Network } from "./fetch.ts";
import { isDay, isEtag, isEvent } from "./google.ts";
import { json, list, service, string, type Account } from "./service.ts";
import type { Approved } from "./social.ts";

const EVENTS = "https://www.googleapis.com/calendar/v3/calendars/primary/events";
const FIELDS = "fields=id,etag,status,summary,description,location,start,end,attendees,recurrence";
/** Not stated on the pages above. Longer ones are refused before anything is sent. */
const LONGEST = { title: 1024, text: 8192, place: 1024 };

/** A moment with its offset, such as `2027-01-31T10:00:00+05:30`. */
const isMoment = (at: unknown): at is string => typeof at === "string" && isDay(at.slice(0, 10))
  && /^.{10}T([01]\d|2[0-3]):[0-5]\d:[0-5]\d(\.0+)?(Z|[+-]([01]\d|2[0-3]):[0-5]\d)$/.test(at);

/** Throws `invalid` before the first request if the event cannot be made exactly as approved. */
export function checkEvent({ title, text, digest, details }: Approved): void {
  const { calendar, start, end, place, change } = details;
  const known = Object.keys(details).every((k) => ["calendar", "start", "end", "place", "change"].includes(k));
  const line = (value: unknown, most: number) => typeof value === "string" && value.length <= most && !/[\r\n]/.test(value);
  if (!known || calendar !== "primary" || !(isDay(start) && isDay(end) || isMoment(start) && isMoment(end)) || Date.parse(start) >= Date.parse(end)
    || !line(title, LONGEST.title) || !title.trim() || place !== undefined && !line(place, LONGEST.place) || text.length > LONGEST.text || !/^[0-9a-f]{64}$/.test(digest)
    // Google shows a description as HTML, so with one of these it would not appear as the owner read it.
    || /<[a-z/!?]|&(#|[a-z][a-z0-9]*;)/i.test(text)) throw new FetchError("invalid");
  if (change === undefined) return;
  if (typeof change !== "object" || change === null || Object.keys(change).sort().join() !== "etag,id" || !isEvent(change.id) || !isEtag(change.etag)) throw new FetchError("invalid");
}

const guests = (event: any) => list(event?.attendees).length > 0;
/** Whether the calendar holds exactly the approved event. Google may write a moment with another offset. */
function same(event: any, id: string, { title, text, details: { start, end, place, change } }: Approved): boolean {
  const at = (value: any, wanted: string) => (isDay(wanted) ? value?.date === wanted && value.dateTime === undefined
    : value?.date === undefined && isMoment(value?.dateTime) && Date.parse(value.dateTime) === Date.parse(wanted));
  return event?.id === id && event.status !== "cancelled" && string(event.summary) === title && string(event.description) === text
    // A change that names no place leaves the old one.
    && (change !== undefined && place === undefined || string(event.location) === (place ?? ""))
    && at(event.start, start!) && at(event.end, end!) && !guests(event);
}

/** `ready` throws unless the event may still go out. It is asked right before the write. */
export async function calendar(network: Network, account: Account, post: Approved, signal: AbortSignal, ready: () => Promise<void>): Promise<void> {
  const { title, text, digest, details: { start, end, place, change } } = post;
  // Google allows a-v and 0-9. The same approval always gives the same ID, so it cannot make two events.
  const id = change?.id ?? `ridge${digest}`;
  const one = `${EVENTS}/${encodeURIComponent(id)}`;
  // A change keeps every field that is not named, so the other way to give a time is removed by name.
  const when = (at: string) => ({ ...isDay(at) ? { date: at, ...change && { dateTime: null, timeZone: null } } : { dateTime: at, ...change && { date: null } } });
  const body = { summary: title, description: text, location: place, start: when(start!), end: when(end!) };

  if (change) {
    const now = json(await service(network, account, `${one}?${FIELDS}`, { signal }));
    if (now.id !== id) throw new FetchError("bad_answer");
    if (now.etag !== change.etag || now.status === "cancelled") throw new FetchError("changed");
    // Guests would see the change, and a changed series changes many days. The review showed neither.
    if (guests(now) || list(now.recurrence).length > 0) throw new FetchError("shared_event");
  }
  await ready();
  try {
    const reply = change
      ? await service(network, account, `${one}?sendUpdates=none&${FIELDS}`, { signal, method: "PATCH", body, headers: { "if-match": change.etag } })
      : await service(network, account, `${EVENTS}?sendUpdates=none&${FIELDS}`, { signal, body: { id, ...body } });
    if (same(json(reply), id, post)) return;
  } catch (error) {
    if (!(error instanceof FetchError)) throw error;
    if (change && error.status === 412) throw new FetchError("changed");
    // 409: an event with this approval's ID is already there. Look, like after an unclear answer.
    if (!error.doubtful && error.code !== "bad_answer" && (change || error.status !== 409)) throw error;
  }
  // One look, no second try. Not finding it proves nothing, because the request may still arrive.
  const found = await service(network, account, `${one}?${FIELDS}`, { signal }).then(json).catch(() => undefined);
  if (!same(found, id, post)) throw new FetchError("doubtful", true);
}
