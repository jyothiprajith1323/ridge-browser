# Engineering status

A running log, newest first. Each entry: what was done, on which branch and commit, what was verified, what is blocked, and what to do next. Summaries live in [project status](PROJECT_STATUS.md) and the [acceptance matrix](ACCEPTANCE_MATRIX.md).

## 2026-12-26: first isolated live run

Windows Sandbox, enabled by the owner, networking off, as a throwaway standard user; commit `16040c9` with `a5401cc` as the baseline. Results in `docs/live-results/2026-12-26/`.

- Event rows: 31 passed, 1 failed, 2 not run. The failure is the client-certificate row: the engine refused the test server's own certificate before asking for ours, so the handler never ran. The harness now records that case as not tested.
- Lifecycle rows (killed host, two instances, cleanup) and accessibility reachability passed.
- Startup, medians of five warm runs: Ridge 2.46 s, baseline 2.53 s, Edge InPrivate 2.06 s, under the 3 s target. The reordering in `feaff61` is neutral in this setting (inside the spread). The first cold start in a fresh Sandbox took 20.9 s to ready.
- `sandbox-run.ps1` (`00e2f1b`) now waits on live-check itself; its commit message says the run hung, which was wrong: it was still measuring. The change is kept because it is still the right wait.
- Not done: DPI, screen reader, SmartScreen; owner for host updates. 0.11 is still not accepted.

## 2026-12-25: integration, CI fixes, Windows Sandbox preparation

**Integration.** With the owner's approval, #1 to #8 were merged into `main` bottom-up with merge commits, then #11 (the cleanup fix). `main` is 0.10 plus that fix, CI green. #9 (0.11) is retargeted to `main`, still a draft. The companion and dashboard design work was split from #10 into #12 against `main`; #10 merges #12 and keeps the native colours.

**Fixed**
- Cleanup timeout (#11): removal could delete the ownership marker and then fail as Chromium's helper processes still wrote; every later cleanup refused the folder. The marker now goes last and comes back if removal fails. A regression test failed on the old code.
- Transfer check on CI (run 51714398866): Export was clicked in a background tab and reported outside the viewport. One shared helper brings a tab forward and confirms the control is on screen before clicking, with numbers-only diagnostics. Not reproduced locally on Chromium 159 (CI used 151); 9/9 at three screen sizes under load. CI green at the current heads: #9 run 51736044773, #10 run 51736402535, #12 run 51735463942, `main` run 51721251156.

**Prepared, not run**
- Windows Sandbox route ([windows sandbox](windows-sandbox.md)): read-only inventory found no disposable VM; Sandbox is recommended and needs the owner to enable it. `live-check.ps1 -BinDir` runs prebuilt self-contained builds; an input builder publishes from an exported commit (tested on Linux, 8 minutes, 0.85 GB).
- Startup milestones written by the app (fixed names, milliseconds) and collected per measured row.
- [v0.12 requirements](V0_12_REQUIREMENTS.md), a draft with a gate: no live general browsing until every 0.11 native row passes in an isolated run.

**Startup hypotheses, unmeasured** (from reading the code): tab 2's control is added visible over tab 1 until its own engine starts, so the first page may wait for both; a fresh on-disk profile with every step in series; WebView2's managed code is not precompiled; the stale-session sweep runs before the window. Each needs the new milestones on Windows before anything is changed.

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
