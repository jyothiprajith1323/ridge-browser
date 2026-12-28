# Acceptance matrix

One row per gate. PASS needs a test or an observed result you can repeat; BLOCKED says what is missing; PLANNED has no code. The native prototype's security rows, with the event behind each, are in [native shell](native-shell.md#security-matrix) and are summarised here, not copied.

Updated 2026-12-27 with the isolated live runs 1 to 7, 12 and 13 (Windows Sandbox). Runs 8 to 11 were [blocked before Ridge opened](windows-sandbox.md#blocked-runs-8-to-10) and change no row.

**"PASS (isolated)"** means observed in Windows Sandbox as a throwaway standard user with networking off, on 2026-12-26, in the run the row cites (run 1, `16040c9`, where it cites `docs/live-results/2026-12-26/`). It holds for that run's commit. No recorded result covers `56b97e1` or later. Windows Sandbox shares the host's kernel; it is disposable, not a separate machine.

## 0.11 gates (from the [specification](native-prototype-v011.md))

| Gate | State | Evidence or reason |
|---|---|---|
| Builds with a locked restore, no warnings | PASS | CI `native-build`, Linux and Windows; also built locally on Linux with SDK 10.0.405 |
| Unit tests: origin rule, content gate, serving, cleanup | PASS | 46 of 46 expected cases on Linux, 2026-12-27, 25 of them for the new tab state model. Windows has one more case (a junction), which runs in CI |
| Refuses to start elevated, before writing anything | PASS | CI `native-refusal` on the elevated hosted runner |
| Event rows run against a hostile page | PASS (isolated) | [Run 13](live-results/2026-12-27-run13/) (`2e3f535`): 44 passed, 0 failed, 0 not run. Earlier: Windows Sandbox, standard user. Run 1 (`16040c9`): 31 passed, 1 failed, 2 not run. [run 2](live-results/2026-12-26-run2/) (`cfb263a`): 32 passed, 0 failed, 2 not run, and the same in run 4 (`7e61229`). Run 3: the shell did not start within the harness's 30 s limit, so no row ran. [Run 6](live-results/2026-12-26-run6/) (`e0d2d35`): 34 passed, 0 failed, 2 not run. [Run 7](live-results/2026-12-26-run7/) (`f1363fd`), the latest: 37 passed, **1 failed**, 2 not run. The failure: maximised, the window covered the taskbar and its status line was off the screen; fixed in `56b97e1`, not confirmed live. Not run since run 2: client certificate (untestable, below) and the fullscreen handler (the engine did not grant fullscreen) |
| External protocol, download, Save As, screen capture | PASS (isolated) | [live run](live-results/2026-12-26/): each refused, with its event |
| External protocol handler itself | PASS (isolated) | [run 2](live-results/2026-12-26-run2/): an `ms-settings:` page raised the scheme event and the handler cancelled it; the same in runs 4, 6 and [7](live-results/2026-12-26-run7/). Run 1 used `mailto:` and saw no event |
| Client certificate request is cancelled | PASS (isolated) | [Run 13](live-results/2026-12-27-run13/) (`2e3f535`): the event was seen and cancelled, 0 certificates sent. The Sandbox alone trusted a one-day server certificate, as the owner allowed. In earlier runs the engine refused the test server first, so this handler did not run |
| Content cannot change or cover the origin line | PASS (isolated) | Harness rows: origin from source, rapid switching, minimum size |
| Renderers below the host's integrity | PASS (isolated) | Renderers at untrusted (0x0000), host at medium (0x2000); a failed lookup counts as failing ([live run](live-results/2026-12-26/)) |
| Temporary folder removed: close, killed host, two instances | PASS (isolated) | `live-check.ps1` rows ([live run](live-results/2026-12-26/)) |
| `live-check.ps1` completes end to end | PASS (isolated) | Reached its end in runs 1 to 4, in Windows Sandbox as a throwaway standard user, networking off (32, 14, 13 and 13 minutes). It has **never exited 0**: 1, not captured, 1, and 3 (incomplete). Runs 5 to 7 did not run it. Run 2 recorded one "window closed when asked" failure during an uncounted warm-up, without naming the program; run 3, which names it, saw none. Run 2's orchestration also reported exit 0 for a failed live-check, fixed since |
| Screen reader (Narrator) | OPEN: reported by hand, not reproduced | Owner, run 3: Narrator kept saying "Beta", "Alpha" and the app name after a click. [Run 5](live-results/2026-12-26-run5/) recorded every accessibility event for 14 s after real clicks, Narrator off and on: one short burst per click, none after 6 s. It records events, not speech, and did not press Tab or click inside the page. Not a pass until a person confirms it. Refusals were not announced up to run 5; since `e0d2d35` the app raises the event, seen in runs 6 and [7](live-results/2026-12-26-run7/). Whether Narrator speaks it has not been checked by ear (debt 27) |
| Display scale (DPI) | BLOCKED | Windows Sandbox offers no display settings; needs another disposable Windows desktop |
| Screenshots of both tabs and a refusal | PASS (isolated) | `docs/live-results/2026-12-26-run2/screenshots`; the black band in run 1's first shot is gone now that the capture waits for the frame to be painted |
| Startup, memory, idle CPU against Edge, five runs each | OPEN for idle processor use, PASS (isolated) for the rest | **Idle processor figures from runs 1 to 17 are not valid** ([technical debt](TECHNICAL_DEBT.md), item 33); measure again. Run 1 medians of five warm runs: launch Ridge 2.46 s, baseline `a5401cc` 2.53 s, Edge InPrivate 2.06 s; run 2: Ridge 2.46 s, baseline 3.06 s, Edge 2.30 s; run 3: Ridge 2.77 s, baseline 2.33 s, Edge 2.17 s; run 4: Ridge 2.81 s, baseline 2.48 s, Edge 2.18 s. Across runs the baseline and current builds overlap: no startup change is shown either way; under the 3 s target. Memory and idle CPU level with the baseline. The first, cold start in a fresh sandbox took 20.9 s to ready in run 1 (18.2 s of it before the first controller), 10.4 s in run 2 and 9.3 s in run 4 ([live run](live-results/2026-12-26/)) |
| Owner named for host updates before distribution | PASS | The repository owner, publishing automatically through GitHub (2026-12-26). No backup. The updater itself is only a [draft design](update-design.md), and distribution has not started |
| Written go/no-go for 0.12 | PASS | No-go, in [native shell](native-shell.md#recommendation-for-012-no-go) |

**0.11 is not accepted.** [Run 14](live-results/2026-12-27-run14/) (`223729d`, faster start and close, sleeping tabs) passed 48 of 48, exit 0. [Run 13](live-results/2026-12-27-run13/) (`2e3f535`) is the first complete isolated run: 44 passed, 0 failed, none skipped, `live-check.ps1` exit 0. It settles the client-certificate and fullscreen handlers and the maximised window. Still open: the screen reader by ear, a display-scale check on another disposable desktop, SmartScreen blocking, and rows for file choosers, printing, clipboard and tall popups. Later builds need their own run.

## Standing gates (all milestones)

| Gate | State | Evidence |
|---|---|---|
| Rust format, Clippy with warnings as errors | PASS | CI `core`, `desk`; local 2026-12-24 |
| Every expected Rust case runs, debug and release | PASS | `check_expected_tests.py`: 90 Linux core cases, desk cases |
| MCP tool list unchanged (four tools) | PASS | `tests/stdio.rs` |
| MCP Python SDK 1.29.0 | PASS | `scripts/check_mcp.py`, in CI from 0.11 |
| MCP in an installed coding assistant | NOT ATTEMPTED | Needs an isolated assistant session with synthetic data |
| Companion permissions are `storage` and `sidePanel` only | PASS | `manifest.test.js` |
| Companion browser checks | PASS, with known intermittency | Four checks under Xvfb in CI. The reading-list check has aborted intermittently in the past ([verification](verification.md)). Cleanup timeout fixed at its cause (#11); background-tab clicks guarded (transfer 9/9 at three screen sizes under load) |
| Dashboard browser check | PASS | `workers/check.py`, in CI from 0.11 |
| Windows review off by default | PASS | `windows-default` list; feature-gated |
| Graphical approval disabled | PASS | By [decision](approval-decision.md); no code path |
| Opt-in audit schema and redaction tests unchanged | PASS | storage suite |
| No secrets, user paths or real data in the repository | PASS | Scoped commits staged by name; reviewed diffs |
