// A signed-in call to one service: fixed host, JSON in and out, and no guess about what happened.
import { ask, FetchError, type Network } from "./fetch.ts";

/** Hands out a short-lived sign-in pass. It is used in one header and never shown, kept or logged. */
export interface Account { token(): Promise<string> }
/** There is no real one yet: where passes are kept is the owner's decision. */
export const noAccount: Account = { token: async () => { throw new FetchError("real_off"); } };

export const TIMEOUT = 20_000;
const MOST = 5 * 1024 * 1024;

export interface Reply { status: number; headers: Record<string, string>; data: Buffer }

/** Anything but a clear yes is an error. For a write, one that may have worked is `doubtful`. */
export async function service(network: Network, account: Account, address: string, how: { method?: "POST" | "PATCH"; body?: object; headers?: Record<string, string>; signal?: AbortSignal; timeout?: number } = {}): Promise<Reply> {
  const url = new URL(address);
  const write = how.body !== undefined;
  const signal = AbortSignal.any([AbortSignal.timeout(how.timeout ?? TIMEOUT), ...how.signal ? [how.signal] : []]);
  const token = await account.token();
  if (!/^[\x21-\x7e]{1,4096}$/.test(token)) throw new FetchError("signed_out");
  let answer;
  try {
    answer = await ask(network, url, [url.hostname], {
      method: write ? how.method ?? "POST" : "GET", most: MOST, signal, body: write ? JSON.stringify(how.body) : undefined,
      headers: { accept: "application/json", authorization: `Bearer ${token}`, ...write ? { "content-type": "application/json; charset=utf-8" } : {}, ...how.headers },
    });
  } catch (error) {
    if (error instanceof FetchError && error.doubtful) throw new FetchError("doubtful", true);
    throw error;
  }
  const { status } = answer;
  if (status >= 200 && status < 300) return answer;
  if (status === 401 || status === 403) throw new FetchError("signed_out", false, status);
  if (status === 404) throw new FetchError("not_found", false, status);
  // The service itself failed, perhaps after it had done the work.
  if (write && status >= 500) throw new FetchError("doubtful", true, status);
  throw new FetchError("http_error", false, status);
}

export function json(reply: Reply): any {
  try {
    const value = JSON.parse(reply.data.toString("utf8"));
    if (typeof value === "object" && value !== null) return value;
  } catch { /* below */ }
  throw new FetchError("bad_answer");
}
export const list = (value: unknown): any[] => (Array.isArray(value) ? value : []);
export const string = (value: unknown): string => (typeof value === "string" ? value : "");
