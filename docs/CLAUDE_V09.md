# Ridge 0.9 • Personal reading lists without additional permissions

Start from PR #6 at f71ccd9. Read CLAUDE.md, docs/NEXT_TASK.md, docs/architecture.md, docs/companion.md, docs/approval-decision.md, SECURITY.md and the actual extension and launcher. Work in IronKV. Preserve unrelated edits. Keep the synthetic developer preview and existing default browser unchanged.

## Record the choice before coding

Compare typed or pasted links, activeTab on user invocation, and the cost of starting a standalone Windows Chromium shell. Check current primary documentation including https://developer.chrome.com/docs/extensions/develop/concepts/activeTab and https://developer.chrome.com/docs/extensions/reference/api/tabs. Explain same-origin grant lifetime, sidebar action conflicts and update responsibility. Choose manual entry for this milestone. Preserve the independent Windows goal and record a concrete v0.10 feasibility checklist for build resources, security updates and distribution. No Chromium source build on this laptop.

## Ship one complete workflow

- Add a visible Add link action on New Tab and the side panel. Use ordinary user typing or paste into a labeled field. No programmatic clipboard access. Show the actual parsed hostname prominently beside a user-editable label and destination workspace. Provide clear Save and Cancel actions. A paste or save never navigates.
- Accept absolute HTTPS only using the platform URL parser. Reject credentials, controls, malformed or unsupported input. For this preview exclude query and fragment from storage, show precisely what will be saved before confirmation, and warn that paths may contain private information. Never log submitted values or include them in test artifacts. No remote metadata, favicons, previews, background checks or network search.
- Add local search, rename, move, deduplicate per workspace, remove and undo. Keep bundled pages distinct. Support keyboard use, narrow sidebar and 200% zoom. Preserve the existing Ridge visual style. Show empty, invalid, duplicate and failed-save states. Render user data as inert text with an unambiguous host even when labels are misleading.
- Revalidate stored destinations on open. Only explicit Open launches a new ordinary browser tab. It is unmanaged from creation. Never inspect, close, focus, track, reopen or restore it automatically. Remove link only removes metadata. Keep the existing bundled-page ownership rules. Do not expose a generic URL-opening message to web pages, workers or agents.
- Reuse the serialized persistence path. Preserve v0.8 notes, workspace selection and bundled tab state on upgrade. Bound record counts and lengths. Handle stale operations, corrupt entries, rapid edits from both views and quota failures without silent data loss. Store links only in the local extension profile. Explain that workspaces are organizational and data is unencrypted.
- Preserve exactly storage and sidePanel. No activeTab, tabs, hosts, new optional permissions, content scripts, external messaging, sync, telemetry or broader CSP. No browser import, real account or company data. Keep four MCP tools unchanged, Windows review off and GUI deny-only.

## Proof and delivery

Test with synthetic reserved example domains only. Keep sandbox enabled and block external traffic in the harness. Prove no outbound request on paste, save, search, startup or restore. Intercept explicit open in the isolated harness to verify the intended target, tab independence and no repeat after restart. Cover two profiles, two workspaces, stale tab IDs, concurrent views, service-worker restart, duplicate and malformed data, URL normalization, private suffix removal, markup-like input, undo, keyboard focus and permission guard. Never use a personal browser profile.

Reproduce the 1366×768 sidebar scrollbar. Identify browser versus extension overflow and fix what Ridge controls. Check 1920×1080, 200% zoom, contrast and accessible names. Capture actual Add link, saved list, search and narrow sidebar states with synthetic data. Report manual screen-reader, Windows UI, Wayland and physical input checks separately. Check Windows live-profile cleanup refusal with disposable data if available. Never weaken deletion safeguards.

Keep core, desktop, MCP, launcher, Node and real sandboxed companion regressions. Use at most two Cargo jobs. Add repeatable tests to CI. Update README, version, permission audit, security limitations, verification, screenshots and next task. Push scoped commits and open a stacked PR against feature/ridge-core-v0.8 while #6 is open. If merged, verify the integrated base first. Monitor CI and fix regressions. No force push, merge, release or deployment. Report exact demo steps, PR and run links, counts and limitations.
