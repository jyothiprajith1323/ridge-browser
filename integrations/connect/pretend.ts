// For tests only: an HTTPS server on this computer that plays a website or a service.
import { execFileSync } from "node:child_process";
import { mkdtempSync, readFileSync, rmSync } from "node:fs";
import { createServer, type RequestListener } from "node:https";
import type { AddressInfo } from "node:net";
import { tmpdir } from "node:os";
import { join } from "node:path";
import type { TestContext } from "node:test";
import type { Network } from "./fetch.ts";

/** The certificate is made with openssl for each run, so that no private key is kept anywhere. */
export const needsLinux = { skip: process.platform !== "linux" && "the pretend server is made on Linux only" };
export const PUBLIC = "93.184.215.14";

export interface Pretend { network: Network; looked: string[]; dialled: string[]; other: Network }

/** `addresses` is what a look-up gives for a host; without an entry it gives one public address. */
export async function pretend(t: TestContext, hosts: string[], listener: RequestListener, addresses: Record<string, string[]> = {}): Promise<Pretend> {
  const folder = mkdtempSync(join(tmpdir(), "ridge-pretend-"));
  t.after(() => rmSync(folder, { recursive: true, force: true }));
  const [key, cert] = [join(folder, "key.pem"), join(folder, "cert.pem")];
  execFileSync("openssl", ["req", "-x509", "-newkey", "ec", "-pkeyopt", "ec_paramgen_curve:prime256v1", "-nodes", "-days", "2", "-subj", "/CN=pretend",
    "-addext", `subjectAltName=${hosts.map((h) => `DNS:${h}`).join(",")}`, "-keyout", key, "-out", cert], { stdio: "ignore" });
  const server = createServer({ key: readFileSync(key), cert: readFileSync(cert) }, listener);
  await new Promise<void>((r) => server.listen(0, "127.0.0.1", r));
  t.after(() => { server.closeAllConnections(); server.close(); });
  const { port } = server.address() as AddressInfo;
  const looked: string[] = [];
  const dialled: string[] = [];
  const network: Network = {
    resolve: async (host) => { looked.push(host); return addresses[host] ?? [PUBLIC]; },
    dial: (address) => { dialled.push(address); return { address: "127.0.0.1", port }; },
    ca: readFileSync(cert, "utf8"),
  };
  // The same server, seen by a client that does not know its certificate.
  return { network, looked, dialled, other: { ...network, ca: [] } };
}

/** The approved picture of the tests, and where it lies. Whatever plays Ridge has to use the same two. */
export const PICTURE = Buffer.from("ffd8ffe000104a46494600010100000100010000ffd9", "hex");
export const PICTURE_AT = "https://pictures.example/a.jpg";

export type Step = "picture" | "container" | "state" | "publish" | "post" | "insert" | "look" | "patch";
/** Only these can be seen by others, or change something the owner has. */
export const VISIBLE: readonly Step[] = ["publish", "post", "insert", "patch"];
/** `cut`: nothing is done and the line drops. `lost`: it is done and the line drops. `slow`: it is done and no answer comes. */
export type Trick = "cut" | "lost" | "slow" | { status: number; body?: string | Buffer; headers?: Record<string, string> } | undefined;
export interface Seen { step: Step; url: string; body: any; headers: Record<string, unknown> }
export interface Services extends Pretend { seen: Seen[]; steps(): Step[]; events: Map<string, any>; done: Step[]; trick: (step: Step, time: number) => Trick }

/** LinkedIn, Instagram, a host with a picture and one calendar, on one server. Each step can go wrong. */
export async function pretendServices(t: TestContext): Promise<Services> {
  const events = new Map<string, any>();
  let version = 1;
  const change = (event: any, body: any) => {
    for (const [key, value] of Object.entries(body)) {
      if (value === null) delete event[key];
      else if (typeof value === "object" && !Array.isArray(value)) event[key] = change({ ...event[key] }, value);
      else event[key] = value;
    }
    return event;
  };
  const store = (event: any) => { event.etag = `"v${version++}"`; events.set(event.id, event); return event; };
  const work: Record<Step, (seen: Seen) => { status: number; body?: any; headers?: Record<string, string> }> = {
    picture: () => ({ status: 200, body: PICTURE }),
    container: () => ({ status: 200, body: { id: "900" } }),
    state: () => ({ status: 200, body: { status_code: "FINISHED" } }),
    publish: () => ({ status: 200, body: { id: "901" } }),
    post: () => ({ status: 201, headers: { "x-restli-id": "urn:li:share:7" } }),
    insert: ({ body }) => (events.has(body.id) ? { status: 409 } : { status: 200, body: store({ status: "confirmed", ...body }) }),
    look: ({ url }) => { const found = events.get(idOf(url)); return found ? { status: 200, body: found } : { status: 404 }; },
    patch: ({ url, body, headers }) => {
      const found = events.get(idOf(url));
      if (!found) return { status: 404 };
      return found.etag === headers["if-match"] ? { status: 200, body: store(change(structuredClone(found), body)) } : { status: 412 };
    },
  };
  const idOf = (url: string) => /\/events\/([^?]+)/.exec(url)?.[1] ?? "";
  const stepOf = (method: string, url: string): Step => (url.startsWith("pictures.example/") ? "picture" : url.endsWith("/rest/posts") ? "post" : url.endsWith("/43/media") ? "container"
    : url.endsWith("/media_publish") ? "publish" : url.includes("/900?") ? "state" : method === "POST" ? "insert" : method === "PATCH" ? "patch" : "look");
  const seen: Seen[] = [];
  const base = await pretend(t, ["api.linkedin.com", "graph.instagram.com", "pictures.example", "www.googleapis.com"], (ask, answer) => {
    let text = "";
    ask.on("data", (d) => { text += d; });
    ask.on("end", () => {
      const url = `${ask.headers.host!.split(":")[0]}${ask.url}`;
      const now: Seen = { step: stepOf(ask.method!, url), url, body: text ? JSON.parse(text) : undefined, headers: ask.headers };
      seen.push(now);
      const trick = services.trick(now.step, seen.filter((s) => s.step === now.step).length);
      if (trick === "cut") return void ask.socket.destroy();
      const got = typeof trick === "object" ? trick : work[now.step](now);
      if (got.status < 300) services.done.push(now.step);
      if (trick === "lost") return void ask.socket.destroy();
      if (trick === "slow") return;
      answer.writeHead(got.status, got.headers);
      answer.end(typeof got.body === "string" || Buffer.isBuffer(got.body) ? got.body : JSON.stringify(got.body ?? {}));
    });
  });
  const services: Services = { ...base, seen, events, done: [], steps: () => seen.map((s) => s.step), trick: () => undefined };
  return services;
}
