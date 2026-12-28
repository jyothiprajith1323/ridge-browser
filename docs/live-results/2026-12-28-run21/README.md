# Run 21: all three sessions' work together

28 December 2026, commit `e11214b`, Windows Sandbox, standard user, networking off, WebView2 159.0.4402.78, calm disk. This is the first live run with the assistant work (#23) in the source. That work has no part in the window yet. **Exit 1: 113 event checks passed, 3 failed, 1 could not run.** Outside the program, 10 checks passed; the only failure there is the event harness itself.

## New and passed

- File chooser: it does not open without a click, and a cancelled one gives the page no file.
- Clipboard: a page cannot read it.
- A list of 500 options and a field's suggestions stay off the origin, also low on the screen.
- The first opening of the palette, settings and the history list takes the focus, and Escape gives it back to the page.
- Ten tab switches are told to a screen reader once each. Run 19's failure was the check: it hears every event twice. This is automated inspection, not a person listening.
- The program survives printing from a script, after a click and with Ctrl+P.

## Failed

| Check | What is known |
|---|---|
| Ctrl+T held for a second in a page opens 2 tabs, not 1 | A fault in Ridge, smaller than in run 19 (4 extra tabs then, 1 now). Of 28 presses of T, 4 reached the window without the mark for a repeat |
| A page's tooltip of 40 lines covers the origin, near the top | A fault: a page can lay its own text over the origin. The tooltip was 168 by 770 pixels |
| The same, low on the screen | The same fault. Run 19 did not see it, because another window was in the way |

## Could not run

Ctrl+T pressed twice quickly: the check itself waited too long between the presses. Corrected for the next run.

## Observed, no rule yet

- A real click on a file field opens Windows' file chooser. It lies over the top bar.
- A page can write to the clipboard after a real click. The program is not asked.
- Printing showed no preview and no dialog in any of the three ways. For the first two the page was told that printing began.

Display scaling, SmartScreen and a person listening to Narrator remain untested.

## One page, five starts each, medians

| | Ridge | Edge |
|---|---|---|
| Window appears | 1.23 s | 0.90 s |
| Page drawn | 3.79 s | 2.38 s |
| Closed | 0.70 s | 0.89 s |
| Private memory | 117 MiB | 129 MiB |
| Working set | 354 MiB | 332 MiB |
| Idle processor use, one core | 0 % | 0.23 % |

Edge still draws its first page sooner. Five starts are few; the longer measurement follows.
