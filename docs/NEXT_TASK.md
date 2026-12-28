# Next task

**0.11 is not accepted.** It ran in Windows Sandbox on 2026-12-26 (runs 1 to 7, `docs/live-results/`; route in [windows sandbox](windows-sandbox.md)). Settled there: the external-protocol handler cancels the launch (runs 2, 4, 6 and 7), and the black band in the first Alpha screenshot is gone (run 2). Runs 8 to 10 were [blocked](windows-sandbox.md#blocked-runs-8-to-10) in the WebView2 installer before Ridge opened.

Left, in order:

1. A full isolated `live-check.ps1` run of a build with `56b97e1`. It must confirm the maximised window (failed in run 7) and repeat the lifecycle rows and measurements, last run at `7e61229`. If the installer stalls again, read its minute samples for the cause.
2. Done on 2026-12-27: the client-certificate and fullscreen handlers both ran and passed in [run 13](live-results/2026-12-27-run13/).
3. Narrator by ear, with the [manual checks](manual-checks.md): the repeats the owner heard, and whether a refusal is spoken.
4. A changed display scale, on another disposable desktop; the Sandbox has no display settings.
5. The slow first start in a fresh Sandbox (20.9 s in run 1), mostly the engine's own first launch ([technical debt](TECHNICAL_DEBT.md), item 24).

Windows Sandbox stays enabled on the laptop; to rerun, build a new input with `prepare-input.sh` and open `ridge-live.wsb`. Or, on a disposable Windows 11 desktop with no real accounts, as a standard user, with the .NET 10 SDK and the WebView2 Runtime 157 or later already installed:

```powershell
git clone <this repository> ridge-browser
cd ridge-browser\apps\native-shell
pwsh -File scripts\live-check.ps1 -Isolated
```

It writes `live-results\` (events, measurements, `summary.csv`, screenshots). Exit 0 is complete, 1 is a failure, 2 is blocked, 3 is incomplete. Record each row in [native shell](native-shell.md).

The startup reordering was to be kept only if the medians supported it. Runs 1 to 4 compared it with `a5401cc` (`-BaselineExe`) and show no change either way ([acceptance matrix](ACCEPTANCE_MATRIX.md)). Keeping or reverting it is still to be decided.

On the owner's everyday desktop, only `live-check.ps1` without `-Isolated` is appropriate, and the result must say it was not isolated.

Keep it local: no general browsing, accounts, agent bridge, approval integration, signing or release. Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the tools of plain `ridge mcp` unchanged. On 2026-12-27 the owner chose to add tools behind `ridge mcp --workspace` ([plan](mcp-next-plan.md)); approval, sending and accounts stay out of them. The same day the owner asked for the large items too ([plan](mcp-large-plan.md)). They are built against pretend services, and constants keep every real website and account refused.

Also open: a human check of the companion on real Windows and Wayland; Windows worker isolation; an installed-assistant MCP check in an isolated session.
