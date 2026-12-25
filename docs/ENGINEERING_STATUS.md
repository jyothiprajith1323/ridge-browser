# Engineering status

A running log, newest first. Each entry: what was done, on which branch and commit, what was verified, what is blocked, and what to do next. Summaries live in [project status](PROJECT_STATUS.md) and the [acceptance matrix](ACCEPTANCE_MATRIX.md).

## 2026-12-24: audit, 0.11 stabilization, design system

**Branches.** `feature/ridge-core-v0.11` (draft PR #9) carries the stabilization. `feature/ridge-design-system`, stacked on it, carries the design tokens. Nothing is merged; no history was rewritten.

**Done on 0.11**
- Phase-zero audit with three read-only reviews (native shell security and startup; companion flakiness; documentation drift). Findings were checked against the code before acting.
- Native shell: no network path in the application (`Serving.Decide`, unit tested); the window.close() fix is confirmed by reading the engine's listener list back (field name and type read from the pinned SDK's metadata); runtime floor re-checked on the loaded runtime; views hidden from their gate without touching a disposed engine; harness honest about the external-protocol handler and free of stack traces; deterministic symbol paths.
- Startup (unmeasured): engine created from the window's constructor; second tab's engine waits up to 5 s for the first tab.
- `live-check.ps1`: same window and content milestones for Ridge and Edge, close time, free memory, a median/min/max summary, and exit 3 for an incomplete matrix.
- Dashboard check repaired and added to CI; MCP SDK check added to CI; companion checks print as they go, name their steps, pin the screen and window size and report why cleanup refused.
- Versions aligned at 0.11.0; stale statements fixed in CLAUDE.md, SECURITY.md, desktop.md, storage.md.
- New: PROJECT_STATUS, ACCEPTANCE_MATRIX, TECHNICAL_DEBT, ROADMAP, this log.

**Done on the design branch**
- `design/tokens.json`, `scripts/check_tokens.mjs` (in CI), tokens applied to the dashboard, companion and native shell; active states off-white, red kept for refusals; [design system](design-system.md) with real before-and-after screenshots.

**Verified here** (WSL2, 2 vCPU, 6 GB): Rust format, Clippy and every expected case (debug and release); MCP SDK 1.29.0; Node 27/27; Python 10/10; native build and 15/15 unit cases on Linux; dashboard check; companion checks (with the intermittency noted in [verification](verification.md)); token check.

**CI:** run 51639177810 (v0.11 at 0da41cb) and 51639273266 (design at 099f010), nine of nine jobs green each; the logs show the MCP, dashboard, companion, reading-list and token checks ran.

**Not verified:** anything on Windows. No native change has run in a window.

**Blocked:** the six native rows, a completed `live-check.ps1`, DPI and screen reader, new startup numbers, an installed-assistant MCP check. All need a disposable Windows desktop or an isolated assistant session.

**Next**
1. Watch CI on both branches and fix genuine regressions.
2. On a disposable Windows desktop: `pwsh -File apps\native-shell\scripts\live-check.ps1 -Isolated` (see [next task](NEXT_TASK.md)).
3. Decide how to treat the untestable external-protocol handler row.
4. Keep or revert the startup reordering on the evidence of `summary.csv`.
