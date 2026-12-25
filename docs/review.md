# 0.5 and 0.6 · Local human review of one synthetic job

A person reviews and approves one synthetic operation in a separate local process. Linux by default. A Windows candidate path exists behind a build feature (see 0.6 below). Everything is synthetic, offline and local. There are no live browser actions, no real profiles or credentials, no external messages, no network listener and no new MCP tools.

## Run it

You need a Linux terminal, a build (`cargo build --release --locked`) and a disposable database in a private directory outside the checkout.

```sh
dir=$(mktemp -d); db="$dir/review.db"; ridge=./target/release/ridge
"$ridge" store "$db" init
"$ridge" job "$db" new                 # prints the job id, for example 1
"$ridge" review "$db" 1                # run this yourself, in this terminal
```

The reviewer prints the request and waits. Type `approve XXXXXXXX` with the eight characters it shows to allow it. Anything else, an empty line, end of input or silence for the whole window (60 seconds by default, `--ttl 5` to `600`) denies. Then check the outcome:

```sh
"$ridge" job "$db" status 1            # completed, or interrupted after a denial
"$ridge" store "$db" audit             # fixed event names and the job id only
```

A denied job becomes `interrupted`. Run `ridge review "$db" 1` again for a fresh review. Nothing carries over.

## Who owns what

- **The operator** starts `ridge review` in a terminal and is the only human input. It needs stdin and stderr to be terminals. Without them it refuses before touching the database.
- **The reviewer** is that process. It owns the endpoint, the approval table (memory only), the clock and the decision. It reads the job row itself and writes the audit rows and the one transition into `running`.
- **The worker** is `ridge worker-session`, started by the reviewer with no arguments. Never run it by hand: it refuses a terminal stdin and has nothing to read without the reviewer. Since 0.6 it holds no database path and no owner token. It can ask for review of one operation, execute after an approval and report finish. It cannot decide and cannot write the database.
- **The agent** (the four MCP tools) has no route to any of this.

## What the reviewer checks

1. **Private endpoint.** A new directory with mode 0700 owned by the current user, created exclusively (under `XDG_RUNTIME_DIR` if set, otherwise the temp directory), holding one Unix socket with mode 0600. Removed when the reviewer ends.
2. **Peer identity.** For each connection it reads the kernel's `SO_PEERCRED` and requires the reviewer's uid and the pid of the child it launched. Other connections are dropped without a response. Eight rejections end the session.
3. **Session authentication.** A fresh 256-bit secret travels once, in a frame on the worker's private stdin pipe, never in arguments, environment, files, logs, SQLite or MCP. The worker proves it with HMAC-SHA256 over a reviewer nonce. The secret is not sent over the socket.
4. **Limits.** Frames are length-prefixed JSON objects of 1 to 4096 bytes with exactly the expected keys. Payloads are at most 1024 bytes. Every read and write has a deadline. The accept wait has its own deadline. At most 8 approvals are pending. Any malformed frame ends the session.
5. **What you see.** The job id and state come from the reviewer's own database read. The operation, the escaped and truncated payload, its SHA-256, the policy version, the expiry and a confirmation code come from the request and the reviewer. No worker-written explanation is shown.
6. **The binding.** Each approval is bound by SHA-256 over a domain tag and these length-prefixed fields in order: reviewer session, job, owner digest, fence, revision, operation, payload digest, policy version, expiry, one-time approval id. The worker must present all of them again. Any difference refuses and burns the approval.
7. **Single use and expiry.** Presenting an id removes it first, then checks expiry and the binding, so replay, late use and concurrent use succeed at most once. Expiry uses an injectable clock. Exactly at the deadline is valid and one millisecond later is not.
8. **Transactional transition.** After a valid presentation, one immediate transaction revalidates that the job is `awaiting_approval`, with the same owner digest, fence and revision, and an unexpired lease. Only then it moves the job to `running` and writes `job.running` and `review.approved`. Anything else changes nothing and records `review.failed`. A failure at any point discards the authorization. The worker must ask again.
9. **Cleanup.** Whenever a session ends by success, error, timeout or peer death, every approval still in memory is cleared. An approval can never be recovered after the process exits.

## Every route into `running`

