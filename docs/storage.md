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
- Initialization creates the current schema (version 3 since 0.5) in a transaction; this section first described version 2. See 0.4 below for migrating v1. The store checks the application ID, schema version, definitions and SQLite quick_check. An unknown schema fails closed. There is no automatic upgrade from future formats.
- Backup and restore both use the SQLite backup API, require a **new** destination and check the result. Keep the original until the restored database passes verification. Failed operations can leave a reserved file. Retry with a new name.
- The database is unencrypted. Access controls, safe paths and backup custody are the operator's responsibility. Schema checks do not authenticate database files. Never open untrusted snapshots.

## Audit contract

Plain `ridge mcp` stays ephemeral. To enable auditing in a trusted client configuration, pass arguments `["mcp", "--audit", "/absolute/path/to/preview.db"]` after initialization. Each process has a fresh random correlation label. This is not proof of identity.

Only sequence number, Unix time in seconds, correlation label and a fixed event name enter the event table. Events cover session start, clean close or detected I/O failure, tool outcomes and rejected protocol requests. A crash may leave a start without a close. Successful initialization, notifications, ping and tool discovery are not tracked. The separate CLI demo is not audited.

Events are written before returning tool responses. A failed write terminates the server, discarding its in-memory drafts. There are no external side effects. On each event insert, one transaction prunes entries older than seven days and caps the live log at 10,000 rows. Idle data and backups can outlive the window. Row deletion is not secure erasure.

The log omits client identifiers, request IDs, arbitrary method names, payloads, secrets, file paths and page content. It is neither immutable nor a company compliance ledger. Do not enable real service access on this basis.

## 0.4 · Schema 2, jobs and recovery

Schema 2 adds a `job` table, a `job` column on audit events and seven job event names (all with the `job.` prefix) (`job.created`, `job.running`, `job.awaiting_approval`, `job.interrupted`, `job.cancelled`, `job.failed`, `job.completed`). Jobs are synthetic and hold no text: only a kind, a state, a revision, a fence, an owner token and a lease deadline. No draft body, URL, path, credential or approval is stored. Jobs are retained, not pruned. There is no delete.

### Migration

A schema 1 file is refused by every command except `migrate`, with a message that says so.

```sh
ridge store DB migrate --dry-run     # validates and migrates an in-memory copy. Reads only.
ridge store DB migrate NEW_BACKUP    # verified backup to a NEW file, then one transaction
```

Both validate the source first: application ID, version, SQLite quick_check and exact table, index and trigger definitions. Foreign, modified, damaged and future (greater than 2) files are refused and left byte-identical. The real migration refuses an existing backup path, verifies the backup as schema 1, then runs rename, create, copy, drop and version bump inside one immediate transaction. It re-validates as schema 2 and compares workspace and event counts before commit. Any failure rolls back. Unit tests inject a failure after each of the four steps and show the original remains valid, writable and migratable afterwards. Audit sequence numbers are preserved. Migration is one-way. Keep the backup.

### Lifecycle

States: queued, awaiting_approval, running, interrupted, cancelled, failed, completed. Legal edges only:

- queued to running or cancelled
- running to awaiting_approval, completed, failed, cancelled or interrupted
- awaiting_approval to running, cancelled, failed or interrupted
- interrupted to awaiting_approval, cancelled or failed
- cancelled, failed and completed are final

Interrupted never returns to running directly. A new claim of an interrupted job lands in awaiting_approval, so any retry needs a fresh review. The same table is enforced twice: by `State::allows` in Rust and by database triggers, and a test compares all 42 ordered pairs. Triggers also require each update to bump the revision by exactly one, forbid fence rollback and forbid any change to a final job or any delete.

### Ownership, leases and fencing

A worker claims a job in one immediate transaction. The claim sets a random 128-bit owner token, increments the fence and sets a lease deadline in milliseconds. Every later write matches the job id, owner, fence, revision and an unexpired lease in one conditional statement. Anything else is `Stale`. A lapsed lease also blocks writes, so a paused worker fails closed. The owner token lives only in the worker's memory and is never printed or logged.

