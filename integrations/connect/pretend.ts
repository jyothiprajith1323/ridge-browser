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
