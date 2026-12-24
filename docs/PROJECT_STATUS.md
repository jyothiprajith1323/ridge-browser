# Project status

Ridge 0.11, developer preview, 2026-12-24. This page says what works, how we know, and what does not exist yet. The release history is in [implementation status](IMPLEMENTATION_STATUS.md), gate by gate results in the [acceptance matrix](ACCEPTANCE_MATRIX.md), and the running log in [engineering status](ENGINEERING_STATUS.md).

## In one paragraph

Ridge is not yet a browser anyone can use every day. It is a tested Rust permission broker with a four-tool MCP adapter, a local workspace companion that runs as a Chromium extension, a standalone dashboard page, and an unreleased Windows prototype that shows two packaged pages in WebView2. Each piece is checked in CI with synthetic data. The Windows prototype has run once on the owner's laptop, which is not an isolated desktop; six of its security rows have never run, and it starts more slowly than Edge.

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
| Native Windows prototype | Compiles, 15 unit cases in CI on Linux and Windows | `native-build`; refusal when elevated in `native-refusal` |
| Native prototype in a real window | Partly run by hand, not isolated | [native shell](native-shell.md): 27 passed, 6 rows not run |

## Simulated or synthetic only

The CLI demo's review, desk windows in CI, review approvals in tests, and all fixture data. Nothing touches a real account, a real browser profile or a real network service.

## Never tested

- The MCP adapter inside an installed coding assistant.
- A screen reader on any surface.
- The companion on real Windows or Wayland by a person.
- The native prototype at a changed DPI, in an isolated environment, or with `live-check.ps1` run to the end.

## Blocked

| What | Why |
|---|---|
| Six native rows (external protocol, download, Save As, screen capture, client certificate; DPI change) | Need a disposable Windows desktop. The owner's desktop is not one |
| Native startup and memory numbers after 0.11's changes | Need a Windows run; this WSL session has no Windows GUI access |
| Windows review by default | Needs Windows worker isolation |
| 0.12 | No-go until the rows above have run |

## What stops daily use

No address bar or general browsing in Ridge's own window; no password manager integration; no profile migration, sync, installer, signing or update channel; the companion depends on Chrome for Testing; review approval has no trustworthy input; the database is not authenticated; the licence is pending. See the [roadmap](ROADMAP.md).

## Documentation known to be stale

Fixed in 0.11: CLAUDE.md's next-task line, crate versions (0.10.0 while the project said 0.11), desktop.md on the worker environment, SECURITY.md on authenticated IPC, storage.md's schema version. Historical headings (verification.md "0.2", storage.md "0.3") are kept as dated log entries.
