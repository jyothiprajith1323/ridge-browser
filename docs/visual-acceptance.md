# Visual acceptance: native shell

What was drawn, looked at and fixed for the browser layout in `apps/native-shell/src/Ridge.Presentation`, and what was not. The rules it was judged against are in the [design system](design-system.md) and the [interaction model](interaction-model.md).

## What the pictures are

**Offscreen renders of the real controls**, made on Windows by `Ridge.Preview --render`. Each scene is laid out in a window that is never shown and saved with WPF's `RenderTargetBitmap` at the stated size and scale. Nothing appears on the desktop and no key is sent.

They are not screenshots of a window in use:

- Text is drawn without ClearType, and Windows' own shadow, rounded corners and snap layouts are absent.
- There is no web view. Pages, sound, sleep and loading are simulated, and a red strip in every picture says so.
- An unshown window cannot have keyboard focus. In the two pictures named `forced`, the focus ring was drawn by hand from the same style.
- Scale is the layout scale of the render, not a monitor set to 200 % in Windows.

All content is made up and every address uses a reserved name.

## Results

Last run on 2026-12-28, on GitHub's Windows machine, at `bab0370`:

| Check | Result |
|---|---|
| Rules behind the layout | 124 of 124 cases pass |
| Pictures drawn | 124 |
| Checks failed | 0 |
| Colour tokens | 17 tokens, 43 contrast pairs, 14 surfaces pass |

Each scene is checked by the renderer: every control has an accessible name, is at least 24 × 22 units, is inside the window, is not cut at its side and does not overlap another; a site's name is never cut at its end and keeps at least eight characters, except in a tab scrolled partly out of a horizontal row; minimise, maximise and close work in every scene; the file has the size on its label.

| Asked for | Scenes |
|---|---|
| 1366 × 768, 1920 × 1080, 2560 × 1440 | Home at all three; page and settings at the first two |
| 100, 125, 150, 200 % | Home at all four; page, palette, workspace editor and settings at 200 % |
| Long address and long title | `page-long-address` |
| Empty | Home, history, palette and downloads |
| Loading and trouble | Loading, blocked, stopped, asleep, and all of them as tab rows |
| Several workspaces | Home, workspace menu, workspace settings |
| Collapsed sidebar, small window | `page-rail`; 640 × 480 home and page |
| Contrast theme | Home and settings with one light set of colours |
| Interface size | Settings, page and delete question at 130 %, the last two in the smallest window |
| Horizontal tabs | All three window sizes and all four scales; 640 × 480 and the smallest window; 24 more tabs; tab states; focus mode; palette; contrast; switched back to vertical |
| Undo, old tabs, sums, a changed key | One scene each |
| Split view, Quick Look | Wide, narrow, too narrow, one page stopped, 130 %, 150 % |
| Profiles, assistants | Lists, permissions, tools, a slow change, the question before a switch |
| Welcome, page widths | Normal and small windows; a width with no room; a stopped page |

## Review

One reviewer who had not worked on the design looked at every picture from the first complete render. What was found and changed:

| Found | Changed |
|---|---|
| A long site name was cut at its end, which is the part that says who owns it | Cut at its start, and the renderer now fails when it happens |
| In a short window the pinned tabs left no room for tabs, and the scroll bar covered the rail's rows | Pinned tabs scroll with the rest; the rail has no scroll bar |
| The delete question counted fewer tabs than the workspace showed | It counts all of them |
| A refused address in the palette looked like a result, with "Enter opens" under it | Refusal picture and colour, and the foot says what Enter does |
| At 200 % the workspace editor hid its buttons below the fold | They stay in view and only the form scrolls |
| Chosen and focused looked the same in the editor | Chosen is a fill with a tick; the ring means focus |
| With the editor open, pinned tabs, tab rows and Ctrl+1 to Ctrl+9 still worked | Nothing but the dialog and the window buttons responds |
| Settings and lists showed the covered tab's address, and no button showed as open | The field names the screen, the open button is marked, and there is a Close button |
| A refused address was explained at the far end of the window | Directly under the address field |
| Narrow settings lost their search | It moves beside the section button |
| The chosen settings section could be out of view | It is scrolled into view |
| Dots ran behind text in a contrast theme | No backdrop in a contrast theme |
| Settings offered a picture where none could be chosen | The words no longer promise it |
| The blocked site's name was fainter than a secure one's | Full strength; quieter only while the page is being checked |

