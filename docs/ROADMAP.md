# Roadmap

Each step has an entry condition. Nothing below is promised by date. Security and correctness come before features.

## Now: finish 0.11

- Run `live-check.ps1 -Isolated` to the end as a standard user on a disposable Windows desktop. Record every row.
- Decide, in writing, how to treat a row that proves untestable (the external-protocol handler is the first candidate).
- Measure startup after 0.11's changes with the same milestones for Ridge and Edge; keep the change only if the numbers support it.
- Screen-reader pass and a DPI change.

## 0.12, only after a GO

- Native shell: an address field limited to a short allow list of fixture and documentation origins, with the origin line still drawn outside the content.
- Replace the private-handler workaround with a self-hosted `CoreWebView2Controller` (see [technical debt](TECHNICAL_DEBT.md)).
- Apply the [design system](design-system.md) to the native shell.
- Updates are automatic, published by the repository owner through GitHub Releases (owner's decisions, 2026-12-26). The WebView2 Runtime already updates itself. Ridge's own updater is a [draft design](update-design.md), not built, and on hold: it needs paid signing, and the owner is spending nothing for now.

## Later, each needing its own decision record

- General browsing in Ridge's window, with permission, download and certificate behaviour reviewed again.
- Workspaces and the reading list inside the native shell, sharing one validated data model with the companion.
- Password manager integration through platform credential services or established managers. Ridge will not build its own vault.
- Migration from Edge, excluding bookmarks, favourites and extensions, as a separate authorisation.
- Windows worker isolation, then Windows review.
- MCP: workspace-scoped permissions, revocation and audit history, tested in an isolated assistant session. No approval through MCP, no script execution, no access to sessions or credentials.
- Installer, signing and updates, following the [draft design](update-design.md).
