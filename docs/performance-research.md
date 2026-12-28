# Making Ridge faster and lighter

Research report, 27 December 2026. Nothing here is implemented unless it says so. "Measured" means a Ridge run on record. "Sourced" means a linked page says it. "Inference" is reasoning that still needs a test.

## The short answer

1. **Ridge uses the same engine as Edge.** Websites should render at about Edge's speed (inference, not measured). Ridge can win on opening, closing, idle tabs and leaving out extras. It cannot win by drawing pages better.
2. **Opening is the slowest part measured so far**, above all the first opening after a fresh start.
3. **For many tabs, the big saving is sleeping and then unloading idle tabs.** Edge, Chrome and Firefox all do a form of this. Ridge has the rules for it, tested but not connected to the window.
4. **Four changes come first:** a precompiled build, starting the engine earlier, a window that disappears at once on close, and tab sleeping.
5. **One Ridge-specific suspect:** the made-up names Ridge gives its own pages may add about 2 seconds on a PC with a network. It needs one test.

## What was measured

Windows Sandbox run 12, medians of five warm launches, one page each ([results](live-results/2026-12-27-run12/)).

| | Ridge | Edge |
|---|---|---|
| Window appears | 1.46 s | 1.36 s |
| Page drawn | 3.65 s | 3.62 s |
| Private memory | 108 MiB | 127 MiB |
| Working set | 333 MiB | 330 MiB |
| Processes | 7 | 7 |
| Close | 1.14 s | 0.67 s |

Where Ridge's opening time goes, from its own clock:

| Step | Run 12 | Runs 1 to 4 | Whose time |
|---|---|---|---|
| Program start to window | 1.04 s | 0.80 s | Ridge: .NET and WPF |
| Connect to WebView2 | 0.22 s | 0.17 s | WebView2 |
| Build the first tab | 0.87 s | 0.68 s | WebView2 starting its processes |
| Rules and page request | 0.08 s | 0.06 s | Ridge |
| Page drawn | 0.88 s | 0.44 s | Both |

- **First opening after a fresh start:** 46 s in run 12, of which 34 s was building the first tab. That was the test program, not the app. Edge's first opening in that run took 60 s. Earlier runs recorded 9 to 21 s to ready.
- **Limits:** the Sandbox has no graphics card (vGPU is off), 4 GB of memory and a mechanical disk under it, so drawing is slower than on the real PC. Five launches are too few to call a small difference real.
- **Not measured:** real websites, scrolling, tab switching time, more than one page, and any browser other than Edge.

## Why browsers are slow or heavy

| Cause | What the sources say | Ridge today |
|---|---|---|
| Many processes | Separate processes give stability and security "at the cost of some memory overhead for each process" ([Chromium][proc]) | Same engine, same cost |
| Cold start | WebView2 must start its processes and disk caches. Microsoft says to avoid slow drives for its data ([WebView2 performance][perf]) | New data folder on every launch, by design |
| Virus scanning | Deep scanning of the runtime and its data slows startup ([Microsoft][sec]) | Not checked. An exclusion weakens protection, so it is not proposed |
| Compiling at launch | Precompiled code reduces work at startup, but makes files two to three times larger ([.NET][r2r]) | Not precompiled |
| Idle tabs | Edge now sleeps tabs after 15 minutes, before that 2 hours ([Edge, December 2026][edge26]) | Tabs start only when selected. No sleeping yet |
| Edge looks faster than it is | Startup boost keeps core Edge processes running in the background; opening was 29 to 41% faster ([Edge][edge21]) | Nothing in the background |
| Host checks on requests | Intercepting requests adds a second hop between processes, "potentially much slower" (WebView2 team, [issue 2381][i2381]). No measured cost was found | Every request is checked by Ridge |

## The suspect in Ridge's own pages

Ridge names its built-in pages `alpha.ridge.invalid` and so on. [Issue 2381][i2381] reports the engine trying to look such names up and waiting about 2 s. One user measured 2.0 s with `.local` and `.test`, and 11 to 79 ms with `.localhost`. That user expects `.invalid` to be slow too but did not measure it. Microsoft's [own page][vhost] warns only about `.local`.

- Our Sandbox runs do not show a 2 s wait, but they have no network, which may hide it.
- It would affect Ridge's built-in pages, such as a new-tab page. It would not affect real websites.
- **Do not simply switch to `.localhost`.** Those names point at this computer, so a page Ridge failed to intercept could reach a local program. An `.invalid` name cannot. Test first, then review it as a security change.

## Recommended changes

### First: small and low risk

| Change | Expected effect | Risk |
|---|---|---|
| 1. Precompiled build (ReadyToRun) | Aimed at the 1.04 s before the window. Our estimate is 0.05 to 0.2 s, more when cold. One small [outside test][zenn] showed no clear gain | Larger files; may read more from disk |
| 2. Start the engine before the window is built | Up to about 0.2 s | Low |
| 3. Hide the window at once on close, clean up behind it | Closing feels instant. The work still takes about 1.1 s | The cleanup must still finish and still be checked |
| 4. Test the page-name delay with a network | 0 or about 2 s on built-in pages | None to test |

### Next: many tabs

