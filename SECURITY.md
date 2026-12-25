# Security status • 0.2 developer preview

**Only exercise the preview with synthetic data.** This is a development prototype, not a supported browser distribution. No real accounts, production sites, company data, payment flows, vaults or saved credentials. Do not set it as the default browser.

## What is enforced

- The policy crate uses distinct in-process capabilities. Each new agent session has a separate identity even for the same role. Opaque object handles cannot be reused across brokers. Approved edits are immutable, single-use and bound to the current revision. Decisions expire after 60 seconds. Tests cover stale state, revocation, concurrent replay and stop.
- The local stdio server retains an agent interface only. It has no network tools, shell, URL input, profile API, reviewer endpoint or connector for external writes. Each child process has a separate in-memory queue. The demonstration auto-approval exists only in the simulated CLI example.
- The optional dashboard extension requests no host permissions and has no background service. It stores plain text in the browser. Exports are unencrypted. Opening links or submitting searches will share information with external sites.
- The separate Playwright check uses the browser sandbox, local fixtures, offline contexts and fresh state. It is not an egress firewall or a safe execution service for untrusted pages.

## What is missing

A local caller with OS privileges may bypass the API. There is no authenticated IPC, strong process isolation, durable ledger, credential store, tenant model or audit backend. Process-local draft IDs are labels, not secrets. The demo reviewer does not represent a trusted human. The dashboard is independent of the MCP queue. Never expose an MCP client to untrusted accounts under the assumption that this protects the host.

The preview launches a separate Chromium runtime with persistent, named test directories. It has no Ridge update service. The runtime may access the network. Update or remove it independently. Separate profile paths are not a security sandbox. Never run as root or disable the browser sandbox. Review the [security and delivery gates](docs/architecture.md) before extending the scope.

## Reporting

Use GitHub private vulnerability reporting if enabled. Otherwise request a private channel from the maintainer without including details. Do not post personal information, tokens, exploit details or account data in public issues.

## Optional 0.3 metadata store

The [SQLite store](docs/storage.md) is for trusted local paths and synthetic labels. Workspace labels and backup copies are plain text. The optional log tracks MCP outcomes only. It cannot prove actor identity or prevent local tampering. No durable approval, secret, draft or authenticated session is stored.

## 0.4 job state

Job state and its events live in the local database, which is neither encrypted nor authenticated. Anyone who can write the file can alter jobs. Leases and fences protect against stale or duplicate cooperating workers, not against a hostile local user. Approvals are never stored and never survive a restart. Interrupted work is never retried automatically. Trusted job commands are local operator commands and are not exposed through MCP. No reviewer IPC exists yet.

## 0.5 local review

Review authenticates a launched worker by uid, pid and an HMAC over a per-session secret, binds each decision to the exact job, owner digest, fence, revision, operation, payload digest, policy and expiry, and keeps approvals in memory only. It runs only on Linux. It does not protect against another process of the same user: ptrace, memory reads, the shared terminal and direct database edits are all out of scope. The database is not authenticated. The reviewed path is isolated from the v0.4 legacy simulations, and the MCP tools cannot reach it. Do not treat this as a production approval system. See [review](docs/review.md).
