# Local MCP adapter

Build with `cargo build --release --locked`. Run `target/release/ridge mcp` in a client that supports stdio and protocol 2025-11-25. Use the absolute executable path in your client's local configuration. No listener, cloud account, API key or live browser is required.

```json
{
  "mcpServers": {
    "ridge-fixture": {
      "command": "/absolute/path/to/ridge-browser/target/release/ridge",
      "args": ["mcp"]
    }
  }
}
```

Only synthetic test data belongs here. Run one process per client session. The client-provided name does not grant privileges. Complete initialize and notifications/initialized before listing or calling tools. Input is newline-delimited JSON-RPC with one object per frame and a 65,536-byte limit including the newline. Malformed JSON receives an error. An oversized frame closes the process. stdout is protocol only.

| Tool | Arguments | Result |
|---|---|---|
| guide.read | {} | Built-in guide string |
| draft.create | {"text":"Fixture example"} | Local label such as draft-1 |
| draft.list | {} | Array of pending labels encoded as text |
| draft.cancel | {"id":"draft-1"} | Removes that local draft |

The queue accepts 32 pending single-line drafts, each up to 4,096 UTF-8 bytes. IDs restart on each launch. EOF discards the queue. No agent tool can approve, execute, navigate, post or expose the dashboard's local data. A future trusted review channel and audit store need independent threat review before any external effects are added.

The test suite launches the actual binary and covers lifecycle, discovery, calls, denied arguments, session reset, malformed JSON and oversized input. The Python SDK check is separate from integration with an installed coding assistant. To reproduce after a release build, install mcp==1.29.0 in a development virtual environment and run python scripts/check_mcp.py.

For drafts that are kept, tasks and limits, see the [assistant workspace](assistant-workspace.md). To register the server with an installed assistant, see [Claude Code](claude-code-setup.md) and [Codex](codex-setup.md).

## Optional local audit

See [storage](storage.md) for the trusted launch option. It adds no MCP tools. The agent cannot choose a database through an RPC call.
