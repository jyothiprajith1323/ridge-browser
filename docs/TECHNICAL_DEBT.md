# Technical debt

Ordered by risk. Each item names where it lives and what would retire it.

## Security-relevant

1. **A private WebView2 handler is removed by reflection** (`apps/native-shell/src/Ridge.Shell/BrowserRules.cs`). The WPF control answers a page's `window.close()` by closing its parent window; there is no public switch (`WindowCloseRequested` has no `Cancel` or `Handled`). Since 0.11 the removal is confirmed by reading the engine's listener list back, and the start stops if either private name is missing, so an SDK update fails closed. It is still tied to the pinned SDK. **Retire by** hosting `CoreWebView2Controller` in an `HwndHost` ourselves, which is all public API; the cost is owning focus, accelerator keys, DPI and visibility. Needs a Windows developer machine to build and test interactively.
2. **Windows has no worker isolation**, so Windows review stays off (`crates/ridge-winpipe`). Thirty-three `unsafe` blocks live in that crate; the core and desk crates forbid `unsafe`.
3. **The database is not authenticated** (`src/store.rs`). Rollback and tampering by the same user are possible.
4. **Session folder sweep** (`SessionStore.Remove`). It now checks owner and links again under the lock and does not go through links while looking for `lockfile`s. A small gap is left between the first link check and opening `lock`; recursive delete does not follow reparse points.
5. **Legacy synthetic grants are still reachable** through `job demo` (`src/store.rs`).

## Correctness and maintainability

6. `src/store.rs` is one 1,149-line file: store, migration, jobs, legacy path and CLI.
7. Two workspace UIs with separate storage and URL validation: `apps/dashboard/app.js` and `apps/companion/links.js`.
8. The companion browser checks import each other in a chain (`check_transfer` → `check_reading` → `check_companion`), and `until()` checks its deadline only between calls, so a hung `evaluate` is ended only by the outer `timeout`. Several fixed sleeps stand in for "nothing happened".
9. The reading-list check takes 2 to 3.5 minutes on this laptop against a 4-minute abort.
10. MCP accepts any `protocolVersion` and answers `2025-11-25` (`src/mcp.rs`). That is allowed by the protocol, but clients that cannot speak it are not told why.
11. The dashboard has no unit tests; its only check was outside CI until 0.11.
12. Manual desktop evidence came from throwaway scripts not kept in the repository.
13. No `.gitattributes`. Every file is LF today and no check compares checked-out bytes, but a future fixture could.

## Performance

