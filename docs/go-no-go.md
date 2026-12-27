# GO or NO-GO: the integrated Ridge window

Draft, 28 December 2026, 04:45. To be finished after the repeat of the second live run and the last measurements. **Nothing here allows a merge to main, a release or a real account.**

| Question | Answer today |
|---|---|
| Use it as a local test version, with its own four pages | **GO** for tests on a disposable Windows desktop |
| Accept version 0.11 | **NO-GO**: see "Missing" |
| Turn on ordinary websites | **NO-GO** |
| Connect real accounts | **NO-GO**. A constant in the code keeps this off |
| Publish or sign a program | **NO-GO**. Not asked for |

## What stands

- The new chrome drives the real engine. [Run 17](live-results/2026-12-28-run17/README.md) (`4206869`): 67 event checks passed, 0 failed, 0 not run. The 48 checks of the old window are among them.
- That run as a whole ended with exit 1. One failure was a fault in the script, now fixed. The other was one close of five that took more than 20 seconds.
- The assistant workspace (#15) was reviewed twice by a separate AI reviewer that had not written it, not by a person. Its three blocking findings were fixed. The merged code passed all nine GitHub checks (`f38b55c`). One fault found later is still in it: under load one program can be told "unavailable" ([technical debt](TECHNICAL_DEBT.md), item 34).

## Missing for 0.11

| Item | State |
|---|---|
| A full live run with exit 0 on the integrated window | Not yet. [Run 18](live-results/2026-12-28-run18/README.md) was not usable |
| The slow close | Cause unknown. Closing is recorded and limited to 15 s |
| File chooser, printing, clipboard, tall popups, keys in a page, split view | Checks written, not run |
| Printing and file choosers | No rule in Ridge covers them. What happens has to be seen first |
| Display scaling | Not testable in Windows Sandbox. Needs another disposable desktop |
| A person listening to Narrator | Not done. Automated inspection does not replace it |
| SmartScreen really blocking something | Not tested. Needs a network |
| Idle processor use | Earlier figures were not valid; measure again |

## Performance

- Edge draws its first page sooner than Ridge at 1, 2, 5, 10 and 20 tabs ([run 16](live-results/2026-12-27-run16/README.md), old window).
- With one page and both settled, Ridge used 121 MiB of private memory and Edge 128 MiB (run 17). No claim is made that Ridge beats Edge.
- [Rust or WPF](rust-or-wpf.md): keep WPF.
