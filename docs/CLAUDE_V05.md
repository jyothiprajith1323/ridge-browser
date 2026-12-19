# Ridge 0.5 developer preview — local review

Start at the verified v0.4 PR #2 head 25f516f. Read CLAUDE.md and its references, docs/NEXT_TASK.md, docs/storage.md and the actual job and worker code. Preserve unrelated edits. Work on feature/ridge-core-v0.5. Keep this project synthetic and offline at runtime.

## First deliverable

Build a complete, runnable example of a human reviewing one synthetic job in a separate local process. Document the exact commands, trust assumptions and process ownership. Include one successful run and one denial in integration tests. No live browser actions, real profiles, credentials, external messages, telemetry, network listeners or new MCP tools.

1. The operator starts the reviewer. It launches the trusted worker with a dedicated private inherited handle for a fresh session bootstrap. Keep secrets out of arguments, environment, files, logs and MCP. The worker must never inherit the human decision input. Use a trusted terminal for interactive review, fail closed without one and keep any simulated decision harness test-only.
2. Implement the peer checks in docs/storage.md on Linux and Windows. Verify OS identity and session authentication before processing requests. Use bounded frames, deadlines, cleanup on failure and no permissive fallback. Keep platform-specific code small. If a platform is incomplete, disable review there and report the gap.
3. Display trusted operation fields derived from the actual immutable request. Bind the decision to the full tuple in docs/storage.md with deterministic encoding and an established digest library. Default to deny. Enforce expiry and one-time consumption even with concurrent requests. Revalidate current job ownership, fence, revision, state and lease at the transactional transition. On ambiguous failure discard the authorization and require fresh review. Never recover a decision after process exit.
4. Trace every route into running, including job run, demo, existing Grant constructors and library entry points. Ensure the reviewed path has no simulated approval shortcut. Clearly isolate legacy simulations. Preserve v0.4 recovery guarantees. Document the limits of same-user isolation and writable SQLite. No production trust claims.

## Evidence

- Use real child processes for IPC tests on both CI platforms. Cover wrong peer/session, replay, concurrent consumption, each changed binding field, timeout, malformed and oversized requests, cancellation, reviewer death, worker death and restart. Use injected clocks for expiry logic and bounded polling for integration. Confirm no secret or payload appears in SQLite, audit or ordinary output.
- Demonstrate the four MCP tools remain unchanged and cannot access review. Keep the existing debug, release, format, strict Clippy, MCP, launcher and sandboxed headless checks. Record actual versions. Use isolated graphical checks only when available.
- Commit reviewer work separately. Follow with separate commits for content-free stale-attempt events and bounded terminal-job retention if feasible. Preserve live and recoverable jobs, prevent ID reuse and document migration and audit behavior. Check SDK availability before porting the MCP harness to 2.x. Keep working checks intact and document outstanding tasks.
- Update README, security limitations, storage, verification, implementation status and next task. Check staged changes for private data. Push scoped commits to this branch and open a PR against feature/ridge-core-v0.4 while #2 is open. If merged, verify ancestry and use main when appropriate. No force push, merge, release or deployment. Report commit, PR, CI links, tests, skipped checks and limitations.
