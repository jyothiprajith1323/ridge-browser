# Ridge: everything Session 3 has finished, and everything still pending

Written 27 December 2026, 19:30. Session 3 covers profiles, moving your accounts, and connecting Ridge to AI assistants. Session 1 (engine) and Session 2 (look and layout) appear only where they affect this work.

## 1. In short

- The first brief, the ten small and medium MCP items and the five large items are built. They are in **seven draft pull requests**, #14 to #20, and each passes 9 of 9 GitHub checks.
- **Nothing is merged.** The Ridge window does not use any of this yet.
- **The five large items work only with pretend services.** Real websites and real accounts are switched off in the code. No real account of yours was used.
- Your own Claude and Codex still use the old Ridge version with four tools.
- The biggest open decision is how you approve posts safely, because an AI that can run commands could approve its own post.

## 2. Pull requests

Each one builds on the one before it, so they have to be merged in this order.

| Pull request | What it holds | Version | GitHub checks |
|---|---|---|---|
| [#14](https://github.com/jyothiprajith1323/ridge-browser/pull/14) | Profiles, account checklist, first AI connection | `6b2457e` | 9 of 9 |
| [#15](https://github.com/jyothiprajith1323/ridge-browser/pull/15) | The ten small and medium items | `aeeacb2` | 9 of 9 |
| [#16](https://github.com/jyothiprajith1323/ridge-browser/pull/16) | Approval | `ebe3c78` | 9 of 9 |
| [#17](https://github.com/jyothiprajith1323/ridge-browser/pull/17) | Reading public websites | `aabdf5e` | 9 of 9 |
| [#18](https://github.com/jyothiprajith1323/ridge-browser/pull/18) | Email | `c96bf53` | 9 of 9 |
| [#19](https://github.com/jyothiprajith1323/ridge-browser/pull/19) | LinkedIn and Instagram | `bc22a48` | 9 of 9 |
| [#20](https://github.com/jyothiprajith1323/ridge-browser/pull/20) | Calendar and files | `63e2377` | 9 of 9 |

Only #14 is in the current merge plan, which Session 1 leads.

## 3. Finished

### First brief (#14)

- **Separate profiles.** Each profile keeps its own browser data. Guest and AI sessions leave nothing behind. This is a library with tests; the Ridge window does not use it yet.
- **Account checklist.** It tracks moving your accounts one by one, and can pause, continue and undo. It was tested with pretend accounts only. It copies no passwords or cookies from Edge.
- **AI connection with four tools**, installed in your Claude and Codex on WSL and your Claude on Windows. Ridge is not set up in Codex on Windows.
- **An install and removal script** that changes only Ridge's own entry and makes a backup first.
- **A hidden test browser** for Ridge's own pages, and an experimental browser connection that is off.

### Small and medium items (#15)

| # | Item | What it does |
|---|---|---|
| 1 | Save drafts | Drafts stay after the AI session closes |
| 2 | Edit drafts | With a type and a title. An edit based on an old version is refused |
| 3 | Read Ridge help | The AI can look up how Ridge works |
| 4 | Check local pages | Opens pages from one folder you choose, without internet, and takes a picture. Linux and WSL only |
| 7 | Readable history | Shows which AI used which tool and when, never the text itself |
| 8 | Off switch and daily limits | Stops one AI or all of them at once |
| 9 | Permissions | Set separately for each AI and profile |
| 10 | Malicious-content tests | Hostile pages and texts are part of the automatic checks |
| 14 | Scheduled tasks | You write them, and the AI sees them when they are due. Nothing starts by itself |
| 15 | One-click setup and updates | One command on WSL, or a folder with `setup.cmd` for Windows |

### Large items (#16 to #20), with pretend services only

| # | Item | What works | What is missing |
|---|---|---|---|
| 6 | Approval | The AI asks, you read the exact text and type a code. It counts once, for ten minutes | Cannot stop an AI that can run commands |
| 5 | Public websites | Reads only the websites you list, as plain text | Real websites are off |
| 11 | Email | Searches and reads mail, and saves drafts. It cannot send; you press Send in Gmail | Sign-in |
| 12 | LinkedIn and Instagram | You choose the account and picture. The posting part posts once and never repeats when unsure | Sign-in. Approval and posting are not connected and have never run together |
| 13 | Calendar and files | Reads events, and text files directly in Drive folders you choose | Sign-in, creating or changing events, and subfolders |

## 4. What was tested

| Test | Result |
|---|---|
| GitHub checks on #14 to #20 | All pass, 9 of 9 each |
| #15 with your installed Claude and Codex on WSL, in temporary settings | 8 of 8 pass |
| Switching from the old version to #15, then updating, in temporary settings | Works for both |
| Windows setup folder with Claude, in temporary settings | Install, repeat, check and remove all work |
| Session 1's own tests of #15 | All four passed. One failed once while the computer was busy, then passed 3 of 3 |

The last four rows were run on #15 **before its last two small fixes** (`28391c9`). GitHub has checked those fixes, but these four tests were not repeated. Your real settings did not change during my tests.

### Problems found today and fixed

- On Windows, one of several AI sessions saving at once could give up waiting. It now waits longer and tries more often. All six pull requests passed afterwards. The cause is likely, not proven.
- The page checker could list one missing file twice.
- An Instagram post could have gone out after Ridge had already given up on it. Posting now stops earlier.
- A text too long for LinkedIn or Instagram is now refused before you are asked to approve it.

### Not tested

- Any real website, account or sign-in.
- Typing the approval code in a real terminal.
- Codex on Windows.
- Separate profiles inside the real Ridge window on Windows.
- Whether an AI picks the right Ridge tool by itself. Testing this could cost paid AI use.

## 5. Pending

### Waiting for your decision

| # | Decision | Why it matters |
|---|---|---|
| 1 | Switch your real Claude and Codex to #15? | You get drafts, history and the off switch. Drafts are saved as plain text on your computer |
| 2 | How is approval kept away from the AI? | Needed before any real posting. The choices are a separate computer account or a second device, such as your phone |
| 3 | Where are sign-in passes kept? | It should be Windows Credential Manager or the Linux equivalent |
| 4 | May company mail and files reach the AI's provider? | Everything an AI reads goes to the company behind it |
| 5 | When may real websites, then real accounts, be turned on? | Both are off in the code until you decide |

**My suggestion:** say yes to 1, then decide 2 before anything else.

### Work I can do next

1. If you say yes to decision 1: build the latest #15, repeat the tests above, then install it with a backup.
2. Connect approval to the LinkedIn and Instagram posting part. This needs decisions 2 and 3.
3. Build creating and changing calendar events, with approval.
4. Build sign-in for each service. This needs decision 3.
5. Three ideas you accepted from Session 2's list, not started:
   - Support for the newer MCP version (July 2026) beside the old one.
   - An assistants page in Ridge: who is connected, what they used, and a disconnect button.
   - A read-only switch and a choice of tools. The permissions in #15 already cover part of this.
6. Sharing one page with an AI when you press a button. You accepted this only after a security review.

### Things only you can do

- Register an app with Google, LinkedIn and Meta in your company's name. LinkedIn also has to review the app and verify the company. Instagram needs a professional account.
- Sign in to your accounts yourself, after Ridge passes its safety tests.
- Keep Google accounts in Edge for now: Google blocks sign-in inside browsers built like Ridge.

### Waiting for the other sessions

- Session 1 has to finish the Windows safety tests. Until then Ridge cannot open real websites.
- Session 1 merges #14 together with the engine and the new layout.
- After that, profiles can be connected to the Ridge window.

### Saved for our discussion

Company automation: Instagram, LinkedIn and company email, and how to stop an AI from misusing them. Decisions 2 to 5 are the start of it.

## 6. Good to know

- **Drafts are not encrypted.** Any program running as you can read them. Never put a password in one.
- **The off switch and permissions apply to Ridge's tools only.** They do not control what an AI does through its own commands.
- **Google's permissions are wider than Ridge's.** Google's Drive permission covers the whole Drive. Ridge itself limits the AI to your chosen folders.
- **An approved Instagram picture could be swapped later** by whoever controls its web address. The approval covers the address, not the picture itself.

## 7. Where the details are

The newest versions are not on the main branch yet. The links open them on the report branch, together with the code:

| File | What it explains |
|---|---|
| [`docs/assistant-workspace.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/assistant-workspace.md) | How to use drafts, permissions, the off switch and approval |
| [`docs/integration-security.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/integration-security.md) | What is protected, what is not, and what was tested |
| [`docs/mcp-next-plan.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/mcp-next-plan.md) | Plan and result of the ten small and medium items |
| [`docs/mcp-large-plan.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/mcp-large-plan.md) | Plan and result of the five large items |
| [`docs/account-migration.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/account-migration.md) | Moving accounts, and which sign-ins are blocked |
| [`docs/approval-decision.md`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/session-3-report/docs/approval-decision.md) | Why approval is not yet a real wall |
