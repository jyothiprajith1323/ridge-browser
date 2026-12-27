# Ridge Browser

**0.11 · Developer preview** — a local browser workspace and an experimental Rust permission broker for AI workflows.

Start with the [workspace companion](docs/companion.md), the [dashboard](apps/dashboard) or the [MCP adapter](docs/mcp.md). They are deliberately separate. The agent cannot read the dashboard or control signed-in tabs.

This is a research preview for synthetic data. A standalone Chromium distribution, password migration, production automation and enterprise controls are future work. See [security limitations](SECURITY.md).

## Try the workspace

Open `apps/dashboard/index.html` from a local checkout. The seven workspace buttons organize links, checklists and notes. Type `/rust` to filter shortcuts locally. A normal search sends the query to Google. Export a JSON backup before moving files or clearing storage. Do not save secrets.

For an optional new-tab override, use a disposable Chromium test profile and load `apps/dashboard` as an unpacked extension. The manifest requests no permissions. In Chrome for Testing 159 the override was seen on Ctrl+T; it is not applied to a `chrome://newtab` given at startup.

## Workspace companion

An optional sidebar, two workspaces, a reading list of links you type, with file export and import, and a local search page, in a new disposable profile. Synthetic data only. See [the companion guide](docs/companion.md).

```sh
python3 workers/companion.py --offline --chromium /absolute/path/to/chrome
```

## Try the Rust broker

With stable Rust and Cargo, run from the repository root.

```sh
cargo fetch --locked
cargo run --locked --offline -- demo
cargo test --locked --offline
cargo build --release --locked --offline
```

The demo simulates review of an in-memory document, a single authorized edit, replay rejection and emergency stop. Run `target/release/ridge mcp` through a local stdio client for the four fixture tools. There is no listener or approval tool.

## Local storage

[SQLite workspace metadata and audited MCP](docs/storage.md) are opt-in. Run `ridge store PATH init` in a private directory to create a new database. Dashboard data stays separate. No approvals or draft bodies survive restart. Version 0.4 adds [restart-safe synthetic jobs](docs/storage.md#04--schema-2-jobs-and-recovery) with leases, fencing and a verified one-way migration. Version 0.5 adds [local human review](docs/review.md) of one synthetic job on Linux, with an authenticated peer, bound single-use approvals and a transactional resume.

## Browser preview and tests

On Linux with Python 3.11+ and the required Chromium system libraries, run the following in a disposable development environment.

```sh
python3 -m venv .venv
. .venv/bin/activate
python -m pip install -r workers/requirements.txt
python -m playwright install chromium
python workers/check.py
```

In a graphical session, `python workers/desktop.py --profile development` launches a separate Chromium runtime pointed at the local dashboard. This preview does not require Edge. It requires a compatible Chromium binary. See [development](docs/development.md) for local runtime paths and test profiles.

## Windows direction

A [dated comparison](docs/windows-engine-decision.md) recommends a small WebView2 [developer prototype](docs/native-prototype-v011.md) next, no Chromium fork, and no public distribution yet. An unreleased [Windows prototype](docs/native-shell.md) has been run once on the owner's desktop; several security rows are still unverified.

## Project map

| Component | What runs today |
|---|---|
| [Rust library](src/lib.rs) | Distinct session capabilities, immutable proposals, expiration, revision guards, revocation and stop |
| [CLI](src/main.rs) | Synthetic demo and stdio mode |
| [MCP](src/mcp.rs) | Read a fixed guide, create, list and cancel process-local drafts |
| [Browser UI](apps/dashboard) | Local workspace, optional new-tab manifest, backup and restore |
| [Workspace companion](apps/companion) | Optional MV3 sidebar and new-tab page, `storage` and `sidePanel` only |
| [Browser checks](workers/check.py) | Sandboxed offline Chromium fixtures |
| [Desktop launcher](workers/desktop.py) | Three named preview directories, no debugger switch |

## Documentation

- [Architecture, threat model, diagrams and 24 primary references](docs/architecture.md)
- [Project status](docs/PROJECT_STATUS.md), [acceptance matrix](docs/ACCEPTANCE_MATRIX.md), [roadmap](docs/ROADMAP.md) and [technical debt](docs/TECHNICAL_DEBT.md)
- [Verification record and remaining gates](docs/verification.md)
- [Development and test commands](docs/development.md)
- [Workspace companion](docs/companion.md)
- [Approval decision record](docs/approval-decision.md)
- [Reading-list decision record](docs/reading-list-decision.md)
- [Standalone Chromium feasibility](docs/standalone-feasibility.md)
- [Desktop windows: read-only activity and deny-only review](docs/desktop.md)
- [MCP client configuration](docs/mcp.md), [what the MCP servers can do](docs/mcp-integration.md), the [assistant workspace](docs/assistant-workspace.md), setup for [Claude Code](docs/claude-code-setup.md) and [Codex](docs/codex-setup.md)
- [Profiles](docs/profile-management.md), [account migration](docs/account-migration.md), [headless work in WSL](docs/headless-wsl.md) and [integration security](docs/integration-security.md)
- [Contributing](CONTRIBUTING.md), [changelog](CHANGELOG.md) and the [pull-request integration plan](docs/INTEGRATION_PLAN.md)
- [Contributor handoff](CLAUDE.md)

Working name. License and redistribution terms are pending. Do not submit third-party source or confidential information.
