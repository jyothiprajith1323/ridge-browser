# Run 19: the integrated window, with the acceptance checks

28 December 2026, commit `fcd57a0`, Windows Sandbox, standard user, networking off, WebView2 159.0.4402.78. It waited for the disk to calm down before it opened the Sandbox. **Exit 1: 102 event checks passed, 3 failed, 11 could not run.** Outside the program, 10 checks passed; the only failure there is the event harness itself.

The first 48 event checks all passed, and so did the 19 for the new window.

## New and passed

- Typing in a page while titles change: every character arrived, focus stayed.
- Enter held for 2 s in the address field: no extra tab.
- Escape, F6, Ctrl+K, Ctrl+T and Ctrl+W from inside a page: each did its work once.
- Split view: both pages show beside each other, a click makes the second the open one with its own origin, and leaving shows one.
- A window larger than the screen is refused. Ctrl+P in a page opens no print window.
- Ridge's own menus, panels and command palette do not cover the origin, also with the window low on the screen.
- Every element that takes the keyboard has a name and a type. This is automated inspection, not a person listening to a screen reader.
- All five closes of the measured program were quick: 0.6 to 1.3 s. The slow close of run 17 did not come back; its cause stays unknown.

## Failed

| Check | What is known |
|---|---|
| Ctrl+T held for a second in a page opened 4 extra tabs | A fault in Ridge. Repeats that come from inside a page are not recognised as repeats. That reason was read in the code, not measured |
| Ten tab switches told a screen reader things twice | Probably the check: exactly every event was doubled, and a listener outside the program heard one focus change for a click. The next run counts the real changes |
| A standard Windows dialog covered the origin during the tooltip check | Not a tooltip. Probably the file chooser of an earlier check, about a minute late |

## Could not run

File chooser, clipboard, and lists, suggestions, tooltips and bubbles of a page. Probable cause: while Windows prepared the chooser, the window took no clicks. Checks by keyboard went on working, those by click did not. The next run does the chooser last, waits two minutes for it, and says when a dialog blocks the window.

Printing after a click is not proven either way for the same reason. Printing from a script fired the page's print event and showed no window.

Display scaling, SmartScreen and a person listening to Narrator remain untested.

## One page, five starts each, medians

| | Ridge | Edge |
|---|---|---|
| Window appears | 1.43 s | 1.52 s |
| Page drawn | 4.00 s | 2.71 s |
| Closed | 0.74 s | 1.98 s |
| Private memory | 121 MiB | 129 MiB |
| Working set | 362 MiB | 331 MiB |
| Processes | 7 | 7 |
| Idle processor, of one core | 0 % (at most 0.08) | 0.47 % (0.23 to 2.03) |

These are the first valid idle processor figures of this script. They cover 20 s, and the clock they come from has steps of about 0.08 %. **Edge draws the page sooner; Ridge used a little less private memory and more working set.** Five starts of one page do not show that Ridge is better than Edge.
