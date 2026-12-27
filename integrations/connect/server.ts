// The MCP stdio side of the connectors, and the question to Ridge before each call. Every call is
// permitted, counted and recorded by `ridge assistant`, which holds the owner's decisions.
import { execFile } from "node:child_process";
import type { Readable, Writable } from "node:stream";
import { discovery, dressed, isModern, problem, VERSION } from "../mcp.ts";

const MAX_FRAME = 65_536;
/** Questions to Ridge beside the call that runs. Each is a small program. */
const MAX_ASKING = 8;
const MAX_QUEUE = 4;

type Id = string | number;
export interface Tool {
  name: string;
  description: string;
  inputSchema: object;
  readOnly: boolean;
  /** Checked arguments, or undefined if they do not fit. */
  fits(args: Record<string, unknown>): boolean;
  run(args: any, signal: AbortSignal): Promise<unknown>;
}
/** The words are Ridge's own. Anything else, or no answer, is a refusal. */
export interface Gate {
  /** The names of the tools that the owner's choices leave. */
  offered(): Promise<string[]>;
  permit(tool: string): Promise<string>;
  result(outcome: string): Promise<boolean>;
  choices(what: string): Promise<string[]>;
}
export function ridgeGate(ridge: string, workspace: string, name: string, profile: string): Gate {
  const ask = (command: string, ...rest: string[]) => new Promise<{ code: number; text: string }>((done) => {
    execFile(ridge, ["assistant", "--workspace", workspace, command, name, profile, ...rest], { timeout: 45_000, maxBuffer: 1024 * 1024, windowsHide: true },
      (error, out) => done({ code: error ? (typeof error.code === "number" ? error.code : 1) : 0, text: out.trim() }));
  });
  return {
    offered: async () => { const a = await ask("offered"); return a.code === 0 ? a.text.split(/\r?\n/) : []; },
    permit: async (tool) => {
      const a = await ask("permit", tool);
      if (a.code === 0) return a.text === "ok" ? "ok" : "unavailable";
      return a.code === 3 && /^[a-z_]{2,20}$/.test(a.text) && a.text !== "ok" ? a.text : "unavailable";
    },
    result: async (outcome) => { const a = await ask("result", outcome); return a.code === 0 && a.text === "ok"; },
    choices: async (what) => { const a = await ask("choices", what); return a.code === 0 && a.text ? a.text.split(/\r?\n/) : []; },
  };
}

export interface Options { name: string; instructions: string; tools: Tool[]; gate: Gate }
interface Call { id: Id; tool: Tool; args: Record<string, unknown>; stop: AbortController; cancelled: boolean }
/** The fixed word an error carries, if it is one of ours. */
const word = (error: unknown) => {
  const code = (error as { code?: unknown } | undefined)?.code;
  return typeof code === "string" && /^[a-z_]{2,20}$/.test(code) ? code : "failed";
};

