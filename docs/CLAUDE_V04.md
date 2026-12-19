# Claude Code task • Ridge 0.4

Implement restart-safe job tracking for the synthetic broker. Work through implementation, tests, commits and the development pull request. Do not stop after writing a plan.

## Start from the reviewed scope

Use feature/ridge-core-v0.4. This branch starts from the head of PR #1 (feature/ridge-core-v0.3). Inspect git status and origin first. Keep user changes intact. Read CLAUDE.md, SECURITY.md, docs/architecture.md, docs/storage.md, docs/NEXT_TASK.md and docs/IMPLEMENTATION_STATUS.md. Review existing tests and schema validation before coding. The primary task here takes precedence over optional GUI checks. Keep all fixtures synthetic.

Establish the baseline with cargo fetch --locked and cargo test --locked --offline. Expect 23 Rust checks on the initial branch. Limit build parallelism to two jobs on small machines.

## Deliver a working vertical slice

1. Add regression tests first. Define a typed job lifecycle with explicit allowed transitions. Distinguish queued, waiting for approval, running, interrupted, cancelled, failed and completed. Prevent stale or duplicate transitions with transactional ownership and revision checks.
2. Extend the existing SQLite store through a versioned, transactional migration. Preserve validated v1 workspaces and audit data. Offer a dry run and backup to a new destination before migration. Reject foreign, modified and future schemas. On injected migration failure, prove the original remains usable. Use only disposable test databases during development.
3. Implement explicit recovery. A second process opening the same database must never interrupt a live job. Use a documented ownership mechanism with fencing for stale workers. Never infer process death from PID alone. Make repeated reconciliation idempotent. Do not automatically retry ambiguous writes. Clear authority on restart. Require fresh review for any retry.
4. Add local CLI commands for a synthetic job demo, status, cancellation and reconciliation. Document the command syntax. Keep the four existing MCP tools unchanged. Do not expose reviewer operations to the agent. No external write connectors, browser-profile access, credential import or remote listeners.
5. Commit state changes and content-free audit records together. Do not persist draft bodies, tokens, raw URLs, user paths or reusable approval grants. Preserve default in-memory behavior. Document how a future trusted reviewer will verify session identity and bind approval to an exact operation.
6. Exercise real child-process termination, simultaneous launches, concurrent readers, stale worker completion, repeated recovery, expired and revoked approvals, wrong-owner access, migration rollback and redaction. Use deterministic handshakes, bounded waits and owned test processes only. Never kill a user process.

## Verify and deliver

Run cargo fmt --check, cargo clippy --locked --offline --all-targets -- -D warnings, cargo test --locked --offline, cargo test --release --locked --offline, cargo build --release --locked --offline and cargo run --locked --offline -- demo. Re-run the Python MCP SDK check, launcher unit tests and sandboxed headless checks if supported. Report unavailable dependencies separately. Do not disable isolation or remove failing tests.

Update README, SECURITY, storage and verification notes, IMPLEMENTATION_STATUS and NEXT_TASK. Review the diff for private data. Commit only relevant files. When authorized by the user, push only feature/ridge-core-v0.4 and open a pull request targeting feature/ridge-core-v0.3 while #1 remains open. If #1 merged, verify the base and target main. Never force-push, merge, publish a release or alter other branches. If the existing base changed significantly, preserve the work and report the conflict.

Watch the Windows and Linux checks. Fix regressions and report the commit, PR URL, exact test counts, migration and recovery evidence, remaining limitations and the next handoff. A developer preview passing tests does not establish production security.
