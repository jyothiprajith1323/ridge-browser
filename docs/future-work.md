# What Ridge is made of, what we could write ourselves, and what comes later

27 December 2026. Evidence for the speed claims is in [performance research](performance-research.md). "Estimate" means nobody has measured it on Ridge.

## The technical stack today

Ridge runs on **WebView2**, Microsoft's Edge engine for other programs. Edge is itself built on **Chromium**, the open-source browser that Chrome also uses. So the answer to "Edge or Chromium?" is both.

| Layer | What it does | Written in | Whose |
|---|---|---|---|
| Blink, V8, Skia | Lay out pages, run their scripts, draw them | C++ | Chromium |
| WebView2 Runtime | Processes, network, site isolation, updates | C++ | Microsoft |
| WebView2 SDK 1.0.4402.50 | Connects Ridge to the engine | C#, C++ | Microsoft |
| Ridge window | Tabs, address line, rules, start and close | C# with WPF, on .NET 10 | **Ours** |
| Ridge policy and review | Approvals, job history, MCP server, SQLite storage | Rust | **Ours** |
| Companion extension and dashboard | Panel and pages inside a browser | JavaScript, HTML, CSS | **Ours** |
| Tests and measuring | Sandbox runs, benchmarks, checks | PowerShell, Python | **Ours** |

Lines in the repository: Rust 9,176; C# 3,650; JavaScript 2,030; Python 1,751; PowerShell 1,270; HTML, CSS and XAML 765. Tests are included.

## Which slow parts are ours

One warm opening, 3.65 s at the median (Sandbox run 12). Medians of separate steps do not add up exactly.

| Step | Time | Can we rewrite it? |
|---|---|---|
| Program start to window | 1.04 s | **Yes.** All of it is .NET, WPF and our code |
| Connect to WebView2 | 0.22 s | No, but it can overlap with the window |
| First tab's engine processes | 0.87 s | No, only start it earlier |
| Rules and page request | 0.08 s | Yes, but little to gain |
| Page drawn | 0.88 s | Mostly the engine's |

So about a third of the opening time is ours. The rest belongs to the engine.

## Every part, against its alternatives

Checked on 27 December 2026 at the projects' own pages, except where a row says otherwise.

### The engine