| Change | Expected effect | Risk |
|---|---|---|
| 5. Start tabs only when selected | **Done**, 0.11. Seven processes with one page, against eight with two | None seen in run 12 |
| 6. Sleep idle tabs after about 15 minutes | Edge measured 16% less memory (2021), and 138 MB less on its heaviest devices (2026) | A sleeping page stops updating |
| 7. Unload the least recently used tabs when memory runs low | The largest saving, since the page is gone. Firefox does this in the same order ([Mozilla][ff]) | The page reloads, and unsaved text would be lost |
| 8. Show each tab's memory and a "sleep now" button | Lets a person see and control it | Low |

Tabs that must never be slept or unloaded: the one on screen, and any with sound, a call, camera or screen capture, a download, or typed text not yet sent. Pinned tabs go last. The [Edge][sleepfaq] and Firefox lists cover most of these.

Microsoft offers two ways to rest a tab, and advises against mixing them ([suspend][suspend], [low memory mode][memlevel]). **Use suspend.** The low memory mode can push memory out to disk, which is slow on a mechanical disk. It would also make the memory number look better than it feels.

### Later: when real websites are allowed

| Change | Why | Needs |
|---|---|---|
| 9. Check fewer requests | Today every image and script passes through Ridge. Checking page moves and only the risky kinds should cost less | A security review: today's rule is also what blocks everything |
| 10. Keep a permanent profile | Reuses the cache, so repeat visits and launches do less work | Session 3's profiles, and 0.11 accepted |
| 11. Block trackers and heavy ads | Less to download and run. With ten real sites on Windows, Brave used 943 MB against Edge at 1,837 ([test][bench1]). With simple local pages the two were level, 489 and 504 MiB ([test][bench2]). Blocking may explain that (inference; neither test gives a reason) | A choice about which lists to trust |
| 12. Optional background start | The same idea as Edge's startup boost | It uses memory all the time, so off by default |

## What not to do

- **Do not turn off site isolation** or force sites to share processes. It saves memory by removing the wall between websites.
- **Do not turn off the graphics card.** Microsoft says not to, except when troubleshooting.
- **Do not turn off SmartScreen**, even though one user says it removes the 2 s wait.
- **Do not rely on hidden engine flags.** Microsoft says apps in production should not use them ([flags][flags]).
- **Do not force memory out to disk** to make the numbers look good.
- **Do not build our own Chromium for speed.** It is the same engine, and Ridge would then own every security fix ([engine decision](windows-engine-decision.md)).

## How each change is judged

One change at a time, against the build before it, at least five runs each and ten for the final comparison. Keep it only if the medians separate and no security row changes. Results that go the wrong way are recorded too.

Targets proposed for discussion, not promises:

| | Now | Target |
|---|---|---|
| Warm opening, Sandbox | 3.65 s | Under 3.0 s |
| Close, as felt | 1.14 s | Under 0.2 s |
| Private memory, 20 tabs, most asleep | Not measured | At least 25% under Edge with its default settings |
| Returning to a sleeping tab | Not measured | Under 0.3 s |

The benchmark for 1, 2, 5, 10 and 20 tabs is written and runs next. Its numbers may change this order.

## Things to decide together

1. **Speed or memory first?** Recommended: the four small changes, then tab sleeping.
2. **How soon should tabs sleep?** Recommended: 15 minutes, as Edge does, and adjustable.
3. **May Ridge unload tabs by itself?** Recommended: only when memory is low, never one with typed text.
4. **Should Ridge keep a permanent profile?** It is faster, and it leaves data on the computer.
5. **Built-in blocking of ads and trackers?** Probably the change people would notice most on real websites.
6. **The disk.** A mechanical disk is a likely cause of the long first openings. An SSD may do more than any code change here. No spending is assumed.

## Sources that could not be used

The Firefox developer page on tab unloading was missing, and Chromium's 2020 article on tab throttling loaded without its text. No current, complete list of the tabs Chrome protects was found. Published memory tests disagree because they count different things: Chrome with ten tabs was 1,876 MB in [one][bench1] and 6,125 MB in the sample log of [another][bench3].

[perf]: https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/performance
[proc]: https://chromium.googlesource.com/chromium/src/+/main/docs/process_model_and_site_isolation.md
[sec]: https://learn.microsoft.com/en-us/deployedge/webview2-security-tools
[r2r]: https://learn.microsoft.com/en-us/dotnet/core/deploying/ready-to-run
[edge26]: https://blogs.windows.com/msedgedev/2026/12/16/edge-makes-the-most-of-your-memory-with-improved-sleeping-tabs/
[edge21]: https://blogs.windows.com/msedgedev/2021/03/04/edge-89-performance/
[i2381]: https://github.com/MicrosoftEdge/WebView2Feedback/issues/2381
[vhost]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.setvirtualhostnametofoldermapping
[zenn]: https://zenn.dev/suusanex/articles/f642d91df412c9?locale=en
[ff]: https://hacks.mozilla.org/2021/10/tab-unloading-in-firefox-93/
[sleepfaq]: https://techcommunity.microsoft.com/t5/articles/sleeping-tabs-faq/m-p/1705434
[suspend]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.trysuspendasync
[memlevel]: https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.memoryusagetargetlevel
[flags]: https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/webview-features-flags
[bench1]: https://computingforgeeks.com/best-web-browsers-for-windows-and-linux/
[bench2]: https://blog.gridinsoft.com/fastest-browser-8gb-windows/
[bench3]: https://gadgetisimo.ro/en/windows-browser-ram-benchmark-2026/
