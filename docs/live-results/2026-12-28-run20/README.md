# Run 20: how long each side stays busy, and four programs opening one page

28 December 2026, commit `f65d5e7`, Windows Sandbox, networking off, WebView2 and Edge 159.0.4402.78. Exit 0. Eight rounds each, order changed every round, every row complete, nothing left out. The PC's disk was calm the whole time.

## Edge's two memory figures are two moments

One page in Edge, nothing read through accessibility, medians of eight:

| After the page is drawn | Private memory | Processes |
|---|---|---|
| 15 s | 339 MiB | 18 |
| 30 s | 226 MiB | 12 |
| 35 s | 127 MiB | 7 |
| 60 s | 124 MiB | 7 |
| 180 s | 130 MiB | 8 |

Ridge stays at 116 to 118 MiB with 7 processes from 15 s to 180 s. So the 226 MiB of runs 15 and 16 was a start-up moment. **After about 35 s the two differ by 8 to 14 MiB, not by half.** Ridge's working set is a little larger (352 against 328 to 349 MiB).

Between 30 and 180 s neither side uses more than 0.4 % of one core in the median.

## Opening one page

Medians of eight, looked at 30 s after the page was drawn:

| | Old Ridge window | New Ridge window | Rust window, version 2 | Edge |
|---|---|---|---|---|
| Window appears | 1.11 s | 1.52 s | 0.10 s | 0.97 s |
| Page drawn | 2.78 s | **3.80 s** | 1.73 s | 2.37 s |
| Processor time in all | 4.4 s | 5.6 s | 3.0 s | 7.8 s |
| Processor time in the 30 s after drawing | 0.2 s | 0.8 s | 0.1 s | 2.9 s |
| Private memory | 108 MiB | 119 MiB | 85 MiB | 226 MiB (still settling) |
| Working set | 332 MiB | 353 MiB | 268 MiB | 503 MiB (still settling) |
| Program ended after closing | 0.89 s | 0.67 s | 0.51 s | 0.39 s |

- **The new chrome made Ridge slower to open: about 1.0 s later than the old window**. It drew the page later than the old window in seven of the eight rounds.
- After drawing, the new window used about 0.8 s of processor time, the old one about 0.2 s. The column `quiet_ms` in the raw rows is not used here: it moves in steps of about five seconds, so it exaggerates small differences.
- Edge drew the page sooner than the new Ridge window. Ridge does not beat Edge at opening.
- The second Rust window ran on Windows here for the first time. It started, drew its page and closed in every round. It has far fewer features, so this is not a comparison of equal programs, and none of the live checks has been run on it.
- Memory inside Ridge's own process: 36.7 MiB for the new window, 26.4 for the old one, 3.5 for the Rust one. The rest is the engine's and is the same for all three.
