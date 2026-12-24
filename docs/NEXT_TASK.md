# Next task

On a disposable Windows 11 desktop with no real accounts, as a standard user, with the .NET 10 SDK and the WebView2 Runtime 157 or later already installed:

```powershell
git clone <this repository> ridge-browser
cd ridge-browser\apps\native-shell
pwsh -File scripts\live-check.ps1 -Isolated
```

It writes `live-results\` (events, measurements, `summary.csv`, screenshots). Exit 0 is complete, 1 is a failure, 2 is blocked, 3 is incomplete. Record each row in [native shell](native-shell.md), then:

1. Decide how to treat a row that proves untestable. The external-protocol handler is the first candidate: the navigation rule refuses the address before the engine asks.
2. Compare startup before and after 0.11's changes using `summary.csv`. Keep the reordering only if the medians support it.
3. A screen-reader pass and a DPI change.

On the owner's everyday desktop, only `live-check.ps1` without `-Isolated` is appropriate, and the result must say it was not isolated.

Keep it local: no general browsing, accounts, agent bridge, approval integration, signing or release. Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the MCP tool list unchanged.

Also open: a human check of the companion on real Windows and Wayland; Windows worker isolation; an installed-assistant MCP check in an isolated session.
