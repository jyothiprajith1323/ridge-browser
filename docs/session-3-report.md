# Ridge: everything Session 3 has finished, and everything still pending

Written 28 December 2026. Session 3 covers profiles, moving your accounts, and connecting Ridge to AI assistants. Session 1 (engine) and Session 2 (look and layout) appear only where they affect this work. This replaces the report of 27 December.

## 1. In short

- The separate parts now work together in one new draft pull request, **#23**, on top of #14 to #20.
- Session 1 has joined #23 into the shared branch `campaign/integration`. **It is not in `main`, and nothing is released.** The Ridge window does not use any of this yet.
- **Email, calendar, files, LinkedIn and Instagram still work only with pretend services.** Real websites and accounts are switched off in the code.
- **Your own Claude and Codex are unchanged.** They still use the old Ridge with four tools, until you say yes to saved drafts.
- Three independent reviews looked at #23. They found serious faults in the upgrade and undo steps. Those are fixed, and each has a test.

## 2. Pull requests

Each contains the one before it, so the order below is the merge order.

| Pull request | What it holds | Version | GitHub checks |
|---|---|---|---|
| [#14](https://github.com/jyothiprajith1323/ridge-browser/pull/14) | Profiles, account checklist, first AI connection | `6b2457e` | 9 of 9 |
| [#15](https://github.com/jyothiprajith1323/ridge-browser/pull/15) | Saved drafts, history, permissions, setup | `add1768` | 9 of 9 |
| [#16](https://github.com/jyothiprajith1323/ridge-browser/pull/16) | Approval | `4abb781` | 9 of 9 |
| [#17](https://github.com/jyothiprajith1323/ridge-browser/pull/17) | Reading public websites | `cd4f37c` | 9 of 9 |
| [#18](https://github.com/jyothiprajith1323/ridge-browser/pull/18) | Email | `0360e5a` | 9 of 9 |
| [#19](https://github.com/jyothiprajith1323/ridge-browser/pull/19) | LinkedIn and Instagram | `3a32d16` | 9 of 9 |
| [#20](https://github.com/jyothiprajith1323/ridge-browser/pull/20) | Calendar and files | `067daa1` | 9 of 9 |
| [#23](https://github.com/jyothiprajith1323/ridge-browser/pull/23) | Everything joined together | `316db4b` | 9 of 9 |

## 3. What #23 adds

| Part | What it does now | What is missing |
|---|---|---|
| Profiles | One service creates, opens, renames, switches and deletes profiles. It has guest and AI sessions, recovery after a crash, and account checklist progress | The Ridge window has to use it (Session 1) |
| Assistants page | Shows who is connected, what they may do, last use and limits. Can disconnect, set read-only, switch off one tool, or stop everything | The page itself (Session 2) |
| Newer MCP version | Works with the versions of November 2025 and July 2026 | |
| Upgrade and undo | One command moves Claude and Codex together. Undo brings the old Ridge back and **keeps the drafts you have at that moment** | Not used on your real setup |
| Approval to posting | You approve one exact text, and only that text reaches the pretend service, once | Real accounts and a safe way to approve |
| Calendar and files | Can prepare new and changed events. Reads folders with their subfolders | Real accounts |

The window can only take rights away from an AI. Giving rights needs a typed answer in a terminal.

## 4. What was tested

| Test | Result |
|---|---|
| GitHub checks on #14 to #20 | All pass, 9 of 9 each |
| GitHub checks on #23 | All pass, 9 of 9 |
| Final #15 with your installed Claude and Codex on WSL, in temporary settings | 18 of 18 pass |
| Separate profiles with the real Windows web engine, in Windows Sandbox | 40 of 40 pass, made-up data only |
| Final #23 built on this computer, with Ridge's own Rust tests | 149 of 149 pass |
| #23 with your installed Claude and Codex on WSL, in temporary settings, including upgrade and undo | 22 of 22 pass |
| The finished Windows program with your Claude on Windows, in temporary settings | 4 of 4 pass |
| Pretend services, approval and page checks, with the real Ridge program | 55 of 55 pass |

### Problems found and fixed

- An upgrade that was refused could already have changed your saved drafts file. It now checks everything first.
- Undoing an upgrade put back an old copy. That could have brought back deleted drafts and removed new ones, and undone an "off". It now keeps today's state.
- An upgrade that stopped halfway could leave Claude and the drafts file in different versions. The next run now takes the half-finished one back first.
- Only looking at the assistants page could upgrade the file. It no longer changes anything.
- With several AI programs writing at once, Ridge on Windows could sometimes answer that saving is unavailable. Nothing was lost. The programs now wait in a line, for up to 30 seconds. With a very busy disk, 100 of 100 runs passed, against 93 of 100 with the same waiting time but no line. The original version passed 98 of 100; that gap is too small to prove an improvement. An extremely slow disk can still refuse a save. My first two fixes did not solve it.
- A leftover file from a crash could have kept you out of Ridge. You now get a guest session instead.

### Not tested

- Any real website, account or sign-in.
- Separate profiles in the Ridge window itself. The part that keeps them separate passed with the real web engine, but the window does not use it yet.
- Codex on Windows. Only the Codex app was found there, without a command to test with.
- Typing the approval code in a real terminal.
- Whether an AI picks the right Ridge tool by itself. Testing this could cost paid AI use.

One helper working on profiles was not allowed to save files in its own folder. I copied its files from there into this branch and tested them here.

## 5. Waiting for your decision

| # | Decision | Why it matters |
|---|---|---|
| 1 | Switch your real Claude and Codex to the version that saves drafts? | Drafts are kept as plain text on your computer. Details: [`draft-storage-decision.md`](draft-storage-decision.md) |
| 2 | How is approval kept away from the AI? | An AI that can run commands could approve its own post. The choices are a separate computer account or a second device, such as your phone |
| 3 | Where are sign-in passes kept? | Suggested: Windows Credential Manager, or the Linux equivalent. Details: [`authentication-decision.md`](authentication-decision.md) |
| 4 | May company mail and files reach the AI's provider? | Everything an AI reads goes to the company behind it |
| 5 | When may real websites, then real accounts, be turned on? | Both stay off in the code until you decide |

**My suggestion:** say yes to 1 once #23 is accepted, then decide 2 before any real posting.

### Things only you can do

- Register an app with Google, LinkedIn and Meta in your company's name. LinkedIn also reviews the app and verifies the company. Instagram needs a professional account.
- Sign in to your accounts yourself, after Ridge passes its safety tests.
- Keep Google accounts in Edge for now: Google blocks sign-in inside browsers built like Ridge.

### Saved for our discussion

Company automation: Instagram, LinkedIn and company email, and how to stop an AI from misusing them. Decisions 2 to 5 are the start of it.

## 6. Good to know

- **Drafts are not encrypted.** Any program running as you can read them. Never put a password in one.
- **Ridge controls only Ridge's own tools.** It does not control what an AI does through its own commands or other connections.
- **After an upgrade, close the AI sessions that are open.** They keep the old program, which does not know read-only or disconnect.
- **Undo switches everything off** if you had used read-only or switched off single tools, because the older Ridge does not know them.
- **Your approval now covers the Instagram picture itself**, and Ridge compares it again before and during posting. But Instagram downloads it on its own from a web address, so whoever controls that address could still swap it. This has to be solved before real posting.
- **A changed calendar event** shows you the new version, but not yet the old one next to it. This is needed before a real calendar is used.

## 7. Where the details are

| File | What it explains |
|---|---|
| [`assistant-workspace.md`](assistant-workspace.md) | Drafts, permissions, the off switch, approval, upgrade and undo |
| [`profile-api.md`](profile-api.md) | How the Ridge window uses profiles |
| [`integration-security.md`](integration-security.md) | What is protected, what is not, and what was tested |
| [`mcp-integration.md`](mcp-integration.md) | How assistants connect, and which versions work |
| [`account-migration.md`](account-migration.md) | Moving accounts, and which sign-ins are blocked |
| [`approval-decision.md`](approval-decision.md) | Why approval is not yet a real wall |
