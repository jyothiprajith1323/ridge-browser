# Integration security

## Boundaries

| From | To | What stands between |
|---|---|---|
| An assistant | A profile | No tool takes or returns one. The Rust server does not contain the profile code |
| An assistant | A signed-in session | Agent sessions are new, empty folders outside the profiles, removed after use |
| An assistant | Approval | No such tool; the reviewer is not reachable from MCP ([review](review.md)) |
| An assistant | The network | `ridge mcp` has no network code. The experimental browser loads packaged files only. The page tools load one folder the owner chose and refuse every other request |
| An assistant | Drafts and tasks of another assistant or profile | The name and profile come from the registration, never from a call ([workspace](assistant-workspace.md)) |
| An assistant | Its own limits and permissions | No tool changes them. The commands that widen access need a terminal. `enroll`, which setup uses, does not: it adds a profile with the first permissions only, and one that is off stays off |
| An assistant | Websites, mail, calendar, files | Separate programs in `integrations/connect`. Constants refuse every real host and account, and setup does not install them. Each has its own permission, off at first, and a daily limit |
| An assistant | Publishing, and changing a calendar | No tool. The owner types the account and picture in `review`, both are part of the approval, and `send` refuses real services |
| An approved text | The service | `publish.ts` gets the text from Ridge, once, with its digest. It asks Ridge again before each visible step, so a stop still counts. A picture is compared with the approved content before it is used |
| The window | An assistant's permissions | It can only narrow them. Widening needs the owner at a terminal ([commands](assistant-workspace.md#your-command)) |
| Ridge | Edge or another browser | No code reads one; their folders are refused as roots |
| A checklist or backup file | A profile | Size cap, strict parsing, refused whole |
| The registration script | Other settings | One entry through the client's own command, then a comparison |

## What this does not protect against

- **Anything Ridge does not provide.** Permissions, read-only, disconnect and the emergency stop act on Ridge's own tools. An assistant's own commands and its other servers are untouched.
- A program running as the same user. It can read every profile, change the registration, replace the copied binary or turn the experimental adapter on.
- An assistant with a shell. It can start any program, including the developer tool `ridge-profiles` and a browser. MCP limits apply to MCP only; the assistant's own permissions decide the rest.
- Reading what is stored. Profiles, checklists, backups, drafts and tasks are not encrypted.
- A sign-in pass that allows more than Ridge does, once one exists. Google's `drive.readonly` covers the whole Drive and `gmail.compose` allows sending. The limit to picked folders and to drafts is kept by Ridge, not by Google.
- A picture that Instagram fetches by itself. The approval covers its content, and Ridge compares it before and during publishing, but Instagram downloads the picture on its own, so whoever controls the address could show it another one.
- A changed calendar event: the review shows the new title, text and times, and only the ID of the event that is replaced. It has to show the present event too before a real calendar is used.
- A model choosing a wrong tool.
- A flaw in Chromium. The headless runner is for packaged pages and for local pages of your own.

## Privacy

Audit files hold fixed words and numbers. Messages hold no path, name or address. Configuration values are compared in memory and never printed. The backup of an assistant's configuration can hold its tokens; it is private to you, outside Git, and yours to delete.

## What was checked

On 2026-12-27, in WSL2, with synthetic data. No model was called and no account was used.

| Feature | Status | Evidence |
|---|---|---|
| Create, rename, avatar, settings, switch, delete, backup, recovery | VERIFIED on Linux and Windows, library only | 43 profile and migration cases, on both in CI |
| Separate browser data between profiles, guest and agent sessions | VERIFIED with Chromium on Linux | `check_profiles.ts`: cookie and stored-value canaries, also searched for in the files |
| The same with WebView2 on Windows | VERIFIED in Windows Sandbox, library only | `live-profiles` at `bb14663`, WebView2 159.0.4402.78: 40 of 40, made-up values, also searched for in the files. The Ridge window does not use the library yet |
| Migration checklist, interruption, resume, undo, invalid imports | SIMULATED | The same 43 cases, pretend sign-ins only |
| Real account sign-in | BLOCKED, then REQUIRES HUMAN SIGN-IN | See the [readiness matrix](account-migration.md#readiness-matrix) |
| `ridge mcp`: four tools, probe, cancellation, concurrent sessions, shutdown | VERIFIED on Linux and Windows | 94 Rust cases on Linux and the Windows list, in CI; Python SDK 1.29.0 and 2.4.0 on Linux |
| Claude Code 2.1.358 and Codex 0.179.0 connect | VERIFIED on Linux, in throwaway configurations and in the owner's own. Codex also called all four tools | `register.test.ts` with `RIDGE_REAL_CLIENTS=1` |
| Registration, repeat, update, failure, removal | VERIFIED on Linux | The same, and a stand-in client |
| Claude Code 2.1.357 on Windows, the four-tool server | VERIFIED: installed, repeated, checked and removed in throwaway settings, then installed in the owner's own | Run by hand on 2026-12-27 |
| Codex on Windows | IMPLEMENTED, never run | |
| Workspace: drafts, tasks, history, switch, limits, permissions | VERIFIED on Linux and Windows | `tests/assistant.rs`, `tests/workspace.rs`, in CI (run 52175746738 at `add1768`) |
| Page tools with hostile pages | VERIFIED on Linux; not offered on Windows | `site.test.ts`, `check_pages.ts`, same run |
| Setup of the workspace in real assistants | VERIFIED on Linux at `add1768` with the installed Claude Code and Codex, in throwaway configurations | `register.test.ts` with `RIDGE_REAL_CLIENTS=1`, 18 of 18 |
| Upgrade to a newer workspace form, and back with today's drafts | On Linux and Windows for the file, in CI; the command with stand-in clients | `tests/live.rs`, `register.test.ts` |
| Headless runner: limits, cancelling, cleanup, pages, screenshot | VERIFIED on Linux | `headless.test.ts`, first part of `check_headless.ts` |
| Headless runner: no listening port, every renderer sandboxed, killed owner, with a real Chromium | VERIFIED on Linux | `check_headless.ts`, in CI (run 52088448887) |
| Experimental adapter | VERIFIED with a pretend browser; off by default | `ridge_browser_mcp.test.ts` |
| Websites, mail, calendar with changes, files with subfolders, publishing | SIMULATED on Linux, against pretend services on this computer | `integrations/connect/*.test.ts`; permissions and limits in `tests/assistant.rs`, `tests/requests.rs` |
| Approval and publishing together | SIMULATED on Linux: a real Ridge approval, the publishing program and pretend services. `send` still does not start the publishing program | `end_to_end.test.ts` |
| Page for the window, read-only, single tools, disconnect, emergency stop | On Linux and Windows, in CI | `tests/live.rs`, `ridge_browser_mcp.test.ts` |
| Protocol version 2026-07-28 beside the older one | On Linux and Windows, in CI | `tests/stdio.rs`, `research.test.ts`, `ridge_browser_mcp.test.ts` |
| Whether a model picks the right tool | Not tested | Would need paid model calls |

An independent review of these changes found four faults that were fixed before the first commit, each with a test: a first registration was taken back by mistake, a similar path was taken for ours, a failed update lost the earlier entry, and a deletion could leave files without saying so. The first registration in a real Codex configuration found one more: Codex prints the same settings in a varying order, which was taken for a change. The script had put everything back. A last check found that an update dropped approval rules added by hand; it now stops instead.
