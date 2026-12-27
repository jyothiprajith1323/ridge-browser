// One guarded HTTPS request. Everything in this folder that touches a network goes through here.
// Real hosts are off by the two constants below: see docs/mcp-large-plan.md.
import { lookup } from "node:dns/promises";
import { Agent, request } from "node:https";
import { BlockList, isIP } from "node:net";
import { rootCertificates } from "node:tls";

/** The owner's later decisions. No option, variable or file changes them. */
export const REAL_WEBSITES: boolean = false;
export const REAL_ACCOUNTS: boolean = false;

/** Fixed words only. They reach the history; the address and the server's words do not. */
export type Code = "real_off" | "address" | "not_listed" | "private_address" | "redirects" | "not_text" | "http_error"
  | "network" | "timeout" | "cancelled" | "too_large" | "bad_answer" | "signed_out" | "not_found" | "doubtful" | "invalid"
  // Only from publishing. Ridge does not know these as the result of a tool.
  | "stopped" | "changed" | "shared_event" | "picture_changed" | "not_jpeg";
export class FetchError extends Error {
  readonly code: Code;
  /** True when the server may have acted on the request although no clear answer came. */
  readonly doubtful: boolean;
  /** What a service answered, if it said no. */
  readonly status: number | undefined;
  constructor(code: Code, doubtful = false, status?: number) { super(code); this.code = code; this.doubtful = doubtful; this.status = status; }
}

/** How to reach a host. Tests pass their own; the program has no way to. */
export interface Network {
  resolve(host: string): Promise<string[]>;
  /** Where to connect for an address that has passed the check. */
  dial(address: string): { address: string; port: number };
  ca: string | readonly string[];
}
export function realNetwork(allowed: boolean): Network {
  return {
    async resolve(host) {
      if (!allowed) throw new FetchError("real_off");
      return (await lookup(host, { all: true, verbatim: true })).map((a) => a.address);
    },
    dial: (address) => ({ address, port: 443 }),
    ca: rootCertificates, // only these, whatever the environment adds
  };
}

const closed = new BlockList();
for (const [net, bits] of [["0.0.0.0", 8], ["10.0.0.0", 8], ["100.64.0.0", 10], ["127.0.0.0", 8], ["169.254.0.0", 16], ["172.16.0.0", 12],
  ["192.0.0.0", 24], ["192.0.2.0", 24], ["192.88.99.0", 24], ["192.168.0.0", 16], ["198.18.0.0", 15], ["198.51.100.0", 24],
  ["203.0.113.0", 24], ["224.0.0.0", 4], ["240.0.0.0", 4]] as const) closed.addSubnet(net, bits, "ipv4");
for (const [net, bits] of [["2001::", 23], ["2001:db8::", 32], ["2002::", 16], ["3fff::", 20]] as const) closed.addSubnet(net, bits, "ipv6");
const open6 = new BlockList();
open6.addSubnet("2000::", 3, "ipv6");

/** Only addresses on the public internet. In IPv6 that is 2000::/3, so mapped and local ones fall out. */
export function isPublic(address: string): boolean {
  const family = isIP(address);
  if (family === 4) return !closed.check(address, "ipv4");
  return family === 6 && !address.includes("%") && open6.check(address, "ipv6") && !closed.check(address, "ipv6");
}

/** A full host name: at least two parts, the last one not a number. */
export const isHost = (host: string) => host.length <= 253
  && /^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]{1,59})$/.test(host);

export interface Ask {
  method?: "GET" | "POST" | "PATCH";
  headers?: Record<string, string>;
  body?: string;
  most: number;
  /** Cut the answer at `most` instead of failing. */
  cut?: boolean;
  signal: AbortSignal;
}
export interface Answer { status: number; headers: Record<string, string>; data: Buffer; cut: boolean }

/** One request, no redirect followed. `hosts` is the complete list this caller may reach. */
export async function ask(network: Network, url: URL, hosts: readonly string[], how: Ask): Promise<Answer> {
  if (url.protocol !== "https:" || url.port || url.username || url.password || !isHost(url.hostname)) throw new FetchError("address");
  if (!hosts.includes(url.hostname)) throw new FetchError("not_listed");
  let addresses: string[];
  try { addresses = await network.resolve(url.hostname); } catch (error) {
    throw error instanceof FetchError ? error : new FetchError("network");
  }
  if (how.signal.aborted) throw new FetchError("cancelled");
  if (addresses.length === 0) throw new FetchError("network");
  // One private address among public ones is enough to refuse.
  if (!addresses.every(isPublic)) throw new FetchError("private_address");
  const to = network.dial(addresses[0]);

  return new Promise<Answer>((resolve, reject) => {
    // A new agent for each request: no proxy, no reused connection, no session.
    const agent = new Agent({ keepAlive: false, maxCachedSessions: 0 });
    let sent = false;
    const fail = (code: Code) => { reject(new FetchError(code, sent && (how.method ?? "GET") !== "GET")); call.destroy(); agent.destroy(); };
    const call = request({
      agent, host: url.hostname, servername: url.hostname, port: to.port, path: url.pathname + url.search, method: how.method ?? "GET",
      ca: network.ca as string | string[], rejectUnauthorized: true, minVersion: "TLSv1.2", signal: how.signal, maxHeaderSize: 32_768,
      headers: { "user-agent": "Ridge", "accept-encoding": "identity", ...how.headers, ...how.body === undefined ? {} : { "content-length": Buffer.byteLength(how.body) } },
      // The address that was checked, never a second look-up.
      lookup: (_host, options, done) => {
        const family = isIP(to.address);
        if ((options as { all?: boolean }).all) (done as (e: null, a: object[]) => void)(null, [{ address: to.address, family }]);
        else done(null, to.address, family);
      },
    });
    const aborted = () => (how.signal.reason instanceof DOMException && how.signal.reason.name === "TimeoutError" ? "timeout" : "cancelled");
    call.on("socket", (socket) => socket.once("secureConnect", () => { sent = true; }));
    call.on("error", () => fail(how.signal.aborted ? aborted() : "network"));
    call.on("response", (answer) => {
      const parts: Buffer[] = [];
      let size = 0;
      const finish = (cut: boolean) => {
        const headers = Object.fromEntries(Object.entries(answer.headers).map(([k, v]) => [k, String(v)]));
        resolve({ status: answer.statusCode ?? 0, headers, data: Buffer.concat(parts).subarray(0, how.most), cut });
        call.destroy();
        agent.destroy();
      };
      answer.on("data", (part: Buffer) => {
        parts.push(part);
        size += part.length;
        if (size > how.most) { if (how.cut) finish(true); else fail("too_large"); }
      });
      answer.on("end", () => (answer.complete ? finish(false) : fail("network")));
      answer.on("error", () => fail(how.signal.aborted ? aborted() : "network"));
    });
    call.end(how.body);
  });
}
