# Run 15: opening four programs, and sleeping tabs

27 December 2026, Windows Sandbox, networking off, 4096 MB. Engine commit `223729d`; "old Ridge" is `2e3f535`; the Rust window is `experiments/native-window`. Eight rounds in a balanced order, new empty data each time, one local page. `bench.ps1` exit 0, every measured row complete. Two warm-up launches are not counted; in one of them Edge did not draw its page. Medians, with the lowest and highest.

## Opening

| | Old Ridge | New Ridge | Rust window | Edge |
|---|---|---|---|---|
| Window appears, ms | 1177 (909 to 1533) | 1119 (837 to 1404) | 92 (69 to 351) | 1033 (924 to 3512) |
| Page drawn, ms | 2655 (2277 to 3694) | 2490 (2279 to 3134) | 1791 (1658 to 2048) | 2370 (2206 to 6012) |
| Window gone after closing, ms | 481 (432 to 931) | 22 (5 to 38) | 14 (0 to 30) | 14 (7 to 37) |
| Program ended, ms | 596 (537 to 1113) | 602 (513 to 1752) | 532 (435 to 1436) | 529 (389 to 1851) |
| Private memory, MiB | 108 | 108 | 84 | 226 |

- **Closing is faster in all 8 rounds.** The window goes sooner; the program ends no sooner.
- **Faster opening is not shown.** New Ridge drew the page before old Ridge in 4 of 8 rounds. The medians differ by 0.17 s, less than the spread.
- **The Rust window was faster than new Ridge in all 8 rounds**, by 0.70 s at the median. The limit for continuing was 0.4 s. It has no controls and no screen-reader support, so this is its best case.
- Corrected later: all four programs are timed from outside, by the same script. Edge's memory here was read about 30 s after the page was drawn, with 12 processes still open. Run 14 read it at least 35 s after, with 7 processes, and got 127 MiB. So 226 MiB is most likely a start-up moment, and about 127 MiB the steady figure. This is strongly supported, not proven, so no claim that Ridge uses half of Edge's memory stands.

## Ten tabs, nine put to sleep

| | All awake | Nine asleep |
|---|---|---|
| Private memory, MiB | 306 (299 to 310) | 299 (292 to 302) |
| Working set, MiB | 815 (809 to 835) | 391 (381 to 411) |

Sleeping releases about 7 MiB of private memory. The working set halves, which lets Windows reuse that memory sooner but does not free it. The test pages are very small.
