# Run 22: both faults of run 21 are gone

28 December 2026, commit `7f92e19`, Windows Sandbox, standard user, networking off, WebView2 159.0.4402.78, calm disk. **Exit 3 (incomplete): 117 event checks passed, 0 failed, 1 could not run.** Outside the program, 10 checks passed and none failed. The event harness counts as incomplete because of the one row.

The version now on `campaign/integration` (`262b7e1`) differs in the window by one width limit in the top bar.

## Repaired since run 21

| Check | Run 21 | Run 22 |
|---|---|---|
| Ctrl+T held for a second in a page | 2 more tabs | 1 more tab |
| Ctrl+T pressed twice, 0.3 s apart | could not run | 2 more tabs, as wanted |
| A page's tooltip of 40 lines, window low on the screen | 310 px above the origin's bottom edge, over it | 52 px below it |

Again 4 of the held presses reached the window without the mark for a repeat, so the new rule is what stops them.

## Could not run

The same tooltip near the top of the page: no window was found. The check looks again 0.7 s after a window appears, so it cannot tell "never came" from "came and went". Corrected for the next run. In run 21 the tooltip did appear there and covered the origin.

## What this does not show

- For a moment after it appears, a tall tooltip can still lie over the origin: Windows tells Ridge only afterwards. How long was not measured.
- No rule covers printing, a file chooser after a real click, or writing to the clipboard after a real click. All three were seen again as in run 21.
- Display scaling, SmartScreen and a person listening to Narrator remain untested.

## One page, five starts each, medians

| | Ridge | Edge |
|---|---|---|
| Window appears | 1.43 s | 1.10 s |
| Page drawn | 3.75 s | 2.24 s |
| Closed | 0.75 s | 0.82 s |
| Private memory | 120 MiB | 126 MiB |
| Working set | 357 MiB | 329 MiB |
| Idle processor use, one core | 0 % | 0.31 % |
