# Ridge design: report and acceptance

28 December 2026. This covers Session 2, the design session. Session 1 owns the engine, safety and the final integration. Session 3 owns profiles, accounts and assistants. It replaces the report of 27 December.

## Where things stand

The new layout is the real Ridge window now. It drives the real page engine, with Ridge's own local pages. Ordinary websites and `localhost` stay switched off.

- The design work is in [draft pull request 21](https://github.com/jyothiprajith1323/ridge-browser/pull/21). Session 1 joins it with the other work in [draft pull request 22](https://github.com/jyothiprajith1323/ridge-browser/pull/22).
- Nothing is merged into `main` or released.

| The real window, run 21 | A refused link, run 21 |
|---|---|
| ![A local page in the real window](screenshots/native-design/live-page.png) | ![A refused link in the real window](screenshots/native-design/live-refused.png) |

## Design acceptance

**The design is accepted for tests on a disposable Windows desktop. It is not accepted for daily use.**

| Part | Drawn and checked | Seen with a real page |
|---|---|---|
| Vertical tabs, toolbar, origin, refusals | Yes | Yes. A tall tooltip near the top of a page could not be tested in run 22 |
| Command palette, settings and history from a page, and the focus back | Yes | Yes, run 21 |
| Typing in a page while titles change; Escape, F6, Ctrl+W | Yes | Yes, run 19 |
| Split view | Yes | Yes, runs 19 and 21 |
| A command key held in a page | By tests | Yes, run 22, at `342035a`. `7bd7168` changes that code again and has not been in a live run |
| Quick Look | Yes | Not reported in the run summaries |
| Horizontal tabs | Yes | No |
| Welcome page, page widths, question before a profile switch | Yes | No. No live check covers them yet |
| Profiles page | With sample data | No. No profile is connected to the window |
| Assistants page | With sample data | No. Its connector is being written |
| 125, 150 and 200 % | Yes, as drawings | No. Windows Sandbox cannot change its scale |
| Contrast theme, reduced motion | Colours swapped in the drawing | No |
| Dragging tabs, two monitors, 200 tabs | No | No |
| A screen reader heard by a person | No | No. Announcements were counted by a program only |

Results of the live runs are Session 1's, in `docs/live-results` on `campaign/integration`. Run 22 (`7f92e19`): 117 checks passed, 0 failed, 1 could not run. Run 21 before it had 3 failures: the held key, and a page's tall tooltip over the origin, in two places.

## What is new since 27 December

| Area | What it does |
|---|---|
| Real engine | Every control follows what the engine reports. What it cannot do is switched off and says why |
| Split view | Two tabs side by side, each under a line with its own site |
| Quick Look | Shift+click opens a link beside the page. It is not a tab until it is kept |
| Welcome | Three working choices and what is different in Ridge. It opens by itself only in a host that saves, on the first start. Ctrl+K finds it as "Introduction to Ridge" |
| Page widths | One page as wide as a phone (390), tablet (820) or laptop (1280). Only the edges of the page move |
| Profiles | List, create, rename, guest session. A switch asks first and says what closes |
| Assistants | Permissions, tools, limits, history and an emergency stop. The window can only take rights away; for giving, it copies the command |
| Slow changes | The button says that it waits. Time alone is never shown as a failure |
| Safety of names | A page's title cannot name another site. The site's name stays whole in the smallest window |
| Start | Home, settings, lists and dialogs are built when they are first shown. The gain in time is not measured yet |

| Welcome | Page as wide as a phone |
|---|---|
| ![Welcome](screenshots/native-design/welcome.png) | ![Phone width](screenshots/native-design/width-phone.png) |

| Question before a switch | Split view |
|---|---|
| ![Profile switch](screenshots/native-design/profile-switch.png) | ![Split view](screenshots/native-design/split.png) |

## Switching profiles

Tabs, workspaces, notes and saved pages belong to a profile. None of them goes along to another one, because an address would open there with the other sign-ins. The window is built anew with a new engine each time. Settings and keys stay. The switch itself is not connected yet.

## Checks

At `7bd7168`, on GitHub:

| Check | Result |
|---|---|
| Rules behind the layout | 126 of 126 on Linux and on Windows |
| Pictures drawn on Windows | 124, with no failed check |

Two reviewers who had not worked on it, both AI helpers, read the horizontal tabs and the keyboard and focus. Their major findings are fixed. A third one read the newest parts and their pictures: 12 findings, one of them high (a lost answer could end the program). All are answered in code, with tests where a test can show it. None of the three used the window.

## Not supported

Ordinary websites, `localhost`, developer tools, downloads, site permissions, a search engine, find in page, printing from Ridge, deleting a profile in the window, and tabs that survive a restart.

## What is left

| Task | Who | Waits for |
|---|---|---|
| The held key again, and first live checks of the welcome page and page widths | Session 1, then Session 2 for faults | The next live run |
| Opening speed. In run 21 a page was drawn after 3.8 s, in Edge after 2.4 s | Sessions 1 and 2 | The next measurement |
| Keyboard and drag tests of the newest parts in the real window | Session 2 | A free Sandbox |
| Connect profiles and assistants | Session 3 | A clean live run, then Session 1's review |
| Listen to Narrator, and look at other display scales | The owner | A spare Windows desktop |

## Decisions already made

Vertical tabs are the default and horizontal tabs a choice. `localhost` needs its own security decision. The owner's answers to the 22 recommendations are in [the recommendations](experience-recommendations.md).

## More

[Design system](design-system.md) · [Interaction model](interaction-model.md) · [Keyboard shortcuts](keyboard-shortcuts.md) · [Visual acceptance](visual-acceptance.md)
