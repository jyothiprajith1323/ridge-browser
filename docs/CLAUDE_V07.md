# Ridge 0.7 • Review window and audit viewer

Base PR #4 at 3107c8c. Read CLAUDE.md, SECURITY.md, docs/NEXT_TASK.md, docs/review.md, docs/storage.md, both platform implementations and the CI test manifest. Implement working offline desktop UI for disposable synthetic jobs. Work in small commits. Preserve all four MCP tools and the v0.6 protocol and isolation tests.

## First runnable slice — read-only activity

Build an on-demand native desktop app with a documented command and a reproducible synthetic fixture. Keep GUI dependencies optional so CLI, WSL headless and MCP users can build without a display. Prefer a lightweight Rust UI compatible with the repository toolchain. No embedded browser, external assets, network, resident tray service or new permissions.

- Show Pending and History with counts, state labels, job IDs, timestamps where available and a detail panel. Provide keyboard navigation, explicit refresh, bounded paging, empty, busy, stale and error states. Display only fields supported by storage. Never invent a reviewer identity or treat an interrupted job as proof of denial.
- Open existing validated databases read-only. No creation, migration, reconcile, pruning, approval, retry or audit writes on open or refresh. Test old, missing, invalid and busy databases and concurrent updates. Do not expose secrets, file paths or raw draft content. Mark the history as local and unauthenticated.
- Use opaque graphite surfaces, off-white text, restrained red accents and a small locally drawn dot-matrix RIDGE wordmark. Use ordinary readable text for operations. Support 1366×768 and 1920×1080, resizing and 125–150% scaling. Preserve visible focus, high contrast and text labels independent of color.

## Decision window — separate from the viewer

The human starts a graphical reviewer process separate from the worker, browser, agent and read-only viewer. Prefer placing the UI in the reviewer itself. Keep reviewer ownership of the lease, database, clock and single-use grants. Do not expose a decision API, approval argument, webview bridge, local HTTP service or automation flag. No fallback from a failed graphical request to a weaker channel.

- Render the exact bound operation and payload in inert text with escaping for misleading controls. Show job ID, revision, policy, effect, time remaining and a clear synthetic preview label. Never show secrets. Ensure long values are inspectable. Keep lease heartbeats and expiry responsive while the window is open.
- Default to Deny. Escape, close, timeout, stale state, worker loss or UI failure must never authorize. No default Enter approval, global shortcut or remembered consent. Preserve one-time confirmation safeguards. Recheck the existing binding and transaction before execution. Discard late and duplicate events.
- Follow the input trust requirement in NEXT_TASK. Document supported display backends and the evidence for any input-origin guarantee. Block synthetic input and disable authorization wherever trustworthy input cannot be established. A separate process, a click or a code alone is insufficient evidence. Provide a useful read-only preview with a reason when blocked. Keep Windows review off by default. No claim of Windows worker isolation. Keep existing explicit terminal review independently testable during transition.
- Test review state through a test-only harness that cannot ship in the normal binary. Distinguish simulated state tests from real human input. Demonstrate denial, cancellation, expiry, stale revision, duplicate input and worker exit. Verify the agent has no decision channel. Never drive a user's existing windows.

## Verification and delivery

Exercise actual rendering with isolated graphical sessions and synthetic fixtures. Capture clean screenshots for Pending, History, decision preview and expiry. Check clipping and focus order. Test the existing launcher and unpacked new-tab extension separately where available. Report unavailable environments honestly. Measure launch and idle resources with methodology. Never weaken the sandbox to obtain a screenshot.

Keep Linux, default Windows and windows-review debug/release test guards. Add GUI build and test coverage and ensure the manifest catches missing cases. Run formatting, strict Clippy, locked tests, SDK checks, launcher, dashboard and sandboxed headless regressions. Document commands, evidence, security limits and remaining manual checks. Update status, version and next task.

Push scoped commits to feature/ridge-core-v0.7. Open a PR against feature/ridge-core-v0.6 while #4 is open. If merged, verify the integrated base first. Monitor CI and fix regressions. No force push, merge, release, company deployment, real account access or personal data. Return PR and run links, screenshots, a runnable demo command and a platform-specific pass/fail/blocked table.
