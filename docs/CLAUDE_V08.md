# Ridge 0.8 • Browser workspace preview and approval decision record

Start at PR #5 head fcdb0df. Read CLAUDE.md, docs/NEXT_TASK.md, docs/architecture.md, docs/review.md, docs/desktop.md, SECURITY.md and the actual launcher and dashboard. Preserve unrelated edits. Deliver two independent changes in separate commits. Keep this a synthetic developer preview.

## 1. Decide the approval boundary first

Write docs/approval-decision.md before UI work. Compare platform WebAuthn with Windows Hello, external security keys and a trusted display or secure desktop where supported. Cite primary sources, including https://www.w3.org/TR/webauthn-3/. Distinguish presence, verification, exact challenge binding, trustworthy display of the operation, user intent and resistance to same-user injection. Map what each actually establishes. Explain credential enrollment and replacement, relying party identity, challenge freshness, existing operation digest, one-time consumption, expiry and denial under substitution, cancellation or replay. Document remaining trust assumptions for desktop and terminal together.

Keep the graphical window deny-only. Restrict the existing terminal example to synthetic work and label its input weakness prominently. No live authenticator enrollment, approval controls, new MCP tools or access to reviewer IPC. Leave Windows review off. Review worker display environment inheritance, remove unnecessary display variables from the child where safe and add a regression test. Distinguish environment cleanup from sandboxing.

## 2. Build a usable browser workspace

Deliver a runnable optional Chromium companion in its own directory, using a dedicated disposable profile. Keep the permission-free dashboard available separately. This is an intermediate step toward docs/architecture.md. Preserve the standalone Windows goal. Do not build Chromium on the laptop or mislabel an extension as a standalone browser.

- Use the browser's actual tabs and navigation. Prefer a collapsible vertical side panel with workspace switcher, new tab, select, close and restore recently closed Ridge fixture tabs. Keep the native address bar and browser security indicators visible. Support back, forward and reload via native controls. No imitation origin indicator or arbitrary webpage iframe.
- Provide a polished Ridge new-tab surface with keyboard-first local search across fixture pages, workspace shortcuts and notes. Use graphite, off-white, restrained red, dot-matrix wordmark, crisp spacing, accessible names, visible focus and reduced motion. Include sensible narrow layouts. Never send search text externally. Show a clear preview label.
- Create two synthetic workspaces with bundled documentation and distinct notes. Restore workspace selection and fixture references on relaunch without duplicating tabs. Model workspace grouping separately from browser profile isolation. Exercise two disposable profiles and prove separation. Handle tab closure outside the panel, stale IDs, duplicate titles, rapid switching and interrupted startup.
- Limit management to Ridge-created fixture tabs in the intended window. Leave unrelated tabs untouched. No arbitrary URL entry in companion controls, external requests, history scraping, content scripts, cookies, credentials, broad host permissions, native messaging or production debug listener. Audit and justify every permission. Prefer fewer capabilities over expanding access. Never point at the user's existing browser profile or change browser defaults.
- Keep the headless CLI independent. Provide one documented safe launch command with a new disposable data directory and explicit cleanup limited to created fixtures. No always-on service.

## Evidence and delivery

- Use a sandboxed browser in a private virtual display. Test real tab operations, keyboard navigation, persistence, cross-profile separation, unmanaged tabs, URL changes to an unmanaged page, permission boundaries and offline behavior. Keep browser control confined to the isolated test harness. Include repeatable launcher and extension tests. Capture actual screenshots of the new tab, sidebar and two workspaces at 1366x768 and 1920x1080. Distinguish real graphical tests, headless runs and blocked platforms.
- Compare launch, idle CPU and process-tree memory against the same clean Chromium version with equivalent tabs. Record methodology and limitations. Use two Cargo jobs at most. Avoid parallel browser sessions under memory pressure.
- Keep Linux and Windows core and desktop guards, debug/release, strict Clippy, formatting, SDK and launcher regressions. Add companion tests to CI. Correct the stale README version and extension verification status. Document remaining accessibility, Windows isolation, Wayland and physical-input gaps. Update status and next task.
- Push scoped commits to feature/ridge-core-v0.8. Open a PR against feature/ridge-core-v0.7 while #5 is open. Recheck ancestry if merged. Monitor CI, fix regressions and return the demo command, screenshots, permissions list, counts, PR and CI links. No merging, releases, deployments or force pushes.
