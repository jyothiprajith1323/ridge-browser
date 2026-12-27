# MCP integration

This page covers the four-tool server and the adapter for packaged pages. For drafts that are kept, tasks and checks of your own pages, see the [assistant workspace](assistant-workspace.md).

| | `ridge mcp` | Experimental browser adapter |
|---|---|---|
| Program | The Rust binary | `integrations/experimental/ridge_browser_mcp.ts` |
| State | On when registered | Off; needs two switches; never registered by the script |
| Tools | `guide.read`, `draft.create`, `draft.list`, `draft.cancel` | `fixture.title`, optionally `fixture.screenshot` |
| Reaches | Its own memory | Seven packaged pages, offline, in a disposable browser |

Both use stdio only: no port, no background service, one process per client session, started and ended by the client.

## What was added to `ridge mcp`

The four tools and their behaviour are unchanged. `initialize` now returns `instructions`, the descriptions say what the tools cannot do, and hints mark `guide.read` and `draft.list` as read-only so that a client need not ask before them. These are advice to a client. The limits are enforced by the tools that do not exist.

Tested with Claude Code 2.1.358, Codex 0.179.0 and the Python SDK (see [setup](claude-code-setup.md) and [verification](integration-security.md#what-was-checked)). 

## Two versions of the protocol

Ridge's three servers answer `2025-11-25`, which starts with `initialize`, and `2026-07-28`, in which each request names its version and stands alone. A client may ask `server/discover` first. A version Ridge does not know is refused with the list of those it does.

- A cancelled request gets no answer. One request runs at a time, a few wait, and the rest are refused.
- What an assistant may do can change at any time, so every list says that it must not be kept.
- `subscriptions/listen` is refused as unknown. A client therefore sees a changed list only when it asks again; a call that is no longer allowed is refused anyway.

## Limits

| | `ridge mcp` | Experimental |
|---|---|---|
| One message | 65,536 bytes; more ends the process | The same |
| Held work | 32 drafts of 4,096 bytes | One page open, four waiting, 200 calls a session |
| Time | Calls finish at once | 45 s a call |
| Cancelling | Nothing is ever left to cancel | Ends the browser |
| Errors | JSON-RPC codes; `isError` when the queue is full | The same, with a fixed `code` word |
| Audit | Optional [SQLite log](storage.md) of outcomes | Optional file of fixed words, 1 MiB, stops when full |

Claude Code on Linux stops a server with signals and may not close its input first. `ridge mcp` then ends without a closing audit record; its drafts are in memory, so nothing else is lost.

## Routing

| Task | Goes to |
|---|---|
| Synthetic Ridge drafts and guide | `ridge` |
| Does a packaged Ridge page open | The experimental adapter, if you turned it on |
| Ordinary coding | Nothing here. No browser starts |
| Other browser work | The assistant's existing tools, unchanged |
| Your signed-in browsing | No assistant. No tool reaches a profile |

The descriptions make the right choice likely. **They cannot guarantee it**: a model decides. Use the client's permission rules where it must be certain.

## Not built

Reading public documentation, opening local development servers and searching workspace records. The first two need a network path that the [0.12 gate](V0_12_REQUIREMENTS.md) forbids; the third would show stored data to an agent and needs its own decision. Also absent by design: scripts, clicks, forms, addresses, shell commands, cookies, credentials, accounts and approval.