A second reviewer read the source for accessibility only. The main changes: focus always lands somewhere visible after a control goes away, buttons give their reason when they are unavailable, menus and dialogs grow with the interface size, and every list row has a full spoken name. Tooltips stay at 100 % at every interface size.

The second look at the pictures was by the author, not by an independent reviewer, after the horizontal tabs and the other accepted features were added:

| Found | Changed |
|---|---|
| Short horizontal tabs showed "H…" over "…le" | Tabs are at least 140 units, then the row scrolls; the close button of other tabs takes no room |
| In the smallest window at 130 % the address field showed "…le" | The save button moves to the More menu and the window buttons are narrower there |
| In the same window "Keep workspace" was cut at its side | The two buttons go one above the other |
| Keys in the shortcuts list did not line up | They line up on the right |
| With horizontal tabs, an open dialog switched the window buttons off (found by reading the code) | Only the tabs are switched off |

On 2026-12-28 the drawing checks and the author found two more. In the smallest window at 100 % the site was cut to "…ple": back, forward and reload now go into the menu there. At 150 % the page widths took two lines: the size beside them is shorter now.

Kept against the review: the origin is not dimmed behind a dialog, because security information stays readable. The deleting button stays red, because it is a warning, while the small bin icons stay plain so that a list is not full of red.

## Before and after

"Before" is the 0.11 prototype, photographed on Windows on 2026-12-20 with two fixed local pages. The new layout has replaced it on `campaign/integration`; two photographs of the real window are in the [design report](design-session-report.md).

| Before | After |
|---|---|
| ![Before: the 0.11 prototype](screenshots/native-tab-alpha.png) | ![After: a page](screenshots/native-design/page-1366x768.png) |
| ![Before: a refused link](screenshots/native-refused-link.png) | ![After: a blocked page](screenshots/native-design/state-blocked.png) |

Horizontal tabs: [a page](screenshots/native-design/across-page.png), [many tabs](screenshots/native-design/across-many.png), [at 200 %](screenshots/native-design/across-200.png). Newer features: [tab settings](screenshots/native-design/settings-tabs.png), [changing a key](screenshots/native-design/settings-shortcuts-changed.png), [undo](screenshots/native-design/undo-delete.png), [old tabs](screenshots/native-design/tidy-offer.png), [a sum](screenshots/native-design/palette-sum.png).

More: [home](screenshots/native-design/home-1366x768.png), [home at 2560 × 1440](screenshots/native-design/home-2560x1440.png), [home at 200 %](screenshots/native-design/home-1366x768-200.png), [small window](screenshots/native-design/home-small.png), [tab states](screenshots/native-design/page-states.png), [long address](screenshots/native-design/page-long-address.png), [command palette](screenshots/native-design/palette-results.png), [settings](screenshots/native-design/settings-appearance.png), [workspace editor](screenshots/native-design/workspace-new.png), [contrast theme](screenshots/native-design/contrast-home.png), [menus and panels](screenshots/native-design/menus-and-panels.png), [mark, icons and lettering](screenshots/native-design/identity.png).

## Not checked

- The preview was started once on Windows, minimised, answered, and closed normally. No key or click was sent to it.
- The window in use by hand: dragging tabs, hover, transitions, resizing, two monitors with different scales. Real keyboard focus is tested by Session 1's live runs.
- A screen reader. Names and announcements are in the code and were read there, not heard.
- Windows with a contrast theme on. The colours were swapped in the render only.
- The cost in time and memory of the home background and of 200 tabs.

## Build and launch

The preview builds anywhere the .NET 10 SDK runs and starts only on Windows. From a checkout on a Windows drive:

```powershell
cd apps\native-shell
dotnet restore preview\Ridge.Preview --locked-mode
dotnet build preview\Ridge.Preview -c Release --no-restore -m:2
.\preview\Ridge.Preview\bin\Release\net10.0-windows\Ridge.Preview.exe
```

| Option | Effect |
|---|---|
| None | Opens the preview and keeps its tabs and settings in `%LocalAppData%\RidgeDesignPreview` |
| `--fresh` | Sample data, saves nothing |
| `--render C:\some\folder` | Draws every scene to PNG, writes `checks.txt`, exits 1 if a check fails |

The rules behind it have their own tests, on any system:

```sh
cd apps/native-shell
dotnet restore tests/Ridge.Experience.Tests --locked-mode
dotnet build tests/Ridge.Experience.Tests -c Release --no-restore -m:2
dotnet tests/Ridge.Experience.Tests/bin/Release/net10.0/Ridge.Experience.Tests.dll
```
