# 0.11: native Windows prototype

Status: built and unit tested in 0.11, partly run live on a desktop that was not isolated, **not accepted**; see the [prototype notes](native-shell.md). The text below is the specification. It follows the [engine decision](windows-engine-decision.md) and is a developer prototype, never a release.

## Question it must answer

Can a Ridge-drawn window on Evergreen WebView2 keep web content away from the host, tell the person truthfully what they are looking at, and leave nothing behind?

## Not in scope

Real accounts, general browsing, an address box, reading-list import, the companion extension, the MCP or agent bridge, review or approval integration, an installer, signing, auto-update and distribution.

## Shape

- `apps/native-shell/`: C# with WPF on .NET 10, using the `Microsoft.Web.WebView2` package at a pinned version. .NET is a [supported environment](https://learn.microsoft.com/en-us/microsoft-edge/webview2/); Rust bindings are third-party and are not used here.
- The Rust crates and the companion are untouched and not linked.
- One window. Native controls: two tab buttons, an origin line, a status line, Close. Two WebView2 controls in one environment.
- Two pages from the app's own folder, mapped to two reserved `.invalid` host names, so no server and no network are needed.
- Keeps the Nothing-inspired look: dot wordmark, near-black, one red accent, monospace labels. Text must meet the companion's contrast checks.

## Trusted chrome and origin

The origin line is drawn by WPF, outside every web view. It comes only from the view's `Source` on `SourceChanged`, never from the title or a message from the page. It reads `LOCAL FIXTURE · <host>`. Anything that is not one of the two fixture origins reads `BLOCKED` and the view is hidden. The line is read-only.

## Profile

A new folder under the temporary directory for each launch, holding a marker file; passed as the [user data folder](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder). The default location and the person's Edge profile are never used. On exit: dispose the views, wait for `BrowserProcessExited`, delete the folder. At the next start, delete only folders that carry the marker and are not in use.

## Events: deny by default

| Event or setting | Behaviour |
|---|---|
| `NavigationStarting`, `FrameNavigationStarting` | Cancel anything but the two fixture origins |
| `NewWindowRequested` (popups) | Handled, nothing opened |
| `PermissionRequested` | Deny, not saved |
| `ServerCertificateErrorDetected` | Cancel, never "continue anyway" |
| `LaunchingExternalUriScheme` | Cancel |
| `DownloadStarting` | Cancel |
| `BasicAuthenticationRequested`, `ClientCertificateRequested` | Cancel |
| `ScriptDialogOpening` | Default dialogs off; dismissed |
| `ProcessFailed` | Native message; no automatic reload loop |
| Host objects, web messages | **Off.** There is no browser-to-host channel |
| Password autosave, general autofill, extensions, DevTools, context menus | Off |
| SmartScreen | Left at its default (on). It may send addresses to Microsoft; only fixture addresses exist |

The host adds no script to pages and does not call `ExecuteScript`, outside tests.

## Sandbox, privileges, environment

- Never pass `--no-sandbox` or any other switch that reduces isolation.
- Refuse to start elevated.
- Remove `WEBVIEW2_*` environment variables before creating the environment. Machine policy still applies and is reported, not overridden ([guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)).
- Show the runtime version. Refuse to start if it is missing or below the minimum recorded in the project; download nothing. On `NewBrowserVersionAvailable`, say that a restart is needed.

## Tests (Windows CI)

Unit tests for the origin rule and folder cleanup. An integration run on the standard Windows runner that asserts: each row of the table above with a hostile fixture; a self-signed loopback HTTPS origin, allowed only in the test build, to exercise the certificate row; renderer processes run at a lower integrity level than the host; no folder or process remains after a normal exit; a killed host leaves a folder that the next start removes; launch time, memory and idle CPU against Edge, five samples each.

**Unverified assumption:** that the runner has a runtime and a desktop session able to run these. Check this first.

## Stop conditions

Stop and report, without working around, if any of these happens:

1. Content can change or cover the origin line.
2. Any row of the event table cannot be enforced or tested.
3. The sandbox has to be weakened to run.
4. The temporary folder cannot be reliably removed.
5. It needs administrator rights, a paid service or a real account.
6. No one can be named to own host updates before any build leaves a developer machine (the prototype may finish; distribution may not start).

## Done when

The tests pass in CI, screenshots show both tabs and a blocked navigation, measurements are recorded next to the companion's, and a written go/no-go for 0.12 exists.