- Liveness is the lease only. A process id is never read, so a recycled PID or an unrelated process cannot revive or kill a job.
- Workers renew at a quarter of the lease. The default is 30 seconds. The CLI accepts 1 to 3600 seconds.
- `reconcile` interrupts only jobs whose lease has lapsed. Live jobs are untouched, even when many processes reconcile at once. It advances the fence and clears owner and lease, so a late worker cannot finish. It is idempotent and never retries or replays anything.
- A lapsed but unreconciled job cannot be claimed. Run reconcile first.
- `cancel` is a trusted local command. It advances the fence, so a running worker finds out at its next renewal, exits with code 3 and writes nothing.
- A state change and its audit row commit in one transaction. If one fails, neither is kept.

### Approvals after restart

Approval decisions exist only in the memory of the process that obtained them. Nothing about an approval is written to the database, and `resume` needs an in-memory `Grant` that cannot be serialized. After a restart, an awaiting job can only be interrupted, cancelled or failed. The `Grant` type is a placeholder for the synthetic reviewer. It does not authenticate anyone.

### Commands

```sh
ridge job DB new                  # prints the new job id
ridge job DB status [ID]          # JSON lines. No owner token
ridge job DB cancel ID
ridge job DB reconcile            # prints "reconciled N"
ridge job DB run ID [--lease SECONDS] [--await-approval]
ridge job DB demo                 # in-process synthetic lifecycle with simulated review
```

`run` is a synthetic worker for tests and demos. It claims, prints `ready ID STATE`, then reads `complete` or `fail` on stdin. End of input releases the job as interrupted. These are trusted operator commands. The four MCP tools are unchanged and cannot reach them.

## Trusted reviewer identity (implemented for Linux in 0.5, see [review](review.md))

The 0.5 reviewer implements this design on Linux. Windows remains disabled until it can meet every item:

1. The reviewer is a separate process started by the user, never by an agent. It listens only on a per-user local endpoint: a Unix socket in a 0700 directory, or a Windows named pipe with an ACL for the current user. No network listener.
2. Each connecting peer is identified by the operating system (peer credentials on a Unix socket, the client token on a named pipe) and then by a fresh session secret issued to a client at start-up over an inherited handle. The agent receives neither the secret nor the endpoint path.
3. An approval names exactly one session identity, job id, fence, revision, operation name, a digest of the exact payload, the policy version and an expiry, and is single use. Any mismatch is a denial. Approval records stay in memory.
4. The reviewer displays the operation itself and not agent-supplied prose. The agent can neither read nor submit the decision channel.
5. A change of job revision or fence, such as a restart or reconcile, voids pending approvals.

Rust type safety alone is not a process boundary. Until the reviewer runs as a separate authenticated process, treat the in-process broker as a model.

## 0.5 · Schema 3, stale-attempt events and retention

Schema 3 adds fixed event names `job.stale`, `job.refused`, `job.pruned`, `review.requested`, `review.approved`, `review.denied`, `review.expired` and `review.failed`, and a deletion trigger. Migration chains 1 to 2 to 3 inside one transaction with the same dry run, new-file verified backup and rollback behavior. Every step of the chain has an injected-failure test. A schema 2 file is refused by everything except `migrate` until upgraded. Migration is one way.

**Stale and refused attempts.** A write with lost authority records `job.stale`. A claim or cancel that is not allowed (live owner, unreconciled lapse, wrong state) and an illegal transition record `job.refused`. Each row holds only a session label, a time, a fixed name and the job id. The write is best effort and never changes the answer the caller sees. A looping client can add rows only up to the existing seven-day and 10,000-row audit caps. Attempts on unknown job ids are not recorded.

**Retention.** `ridge job DB prune DAYS` (1 to 3650) deletes cancelled, failed and completed jobs last updated at least that many days ago, in one transaction with one `job.pruned` row each. Queued, running, awaiting and interrupted jobs are never deleted, so nothing live or recoverable is lost. To make an abandoned interrupted job eligible, cancel it first. A database trigger independently refuses deleting any non-final job or any job updated in the last day. Job ids are never reused, because the AUTOINCREMENT high-water mark survives deletion. Audit rows are separate and keep their own retention, so a pruned job's events may linger until the seven-day window. Deleted rows leave free pages in the file until SQLite reuses them. This is not secure erasure.

## 0.6 · Reviewer-controlled database operations

Schema stays at version 3. What changed is who may operate on it during review. The reviewer opens the file, runs `claim_awaiting`, `snapshot` and `approve_resume`, and writes review events. The review worker process never opens the file, and on Linux the Landlock ruleset denies it even if the worker tried. Review events still hold fixed names and the job id only. Remaining exposure is documented in [review](review.md): the file is not authenticated, so direct edits and restoring an older copy cannot be detected reliably.
