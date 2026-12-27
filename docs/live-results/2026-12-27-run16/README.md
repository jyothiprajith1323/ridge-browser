# Run 16: 1 to 20 tabs, Ridge and Edge

27 December 2026, Windows Sandbox, networking off, 4096 MB, 4 logical processors, Edge and WebView2 159.0.4402.78. Ridge is commit `223729d`: **the window before the new chrome was connected.** Five rounds for each number of tabs and each program, alternating, after warm-ups that are not counted. New empty data each time. `bench.ps1` exit 0; every row complete, none left out. Medians.

Every tab holds a small local page. In Ridge all tabs are loaded for this test; in normal use a tab loads when it is first chosen.

| Tabs | Page drawn, Ridge | Page drawn, Edge | Private memory, Ridge | Private memory, Edge | Processes, Ridge | Processes, Edge |
|---|---|---|---|---|---|---|
| 1 | 3.35 s | 2.82 s | 108 MiB | 223 MiB | 7 | 12 |
| 2 | 4.31 s | 3.22 s | 130 MiB | 243 MiB | 8 | 13 |
| 5 | 3.65 s | 2.21 s | 195 MiB | 305 MiB | 11 | 16 |
| 10 | 4.07 s | 2.64 s | 305 MiB | 403 MiB | 16 | 21 |
| 20 | 6.02 s | 3.05 s | 514 MiB | 599 MiB | 26 | 31 |

| Tabs | Processor time to the reading, Ridge | Same, Edge | Working set, Ridge | Working set, Edge | Read and written, Ridge | Same, Edge |
|---|---|---|---|---|---|---|
| 1 | 4.6 s | 8.5 s | 332 MiB | 499 MiB | 4 + 4 MiB | 13 + 12 MiB |
| 2 | 5.3 s | 9.2 s | 386 MiB | 546 MiB | 4 + 4 MiB | 15 + 14 MiB |
| 5 | 6.5 s | 10.5 s | 548 MiB | 676 MiB | 5 + 5 MiB | 16 + 15 MiB |
| 10 | 9.4 s | 13.1 s | 821 MiB | 894 MiB | 6 + 6 MiB | 20 + 19 MiB |
| 20 | 15.5 s | 19.3 s | 1371 MiB | 1330 MiB | 9 + 9 MiB | 27 + 26 MiB |

"Read and written" is what the programs asked for, pipes and cache included. It is not disk traffic.

## What it shows

- **At the median Edge draws the first page sooner at every number of tabs**: by 0.5 s with one tab and 3 s with twenty. It won every round with ten and twenty tabs; Ridge won one round each with one, two and five.
- **Each further tab costs about the same**: 21 MiB of private memory in Ridge and 20 MiB in Edge. Ridge has no advantage for each tab.
- **The memory lead is not proven.** Edge was read about 30 s after its first page was drawn. [Other samples](../../benchmark-investigation.md), with one and two tabs, suggest that Edge gives back about 95 MiB when read at least 34 s after drawing. If that holds for more tabs, the two are about equal from ten tabs on. A test of its own has to decide it.
- In the 30 s after the first page Edge used 14 to 42% of one core and Ridge under 2% (medians). For Edge that probably includes loading its other tabs, so it is not idle use.
- **Ridge takes longer to end** after its window has gone, except with two tabs: 1.35 s against 0.69 s with twenty.
- One of Edge's rounds with two tabs shows this: read 33.9 s after drawing, it had 8 processes and 145 MiB. The others, read at about 30 s, had 13 and about 243.
- With twenty tabs the working set is larger in Ridge.
- Two of Ridge's five starts with two tabs took 15.6 s and 17.8 s, and one of Edge's 7.9 s. They stay in the results. Processor time was normal, so they were waiting for something. Other programs were in use on the PC around then. Do not rely on the two-tab opening times.

This is a Sandbox on a small laptop, with tiny pages and an Edge without a real profile. It does not say how either behaves with real websites.
