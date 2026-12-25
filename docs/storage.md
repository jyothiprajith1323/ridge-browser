# 0.3 · Local workspace metadata and MCP audit

This preview stores workspace labels and optional MCP event metadata. The browser dashboard still uses its own storage. The CLI does not expose saved workspaces or audit records through MCP.

## Try it

From the repository root in a Linux shell, use a new private directory outside the checkout. Use synthetic labels only.

```sh
cargo build --locked
dir=$(mktemp -d)
db="$dir/preview.db"
ridge=./target/debug/ridge
"$ridge" store "$db" init
"$ridge" store "$db" add development "Example"
"$ridge" store "$db" list
printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"ping"}' | "$ridge" mcp --audit "$db"
"$ridge" store "$db" audit
"$ridge" store "$db" backup "$dir/snapshot.db"
"$ridge" store "$dir/snapshot.db" restore "$dir/recovered.db"
"$ridge" store "$dir/recovered.db" check
```

Use an existing private directory with restricted ACLs on Windows. The native binary is target/debug/ridge.exe. New Unix files request mode 0600. Keep the database on the local filesystem. Never use arbitrary paths provided by agents.

- The three profile labels are development, research and testing. Names are unique within a profile. Labels are 1–80 UTF-8 bytes with no leading or trailing whitespace or control characters.
- Initialization runs schema v1 in a transaction. The store checks the application ID, schema version, definitions and SQLite quick_check. An unknown schema fails closed. There is no automatic upgrade from future formats.
- Backup and restore both use the SQLite backup API, require a **new** destination and check the result. Keep the original until the restored database passes verification. Failed operations can leave a reserved file. Retry with a new name.
- The database is unencrypted. Access controls, safe paths and backup custody are the operator's responsibility. Schema checks do not authenticate database files. Never open untrusted snapshots.

## Audit contract

Plain `ridge mcp` stays ephemeral. To enable auditing in a trusted client configuration, pass arguments `["mcp", "--audit", "/absolute/path/to/preview.db"]` after initialization. Each process has a fresh random correlation label. This is not proof of identity.

Only sequence number, Unix time in seconds, correlation label and a fixed event name enter the event table. Events cover session start, clean close or detected I/O failure, tool outcomes and rejected protocol requests. A crash may leave a start without a close. Successful initialization, notifications, ping and tool discovery are not tracked. The separate CLI demo is not audited.

Events are written before returning tool responses. A failed write terminates the server, discarding its in-memory drafts. There are no external side effects. On each event insert, one transaction prunes entries older than seven days and caps the live log at 10,000 rows. Idle data and backups can outlive the window. Row deletion is not secure erasure.

The log omits client identifiers, request IDs, arbitrary method names, payloads, secrets, file paths and page content. It is neither immutable nor a company compliance ledger. Do not enable real service access on this basis.