14. A new WebView2 profile is created on every launch, by specification. On a mechanical disk that is likely the largest part of startup and cannot be removed without changing the privacy model. Measure first (see [native shell](native-shell.md#measurements)).
15. Done: published builds are compiled ahead of time since `223729d`. Run 15 did not show a faster start from it (faster in 4 of 8 rounds).
16. A tab's engine starts when the tab is first selected (`WebEngine.cs`, `Open`), so later tabs no longer compete with the first page. Confirmed in runs 12 and 13: one view and one renderer for six tabs, and seven processes with one page.
17. The stale-session sweep walks a leftover profile before the window appears. Free normally, possibly seconds after a crash. Could move after first paint; the lock-then-mark design already allows it.
18. A self-contained Windows publish cannot use the locked restore (the runtime packs are not in the lock files), so `scripts/sandbox/prepare-input.sh` restores without the lock and records the SDK and executable hashes instead.
19. `live-check.ps1` detects the fixture by one exact pixel colour (`#17181B`). Colour management or scaling could make it miss; the shell's own surface (`#18181B`) does not match, so a false pass is unlikely.
20. Companion cleanup: if the process dies between removing the marker and removing the empty folder, that folder is left unrecognised (a narrow window; the folder is empty by then).
21. #9 carries #11's cleanup fix as separate commits instead of a merge of `main`; the content is identical, so a later merge resolves without conflict.
22. `tests/jobs.rs` heartbeat test failed once on the Windows runner (PR #12, run 51738456468): a live worker renewed after its 4 s lease lapsed, and the broker correctly revoked it. Partly addressed on 2026-12-25: renewals now run on a fixed schedule from the last renewal (before, every input line and every slow renewal pushed the next one back), and a lost lease prints how late the renewal started and how long it took; the test shows that text when it fails. A real stall over 3 s still fails, correctly. It failed again on 2026-12-26 (run 51952158410), at an earlier assertion that did not print the timing; that one prints it now too. The cause of the stall is still unknown.
23. The first Alpha screenshot in the isolated run had a pure black band where the frame belongs, while the page area was drawn: most likely captured before WPF repainted at the window's final size (software rendering in the Sandbox). `live-check.ps1` now waits up to 5 s for the frame's corner to be painted and notes it in `checks.txt` if it never is. Closed: the shot is clean in run 2 (`cfb263a`).
24. Cold start in a fresh Windows Sandbox took 20.9 s to ready. From the app's own marks: window 2.9 s (cold .NET start), engine environment 3.5 s, then 14.7 s inside `EnsureCoreWebView2Async` for the first controller: the WebView2 runtime's first launch after a fresh install, not Ridge's code. Warm, the same step takes about 0.7 s. Compiled ahead of time since `223729d`; a cold start has not been compared since.
25. Client-certificate row, closed: passed in run 13 with a server certificate trusted inside the Sandbox only. External-protocol row, closed: changed to `ms-settings:` after `mailto:` raised no event in run 1, probably for want of a mail program; the handler cancelled the launch in runs 2, 4, 6 and 7.
26. Run 3 (`8386c98`): the event harness stopped at its 30 s start watchdog: the engine's first launch in a fresh Sandbox took longer (20.9 s and 10.4 s in runs 1 and 2). No error was shown. The watchdog is now 120 s and the harness prints its time to ready (7.7 s in run 4, which completed); the harness rows stand from run 2, whose Ridge binaries are the same.
27. Narrator. (a) The owner heard repeated tab names after a click; runs 4 and 5 found neither moving focus nor repeating events, with Narrator on or off, so nothing was changed. (b) Found while looking: the origin line and the status line are marked as polite live regions, but the app never raised the live-region event WPF needs, so a screen reader was not told that a link was refused. Fixed for the status line in `e0d2d35`, and reported once per link in `f1363fd`; the event was seen in runs 6 and 7. Speech is still to be checked by ear.
28. Display-scale check is impossible in Windows Sandbox (no display settings).
29. A maximised window covered the taskbar, so the status line was off the screen (run 7, failed). `56b97e1` takes the size from the monitor's free area. Not confirmed live.
30. The WebView2 offline installer stalled in Windows Sandbox in runs 8 to 10, before Ridge opened ([windows sandbox](windows-sandbox.md#blocked-runs-8-to-10)). The cause is not established; a starved machine is the current hypothesis. **Retire by** a run whose minute samples show the cause.
31. The host adds only `connect-src 'none'` to the pages it serves (`BrowserRules.cs`). Script is blocked by the packaged pages' own policy, not by the host, so WebRTC, and possibly preconnect, would be open to a page that ran script. **Before any page may run script**, the host must send the full policy. That would also stop some harness rows at the policy instead of at the rule they test, so those rows need another way to reach their rule.
32. No rule or harness row covers file choosers, `window.print()`, clipboard writes or tall `<select>` popups. A popup that covers the origin line would be a stop condition of the specification, so this row matters most.
33. **Idle processor use from `live-check.ps1`, runs 1 to 17, is not valid.** `[Math]::Max(0, x)` in the script's PowerShell takes whole numbers when its first value is one, so each small sample became 0, for Ridge and Edge alike. Found and fixed on 2026-12-28. `bench.ps1` does not use that line, so its processor times stand. The laptop figures of 2026-12-20 came from another script.
34. **The assistant workspace can starve one program** (`src/assistant.rs`). When several write at once, one can wait its full time and get "unavailable". By its author's account nothing is lost. Seen repeatedly on GitHub's Windows machines. **The cause is not known.** A first-come, first-served queue (#23, `bb14663`) did not cure it: with another program keeping the disk busy, the versions with and without the queue each failed 3 of 40 times (Session 3, 2026-12-28). **Retire by** finding which step fails, then a fix that passes under the same disk load.
