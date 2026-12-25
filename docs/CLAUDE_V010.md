# Ridge 0.10 • Windows architecture decision and portable reading lists

Start at PR #7, 911201a. Work inside IronKV. Inspect the checkout first and preserve unrelated edits. Read CLAUDE.md, docs/NEXT_TASK.md, docs/architecture.md, docs/standalone-feasibility.md, docs/companion.md, docs/approval-decision.md and the existing code. Use at most two Cargo jobs.

## Decide the Windows direction

Write docs/windows-engine-decision.md. Reconcile each of the ten feasibility items against three options — current companion, native Ridge shell on Evergreen WebView2 and upstream Chromium fork. Give a separate go/no-go for a developer prototype and public distribution. Prefer a WebView2 prototype next if evidence supports it. Preserve the companion and Linux headless workflow. Do not assume the extension will run unchanged in WebView2.

- Cite current primary documentation and dated prices for one suitable Windows build host. Show currency, CPU, RAM, SSD size, billable hours, storage while stopped and monthly assumptions. Separate estimates from measurements. No paid services, builds from Chromium source, account changes, signing, releases or deployments.
- Distinguish runtime updates from host software updates. Cover missing or outdated runtime, managed machines, restart behavior, security patch targets, downgrade prevention, distribution terms and incident response. Mark owners as unassigned until confirmed. No promises on behalf of the maintainer.
- Specify a minimal v0.11 prototype with native trusted chrome, isolated temporary data directories, two local fixture tabs and a truthful origin display. Document navigation, permission prompts, certificate failures, external protocols, downloads, popups, browser-to-host communication, sandbox and crash cleanup. Define stop conditions. No real accounts, general browsing, agent bridge or approval integration.
- Start with https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution and https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder . Verify security recommendations against current Microsoft guidance. Do not infer runtime memory use from install size.

## Implement portable reading lists

Add accessible Export and Import controls to the existing companion, using local file selection and user-initiated saving with no new permissions. Export versioned JSON containing only approved reading-list fields and workspace mapping. Warn about plaintext and sensitive paths. Exclude notes, session details, tab IDs, profile paths, deleted entries and internal state. Keep the extension offline until explicit Open.

Treat imported JSON as untrusted. Enforce size limits before reading, validate schema and each value using the existing URL policy, reject unsupported versions, invalid fields and oversized inputs. Preview per-workspace changes, conflicts and duplicates. Require explicit confirmation for a merge. Never overwrite existing entries silently. Revalidate against current state on commit, serialize writes and leave existing data intact on failure or cancellation. Never navigate, fetch metadata or render markup from an import. No raw URLs in logs. No browser profile import.

Test a round trip across fresh disposable profiles, duplicate import, stale preview, invalid and oversized files, unsafe URLs, misleading labels, quota failure, cancellation, no network activity and unchanged notes and session state. Exercise the actual file controls with isolated browser tests. Capture clean screenshots at narrow width and 200% zoom.

## Investigate idle CPU

Repeat the 0.9 comparison with the same browser, eight comparable tabs, zero versus 40 entries, sidebar closed and open. Alternate run order, use at least five samples per condition, fixed settling and sampling intervals, and report spread, process-tree CPU, memory and timing. Inspect service worker wakeups, redraws and timers. Only change code for a demonstrated cause. If inconclusive, report it. Never call warm-cache results cold-start results.

## Release discipline

Keep exactly storage and sidePanel, four MCP tools, Windows review off and GUI deny-only. Use disposable synthetic data exclusively. Preserve core, desktop, launcher, SDK, Node, browser and Windows cleanup checks. Add regression coverage to CI. Update version, README, verification, permissions, security limitations and next task. Push scoped commits and open a stacked PR against feature/ridge-core-v0.9 while #7 is open. Verify ancestry if merged. Monitor CI and fix regressions. No merge, force push, release or deployment. Return evidence, links, demo steps, blockers and the recommended v0.11 decision.
