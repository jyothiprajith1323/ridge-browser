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
- [Run 19](live-results/2026-12-28-run19/README.md) (`fcd57a0`): 102 event checks passed, 3 failed, 11 could not run. One failure is a real fault (Ctrl+T held in a page opens several tabs). The other two are probably the checks themselves. All five closes took at most 1.3 s.
- [Run 21](live-results/2026-12-28-run21/README.md) (`e11214b`, all three sessions' work): 113 event checks passed, 3 failed, 1 could not run. The failures are two real faults: Ctrl+T held in a page opens one tab too many, and a page's tall tooltip covers the origin.
- [Run 22](live-results/2026-12-28-run22/README.md) (`7f92e19`): 117 event checks passed, 0 failed, 1 could not run; exit 3, incomplete. Both faults are gone. A tall tooltip can still lie over the origin for a moment before Ridge moves it ([technical debt](TECHNICAL_DEBT.md), item 36).
- The assistant workspace (#15, #23) was reviewed by a separate AI reviewer that had not written it, not by a person. The merged code passed all nine GitHub checks (`e11214b`), Windows only on the second attempt: three timing tests failed in the first, cause not proven. On a slow disk a call can take 30 s ([technical debt](TECHNICAL_DEBT.md), item 34).

## Missing for 0.11

| Item | State |
|---|---|
| A full live run with exit 0 on the integrated window | Not yet: run 22 failed nothing, but one row could not run (exit 3). [Run 18](live-results/2026-12-28-run18/README.md) was not usable |
| The slow close | Cause unknown. Closing is recorded and limited to 15 s |
| Keys in a page, split view | Passed in run 22, held Ctrl+T included |
| File chooser, clipboard, tall popups of a page | Passed in run 22: reading the clipboard is refused, a chooser needs a click, lists and a tall tooltip low on the screen stay off the origin. The tooltip near the top could not be checked |
| Printing, choosing files, writing to the clipboard | No rule in Ridge covers them. After a real click a page can open the file chooser and write to the clipboard. Printing showed no window in runs 21 and 22. Ridge's own four pages have no scripts and no file fields, so none of this can happen in 0.11. Rules are needed before ordinary websites |
| Display scaling | Not testable in Windows Sandbox. Needs another disposable desktop |
| A person listening to Narrator | Not done. Automated inspection does not replace it |
| SmartScreen really blocking something | Not tested. Needs a network |
| Idle processor use | Measured again in run 19: Ridge 0 %, Edge 0.47 % of one core, medians of five |

## Performance

- Edge draws its first page sooner than Ridge at 1, 2, 5, 10 and 20 tabs ([run 16](live-results/2026-12-27-run16/README.md), old window).
- **The new window opens a page about 1.0 s later than the old one** (3.8 against 2.8 s; Edge 2.4 s) ([run 20](live-results/2026-12-28-run20/README.md)). The cause is being looked for.
- About 35 s after opening, one page in Edge and in Ridge differ by 8 to 14 MiB of private memory. The larger differences reported earlier were a start-up moment of Edge.
- With one page and both settled, medians of five: private memory 120 MiB for Ridge and 126 for Edge, working set 357 and 329 MiB, page drawn after 3.8 and 2.2 s (run 22). No claim is made that Ridge beats Edge.
- [Rust or WPF](rust-or-wpf.md): keep WPF.