- `claim_awaiting` (the reviewed claim) never commits `running`. A queued job goes through running to awaiting inside one transaction, and an interrupted job goes straight to awaiting. A test checks no `job.running` event exists before approval.
- `approve_resume` is the only reviewed route into `running`. It is `pub(crate)`, called only by the reviewer after a consumed, bound approval. It cannot be called from outside the crate.
- **Legacy, v0.4, no review:** `claim` on a queued job (used by `job run`), `legacy_resume` with the in-process `Grant` (used by `job demo`). They are labelled `LEGACY SIMULATION` in output and live in the `store::legacy` module. They stay for the v0.4 recovery tests. They prove nothing about review.

## Limits you must not forget

- A hostile process of the same user outside the worker is not stopped. It can edit the SQLite file directly, read the reviewer's memory (the reviewer is non-dumpable on Linux, which blocks only unprivileged ptrace and core dumps), or type into your terminal. The worker itself is isolated on Linux (see 0.6).
- The database is unencrypted and unauthenticated. Anyone who can write it can change a job's state. The reviewer's checks assume honest database contents.
- The approval id and the secret live in process memory. Memory is not zeroized.
- The confirmation code stops stale typed input and blind approval. It does not prove the human understood the payload.
- On Windows `review` and `worker-session` refuse in the normal binary. The candidate named-pipe path is compiled only with `--features windows-review` and is not enabled by default.
- A preview that passes its tests does not establish production security.

## 0.6 · Trust boundary and isolation

**Reviewer-owned storage.** The reviewer opens the database, holds the lease and owner token, claims the job (`claim_awaiting`) before spawning the worker, and is the only code that calls `approve_resume`. The worker receives `{endpoint, secret, ttl}` once on its private stdin and a request carries only job, fence, revision, operation and payload. The reviewer checks each against its own lease and a fresh database snapshot. A mismatch or a database that changed under it (tampering) is refused before and again inside the transition transaction. When a session ends for any reason the reviewer clears the approval table and releases the job as interrupted.

**Worker isolation, what is enforced**

| | Linux | Windows candidate |
|---|---|---|
| Local-only endpoint | Unix socket in a 0700 directory, 0600 socket | Named pipe, remote clients rejected, first instance only, max one instance |
| Endpoint ACL | Directory and socket modes | Protected DACL, one allow entry for the current user, read back and compared |
| Peer identity | `SO_PEERCRED` uid and pid | Client pid from the OS, retained process handle still running with that pid, same token user, same logon session |
| Controlling terminal or console | New session; test shows `/dev/tty` unreachable | `DETACHED_PROCESS`, new process group. Not tested for hostile behavior |
| Inherited handles | Test lists open descriptors: no database, listener or terminal | Only the three standard handles Rust passes. No handle to the pipe server is inheritable |
| Database, sidecar and decision input | Landlock denies open, create and read of the database directory (tested with a disposable fixture) | Not enforced. The worker has no path by construction only |
| Network | Landlock TCP deny when ABI 4 or newer, otherwise reported as not enforced | Not enforced |
| Memory reads by same-user processes | Non-dumpable, tested | Not enforced |

Unsupported isolation fails closed on Linux: a required Landlock rule that cannot be applied makes the worker exit with code 7 and the review fails. On Windows the worker reports honestly that nothing is enforced, which is why the path is feature-gated.

**Exposure that remains.** The database is unencrypted and unauthenticated. A same-user process can edit it or restore an older copy (rollback). Triggers stop honest code from rolling back fences, and the reviewer notices some tampering, but a local attacker can rewrite the file wholesale. No custom encryption was added and none is claimed.

## 0.7 · Review window

`ridge-desk review` runs this same reviewer behind a window that can only deny. The protocol, binding and isolation are unchanged. The reviewer's `View` gained `payload_full`, the whole payload with everything outside printable ASCII (and the backslash) escaped. See [desktop](desktop.md).

## 0.8 · Approval decision, worker environment and terminal warning

The decision on how a human could approve is in [approval-decision](approval-decision.md). Nothing approves graphically, no authenticator is used, and the terminal prompt now says it is for synthetic tests and is not secure.

**Environment.** On Linux the worker is started with an empty environment, so `DISPLAY`, `WAYLAND_DISPLAY`, `XAUTHORITY` and everything else are gone. A test fails if any variable reaches the worker. This is cleanup, **not** a sandbox: a compromised worker could still find a display without the variables, for example through the X server's abstract socket, which the worker's Landlock file rules do not cover. Landlock ABI 6 can scope abstract sockets; that is not applied yet. The Windows candidate is unchanged: it has no display variables, and clearing its environment can stop a process from starting.
