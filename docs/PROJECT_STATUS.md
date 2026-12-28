# Project status

Ridge 0.11, developer preview, 2026-12-27. This page says what works, how we know, and what does not exist yet. The release history is in [implementation status](IMPLEMENTATION_STATUS.md), gate by gate results in the [acceptance matrix](ACCEPTANCE_MATRIX.md), and the running log in [engineering status](ENGINEERING_STATUS.md).

## In one paragraph

Ridge is not yet a browser anyone can use every day. It is a tested Rust permission broker with a four-tool MCP adapter, a local workspace companion that runs as a Chromium extension, a standalone dashboard page, and an unreleased Windows prototype that shows two packaged pages in WebView2. Each piece is checked in CI with synthetic data. The Windows prototype has run on the owner's laptop and, on 2026-12-26, in Windows Sandbox. It is not accepted: two of its handlers (client certificate and fullscreen) have never run, its latest isolated run had one failure whose fix is not confirmed live, and it starts more slowly than Edge.

## What works, and the evidence

| Component | State | Evidence |
|---|---|---|
| Policy broker: capabilities, replay, revocation, stop | Tested in CI | `tests/policy.rs`, debug and release, Linux and Windows |
| MCP adapter: `guide.read`, `draft.create`, `draft.list`, `draft.cancel` | Tested in CI | `tests/stdio.rs`; Python SDK 1.29.0 check (`scripts/check_mcp.py`) now in CI |
| SQLite store, schema 3, migrations, jobs, leases, audit | Tested in CI | storage, migration and jobs suites |
| Linux terminal review and worker isolation | Tested in CI with synthetic input | `tests/review.rs`, `tests/isolation.rs` |
| Windows named-pipe review | Compiles and tested in CI behind a feature; **off by default** | `windows-review` list; Windows worker isolation does not exist |
| Desktop viewer and deny-only review window | Synthetic in CI; real windows checked by hand once | `desk` job |
| Workspace companion: sidebar, workspaces, reading list, export and import | Tested in CI | 27 Node tests; four browser checks under Xvfb; cleanup on Windows |
| Dashboard page | Tested in CI from 0.11 | `workers/check.py` (it had been outside CI and was broken) |
| Native Windows prototype | Compiles; 19 unit cases listed at `06381db` for CI on Linux and Windows (last recorded result 15 of 15) | `native-build`; refusal when elevated in `native-refusal` |
| Native prototype in a real window | Run in isolation, **not accepted** | [native shell](native-shell.md#security-matrix), run 7 (`f1363fd`): 37 passed, 1 failed, 2 event rows not run |

## Simulated or synthetic only

The CLI demo's review, desk windows in CI, review approvals in tests, and all fixture data. Nothing touches a real account, a real browser profile or a real network service.

## Never tested

- The MCP adapter inside an installed coding assistant.
- A screen reader on the companion or dashboard. On the native prototype the owner tried Narrator once and heard repeats that the event traces did not reproduce; that row is open.
- The companion on real Windows or Wayland by a person.
- The native prototype at a changed DPI, or with a `live-check.ps1` run that exits 0.

## Blocked

| What | Why |
|---|---|
| Client-certificate handler | Needs a change to certificate trust, which is ruled out; a decision is needed |
| Fullscreen handler | The engine rejects the harness's request before the handler is asked |
| DPI change | Windows Sandbox has no display settings; needs another disposable Windows desktop |
| Live confirmation of the maximised-window fix (`56b97e1`) | Runs 8 to 10 [stalled](windows-sandbox.md#blocked-runs-8-to-10) in the WebView2 installer before Ridge opened |
| Windows review by default | Needs Windows worker isolation |
| 0.12 | No-go until the native rows above have run or a written decision covers them |

## What stops daily use

No address bar or general browsing in Ridge's own window; no password manager integration; no profile migration, sync, installer, signing or update channel; the companion depends on Chrome for Testing; review approval has no trustworthy input; the database is not authenticated; the licence is pending. See the [roadmap](ROADMAP.md).

## Documentation known to be stale

Fixed in 0.11: CLAUDE.md's next-task line, crate versions (0.10.0 while the project said 0.11), desktop.md on the worker environment, SECURITY.md on authenticated IPC, storage.md's schema version. Historical headings (verification.md "0.2", storage.md "0.3") are kept as dated log entries.
