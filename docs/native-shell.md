# Native prototype (0.11)

A developer prototype of the [specification](native-prototype-v011.md): a Ridge-drawn WPF window with two local pages in WebView2. It is **not a browser**, is not released and **has never been run**: it compiles and its rules pass unit tests, but no eligible Windows desktop has been available.

## Run it

On a Windows test desktop, as a **standard user** (not administrator), with the .NET 10 SDK and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) 157 or later. From a checkout on a Windows drive:

```powershell
cd apps\native-shell
dotnet restore src\Ridge.Shell --locked-mode
dotnet build src\Ridge.Shell -c Release --no-restore -m:2
.\src\Ridge.Shell\bin\Release\net10.0-windows\Ridge.Shell.exe
```

It has no command-line options. Keys: Ctrl+1, Ctrl+2 and Ctrl+Tab switch tabs, Alt+F4 closes. Exit codes: 10 elevated or unusual integrity, 11 runtime missing or too old, 12 data folder refused, 13 engine failed to start.

## Verify it

```powershell
pwsh -File apps\native-shell\scripts\live-check.ps1
```

Runs the preflight, the event harness with hostile pages, killed-host and two-instance cleanup, and five measured runs each of the prototype and an InPrivate Edge on an empty profile. It writes `live-results\`. Exit 2 means blocked. **The script has been parsed, never completed.** Leave the desktop alone while it runs, and review the screenshots by eye.

## How it works

- `src/Ridge.Shell.Policy`: what may load, when content may be shown, the runtime floor and which folders may be deleted. No Windows dependency; unit tested on Linux and Windows.
- `src/Ridge.Shell`: startup checks, then the window. Elevation is checked before anything is written.
- `src/Ridge.Preflight`: reports what a session offers. `live/Ridge.Shell.Live`: the harness, a separate program.
- Data: `%TEMP%\ridge-native-shell\session-<random>`, locked while in use, removed on close or at the next start. A folder is deleted only if it has Ridge's marker, is unlocked, is owned by the person and holds no link.

**One difference from the specification:** pages are not mapped with a virtual host folder. Every request is intercepted and answered only for the tab's two exact addresses, so there is no mapped directory and one rule covers every request. Whether WebView2 raises the interception for `.invalid` hosts is **unverified**.

## Security matrix

"Unit" is a passing test of the decision. "Live" is an observed WebView2 event. **No live result exists.**

| Row | Handling | Unit | Live |
|---|---|---|---|
| Elevated or unusual integrity | Refuse before any data | standard users only | Refusal **observed** on the elevated CI runner |
| Navigation, other tab, look-alike addresses | Cancel | exact destinations only | Not run |
| Frame navigation | Cancel all | none | Not run |
| Other resources | 403 | exact destinations only | Not run |
| Popup | Handled, nothing opened | none | Not run |
| Permission | Deny, not saved | none | Not run |
| Certificate error | Cancel | none | Not run |
| External protocol | Cancel | exact destinations only (navigation layer) | Not run |
| Download, Save As | Cancel | none | Test exists, not run |
| Basic authentication | Cancel | none | Not run |
| Client certificate | Cancel | none | Test exists, not run; may not be reachable, see below |
| Script dialog, window close, fullscreen | Dismiss, ignore, window unchanged | none | Not run |
| Screen capture | Cancel | none | Test exists, not run |
| Host objects, web messages | Off | none | Test exists, not run |
| Origin line and hidden content | From `Source` only | content gate, stale completion, failed process | Not run |
| Process failure | Hide, no reload | a failed process stays hidden | Not run |
| Data cleanup | As above | nine session cases, junction on Windows | Not run with a live engine |
| Sandbox, renderer integrity | No switches added | none | Not run |
| SmartScreen and settings | SmartScreen left on | none | Setting read back by test, not run; **blocking itself has no test** |
| DPI, keyboard, screen reader | | none | **No test** |

## Open question on one row

The specification says to stop if any event row cannot be enforced or tested. The harness has a loopback server that requires a client certificate, on a throwaway server certificate trusted nowhere. **It is not known** whether WebView2 then raises the client-certificate event or only the server-certificate error. If only the latter, the client-certificate row cannot be tested without changing a trust store, which is not allowed here, and that stop condition applies.

WebRTC traffic does not pass through request interception. What prevents it is that the packaged pages run no script (`default-src 'none'`). The runtime floor (157) is a compatibility choice, not a security one: Microsoft ships security updates only to the latest Stable release.

## Measurements

**None.** No launch time, memory or CPU figure exists for the prototype.

## Recommendation for 0.12: no-go

Do not extend the prototype until `live-check.ps1` has passed on a standard-user desktop, screenshots have been reviewed, and someone has decided how to treat any row the run shows to be untestable: accept them as reviewed code, or provide a disposable test machine where a test certificate may be trusted.
