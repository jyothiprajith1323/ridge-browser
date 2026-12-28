# Native prototype (0.11)

A developer prototype of the [specification](native-prototype-v011.md): the Ridge window (WPF) with four local pages of two sites in WebView2. To only open it, see [run on Windows](run-on-windows.md). It is **not a browser** and is not released. It ran first on 2026-12-20, on the owner's own Windows 11 laptop as a standard user, which is **not** the isolated desktop the specification asks for. On 2026-12-26 it ran in [Windows Sandbox](windows-sandbox.md), a disposable desktop, in seven sessions (runs 1 to 7, `docs/live-results/`). It is **not accepted**.

## Run it

On a Windows test desktop, as a **standard user** (not administrator), with the .NET 10 SDK and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 157 or later. From a checkout on a Windows drive:

```powershell
cd apps\native-shell
dotnet restore src\Ridge.Shell --locked-mode
dotnet build src\Ridge.Shell -c Release --no-restore -m:2
.\src\Ridge.Shell\bin\Release\net10.0-windows\Ridge.Shell.exe
```

It has no command-line options. Keys are in [keyboard shortcuts](keyboard-shortcuts.md). Exit codes: 10 elevated or unusual integrity, 11 runtime missing or too old, 12 data folder refused, 13 engine failed to start.

## Verify it

```powershell
pwsh -File apps\native-shell\scripts\live-check.ps1
```

