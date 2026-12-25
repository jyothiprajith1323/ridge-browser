# Next task

**No disposable Windows desktop exists yet.** The prepared route is Windows Sandbox on the development laptop: see [windows sandbox](windows-sandbox.md) for the owner's approval step, the input builder (`scripts/sandbox/prepare-input.sh`, no SDK needed in the Sandbox) and the exact run. It also measures a build of `a5401cc` in the same rotation when one is supplied. The steps below are the same run on any other disposable desktop.

On a disposable Windows 11 desktop with no real accounts, as a standard user, with the .NET 10 SDK and the WebView2 Runtime 157 or later already installed:

```powershell
git clone <this repository> ridge-browser
cd ridge-browser\apps\native-shell
pwsh -File scripts\live-check.ps1 -Isolated
```

It writes `live-results\` (events, measurements, `summary.csv`, screenshots). Exit 0 is complete, 1 is a failure, 2 is blocked, 3 is incomplete. Record each row in [native shell](native-shell.md), then:

1. Decide how to treat any row that proves untestable. The external-protocol handler now has its own harness case; check that it records the scheme event.
2. Compare startup before and after 0.11's changes. Build commit `a5401cc` (before the reordering) in a second worktree, then run `live-check.ps1 -BaselineExe <that build>\Ridge.Shell.exe`, which rotates the current build, the old build and Edge under the same milestones. Keep the reordering only if the medians in `summary.csv` support it.
3. A screen-reader pass and a DPI change.

On the owner's everyday desktop, only `live-check.ps1` without `-Isolated` is appropriate, and the result must say it was not isolated.

Keep it local: no general browsing, accounts, agent bridge, approval integration, signing or release. Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the MCP tool list unchanged.

Also open: a human check of the companion on real Windows and Wayland; Windows worker isolation; an installed-assistant MCP check in an isolated session.
