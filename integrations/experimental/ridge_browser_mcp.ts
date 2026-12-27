// EXPERIMENTAL and off by default: an MCP stdio server that opens Ridge's packaged pages in a
// disposable headless browser. It is a separate program from `ridge mcp`, and the registration
// script never registers it. See README.md for what it does not do.
//
//   RIDGE_EXPERIMENTAL_BROWSER=1 node ridge_browser_mcp.ts --enable-experimental
//       [--allow-screenshots] [--audit /absolute/file.jsonl]
import { closeSync, constants, fstatSync, openSync, writeSync } from "node:fs";
import { basename, isAbsolute } from "node:path";
import type { Readable, Writable } from "node:stream";
import { FIXTURES, JobError, run, type Request, type Result } from "../headless/headless.ts";

const VERSION = "2025-11-25";
const MAX_FRAME = 65_536;
const MAX_QUEUE = 4;
const MAX_CALLS = 200;
const CALL_TIMEOUT = 45_000;
const MAX_IMAGE = 1024 * 1024;
const MAX_AUDIT = 1024 * 1024;

type Runner = (request: Request) => Promise<Result>;
type Id = string | number;
export interface Options { screenshots?: boolean; audit?: string; runner?: Runner; timeoutMs?: number; maxCalls?: number }
interface Call { id: Id; tool: string; fixture: string; stop: AbortController; cancelled: boolean }

const INSTRUCTIONS = "Experimental Ridge browser check. Use only to confirm that one of Ridge's own packaged test pages opens: "
  + "it takes a fixture name, never a web address. It cannot browse the web, click, type, run scripts, sign in or see any profile. "
  + "For any other browser task use other tools.";

/** Fixed words and numbers only, so nothing a client sends can reach the file. */
class Audit {
  private readonly file: number;
  private size: number;
  private sequence = 0;
  constructor(path: string) {
    if (!isAbsolute(path)) throw new Error("audit path");
    // O_NOFOLLOW: a link at this path is refused, not followed.
    this.file = openSync(path, constants.O_WRONLY | constants.O_APPEND | constants.O_CREAT | (constants.O_NOFOLLOW ?? 0), 0o600);
    const info = fstatSync(this.file);
    if (!info.isFile() || (info.mode & 0o077) !== 0 && process.platform !== "win32") throw new Error("audit file");
    this.size = info.size;
  }
  write(event: "start" | "call" | "rejected" | "stop", outcome = "ok", fixture = "", milliseconds = 0): void {
    const line = JSON.stringify({ n: ++this.sequence, event, outcome, fixture, seconds: Math.ceil(milliseconds / 1000) }) + "\n";
    if (this.size + line.length > MAX_AUDIT) throw new Error("audit full"); // stop, do not go on unrecorded
    this.size += writeSync(this.file, line);
  }
  close(): void { closeSync(this.file); }
}

