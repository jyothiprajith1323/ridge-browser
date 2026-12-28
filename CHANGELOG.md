# Changelog

Developer previews only; nothing here is a release. Each version's details are in [implementation status](docs/IMPLEMENTATION_STATUS.md) and its pull request.

## 0.11 (unreleased, not accepted)

- An unreleased WPF and WebView2 [prototype](docs/native-shell.md): two packaged pages, deny-by-default event rules, a private temporary profile per launch, refusal to run elevated. Run in Windows Sandbox since 2026-12-26.
- Stabilization: the application has no request path to the network; the window.close() workaround is checked after removal; the runtime floor is re-checked on the loaded runtime; startup reordered (unmeasured).
- `live-check.ps1`: equal milestones for Ridge and Edge, a summary, a baseline build option, and exit 3 for an incomplete matrix.
- CI runs the dashboard check (repaired) and the MCP Python SDK check.
- Status, acceptance, debt, roadmap and integration documents.
- A Windows Sandbox route for the live checks (`live-check.ps1 -BinDir`, an input builder, a logon script) and startup milestones written by the app.
- The window is rebuilt around the new chrome with a real page engine: open and close tabs, back, forward, reload, stop, sleep, and a new view after a crash. General browsing stays off.
- Native window: refusals are named in plain words, shown in the alert colour and announced to screen readers, at most once every three seconds; it says when it is still loading; Ctrl+Shift+Tab goes back a tab.
- Draft v0.12 requirements with a gate on live general browsing.
- Draft, separate: design tokens and a contrast check for the companion and dashboard (PR #12, against `main`), and the native colours (PR #10).

### Groundwork for 0.12, not used by the window

- A profile library: separate browser data per profile, guest and agent sessions that leave nothing, recovery from interrupted changes, settings-only backup.
- One profile service for the window ([profile API](docs/profile-api.md)), and a check with a real WebView2 in Windows Sandbox. Built, not run.
- A resumable account checklist, simulated only. Real accounts are off by a constant. Google does not allow sign-in in WebView2.
- MCP: the same four tools, now with instructions, clearer descriptions and read-only hints.
- Registration of the MCP server with Claude Code and Codex, with removal; a headless runner for packaged pages; an experimental browser adapter, off by default.

### Assistants page, newer protocol and upgrade

- `ridge assistant page` gives the window everything about each assistant. New for the owner: read-only, single tools off, disconnect and emergency stop.
- All three servers also speak MCP 2026-07-28.
- `upgrade.ts` moves the registered entries to a new build and back.
- An approved text, picture or event runs through to a pretend service in one test. Events can be created and changed, and Drive folders can include what is below.
- Not used by the window yet.

### Calendar and files

- Read the calendar, and text files in Drive folders the owner picks, against a pretend Google. Each has its own permission, off at first, and a daily limit.

### LinkedIn and Instagram

- An approved text can be published once, against a pretend LinkedIn and Instagram. The owner picks the account and picture during review. Constants refuse both real services, and `send` does not start the publishing program.

### Mail

- Search and read mail, and put a draft into Drafts, against a pretend Gmail. Nothing sends, and a constant refuses every real account.

### Reading listed websites

- A separate program reads pages of websites the owner has listed, as text. Built against a pretend server: a constant refuses every real website, and setup does not install it.

### Requests and approval

- An assistant can ask the owner to let one draft go. The owner reads it in a terminal and types a code; it holds for one use and ten minutes. The only destination, `practice`, goes nowhere. Workspaces of the first version are upgraded when opened.

### Assistant workspace

- `ridge mcp --workspace`: drafts that are kept and can be edited, tasks set by the owner, and built-in help. Plain `ridge mcp` is unchanged.
- `ridge assistant`: status, drafts, a history without content, an off switch, daily limits and permissions for each assistant and profile.
- Page checks for one local folder without network, off by default, Linux only.
- One setup command for Claude Code and Codex, also as a folder for Windows.

## Merged to main on 2026-12-25

- 0.3 to 0.10 (#1 to #8), with merge commits.
- Companion cleanup fix (#11): a removal that stopped part way no longer leaves a folder that cleanup refuses as not its own.

## 0.10

Reading-list export and previewed, add-only import; the Windows engine decision (WebView2 developer prototype, no Chromium fork); idle CPU cause found and fixed.

## 0.9

A reading list of typed `https` links in the companion, with no new permission; standalone Chromium assessed on paper.

## 0.8

The approval decision (no graphical or authenticator approval); the Linux worker starts with an empty environment; the optional workspace companion.

## 0.7

Optional desktop windows: a read-only activity viewer and a deny-only review window.

## 0.6

Storage moves into the reviewer; Linux worker isolation; a candidate Windows named-pipe reviewer behind a feature, off by default.

## 0.5

Local human review on Linux with an authenticated peer and bound single-use approvals; schema 3.

## 0.4

Restart-safe synthetic jobs, leases, fencing and the schema 2 migration.

## 0.3

SQLite workspace metadata, backup and restore, and an opt-in MCP event log.
