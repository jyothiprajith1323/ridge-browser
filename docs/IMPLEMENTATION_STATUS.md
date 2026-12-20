# Implementation status

- 0.2 introduced process-local policy, the isolated fixture MCP interface, dashboard, desktop launcher and headless checks.
- 0.3 added local workspace metadata, explicit backup and restore, schema validation and an opt-in MCP event log.
- 0.4 added restart-safe synthetic jobs, leases, fencing, reconciliation and the schema 2 migration.
- 0.5 adds local human review on Linux ([review](review.md)): separate reviewer process, uid and pid peer checks, HMAC session authentication, SHA-256 bound single-use in-memory approvals and a transactional resume. Schema 3 adds review events, content-free stale-attempt events and bounded terminal-job retention (`job prune`). v0.4 simulations are isolated as legacy. The MCP tools and permissions are unchanged. scripts/check_mcp.py runs on mcp 1.29.0 and 2.4.0.
- 0.6 moves storage and transitions into the reviewer, gives the worker no database path, and isolates the Linux worker (new session, non-dumpable, Landlock for files and TCP where supported) with tests. Windows gets a candidate named-pipe reviewer (protected ACL checked, pid, token and logon-session verification, retained child handle) behind the `windows-review` feature, exercised with real child processes in CI. The normal Windows binary still refuses. `scripts/check_expected_tests.py` fails CI when an expected case is missing or skipped. Windows does not restrict worker file or network access.
- 0.7 adds optional desktop windows ([desktop](desktop.md)): a read-only activity viewer and a review window that can deny but not approve, since input origin cannot be established on any supported display system.
- 0.8 records the approval decision (no graphical or authenticator approval), starts the Linux worker with an empty environment, labels terminal review as not secure and adds an optional [workspace companion](companion.md) with a browser test.
- 0.9 adds a reading list of typed `https` links to the companion with no new permission ([decision](reading-list-decision.md)), and assesses a [standalone Chromium](standalone-feasibility.md) build without building it.
- 0.10 adds reading-list file export and previewed, add-only import, recommends a WebView2 developer prototype without building it ([decision](windows-engine-decision.md)), and repeats the idle CPU measurement.
- 0.11 adds an unreleased WPF and WebView2 [prototype](native-shell.md) that compiles, passes unit tests and refuses elevation. It has run live once on the owner's desktop (not isolated); some event rows remain blocked.
- Outstanding: enabling Windows review by default (needs Windows worker isolation), an authenticated database, approval with trustworthy input, connecting review to real operations, native Windows and Wayland desktop verification, an installed-assistant check, upstream patch rehearsals and security review. The company pilot remains blocked.

See [next task](NEXT_TASK.md) and [architecture gates](architecture.md).