/** Serves one client, one call at a time, until its input ends. */
export function serve(input: Readable, output: Writable, { name, instructions, tools, gate }: Options): { done: Promise<number>; stop: () => void } {
  const queue: Call[] = [];
  /** Questions that still have to be answered, and how many run. */
  const asking = new Map<Id, object>();
  let open = 0;
  let ended = false;
  let phase: "new" | "negotiated" | "ready" = "new";
  let running: Call | undefined;
  let closing = false;
  let exit = 0;
  let finish: (code: number) => void;
  const done = new Promise<number>((r) => { finish = r; });

  const server = { name, version: "0.11.0" };
  /** Requests of the newer version that still wait for their answer. */
  const modern = new Set<Id>();
  const send = (message: { id: Id | null; result?: object; error?: object }) => {
    const newer = modern.delete(message.id!);
    const out = newer && message.result ? { ...message, result: dressed(message.result, server) } : message;
    if (!closing && !output.destroyed) output.write(JSON.stringify({ jsonrpc: "2.0", ...out }) + "\n");
  };
  const refuse = (id: Id | null, code: number, message: string, data?: object) => send({ id, error: { code, message, ...data ? { data } : {} } });
  const answer = (id: Id, value: unknown, isError = false) => send({ id, result: { content: [{ type: "text", text: JSON.stringify(value) }], isError } });
  const settle = () => { if (closing && !running) finish(exit); };
  const shut = (code: number) => {
    exit = Math.max(exit, code);
    if (closing) return;
    closing = true;
    queue.length = 0;
    running?.stop.abort();
    input.destroy();
    settle();
  };

  async function next(): Promise<void> {
    if (running || closing) return;
    const call = queue.shift();
    if (!call) return;
    running = call;
    let outcome = "ok";
    let value: unknown;
    const permitted = await gate.permit(call.tool.name);
    if (permitted !== "ok") outcome = permitted;
    else {
      try { value = await call.tool.run(call.args, call.stop.signal); } catch (error) { outcome = word(error); }
      // Recorded before it is answered. If that fails, nothing is answered and the session ends.
      if (!await gate.result(call.cancelled ? "cancelled" : outcome)) { running = undefined; shut(1); return settle(); }
    }
    if (!call.cancelled) answer(call.id, outcome === "ok" ? value : { code: outcome }, outcome !== "ok");
    running = undefined;
    settle();
    void next();
  }

  /** One question that is no call. Nothing is answered if the client has taken it back. */
  async function beside(id: Id, question: () => Promise<() => void>): Promise<void> {
    // One that was taken back still runs until Ridge has answered, so it still counts.
    if (open >= MAX_ASKING) return refuse(id, -32603, "Busy");
    const token = {};
    asking.set(id, token);
    open++;
    try {
      const then = await question();
      if (asking.get(id) !== token) return;
      asking.delete(id);
      then();
    } finally {
      open--;
      if (ended && asking.size === 0) shut(0);
    }
  }
  async function list(id: Id): Promise<() => void> {
    const shown = [];
    const offered = await gate.offered();
    for (const t of tools) {
      if (offered.includes(t.name)) shown.push({ name: t.name, description: t.description, inputSchema: t.inputSchema, annotations: { readOnlyHint: t.readOnly, openWorldHint: true } });
    }
    return () => send({ id, result: { tools: shown } });
  }

  function request(id: Id, method: string, params: any): void {
    if (running?.id === id || asking.has(id) || queue.some((c) => c.id === id)) return refuse(null, -32600, "Invalid request");
    if (isModern(method, params)) {
      const wrong = problem(params);
      if (wrong) return refuse(id, wrong.code, wrong.message, wrong.data);
      modern.add(id);
      if (method === "server/discover") return send({ id, result: discovery(instructions) });
      return common(id, method, params);
    }
    if (method === "ping") return send({ id, result: {} });
    if (method === "initialize" && phase === "new") {
      if (typeof params.protocolVersion !== "string" || typeof params.clientInfo?.name !== "string") return refuse(id, -32602, "Invalid parameters");
      phase = "negotiated";
      return send({ id, result: { protocolVersion: VERSION, capabilities: { tools: {} }, serverInfo: server, instructions } });
    }
    if (phase !== "ready") return refuse(id, -32002, "Not initialized");
    common(id, method, params);
  }
  /** What both versions share. */
  function common(id: Id, method: string, params: any): void {
    if (method === "tools/list") return void beside(id, () => list(id));
    if (method !== "tools/call") return refuse(id, -32601, "Method not found");
    const tool = tools.find((t) => t.name === params.name);
    const args = params.arguments ?? {};
    if (!tool || typeof args !== "object" || args === null || Array.isArray(args) || !tool.fits(args)) {
      // Counted by Ridge, which refuses the word "unknown" as any tool it does not have.
      return void beside(id, async () => { await gate.permit("unknown"); return () => refuse(id, -32602, "Invalid parameters"); });
    }
    if (queue.length >= MAX_QUEUE) return answer(id, { code: "queue_full" }, true);
    queue.push({ id, tool, args, stop: new AbortController(), cancelled: false });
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
        if (asking.delete(params?.requestId)) modern.delete(params.requestId);
        else if (waiting !== -1) { queue.splice(waiting, 1); modern.delete(params.requestId); }
        else if (running && running.id === params?.requestId) { modern.delete(params.requestId); running.cancelled = true; running.stop.abort(); }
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
  // A client may ask for the tools and close its side at once. It still gets them.
  input.on("end", () => {
    queue.length = 0;
    running?.stop.abort();
    ended = true;
    if (asking.size === 0) shut(0);
  });
  input.on("error", () => shut(1));
  output.on("error", () => shut(1));
  return { done, stop: () => shut(0) };
}
