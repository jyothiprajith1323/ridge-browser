# Security status • 0.11 developer preview

**Only exercise the preview with synthetic data.** This is a development prototype, not a supported browser distribution. No real accounts, production sites, company data, payment flows, vaults or saved credentials. Do not set it as the default browser.

## What is enforced

- The policy crate uses distinct in-process capabilities. Each new agent session has a separate identity even for the same role. Opaque object handles cannot be reused across brokers. Approved edits are immutable, single-use and bound to the current revision. Decisions expire after 60 seconds. Tests cover stale state, revocation, concurrent replay and stop.
- The local stdio server retains an agent interface only. It has no network tools, shell, URL input, profile API, reviewer endpoint or connector for external writes. Each child process has a separate in-memory queue. The demonstration auto-approval exists only in the simulated CLI example.
- The optional dashboard extension requests no host permissions and has no background service. It stores plain text in the browser. Exports are unencrypted. Opening links or submitting searches will share information with external sites.
- The separate Playwright check uses the browser sandbox, local fixtures, offline contexts and fresh state. It is not an egress firewall or a safe execution service for untrusted pages.

## What is missing

A local caller with OS privileges may bypass the API. Apart from the Linux review channel described below, there is no authenticated IPC, strong process isolation, durable ledger, credential store, tenant model or audit backend. Process-local draft IDs are labels, not secrets. The demo reviewer does not represent a trusted human. The dashboard is independent of the MCP queue. Never expose an MCP client to untrusted accounts under the assumption that this protects the host.

The preview launches a separate Chromium runtime with persistent, named test directories. It has no Ridge update service. The runtime may access the network. Update or remove it independently. Separate profile paths are not a security sandbox. Never run as root or disable the browser sandbox. Review the [security and delivery gates](docs/architecture.md) before extending the scope.

## Reporting

Use GitHub private vulnerability reporting if enabled. Otherwise request a private channel from the maintainer without including details. Do not post personal information, tokens, exploit details or account data in public issues.

## Optional 0.3 metadata store

The [SQLite store](docs/storage.md) is for trusted local paths and synthetic labels. Workspace labels and backup copies are plain text. The optional log tracks MCP outcomes only. It cannot prove actor identity or prevent local tampering. No durable approval, secret, draft or authenticated session is stored.

## 0.4 job state

Job state and its events live in the local database, which is neither encrypted nor authenticated. Anyone who can write the file can alter jobs. Leases and fences protect against stale or duplicate cooperating workers, not against a hostile local user. Approvals are never stored and never survive a restart. Interrupted work is never retried automatically. Trusted job commands are local operator commands and are not exposed through MCP. No reviewer IPC exists yet.

## 0.5 local review

Review authenticates a launched worker by uid, pid and an HMAC over a per-session secret, binds each decision to the exact job, owner digest, fence, revision, operation, payload digest, policy and expiry, and keeps approvals in memory only. It runs only on Linux. It does not protect against another process of the same user: ptrace, memory reads, the shared terminal and direct database edits are all out of scope. The database is not authenticated. The reviewed path is isolated from the v0.4 legacy simulations, and the MCP tools cannot reach it. Do not treat this as a production approval system. See [review](docs/review.md).

## 0.6 reviewer-owned storage and worker isolation

The worker no longer receives a database path. The reviewer owns the store and the job lease and performs every transition, so a worker can only ask for the narrow operations in [review](docs/review.md). On Linux the worker also leaves the controlling terminal (new session), becomes non-dumpable, and runs under a Landlock filesystem ruleset that denies the database, its sidecars and the terminal, plus a TCP deny where the kernel supports it. These are checked by tests with a disposable database. If a required rule cannot be applied, the worker exits and the review fails.

Windows has a candidate reviewer over a local named pipe (first instance only, remote clients rejected, protected single-user ACL read back and checked, client process id, token user and logon session verified against a retained handle of the launched child). It is compiled only with the `windows-review` Cargo feature, which CI enables to run real child processes. The normal binary still refuses `review` on Windows. **Windows does not restrict the worker's file or network access**: only a missing console, a private stdin pipe and no database path by construction.