/** Serves one client until its input ends. Resolves when any running job has been cleaned up. */
export function serve(input: Readable, output: Writable, options: Options = {}): { done: Promise<number>; stop: () => void } {
  const runner = options.runner ?? run;
  const audit = options.audit === undefined ? undefined : new Audit(options.audit);
  const queue: Call[] = [];
  let phase: "new" | "negotiated" | "ready" = "new";
  let running: Call | undefined;
  let calls = 0;
  let closing = false;
  let exit = 0;
  let finish: (code: number) => void;
  const done = new Promise<number>((r) => { finish = r; });

  const send = (message: object) => { if (!output.destroyed) output.write(JSON.stringify({ jsonrpc: "2.0", ...message }) + "\n"); };
  const refuse = (id: Id | null, code: number, message: string) => { record("rejected", String(code)); send({ id, error: { code, message } }); };
  const answer = (id: Id, content: object[], isError = false) => send({ id, result: { content, isError } });
  const failed = (id: Id, code: string) => answer(id, [{ type: "text", text: JSON.stringify({ code }) }], true);

  function record(...entry: Parameters<Audit["write"]>): void {
    try { audit?.write(...entry); } catch { shut(1); }
  }
  function shut(code: number): void {
    exit = Math.max(exit, code);
    if (closing) return;
    closing = true;
    queue.length = 0;
    running?.stop.abort();
    input.destroy();
    settle();
  }
  function settle(): void {
    if (!closing || running) return;
    try { audit?.write("stop", exit === 0 ? "ok" : "error"); } catch { exit = 1; }
    audit?.close();
    closing = false; // once
    running = { id: 0, tool: "", fixture: "", stop: new AbortController(), cancelled: true };
    finish(exit);
  }

  const tools = () => {
    const inputSchema = {
      type: "object", required: ["fixture"], additionalProperties: false,
      properties: { fixture: { type: "string", enum: Object.keys(FIXTURES) } },
    };
    const annotations = { readOnlyHint: true, openWorldHint: false };
    return [
      { name: "fixture.title", description: "Open one of Ridge's packaged test pages offline in a disposable headless browser and return its title, the number of refused requests and the time taken.", inputSchema, annotations },
      ...options.screenshots
        ? [{ name: "fixture.screenshot", description: "The same, and return a PNG picture of the page.", inputSchema, annotations }] : [],
    ];
  };

  async function next(): Promise<void> {
    if (running || closing) return;
    const call = queue.shift();
    if (!call) return;
    running = call;
    const from = performance.now();
    let outcome = "ok";
    let content: object[] = [];
    try {
      const result = await runner({
        action: call.tool === "fixture.screenshot" ? "screenshot" : "title",
        fixture: call.fixture, timeoutMs: options.timeoutMs ?? CALL_TIMEOUT, signal: call.stop.signal,
      });
      if (result.png && result.png.length > MAX_IMAGE) outcome = "too_large";
      const { png, ...facts } = result;
      content = [{ type: "text", text: JSON.stringify({ fixture: call.fixture, ...facts }) },
        ...png ? [{ type: "image", mimeType: "image/png", data: png.toString("base64") }] : []];
    } catch (error) {
      outcome = error instanceof JobError ? error.code : "browser_failed";
    }
    // Recorded before it is answered. If it cannot be recorded, the session ends without an answer.
    record("call", call.cancelled ? "cancelled" : outcome, call.fixture, performance.now() - from);
    if (!call.cancelled && !closing) {
      if (outcome === "ok") answer(call.id, content); else failed(call.id, outcome);
    }
    running = undefined;
    settle();
    void next();
  }

  function request(id: Id, method: string, params: any): void {
    if (method === "ping") return send({ id, result: {} });
    if (method === "initialize" && phase === "new") {
      if (typeof params.protocolVersion !== "string" || typeof params.clientInfo?.name !== "string") return refuse(id, -32602, "Invalid parameters");
      phase = "negotiated";
      return send({ id, result: { protocolVersion: VERSION, capabilities: { tools: {} }, serverInfo: { name: "ridge-browser-experimental", version: "0.11.0" }, instructions: INSTRUCTIONS } });
    }
    if (phase !== "ready") return refuse(id, -32002, "Not initialized");
    if (method === "tools/list") return send({ id, result: { tools: tools() } });
    if (method !== "tools/call") return refuse(id, -32601, "Method not found");
    const args = params.arguments;
    const known = tools().some((t) => t.name === params.name);
    if (!known || typeof args !== "object" || args === null || Array.isArray(args) || Object.keys(args).join() !== "fixture"
      || typeof args.fixture !== "string" || !Object.hasOwn(FIXTURES, args.fixture)) return refuse(id, -32602, "Invalid parameters");
    if (running?.id === id || queue.some((c) => c.id === id)) return refuse(id, -32600, "Invalid request");
    const full = ++calls > (options.maxCalls ?? MAX_CALLS) ? "session_limit" : queue.length >= MAX_QUEUE ? "queue_full" : undefined;
    if (full) { record("call", full, args.fixture); return failed(id, full); }
    queue.push({ id, tool: params.name, fixture: args.fixture, stop: new AbortController(), cancelled: false });
    void next();
  }

  function frame(line: Buffer): void {
    let message: any;
    try { message = JSON.parse(line.toString("utf8")); } catch { return refuse(null, -32700, "Parse error"); }
    if (typeof message !== "object" || message === null || message.jsonrpc !== "2.0" || typeof message.method !== "string") return refuse(null, -32600, "Invalid request");
    const { id, method, params = {} } = message;
    if (!("id" in message)) {
      if (method === "notifications/initialized" && phase === "negotiated") phase = "ready";
      if (method === "notifications/cancelled") {
        const waiting = queue.findIndex((c) => c.id === params?.requestId);
        if (waiting !== -1) record("call", "cancelled", queue.splice(waiting, 1)[0].fixture);
        else if (running && running.id === params?.requestId) { running.cancelled = true; running.stop.abort(); }
      }
      return;
    }
    if (typeof id !== "string" && !Number.isSafeInteger(id)) return refuse(null, -32600, "Invalid request");
    if (typeof params !== "object" || params === null || Array.isArray(params)) return refuse(id, -32602, "Invalid parameters");
    request(id, method, params);
  }

  let rest: Buffer = Buffer.alloc(0);
  input.on("data", (chunk: Buffer) => {
    rest = Buffer.concat([rest, chunk]);
    for (let at = rest.indexOf(10); at !== -1 && !closing; at = rest.indexOf(10)) {
      if (at + 1 > MAX_FRAME) return shut(1);
      const line = rest.subarray(0, at);
      rest = rest.subarray(at + 1);
      frame(line);
    }
    if (rest.length > MAX_FRAME) shut(1);
  });
  input.on("end", () => shut(0));
  input.on("error", () => shut(1));
  output.on("error", () => shut(1));
  record("start");
  return { done, stop: () => shut(0) };
}

if (process.argv[1] && basename(process.argv[1]) === "ridge_browser_mcp.ts") {
  const args = process.argv.slice(2);
  const enabled = args.includes("--enable-experimental") && process.env.RIDGE_EXPERIMENTAL_BROWSER === "1";
  if (!enabled) {
    console.error("The experimental browser adapter is off. See integrations/experimental/README.md.");
    process.exit(3);
  }
  const at = args.indexOf("--audit");
  const audit = at === -1 ? undefined : args[at + 1] ?? "";
  const extra = args.filter((a, i) => !["--enable-experimental", "--allow-screenshots", "--audit"].includes(a) && !(at !== -1 && i === at + 1));
  if (extra.length) {
    console.error("Unknown option.");
    process.exit(2);
  }
  try {
    const server = serve(process.stdin, process.stdout, { screenshots: args.includes("--allow-screenshots"), audit });
    // Claude Code stops a server with SIGINT, then SIGTERM, then SIGKILL within half a second.
    for (const name of ["SIGINT", "SIGTERM", "SIGHUP"] as const) process.on(name, server.stop);
    process.exitCode = await server.done;
  } catch {
    console.error("The audit file cannot be used.");
    process.exitCode = 1;
  }
}
