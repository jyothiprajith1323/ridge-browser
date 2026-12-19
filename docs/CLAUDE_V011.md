# Ridge 0.11 • Local Windows shell prototype

Base PR #8 at 5bc3bde. Inspect git status and preserve unrelated work. Keep the checkout in IronKV. Read CLAUDE.md, SECURITY.md, docs/NEXT_TASK.md, docs/windows-engine-decision.md and docs/native-prototype-v011.md. The latter defines the scope, event matrix and stop conditions. This handoff clarifies the runner constraint. No general browsing, new credentials, personal profiles, external services, installers, signing, release artifacts or deployment.

## First commit — measure Windows feasibility

GitHub documents hosted Windows VMs as administrators with UAC disabled. Microsoft recommends a standard-integrity WebView2 host. Check these sources and the actual environment.

- https://docs.github.com/en/actions/reference/runners/github-hosted-runners
- https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security

Add a bounded Windows preflight before UI work. Record the actual effective elevation and integrity, interactive desktop availability, SDK and installed Evergreen runtime versions without user identifiers. On an eligible standard-user session prove a real WPF window can load a local fixture, render, close and clean up. Report each check separately. Elevated CI must test refusal before profile creation. Never add a bypass flag, change UAC or machine policy, create accounts, install a runtime, register a self-hosted runner or publish binaries.

Keep Windows build and unit tests separate from the live integration result. If the hosted runner is unsuitable, report live tests BLOCKED and document the exact normal-user PowerShell command to run on an isolated Windows developer desktop with disposable data. An unavailable desktop is not proof the prototype requires admin. Continue independent build, unit and harness work. No claiming acceptance for skipped or simulated checks. If the application itself needs elevation or any specified safety stop occurs, stop the affected path, preserve evidence and report a no-go. No relaxed test-only production checks.

## Native implementation

- apps/native-shell/ only for app code. C# WPF, .NET 10, pinned Microsoft.Web.WebView2 and reproducible restore. Keep Rust, MCP, companion and approval paths independent. No Chromium source build. Two native tabs, two local fixture pages on distinct reserved .invalid hosts, one environment and a new private temporary profile per launch.
- Use graphite, off-white, a red accent, dot wordmark, visible focus and accessible native controls. Keep the origin and status outside the web content bounds. Derive the displayed origin only from the active WebView source. Hide unvalidated content on startup, navigation, switching, errors and stale callbacks. Test resize, DPI, keyboard, fullscreen requests and rapid switching. Never render a page title as the origin.
- Apply the entire event matrix before initial navigation. Validate exact fixture destinations, deny unrelated resource loads as well as top-level and frame navigation, restrict mapped directories to packaged fixtures and keep host objects and messaging off. Preserve sandbox, SmartScreen, certificate checks and normal user privileges. No debugging port. Keep test-only loopback exceptions out of the app build.
- Validate the effective user data folder before loading fixtures. Clean only app-created, inactive directories under a dedicated root. Refuse ambiguous ownership, reparse points, redirected paths or live locks. Dispose both views and wait for browser exit with a deadline. Test normal shutdown, crashes, simultaneous launches, unrelated folders and cleanup refusal. Never kill unrelated processes or touch personal Edge data.

## Evidence

Map every event to its test and observed result. Distinguish policy unit tests from real WebView2 events. Use isolated, synthetic fixtures. No automation of existing user windows. Keep the existing six jobs and add locked Windows build, tests, preflight and an explicit live result. Investigate any recurrence of the companion startup timeout with bounded diagnostic logs. Never retry away a failure.

Only on an eligible Windows desktop capture the two tabs and blocked state, verify renderer integrity and lifecycle, and measure five comparable runs with an isolated Edge baseline per spec. No fabricated screenshots, benchmarks or runtime claims. Keep sensitive paths and credentials out of logs. Record reproducible commands, limitations and a go/no-go for 0.12. Live verification is required for GO.

Use at most two local build jobs. Push scoped commits to feature/ridge-core-v0.11 and open a stacked PR targeting feature/ridge-core-v0.10 while #8 is open. If merged verify ancestry first. Monitor CI, fix regressions and return commit, PR, run links, evidence table and the next concrete action. Leave the PR draft if acceptance is blocked. No merge, purchases, distribution or release.
