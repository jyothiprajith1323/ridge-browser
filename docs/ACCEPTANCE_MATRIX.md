# Acceptance matrix

One row per gate. PASS needs a test or an observed result you can repeat; BLOCKED says what is missing; PLANNED has no code. The native prototype's security rows, with the event behind each, are in [native shell](native-shell.md#security-matrix) and are summarised here, not copied.

Updated 2026-12-25 at the head of `feature/ridge-core-v0.11`. CI at that head: run 51736044773, all jobs green.

**"PASS (owner's desktop)"** means one non-isolated run on the owner's Windows 11 laptop on 2026-12-20, of the build before the 0.11 stabilization commits (`feaff61` and later). Those rows do not cover the current code, and no row passes in an isolated run yet. The raw log from that run was not kept; the screenshots were.

## 0.11 gates (from the [specification](native-prototype-v011.md))

| Gate | State | Evidence or reason |
|---|---|---|
| Builds with a locked restore, no warnings | PASS | CI `native-build`, Linux and Windows; also built locally on Linux with SDK 10.0.405 |
| Unit tests: origin rule, content gate, serving, cleanup | PASS | 15 of 15 expected cases |
| Refuses to start elevated, before writing anything | PASS | CI `native-refusal` on the elevated hosted runner |
| Event rows run against a hostile page | PARTIAL | Owner's desktop, not isolated: 27 passed, 0 failed, 6 not run |
| External protocol, download, Save As, screen capture, client certificate | BLOCKED | Each could reach something outside the test on a desktop in use |
| External protocol handler itself | BLOCKED | Harness case added (a tab whose page is a `mailto:` address, isolated runs only); not yet run |
| Content cannot change or cover the origin line | PASS (owner's desktop) | Harness rows: origin from source, rapid switching, minimum size |
| Renderers below the host's integrity | PASS (owner's desktop) | Harness row |
| Temporary folder removed: close, killed host, two instances | PASS (owner's desktop) | `live-check.ps1` rows, run separately |
| `live-check.ps1` completes end to end | BLOCKED | Never completed. No disposable Windows desktop exists; Windows Sandbox is prepared ([windows sandbox](windows-sandbox.md)) and needs the owner to enable it |
| DPI change, screen reader | BLOCKED | Not tried |
| Screenshots of both tabs and a refusal | PASS (owner's desktop) | `docs/screenshots/native-*.png`; not isolated |
| Startup, memory, idle CPU against Edge, five runs each | PARTIAL | Recorded before 0.11's startup changes. The app now records its own startup milestones and `live-check.ps1 -BaselineExe` compares builds; neither has run on Windows |
| Owner named for host updates before distribution | BLOCKED | No one named; distribution has not started |
| Written go/no-go for 0.12 | PASS | No-go, in [native shell](native-shell.md#recommendation-for-012-no-go) |

**0.11 is not accepted.** Live verification on a disposable desktop is required for GO.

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