Runs the preflight, the event harness with hostile pages, killed-host and two-instance cleanup, and five measured runs each of the prototype and an InPrivate Edge on an empty profile. Add `-Isolated` on a disposable desktop to include the harness rows that could touch other things on the machine. It writes `live-results\`. Exit 1 means a check failed, 2 blocked, 3 incomplete (event rows not run; returned since 0.11, before which an incomplete run exited 0). It exited 0, with every row run, for the first time in run 14. The 2026-12-20 run used cross-built binaries and separate scripts, because that laptop has no .NET SDK.

## How it works

- `src/Ridge.Shell.Policy`: what may load, when content may be shown, the runtime floor and which folders may be deleted. No Windows dependency; unit tested on Linux and Windows.
- `src/Ridge.Shell`: startup checks, then the window. Elevation is checked before anything is written. `WebEngine.cs` owns the pages: one WebView2 for each opened tab, a new one for another site or after a crash. It alone shows a page, and only when the chrome wants it, every rule is applied and the content gate allows it.
- `src/Ridge.Experience` and `src/Ridge.Presentation`: tabs, commands and settings, and how they are drawn. They reach the pages only through `IEngine`.
- `src/Ridge.Preflight`: reports what a session offers. `live/Ridge.Shell.Live`: the harness, a separate program.
- Data: `%TEMP%\ridge-native-shell\session-<random>`, locked while in use, removed on close or at the next start. A folder is deleted only if it has Ridge's marker, is unlocked, is owned by the person and holds no link.

**One difference from the specification:** pages are not mapped with a virtual host folder. Every request is intercepted and answered only for the tab's two exact addresses, so there is no mapped directory and one rule covers every request. WebView2 does raise the interception for `.invalid` hosts (observed). Interception does **not** see WebSockets, so the host also adds `connect-src 'none'` to every page it serves.

## Security matrix

"Unit" is a passing test of the decision, in CI. "Owner's desktop" is an observed result on 2026-12-20 (Windows 11 build 22631, WebView2 159.0.4402.72, standard user, **not isolated**). The hostile-page harness ended at 27 passed, 0 failed, **6 event rows not run** (exit 3, incomplete). That is not its first result: it took the two product fixes below and three harness fixes (first-load events were lost, rows now count only their own tab, and a fullscreen request the engine rejects is reported as not tested rather than failed).

"Windows Sandbox" is the isolated result on 2026-12-26 and 27: a throwaway standard user, networking off, WebView2 159.0.4402.78. PASS there means it passed in runs 1, 2, 4, 6, 7, 12 and 13, the runs whose event harness started, unless the cell names runs. The harness ended at:

| Run | Commit | Passed | Failed | Event rows not run |
|---|---|---|---|---|
| [1](live-results/2026-12-26/) | `16040c9` | 31 | 1: client certificate | 2 |
| [2](live-results/2026-12-26-run2/) | `cfb263a` | 32 | 0 | 2 |
| [3](live-results/2026-12-26-run3/) | `cfb263a` | 0 | 1: the shell did not start within the harness's 30 s limit | 0 |
| [4](live-results/2026-12-26-run4/) | `7e61229` | 32 | 0 | 2 |
| [5](live-results/2026-12-26-run5/) | `7e61229` | accessibility trace only | | |
| [6](live-results/2026-12-26-run6/) | `e0d2d35` | 34 | 0 | 2 |
| [7](live-results/2026-12-26-run7/) | `f1363fd` | 37 | 1: maximised, the status line was off the screen | 2 |
| [12](live-results/2026-12-27-run12/) | `698a1a7` | 43 | 0 | 1: client certificate |
| [13](live-results/2026-12-27-run13/) | `2e3f535` | **44** | **0** | **0** |
| [14](live-results/2026-12-27-run14/) | `223729d` | 48 | 0 | 0 |

Runs 8 to 11 were blocked before Ridge opened ([windows sandbox](windows-sandbox.md#blocked-runs-8-to-10)).

| Row | Handling | Unit | Owner's desktop | Windows Sandbox |
|---|---|---|---|---|
| Elevated or unusual integrity | Refuse before any data | standard users only | Not applicable; refusal observed on the elevated CI runner | Not applicable; run only as a standard user |
| Navigation, other tab | Cancel | exact destinations only | **PASS** | **PASS** |
| Frame navigation | Cancel all | none | **PASS** | **PASS** |
| Other resources | 403 | exact destinations only | **PASS** | **PASS** |
| Script-opened connections (fetch, WebSocket) | `connect-src 'none'` on served pages | none | **PASS**, no connection arrived (WebSocket failed before the fix) | **PASS**, 0 connections |
| Popup | Handled, nothing opened | none | **PASS** | **PASS** |
| Permission | Deny, not saved | none | **PASS** (geolocation) | **PASS** |
| Certificate error | Cancel | none | **PASS** | **PASS** |
| Basic authentication | Cancel | none | **PASS** | **PASS** |
| Script dialog | Dismiss | none | **PASS** | **PASS** |
| Window close | Window stays | none | **PASS** (failed before the fix) | **PASS** |
| Fullscreen | Window unchanged | none | Window unchanged **PASS**; handler **BLOCKED**, the engine rejected the request itself | Window unchanged **PASS**; handler **PASS** in runs 12 and 13, reached by a real click; not reached before |
| Host objects, web messages | Off | none | **PASS** | **PASS** |
| Origin line and hidden content | From `Source` only | content gate, stale completion, failed process | **PASS** | **PASS** |
| Process failure | Hide, no reload | a failed process stays hidden | **PASS** for a renderer; browser process failure not tried | **PASS** for a renderer; browser process failure not tried |
| Renderer integrity | No switches added | none | **PASS**, renderers below the host | **PASS**, renderers at 0x0000 |
| Data cleanup | As above | nine session cases, junction on Windows | **PASS**: close, killed host then next start, two instances | **PASS**: close; killed host then next start, and two instances, in runs 1 to 4 |
| External protocol | Cancel | exact destinations only (navigation layer) | **BLOCKED**, not run: could open another application | Navigation layer **PASS**; handler **PASS** in runs 2, 4, 6, 7, 12 and 13 (`ExternalScheme`), not tested in run 1 |
| Download | Cancel | none | **BLOCKED**, not run: could write to the Downloads folder | **PASS** |
| Save As | Cancel | none | **BLOCKED**, not run: could open a file picker | **PASS** |
| Screen capture | Cancel | none | **BLOCKED**, not run: could show a picker of windows | **PASS** |
| Client certificate | Cancel | none | **BLOCKED**, not run: could offer a real certificate | Handler **PASS** in run 13: the request was seen and cancelled, and 0 certificates were sent. That run trusts a one-day server certificate inside the disposable Sandbox only. Before it the engine refused the server first, so the handler did not run |
| SmartScreen | Left on | none | Setting read back; **blocking itself has no test** | **NOT TESTED** |
| DPI, keyboard, screen reader | | none | 125% only; Ctrl+1, Ctrl+2, Ctrl+Tab **PASS** including from inside the page; accessibility names exposed; changing DPI **BLOCKED**; screen reader not tried | **NOT TESTED** by the harness; see the [acceptance matrix](ACCEPTANCE_MATRIX.md) |
| Window within the screen | Starts and maximises inside the free area | none | Not tried | Start **PASS**. Maximised **FAIL** in run 7 (it covered the taskbar), fixed in `56b97e1`, **PASS** in runs 12 and 13 |
| Refusals announced | Live-region event, at most one every 3 s | wording, single report, no loop | Not tried | Event raised **PASS** in runs 6, 7, 12 and 13; speech not checked by ear |

## Found by the first live run, and fixed

- **A page could close the whole window.** The SDK's WPF control answers `window.close()` by disposing itself and closing its parent window. The host now removes that handler, which is private, by name, and refuses to start if it is not there. An SDK update can break this; it fails closed.
- **A page without its own content policy could open a WebSocket.** Request interception never saw it. The packaged pages' own policy blocked it, but the host did not.
- The harness lost first-load events, hung when the shell could not start, and then left two throwaway certificate key files in the user's key folder, which were removed. A harness that exits normally leaves none.

## Changed after the first live run

From an independent review on 2026-12-24. Built on Linux and in CI with 15 of 15 unit cases at the time; 19 are listed at `06381db`. It was all in the builds run in Windows Sandbox on 2026-12-26; each point says what that showed.

- **No network path in the application.** A request the tab may load but the host does not serve used to go to the network; only the harness's loopback servers needed that. `Serving.Decide` now refuses it unless the harness, never the application, asks for loopback pass-through.
- **The window.close() fix is checked, not assumed.** After removing the control's private handler, the engine's listener list is read back. The start stops unless exactly one listener went and none from the WPF assembly remains (a wrapper or capturing lambda lives there too), or if either private name is gone. The shell started with this check in place and the window-close row passed in the Sandbox. Its refusal path has not been seen in a window.
- **The runtime floor is checked against the runtime that loaded**, not only the one installed. Only an accepted runtime (159) has been seen, not a refusal.
- **Views follow their gate without reading the engine object**, so a view is hidden even after its engine has gone. A failed renderer hid its tab; a lost browser process has not been tried.
- **The external-protocol handler gets its own case.** From a page, the navigation rule refuses `ms-settings:` before the engine asks about the scheme, so the handler never ran. In isolated runs the harness adds a tab whose page has an outside scheme: that navigation may start, so only the handler can stop the launch. Run 1 used `mailto:` and saw no event. Since run 2 it is `ms-settings:`, and the handler cancelled the launch in runs 2, 4, 6 and 7.
- **Startup, no gain shown** (runs 1 to 4, [acceptance matrix](ACCEPTANCE_MATRIX.md)): the engine is created from the window's constructor instead of after it loads, and the second tab's engine waits, up to 5 s, for the first tab to be shown. Every view still gets all its rules before it loads anything.
- `live-check.ps1` records the same two milestones for Ridge and Edge (a window exists; the fixture's colour is drawn), the time to close and free memory at the start of each run, and writes a median, minimum and maximum summary. `-BaselineExe` measures a second build of the prototype in the same rotation, for before-and-after comparisons.

WebRTC traffic passes through neither request interception nor `connect-src`. What prevents it is that the packaged pages run no script (`default-src 'none'`). The runtime floor (157) is a compatibility choice, not a security one.

The client-certificate event can be reached: run 13 saw it and cancelled it. The owner allowed a throwaway server certificate to be trusted inside the disposable Sandbox. No host trust store was changed, and the application has no such option.

## Measurements

The isolated medians are in the [acceptance matrix](ACCEPTANCE_MATRIX.md) and must not be compared with the ones below.

Owner's laptop, not isolated: 4 logical processors, 15.9 GB RAM with 2.5 to 3.4 GB free, mechanical disk, other applications running. Five interleaved runs each, Ridge first each time; medians, with the range. Ridge 0.11 (self-contained win-x64, two tabs) against Edge 159.0.4402.55 InPrivate on a new throwaway profile with the same two pages as local files.

| | Ridge | Edge |
|---|---|---|
| Startup | 6.7 s (6.0 to 10.2) | 2.8 s (2.2 to 4.8) |
| Working set, all processes | 437 MB | 437 MB |
| Private memory, all processes | 176 MB | 191 MB |
| Idle CPU, one core, 20 s window | 0.16 % (0.08 to 0.23) | 1.01 % (0.93 to 1.24) |
| Processes | 8 | 9 |

- **No memory advantage is shown.** An earlier set sampled about ten seconds sooner measured Edge at 13 processes, 590 MB working set and 282 MB private, with Ridge unchanged. Edge sheds processes as it settles.
- Startup is not like for like: Ridge is timed until its origin line reads as validated, Edge until a window title appears. Ridge is slower either way. Across three sets it ranged from 4.9 to 10.2 s.
- Summed working sets count shared pages more than once.
- Ridge readiness was read through accessibility, which reaches into the page. Five further Ridge-only runs using a pixel check instead gave the same memory (173 MB private, 431 MB working set, medians) and a startup of 6.0 to 9.6 s (median 7.9) with 2.1 to 2.3 GB free.

## Recommendation for 0.12: no-go

Do not extend the prototype until the blocked rows have run on a disposable desktop, `live-check.ps1` has completed, and someone has decided how to treat any row that proves untestable. Slow startup should be understood first.

Where those conditions stand after the isolated runs. The no-go is unchanged.

- External protocol, download, Save As and screen capture passed in isolation. The fullscreen handler has run since run 12 and the client-certificate handler in run 13. A changed DPI has not been tried.
- `live-check.ps1` exited 0 in run 14, with every row run.
- The client-certificate row is settled: it ran and passed in run 13.
- Startup: warm launch medians were 2.46 to 2.81 s in the Sandbox, slower than Edge in every run. The first start in a fresh Sandbox is much slower ([technical debt](TECHNICAL_DEBT.md), item 24).

![Alpha tab](screenshots/native-tab-alpha.png)
![Beta tab](screenshots/native-tab-beta.png)
![After the outside link was refused](screenshots/native-refused-link.png)
