# Running the live checks in Windows Sandbox

Status: **in use since 2026-12-26.** The owner enabled Windows Sandbox on the development laptop. Runs 1 to 7 opened Ridge (results in `docs/live-results/`, summary in [native shell](native-shell.md#security-matrix)); runs 8 to 10 were [blocked](#blocked-runs-8-to-10) before Ridge opened.

## Why the Sandbox

The live checks must run as a standard user on a disposable desktop with no real accounts. A read-only inventory of the development laptop before the Sandbox was enabled (Windows 11 Pro 23H2, 16 GB RAM with about 4 GB free in use, 2 cores and 4 threads, WSL2 running, WebView2 Runtime 159, no .NET SDK) found no existing disposable VM: Hyper-V, Windows Sandbox, VirtualBox and VMware were all off or absent.

| Option | Verdict |
|---|---|
| A. Existing disposable VM | None exists |
| B. Windows Sandbox | **Recommended.** Included with Pro; disposable on close; no download, account or persistent service; reversible by disabling the feature |
| C. Local Windows 11 evaluation VM | Not recommended: the evaluation download asks for a Microsoft account sign-in; Windows 11 needs a virtual TPM, which adds certificates to a host store; 64 GB disk and fixed RAM on a host with about 4 GB free |
| D. GitHub-hosted Windows runner | Not a substitute: the runner is elevated, runs Windows Server, and whether its session is interactive is not documented. It already runs the build and elevated-refusal jobs |

Sources: Microsoft's Windows Sandbox [overview](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/), [configuration](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-configure-using-wsb-file) and [install](https://learn.microsoft.com/en-us/windows/security/application-security/application-isolation/windows-sandbox/windows-sandbox-install) pages; WebView2 [distribution](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution).

## What runs

- [`ridge-live.wsb`](../apps/native-shell/scripts/sandbox/ridge-live.wsb): networking, vGPU, clipboard, audio, video and printers off; Protected Client on; 4096 MB; `C:\RidgeLive\input` mapped read-only and `C:\RidgeLive\results` writable.
- [`sandbox-run.ps1`](../apps/native-shell/scripts/sandbox/sandbox-run.ps1), the logon command. It refuses to run outside the Sandbox, records the preflight as the Sandbox account (expected BLOCKED), checks the WebView2 Runtime, creates a throwaway local user in Users only (random password held in memory), runs `live-check.ps1 -Isolated -BinDir` as that user, copies only the results out and leaves Ridge open as that user for the [manual checks](manual-checks.md). Closing the Sandbox discards the user. With `-Accessibility` (runs 5 to 7) it records accessibility events with Narrator off and on, then the event harness, without the lifecycle rows or measurements (the harness was added after run 5).
- [`prepare-input.sh`](../apps/native-shell/scripts/sandbox/prepare-input.sh), on Linux: exports one commit and publishes self-contained win-x64 builds of the preflight, the shell and the harness, without touching the checkout or its lock files. It records the commit, SDK and executable hashes in `SOURCE.txt`.
- [`ridge-bench.wsb`](../apps/native-shell/scripts/sandbox/ridge-bench.wsb) runs only [`bench.ps1`](../apps/native-shell/scripts/bench.ps1), the measurements against Edge with equal page counts, through `sandbox-run.ps1 -Bench`. Not run yet.
- `live-check.ps1 -BinDir` runs those prebuilt builds instead of building. Each measured Ridge row also records the app's own startup milestones (`startup_marks`, fixed names and milliseconds only).

## Steps for the owner

1. **Approve and enable** (done on the development laptop; elevated PowerShell, then reboot). First record the enabled features, so the change can be reversed exactly:
   ```powershell
   New-Item -ItemType Directory -Force C:\RidgeLive | Out-Null
   Get-WindowsOptionalFeature -Online | Where-Object State -eq Enabled | Select-Object -ExpandProperty FeatureName | Sort-Object | Set-Content C:\RidgeLive\features-before.txt
   Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All
   Restart-Computer
   ```
2. **Prepare the input** in WSL, for the 0.11 branch and, for the startup comparison, the baseline:
   ```sh
   apps/native-shell/scripts/sandbox/prepare-input.sh origin/feature/ridge-core-v0.11 /mnt/c/RidgeLive/input
   apps/native-shell/scripts/sandbox/prepare-input.sh a5401cc /tmp/ridge-baseline && cp -r /tmp/ridge-baseline/bin/Shell /mnt/c/RidgeLive/input/bin/Baseline
   ```
   Add by hand: the official portable PowerShell 7 zip (`PowerShell-*-win-x64.zip`) into `input\pwsh\`, and the official offline Evergreen installer into `input\webview2\` (the Sandbox image has had no WebView2 Runtime in any run). Create an empty `C:\RidgeLive\results`.
3. **Run**: close what you can (about 4 GB is free with WSL2 running; `wsl --shutdown` is optional and changes no setting, but it ends everything running in WSL, coding sessions included), then open `ridge-live.wsb`. When `results\run-*\exit-code.txt` appears, read the results and close the Sandbox, which discards everything inside it.
4. **Reverse** (elevated, then reboot): `Disable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM`, plus any other feature that appears in a comparison with `features-before.txt`. Never disable `VirtualMachinePlatform` or `Microsoft-Windows-Subsystem-Linux`: WSL2 needs them. Then delete `C:\RidgeLive`.

When `input\bin\Baseline` exists, `sandbox-run.ps1` passes it as `-BaselineExe`, so the old build, the current build and Edge are measured in one rotation.

## Answered by the first run (2026-12-26)

1. The Sandbox account's token is elevated (integrity 0x3000), so live-check runs as the throwaway user, whose token was not elevated (0x2000, `live-verification: eligible`).
2. A process started with `-Credential` gets a usable window on the Sandbox desktop (session 1, `WinSta0\Default`); the Secondary Logon service was stopped and starts on demand.
3. The Sandbox image has no WebView2 Runtime. The mapped offline Evergreen installer installed 159.0.4402.78 with networking off, in about six minutes.
4. Loopback works with networking off: the fetch and websocket rows ran and saw no connection from the page.
5. About 2.75 GB stayed free on the host during the measurements.

The whole run took about 45 minutes: six for WebView2, seven for unpacking and copying, and 32 for live-check, most of it the measurement rotation. While it measures, the Sandbox can look idle for minutes at a time (an earlier note that it had hung was wrong).

Sandbox timings (software rendering, the image's own Edge) are comparable only with each other in the same session, through the `-BaselineExe` rotation, not with the 2026-12-20 laptop numbers.

## Blocked: runs 8 to 10

All three stopped in the WebView2 offline installer, before Ridge opened, so they say nothing about Ridge. In runs 1 to 7 it finished in about 4 to 8 minutes. Their raw files are not in `docs/live-results/`.

| Run | State | What happened |
|---|---|---|
| 8 | BLOCKED | The installer ended after 37 minutes with exit -2147219196 (0x80040904) |
| 9 | BLOCKED | Stopped at the 12-minute limit added after run 8 |
| 10 | BLOCKED | Stopped at 12 minutes, with the installer's log kept |

**The cause is not established.** In run 10 the updater's log shows trivial steps 10 to 70 seconds apart, and setup had used 16 s of processor time. That suggests a starved machine rather than a deadlock; it is a hypothesis. The log's connection errors are what networking off produces. The other installer log in that folder is from the Sandbox image (Edge 100), older than the run, and is not evidence.

Since `06381db` the script copies the installer to the Sandbox's own disk, samples processor, disk and memory each minute, waits up to 20 minutes and keeps only logs written during the run.

**Run 11** (2026-12-27, build `56b97e1`) is BLOCKED too, and earlier: the Sandbox's window went away about ten minutes after it was opened, before the logon script wrote its first line. Windows logged no error, so whether it was closed by hand or ended by itself is not known. The host's one mechanical disk had up to 21 requests waiting while it started.

**Runs 12 and 13** (2026-12-27) completed. In run 13 the installer took about 20 minutes and copying the input to the Sandbox disk 31 more. The slow disk is the likely reason, not established.
