// What Ridge's two Node servers share: the newer version of the protocol, and showing the owner that
// they run. The main server, `ridge mcp`, has the same rules in src/mcp.rs.
import { spawn } from "node:child_process";

/** Starts with `initialize`. */
export const VERSION = "2025-11-25";
/** Each request names this version in `_meta` and stands alone. */
export const MODERN = "2026-07-28";
const KEY = "io.modelcontextprotocol/";
type Params = Record<string, any>;

export const isModern = (method: string, params: Params) => method === "server/discover" || params._meta?.[`${KEY}protocolVersion`] !== undefined;
/** Why such a request cannot be served, if it cannot. */
export function problem(params: Params): { code: number; message: string; data?: object } | undefined {
  const version = params._meta?.[`${KEY}protocolVersion`];
  const client = params._meta?.[`${KEY}clientCapabilities`];
  if (typeof version !== "string") return { code: -32602, message: "Invalid parameters" };
  if (version !== MODERN) return { code: -32022, message: "Unsupported protocol version", data: { supported: [MODERN], requested: version } };
  if (typeof client !== "object" || client === null || Array.isArray(client)) return { code: -32602, message: "Invalid parameters" };
  return undefined;
}
export const discovery = (instructions: string) => ({ supportedVersions: [MODERN], capabilities: { tools: {} }, instructions });
/** The same result as the newer version wants it. What the owner allows can change, so nothing is kept. */
export const dressed = (result: object, server: object) => ({
  ...result, ..."tools" in result || "supportedVersions" in result ? { ttlMs: 0, cacheScope: "private" } : {},
  resultType: "complete", _meta: { [`${KEY}serverInfo`]: server },
});

/** Shows this program as connected until it ends. `ended` runs when the owner ends it, or if Ridge cannot be asked. */
export function attend(ridge: string, workspace: string, name: string, profile: string, kind: "pages" | "connect", ended: (byOwner: boolean) => void): () => void {
  // Its input closes with this program, however that ends, and then it ends too.
  const child = spawn(ridge, ["assistant", "--workspace", workspace, "attend", name, profile, kind], { stdio: ["pipe", "ignore", "ignore"], windowsHide: true });
  let over = false;
  const once = (byOwner: boolean) => { if (!over) { over = true; ended(byOwner); } };
  child.on("error", () => once(false));
  child.on("exit", (code) => once(code === 3));
  child.stdin.on("error", () => {});
  return () => { over = true; child.stdin.end(); };
}
