# Ridge design session: what is done and what is next

27 December 2026, 19:30 IST. This covers Session 2, the design session. Three sessions worked at the same time: Session 1 on the engine and safety, Session 3 on profiles, accounts and assistants. They appear only where they affect this work. "You" is the owner and "I" is the assistant that did the work.

## Where things stand

The new Ridge layout is designed, built and tested, but the real Ridge window does not use it yet. It runs in a separate design preview where the web pages are simulated.

- This work is in [draft pull request 21](https://github.com/jyothiprajith1323/ridge-browser/pull/21), at commit `9860e07`. All 9 online checks pass.
- Session 1 has joined the engine, the profiles and this layout in [draft pull request 22](https://github.com/jyothiprajith1323/ridge-browser/pull/22). All 9 online checks pass there too.
- Nothing is merged or released. Opening real websites is still switched off.
- The next big step is connecting the layout to the page engine. Most of the remaining design work waits for that.

## For a reviewer checking this work

This report is on `main`, but the work it describes is not. The code is on the branch `campaign/ridge-experience`, and the links below go there.

| Claim | Where to check it |
|---|---|
| The rules pass 90 of 90 tests | [`Cases.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/tests/Ridge.Experience.Tests/Cases.cs), and the `native-build` checks on pull request 21 |
| 89 screens were drawn with no failed checks | [`Renderer.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/preview/Ridge.Preview/Renderer.cs) draws and checks them. This ran on the owner's Windows PC, not on GitHub; 22 of the pictures are in [`native-design`](https://github.com/jyothiprajith1323/ridge-browser/tree/campaign/ridge-experience/docs/screenshots/native-design) |
| The rules have no network code | [`Ridge.Experience`](https://github.com/jyothiprajith1323/ridge-browser/tree/campaign/ridge-experience/apps/native-shell/src/Ridge.Experience) |
| Without an engine every address is refused | `NoEngine` in [`Engine.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/src/Ridge.Experience/Engine.cs) |
| Colours meet the contrast limits | `node scripts/check_tokens.mjs`, with [`tokens.json`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/design/tokens.json) |
| Behaviour matches the description | [Interaction model](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/interaction-model.md) against [`ShellModel.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/src/Ridge.Experience/ShellModel.cs) and [`Ridge.Presentation`](https://github.com/jyothiprajith1323/ridge-browser/tree/campaign/ridge-experience/apps/native-shell/src/Ridge.Presentation) |

Where a second opinion helps most: the horizontal tabs in [`Sidebar.xaml.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/src/Ridge.Presentation/Views/Sidebar.xaml.cs), changing shortcuts in [`KeyChoices.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/src/Ridge.Experience/KeyChoices.cs), undo in `ShellModel.cs`, and reading the saved file in [`StateFile.cs`](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/apps/native-shell/src/Ridge.Experience/StateFile.cs).

## Pending: tasks that can be assigned

A1 comes first, because B1 to B3 depend on it.

### Can start now

| Code | Task | Result | Needs |
|---|---|---|---|
| A1 | Connect the layout to the page engine | The real Ridge window gets the new look, with Ridge's own local pages in it | Agreement with Session 1 on who writes it |
| A2 | Keyboard and focus tests in Windows Sandbox | Proof that shortcuts, dragging and focus work in a real window | A free slot on the computer, shared with Session 1 |
| A3 | Independent review of the horizontal tabs | A second opinion on the newest screens, which only their author has looked at | The owner's yes |
| A4 | Update the sleeping-tabs texts | Settings still says automatic sleep is not built. The engine now sleeps tabs after 15 minutes | Best done with A1 |

### After the layout is connected

| Code | Task | Result | Needs |
|---|---|---|---|
| B1 | Split view | Two pages side by side, each with its site name visible | A1 |
| B2 | Quick look | Shift+click opens a link in a panel over the page | A1 |
| B3 | Developer bar | Inspector, console, network and screen sizes on local pages | A1, and permission for Ridge to open `localhost` |

### After real websites are allowed

| Code | Task | Result | Needs |
|---|---|---|---|
| C1 | One panel for each site | Permissions, zoom, sound and stored data in one place | Safety acceptance and the owner's decision |
| C2 | Ad and tracker blocking | Off, light or strong for each site | Safety acceptance and the owner's decision |
| C3 | Working downloads and site permissions | Today Ridge refuses all of them | The same, plus engine work |

### Decisions for the owner

1. **Default tab layout.** Vertical is the default because the owner prefers it. New users could start with horizontal tabs instead.
2. **Local developer pages.** May Ridge open `localhost`? B3 needs this.
3. **The three "later" ideas.** Site search from the address bar, a small window from any app, and pinned tabs instead of workspace shortcuts. They stay parked.

## Completed

Everything here is written, tested as rules, and drawn as pictures on Windows.

| Area | What is finished |
|---|---|
| Look | Ridge's own dark style, dot-matrix lettering, icons and logo. Red is used only for problems, warnings and the logo's dot |
| Tabs | Vertical or horizontal. Groups, pinned tabs, dragging, mute, sleep, reopen closed tabs, search across all tabs |
| Workspaces | Up to 20, each with tabs, shortcuts and a note. Create, edit, reorder, delete and undo |
| Address bar | Shows the site as the engine reports it. Words are never sent to a search engine |
| Save button | One button for bookmarks, reading list and workspace shortcuts |
| Ctrl+K | Finds tabs, commands, saved pages, notes and settings. Works out sums |
| Settings | 14 sections under four headings, with search. Anything missing is labelled "not built" |
| Keyboard | Every command's shortcut can be changed, with a warning when two clash |
| Old tabs | Can offer to close tabs unused for 7, 14 or 30 days. Off until turned on |
| Home screen | Clock, workspaces, shortcuts, reading list and note. No trackers, news or ads |
| Accessibility | Spoken names on every control, interface size up to 130 %, reduced motion, Windows contrast themes |
| Small windows | Works down to 480 × 360, also with text at 130 % |

### Test results

| Check | Result |
|---|---|
| Rules behind the layout | 90 of 90 pass |
| Screens drawn on Windows | 89, with no failed checks |
| Colour contrast | 43 of 43 pairs pass |
| Preview app on Windows | Started, responded and closed normally |
| Online checks on pull request 21 | 9 of 9 pass |

The screens cover 1366 × 768, 1920 × 1080 and 2560 × 1440, and scaling at 100, 125, 150 and 200 %.

### Documents

- [Design system](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/design-system.md): colours, type, spacing and parts
- [Interaction model](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/interaction-model.md): how everything behaves
- [Keyboard shortcuts](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/keyboard-shortcuts.md)
- [Visual acceptance](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/visual-acceptance.md): pictures, before and after, what the reviews found, and how to build and start the preview
- [Recommendations](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/ridge-experience/docs/experience-recommendations.md): the research on other browsers and MCP servers

## The 22 recommendations

Eight of the 22 are built, plus the tab layout choice the owner added.

| # | Feature | Owner's answer | State |
|---|---|---|---|
| 1 | Undo for a deleted workspace | Yes | Built |
| 2 | Change keyboard shortcuts | Yes | Built |
| 3 | Sums in Ctrl+K | Yes | Built |
| 4 | Tidy old tabs | Yes | Built |
| 5 | Split view | Yes | Waits for the engine (B1) |
| 6 | Quick look | Yes | Waits for the engine (B2) |
| 7 | Developer bar on local pages | Yes | Waits for the engine and `localhost` (B3) |
| 8 | One panel for each site | Yes | Waits for real websites (C1) |
| 9 | Ad and tracker blocking | Yes | Waits for real websites (C2) |
| 10 | Search one site from the address bar | Later | Parked |
| 11 | Small window from any app | Later | Parked |
| 12 | Lock a workspace with Windows Hello | No | Left out |
| 13 | Settings under four headings | Yes | Built |
| 14 | One Save button | Yes | Built |
| 15 | Hide the Downloads button until downloads work | Yes | Built |
| 16 | Hide the Profile button until profiles can be switched | Yes | Built |
| 17 | Pinned tabs instead of workspace shortcuts | Later | Parked |
| 18 | Support the July 2026 MCP version | Yes | Session 3, not started |
| 19 | Assistants page | Yes | Session 3, not started |
| 20 | Read-only switch and choice of tools | Yes | Session 3, partly covered by its permissions |
| 21 | Share one page with an assistant | Yes, after a security review | Session 3, not started |
| 22 | Let an assistant click and type in signed-in pages | No | Left out |
| New | Vertical or horizontal tabs | Yes | Built |

## Not tested, and known limits

Nobody has used the new layout by hand yet. The pictures show how it looks, not how it feels.

**Not tested**

- Clicking, dragging, typing and real keyboard focus in an open window
- A screen reader, listened to by a person
- A real web page under the toolbar
- Two monitors with different scaling
- Speed and memory with 200 tabs

**Known limits**

- Tooltips stay at normal size when the interface is enlarged.
- Tabs, notes and bookmarks are saved unencrypted on the computer. Anything after `?` or `#` in an address is removed first.
- Undo for a deleted workspace works until Ridge closes, not after.
- Workspaces keep work apart, not data. Sites see the same sign-ins in all of them.
- Settings marks these as not built: switching profiles, a download folder, automatic tab sleep, memory by tab, managing assistants, and updates.
- Google sign-in is disabled in the engine Ridge uses. No design change fixes that.

## What happened, in order

1. The owner gave the design brief. The work got its own copy of the project, so the other sessions' work stayed untouched.
2. Specialist helpers worked on the look, the interactions and the structure. The layout, the rules behind it and the preview app were built.
3. An independent reviewer looked at every picture. 13 problems were fixed, such as long site names being cut at the wrong end.
4. A second reviewer read the code for accessibility. The main problems were fixed. Their last verdict was still "concerns", because nobody has tried it with a real keyboard or screen reader.
5. The owner asked for research on other browsers and MCP servers, and got the 22 recommendations.
6. The owner accepted the picks and asked for horizontal and vertical tabs. The tabs, and the picks that could be done now, were built.
7. The first build of these passed 90 of 90 tests. The pictures showed new faults: site names shortened to "…le", a cut-off "Keep workspace" button and uneven shortcut keys. All are fixed.
8. A final code review found that minimise, maximise and close stopped working behind a dialog with horizontal tabs. That is fixed, and an automatic check now guards it.
9. The work was pushed as pull request 21, and its online checks passed.
10. Session 1 got the exact version and the steps to connect it, then joined all three parts in pull request 22.

One problem along the way: the computer's temporary disk filled up. One of Session 1's builds failed because of it and had to be repeated. No design work was lost.

## The other two sessions

Neither has merged anything.

| Session | Done | Still open |
|---|---|---|
| 1: engine and safety | Faster start and close, and tabs that sleep after 15 minutes. The latest Windows safety run passed 48 of 48 | Version 0.11 is not accepted yet. A screen reader check, a display-scale check and a few others are open. The layout is not connected |
| 3: profiles, accounts and assistants | Draft pull requests [14](https://github.com/jyothiprajith1323/ridge-browser/pull/14) to [20](https://github.com/jyothiprajith1323/ridge-browser/pull/20), tested with pretend services only | The owner's decisions on approvals, sign-in storage and moving to the new assistant version |