| Engine | Works on Windows as part of an app? | Who ships security fixes | Verdict |
|---|---|---|---|
| **WebView2** (now) | Yes | Microsoft, [automatically](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/evergreen-vs-fixed-version). It can share its files with Edge | **Keep** |
| [CEF](https://github.com/chromiumembedded/cef) | Yes. Also Chromium, so no faster page drawing is expected (inference) | **We would.** A branch gets broad fixes for [about 2 weeks after reaching stable](https://chromiumembedded.github.io/cef/branches_and_building), or about 8 weeks if extended | Only if Microsoft's limits block a feature we need |
| Electron | Yes, but it says it ["is not a web browser"](https://www.electronjs.org/docs/latest/tutorial/security) and is not meant for untrusted pages | We would | No |
| Our own Chromium | Yes | We would | No, see below |
| [Servo](https://github.com/servo/servo) (Rust) | It builds on Windows, but calls itself "a prototype web browser engine". No page we read describes a Windows sandbox | We would | No. Look again in a year |
| [Ladybird](https://ladybird.org/) | Not yet. The alpha is for macOS and Linux | Not applicable | No |
| Firefox's engine (Gecko) | Its [embedding library](https://firefox-source-docs.mozilla.org/mobile/android/geckoview/index.html) is for Android | Not applicable | No |
| [WebKit for Windows](https://docs.webkit.org/Ports/WindowsPort.html) | It builds a test browser. The page says nothing about embedding or support | We would | No |

**The engine stays.** It is the only one of these where someone else delivers security fixes to every user. The other Chromium options run the same drawing code and add that work to us.

### The window

| Window | For | Against | Verdict |
|---|---|---|---|
| **WPF, C#** (now) | Built, tested, accessible | Slow part of our opening time | Keep until the test below is read |
| **Rust or C++ on plain Windows** | No .NET to start | Controls and screen-reader support must be built by hand | **Passed the speed test**: `experiments/native-window` |
| WinUI 3 | Microsoft's newer kit | One [small outside test](https://github.com/askysh/benchbar/pull/70) found 23.6 to 73.5 MB idle against 16.5 MB for WPF | No reason to switch |
| Window drawn as a web page | Fastest to design | Microsoft's [performance advice](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance) is a native start screen; the address line would also share the page's technology | No |

### Everything else

| Part | Now | Better option | Verdict |
|---|---|---|---|
| Rules and approvals | Rust | None needed | Keep |
| Storage | SQLite | None needed at this size | Keep |
| Release build | Compiled at launch | Compiled ahead of time | **Changed**, gain not shown |
| Request check | C# in the window's thread | Fewer checks first, then Rust | Later |
| Extension and dashboard | Plain JavaScript | No framework to remove | Keep |

## What we could write ourselves

| Part | Worth it? | Why |
|---|---|---|
| **The window, in Rust or C++ instead of WPF** | **Best candidate. Try a small prototype first** | Removes the .NET and WPF start. Microsoft's own [getting-started sample](https://learn.microsoft.com/en-us/microsoft-edge/webview2/get-started/win32) hosts WebView2 in a C++ program |
| The request check | Later, with real websites | Every image and script crosses into our C# code today. A narrower check matters more than the language |
| Ad and tracker blocking | Later, yes | The matching can be our own Rust code. Blocked items are never downloaded or run |
| Tab sleeping and unloading | **Sleeping is written** | The decisions are ours; the engine does the work |
| Page drawing, scripts, network | **No** | This is the engine: very large, and it needs security fixes within days |

**How much could a native window save?** One outside [proof of concept](https://github.com/lezzi/wpfaot) compiles a modified WPF fully ahead of time. It reports 136 ms to start against 652 to 728 ms, on a much faster PC. It also loses features Ridge needs: accessibility is unfinished, and it has no stated licence. Normal WPF [cannot be trimmed](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities), which that kind of build requires. So the number shows what may be possible; it is not something to adopt.

**What a rewrite costs.** The window's security rules, screen-reader support and Session 2's new design would all have to be rebuilt and pass the Sandbox checks again.

**The test, approved and written:** a bare Rust window opens one Ridge page with the same rules (`experiments/native-window`). The `opening` benchmark times it beside Ridge before and after this round, and Edge. Continue only if it saves at least 0.4 s warm. It leaves out controls and screen-reader support, so its number is the best case.

**Our own Chromium** stays rejected. The [engine decision](windows-engine-decision.md) estimates $253 to $647 a month for the build computer alone, and it would run the same drawing code.

## Written in this round

All of it passed the Sandbox checks. The next section says what was gained.

| Change | Where |
|---|---|
| Release builds are compiled ahead of time | `Directory.Build.props` |
| The engine starts before the window is built | `ShellWindow.xaml.cs` |
| The window disappears at once on close, and cleanup follows | `ShellWindow.xaml.cs` |
| A tab left for 15 minutes goes to sleep, unless it plays sound | `TabSleep.cs`, `ShellWindow.xaml.cs` |
| Benchmark of ten pages, awake and then asleep | `bench.ps1`, scenario `sleeping` |

## What the measurements showed

[Run 14](live-results/2026-12-27-run14/) passed 48 of 48 live checks. [Run 15](live-results/2026-12-27-run15/README.md) timed the changes, eight rounds each.

| Change | Result |
|---|---|
| Ahead-of-time build and earlier engine start | **Not shown to help.** Page drawn 2.49 s against 2.66 s, but only 4 of 8 rounds were faster |
| Window disappears at once on close | **Helps.** 0.02 s against 0.48 s, in 8 of 8 rounds |
| Sleeping tabs | **Little real saving.** 306 to 299 MiB private with nine of ten asleep. Working set 815 to 391 MiB |
| Rust window | **Passes the 0.4 s test.** 0.70 s sooner in 8 of 8 rounds, 84 against 108 MiB. Best case: no controls or screen-reader support |

## Later, in this order

1. **Run the tab benchmark** (1, 2, 5, 10 and 20 tabs against Edge). It may change this order.
2. **Decide whether to rebuild the window in Rust.** The test supports it. The cost is controls, screen-reader support, the new design and all the security checks again.
3. **Unload tabs when memory is low.** Sleeping frees little, so this matters more. The model exists in `TabSet`. It first needs a reliable way to know a page holds typed text, so that nothing is lost.
4. **Test the page-name delay** on a PC with a network.
5. **More reasons to stay awake:** calls, camera, screen sharing, downloads. Needed before real websites, not before.
6. **A sleep setting**: the wait, sites that never sleep, a "sleep now" button and memory shown per tab.
7. **Check fewer requests**, after a security review.
8. **A permanent profile**, with Session 3's work. Faster repeat visits, but data stays on the computer.
9. **Ad and tracker blocking.**
10. **Optional start in the background.** Fast to open, but always uses memory. Off by default.

Items 5 to 9 matter only once real websites are allowed, which waits for the 0.11 security acceptance.
