# 0.5 · Local human review of one synthetic job

A person reviews and approves one synthetic operation in a separate local process. Linux only for now. Everything is synthetic, offline and local. There are no live browser actions, no real profiles or credentials, no external messages, no network listener and no new MCP tools.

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
- **The worker** is `ridge worker-session`, started by the reviewer. Never run it by hand: it refuses a terminal stdin and has nothing to read without the reviewer. It owns the job lease and the owner token. It can claim the job, ask for review, and finish or release it. It cannot decide.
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

- Same-user processes are not isolated from each other. A process running as you can use ptrace, read process memory, open the controlling terminal, or edit the SQLite file directly, and the review never sees that. The worker shares the reviewer's controlling terminal. Only its stdin is private.
- The database is unencrypted and unauthenticated. Anyone who can write it can change a job's state. The reviewer's checks assume honest database contents.
- The approval id and the secret live in process memory. Memory is not zeroized.
- The confirmation code stops stale typed input and blind approval. It does not prove the human understood the payload.
- Windows has no peer verification yet, so `review` and `worker-session` are disabled and refuse there. The portable parts (binding, approval table, framing) are tested on Windows. A named pipe with an ACL and client token checks is the remaining work.
- A preview that passes its tests does not establish production security.