Still not covered: a hostile same-user process on Windows, direct edits to the unauthenticated database file (including rollback to an older copy), memory disclosure, a compromised reviewer terminal and kernel bugs. Review is not a production approval system.

## 0.7 desktop windows

The activity viewer opens the database read-only and shows fixed labels, numbers and timestamps. The graphical review window can show and deny a request but has no way to approve one, because no supported display system gives evidence that input came from a human. Terminal review remains the only approving path and is itself exposed to programs that can type into the terminal. See [desktop](docs/desktop.md).

## 0.8 approval decision, worker environment and workspace companion

No graphical or authenticator approval exists. The [decision record](docs/approval-decision.md) finds no option that is safe while the reviewer and its credential store are writable by the user. The terminal prompt now says it is not secure. The Linux worker starts with an empty environment; that is cleanup, not a sandbox.

The optional [companion](docs/companion.md) has the `storage` and `sidePanel` permissions only, no content script and no host access. It acts only on tabs it opened that show its own bundled pages. It stores synthetic notes unencrypted and is not an isolation or security boundary.

## 0.9 reading list

The companion's permissions are unchanged: `storage` and `sidePanel`. A person types or pastes `https://` links; credentials, other schemes, spaces and control characters are refused, and the query and fragment are not stored. Paths may still be private, and everything is stored unencrypted. Only an explicit Open navigates, no message can open an address, and Ridge does not track the tab. Opening a link contacts that site with the preview browser, which may be a Chrome for Testing build that does not update itself: use it for trusted content only. A saved name can say anything; check the host shown beside it.

## 0.10 reading-list files and the Windows direction

An export is **plain text**: link names, addresses and workspaces. Address paths can carry private identifiers. Anyone who can read the file can read them, and Ridge does not encrypt, sign or track it. Once saved it is outside Ridge's control, including any folder that synchronises.

An imported file is untrusted. It is refused whole if larger than 1 MiB (checked before reading), not UTF-8 JSON, a different version, carrying any unexpected field, or holding a name or address the reading list itself would not store unchanged. Nothing is written until the person confirms a preview. The merge is checked again against the current list inside the same queue as other edits, only adds, and is one storage write. Importing opens and fetches nothing. A valid file can still hold misleading names or hostile sites: the preview shows each host, and opening a link later is as risky as opening it anywhere. A file proves nothing about who made it.

Public distribution of a Windows shell is a no-go; see the [engine decision](docs/windows-engine-decision.md).

## 0.11 native prototype

An unreleased [WPF and WebView2 prototype](docs/native-shell.md) shows packaged local pages of two sites and refuses everything else. It refuses to run elevated. Every event rule was observed in a disposable Windows Sandbox: runs 13 and 14 ended with no failure and nothing left out. On 2026-12-27 the window was rebuilt around the new chrome and a new page engine, with the same rules file; results for that build are in the [security matrix](docs/native-shell.md#security-matrix). SmartScreen blocking, file choosers, printing, clipboard and tall popups are **unverified** until that page says otherwise. This is not a claim of production security.

## 0.12 groundwork: profiles, checklist and assistant tools

A [profile library](docs/profile-management.md) exists and the shell does not use it. **Profile data would be stored unencrypted**, and any program of the same user can read it: a separate profile keeps data apart and is not a sandbox. The [account checklist](docs/account-migration.md) copies nothing from another browser, and real accounts are off by a constant in the code.

Plain `ridge mcp` still has four tools and keeps nothing. The [assistant workspace](docs/assistant-workspace.md) **stores drafts and tasks unencrypted**, readable by any program of the same user. Its history holds no content. The owner's off switch, limits and permissions are checked at every call, but a program that runs as the owner can change them: they are not a boundary against an assistant with a shell. Page checks run the scripts of the owner's own pages, from one folder, in Chromium's sandbox and without network.

An [experimental browser adapter](docs/mcp-integration.md) is a separate program that is off by default and opens packaged pages only. An assistant that has a shell is limited by its own permissions, not by these tools. See [integration security](docs/integration-security.md).
