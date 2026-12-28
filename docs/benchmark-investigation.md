# Benchmark questions after run 15

27 December 2026. Written from the scripts, the saved results and Microsoft's documentation. No new run was made. "Measured" is in a saved file. "Inference" still needs a test. The new parts of `bench.ps1` have not been run.

## Short answers

1. **Edge's two memory figures are two moments of the same start. Settled by [run 20](live-results/2026-12-28-run20/README.md):** 226 MiB with 12 processes 30 s after the page is drawn, 127 MiB with 7 processes at 35 s, in the same launches and with nothing read through accessibility.
2. **The Edge warm-up failure cannot be explained from what was saved.** The script kept too little. It now keeps more, and tries a warm-up again.
3. **Sleeping is not meant to lower private memory.** Microsoft promises that Windows may reuse the memory, not that it is given back. Unloading should save far more (inference).
4. **Opening times were already comparable.** All four programs are timed from outside. The run 15 README is wrong to say that the others report their own times. The processor figure was not an idle figure.
5. **New scenarios** compare awake, asleep, unloaded and never-started tabs with Edge at the same number of pages.

## 1. Edge: 127 MiB or 226 MiB

### The two scripts compared

| | `live-check.ps1` (run 14) | `bench.ps1` (run 15) | Can it explain the gap? |
|---|---|---|---|
| Launch arguments | InPrivate, no first run, no sync, no background networking, 1100 by 720 | The same, in the same order | No |
| Profile | New and empty for each launch | New and empty for each launch | No |
| Page | Packaged page, no script | Test page with one small script that does nothing here | Unlikely |
| Page renderers | 2 | 2 | No. The extra processes are something else |
| Memory sample | After 15 s, then 20 s more: at least 35 s after drawing | About 30 s after drawing | **Yes** |
| Processor window | 15 to 35 s after drawing | 0 to 30 s after drawing | **Yes**, for the 11% |
| Processes counted | The first process and its descendants | The same, and it keeps those whose parent has ended | Possible, not likely |
| Memory counter | `PrivateMemorySize64`, summed | The same | No |
| Accessibility | Used on Ridge before, and on Edge in the warm-up | Used on Edge after the sample in every launch | Not in the same launch. An effect on later launches is open |
| Looks while drawing | Every 200 ms | Every 50 ms | Unlikely |

### Evidence for the timing

| Edge launches | Sample, seconds after launch | Processes | Private MiB | Processor time in the window |
|---|---|---|---|---|
| Run 15, rounds 2 to 8 | about 32 to 33 | 12 | 224 to 234 | 3.0 to 3.9 s |
| Run 15, round 1 (slow start) | about 36 | 9 | 160 | 0.7 s |
| Run 14, all 5 | at least 37 to 40 | 7 | 125 to 130 | 0 recorded |

