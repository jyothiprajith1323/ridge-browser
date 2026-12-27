# Run 17: the first live run of the integrated window

28 December 2026, Windows Sandbox, networking off, throwaway standard user, WebView2 159.0.4402.78. Commit `4206869`: the new chrome with the real page engine behind it. `live-check.ps1` **exit 1**: two measurement checks failed.

| Part | Result |
|---|---|
| Event harness | **67 passed, 0 failed, 0 not run.** The 48 checks of run 14 were moved to the new window one for one; 19 are new |
| Checks from outside | 10 passed, 2 failed |

## New and passed

Back, forward and reload; a refused address in the address field; another site in the same tab; recovery after a page process was ended; switching tabs during a load, 20 times; stopping a load; closing a tab while it starts; the origin under dialogs and settings; unloading a page and loading it again; opening a page after every page was closed.

## Failed

1. **"Every measured run showed the fixture"**: a fault in the script. It looked for the page's colour 60 pixels from the left, where the new tab list is. The application's own marks show the first page after 2.6 to 3.7 s in the five measured runs. The script now looks near the right edge. `launch_s` for Ridge in this run is the script's 60 s limit and means nothing.
2. **"Window closed when asked"**: in one of five measured runs Ridge had not ended 20 s after it was asked to close. The others took 0.7 to 0.9 s. **The cause is not known.** Later builds record each step of closing and end the program after 15 s in any case.

## Measured, one page, medians of five

| | Ridge | Edge |
|---|---|---|
| Window appears | 1.84 s | 1.55 s |
| Private memory, read at least 35 s after the page was drawn | 121 MiB | 128 MiB |
| Working set | 360 MiB | 331 MiB |
| Processes | 7 | 7 |

For Ridge the memory was read later than for Edge, because of the first fault. The new chrome costs about 14 MiB more than the old window had in run 14 (107 MiB).

## Seen, not a check

With the focus in a page, WPF reports `Keyboard.FocusedElement` null, `IsFocused` true and `IsKeyboardFocusWithin` false.

## Not tested in this run

File choosers, printing, clipboard, tall popups, keys inside a page, display scaling, SmartScreen, and a person listening to a screen reader.