- An older note in [native shell](native-shell.md#measurements) says the same. On the owner's laptop, a set sampled about ten seconds sooner found Edge at 13 processes and 282 MB private, against 9 and 191 MB later. It says "Edge sheds processes as it settles".
- Across runs 1 to 4 and 12 to 14, 32 of 35 Edge launches in `live-check.ps1` gave 7 processes and 125 to 132 MiB.
- **Three did not:** 225 MiB with 14 processes (run 2), 200 with 11 (run 12, a 60 s start) and 176 with 9 (run 13). Two were slow starts. Run 2's was not, and that script did not yet guard against reused process ids, so another program's processes may have been counted.

### Still open

- **Accessibility.** In run 15, round 1 was the only Edge launch before the script had read Edge through accessibility. Rounds 2 to 8 came after, and were the high ones. In `live-check.ps1` that read never succeeded ("tab titles not readable"). So the order of events also fits this cause.
- **Orphaned processes**, which only `bench.ps1` keeps.
- **The processor column of `live-check.ps1`.** It is exactly 0 in 94 of 95 saved rows, for every program. `[Math]::Max(0, ...)` with a whole number first may round small steps to zero. Against that, the laptop table has 0.08 to 1.24%, and every committed version has the same expression. To test: `[Math]::Max(0, 0.0156)` in PowerShell 7. If it prints 0, those zeros mean nothing.

### The smallest deciding run

`-Scenario settling`, about 30 minutes of waiting. It looks at one Edge and one Ridge launch at 15, 30, 35, 45, 60, 120 and 180 s, names each kind of process with its memory, and reads nothing through accessibility.

| Result | Meaning |
|---|---|
| About 12 processes at 30 s, about 7 at 45 s or later | Timing is the cause |
| About 7 at 30 s | Timing is not enough; accessibility becomes the main suspect |
| About 12 at 180 s | Neither timing nor accessibility; look at which processes are counted |

### Which figure is fair

For memory in steady use, the settled one: about 127 MiB on present evidence. The 226 MiB is the cost of the first half minute, and belongs beside opening time. **Do not claim that Ridge uses half of Edge's memory.** Against 127 MiB, Ridge's 108 MiB is a gap of about 19 MiB.

Neither is a real person's Edge. Both are InPrivate, with an empty profile, no network, no extensions and a tiny page.

## 2. The Edge warm-up that did not draw

- Measured: the window came after 24.7 s. The page's colour was not found in the next 90 s. Asked to close, the window went after 0.2 s and the program ended after 2.7 s.
- It was Edge's first start in a new Sandbox. In run 12 a counted Edge launch took 60 s to draw. A very slow first start fits (inference).
- The script had a weakness. It kept the first window it saw, while `live-check.ps1` asks again each time. But the kept window was still visible until it was told to close, so this is not shown to be the cause.
- The failed row had no processor time, no process count and no colour. That is a measuring fault: a slow page, a blank page and a wrong window all looked the same.
- **Effect:** Edge had no completed warm-up, so its round 1 (6.0 s to draw, against 2.2 to 3.1 s later) was partly cold. It is in the published range. The median barely moves. The old build and the Rust window had no warm-up at all; the Rust window's round 1 also shows it (window after 351 ms, then 69 to 110 ms).

Changed in `bench.ps1`: it asks for the main window at every look until the page is drawn. A failed launch records processor time, process count, reads and writes, the last colour and whether the window changed. Every program gets a warm-up, tried up to three times.

## 3. Sleeping tabs and memory

What Microsoft says:

| Call | Promise | Not promised |
|---|---|---|
| [`TrySuspendAsync`][suspend] | Pauses timers and animations, lowers processor use, and "allows the operating system to reuse the memory". Best effort. The view must be hidden | That memory is released, or that the process ends |
| [`MemoryUsageTargetLevel = Low`][level] | "A best effort to reduce memory usage". Memory may be "swapped out to disk". Scripts go on running. The [performance page][perf] adds that cached data may be dropped | Lower private memory |
| Edge's [sleeping tabs][sleep] | Less processor and memory use | An amount |
| Edge's [discard][discard] | The tab is discarded, and reloaded on return | An amount |

- Suspending **already sets the level to Low**. Microsoft advises against mixing the two. So run 15 measured both, and adding Low is not a new saving.
- [Private memory][private] is memory that belongs to the process alone. The [working set][ws] is what is in physical memory now. Pages that leave the working set can stay in memory until something else needs them. That is why one can halve while the other stays (inference from the definitions).

Measured in run 15, medians of 8, ten tiny pages:

| | Awake | Nine asleep |
|---|---|---|
| Private memory | 306 MiB | 299 MiB (5.5 to 8.2 less in each launch) |
| Working set | 815 MiB | 391 MiB |
| Processes | 16 | 16 |
| Processor time in 30 s | 0.41 to 0.70 s | 0.44 to 0.75 s |

- **Processor use did not fall.** These pages do nothing, so there was little to save, and the second window may hold some of the work of suspending.
- **Free memory on the machine rose by only 18 to 82 MiB**, although the working sets fell by about 420. Summed working sets count shared pages many times, and pages in transition may not count as free.
- **There was no control.** The asleep sample is also a later one. `resting10` adds a Ridge that stays awake on the same timetable.
- **Cost of a tiny page:** (306 - 108) / 9 = about 22 MiB private and one process. Unloading nine should therefore save up to about 200 MiB (inference). A real page holds more, so both savings may differ there.

Sleep is worth having for processor use on busy pages and for memory pressure. Unloading is the way to lower private memory. **Trimming working sets is not proposed**: it would improve the number and not the program.

## 4. Are the measurements comparable?

| Column | Seen from | Same for all? |
|---|---|---|
| `window_ms` | Outside | Yes |
| `first_shown_ms` | Outside, the page's colour in the window's picture | Yes, for the first page only |
| `all_loaded_ms` | The program itself | No. Edge has none. Never compared |
| Processor and memory window | Starts when the page is drawn | Same length, but it holds the end of starting up |
| `pages_loaded` | Edge from tab titles, the others from themselves | No. It confirms a count, not a time |

**A correction for the run 15 README:** its opening table uses `window_ms` and `first_shown_ms`, which are outside times for all four programs. The comparison with the Rust window stands. "Edge was still busy" is right, but 11% is a figure for starting up, not for idling.

There is still no outside signal for "every page has loaded" with several tabs.

New columns in `bench.ps1`, after the old ones, which are unchanged:

| Column | Meaning |
|---|---|
| `ready_ms` | **The one readiness signal.** The page's colour is found in two looks in a row. The same look for every program |
| `quiet_ms` | When the processes first used under 5% of one core with none coming or going. To about 5 s. Never decides when to sample |
| `sample_s` | Seconds from launch to the sample |
| `cpu_ms_open` | Processor time from launch to the start of the first window |
| `io_read_mib_phase`, `io_write_mib_phase` | What the program read and wrote in the window, pipes and cache included |
| `disk_read_mib_phase`, `disk_write_mib_phase` | What the whole machine's disks moved. Blank if a standard user may not read it, which is not known yet |
| `processes_started`, `processes_ended`, `processes_peak` | Changes in the window. Processes that live under 5 s can be missed |
| `process_kinds` | Each kind of process, its count and private memory. Fixed engine names only |
| `pages_live`, `pages_asleep` | Pages that exist at the sample |
| `accessibility_reads_before`, `last_colour`, `window_replaced` | For finding faults |

Processor time over the window was already there (`cpu_ms_phase`, `cpu_ms_total`).

## 5. Sleeping, unloading and starting late

`resting10` and `resting20` start six programs in turn, on one timetable. Each is sampled 30 s after drawing and again for 30 s after the change.

| Kind | Tabs | Pages at the second sample | Compare with |
|---|---|---|---|
| `ridge-awake` | 10 or 20 | All | `edge-all` |
| `ridge-asleep` | 10 or 20 | All, one awake | `ridge-awake`, `edge-all` |
| `ridge-unloaded` | 10 or 20 | 1 | `edge-one` |
| `ridge-lazy` | 10 or 20 | 1, the others never started | `edge-one` |
| `edge-all` | 10 or 20 | All | |
| `edge-one` | 1 | 1 | |

- `edge-one` has one tab, not ten. Edge offers no way to ask for a sleeping or discarded tab, so its own discard is not measured.
- Unloading needs `--unload N` in the Bench program: N seconds after the last page, as `--sleep N`, then the mark `unloaded`. Until then those rows are kept as not complete, with the note `badarguments`.
- How long a tab takes to come back is not measured. Unloading loses there, so it should be measured before a choice is made.

## What still needs a run

`sandbox-run.ps1` stops a benchmark after 90 minutes, so these are separate Sandbox sessions.

| Order | `sandbox-run.ps1` options | Fixed waiting | Answers |
|---|---|---|---|
| 1 | `-Bench settling` | 30 min | Question 1, and the process kinds |
| 2 | `-Bench resting10 -BenchRuns 6` | 45 min | Questions 3 and 5 |
| 3 | `-Bench resting20 -BenchRuns 6` | 45 min | The same at 20 tabs |

Starting, closing and warm-ups come on top. The 20-tab run may reach the memory floor in a 4 GB Sandbox. It then stops and says so.

[suspend]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.trysuspendasync
[level]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.memoryusagetargetlevel
[perf]: https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance
[sleep]: https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/sleepingtabsenabled
[discard]: https://learn.microsoft.com/en-us/deployedge/microsoft-edge-browser-policies/autodiscardsleepingtabsenabled
[private]: https://learn.microsoft.com/en-us/dotnet/api/system.diagnostics.process.privatememorysize64
[ws]: https://learn.microsoft.com/en-us/windows/win32/memory/working-set
