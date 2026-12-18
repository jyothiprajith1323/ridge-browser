# 0.2 local verification

Linux x86-64 development container. These are local results, not a Windows release qualification.

| Check | Observed |
|---|---|
| Rust 1.100.1, debug and release | 15 checks in each mode, including 2 compile-fail examples, 8 policy integration tests, 4 stdio process tests and a deterministic deadline test |
| Static checks | rustfmt and Clippy with warnings denied |
| Official Python MCP SDK 1.29.0 | Negotiated 2025-11-25. Four tools, 32-slot limit, refusal at capacity, cancellation, retry and disconnect passed |
| Python launcher unit tests | Three tests for isolated path selection, invalid profile and missing binary |
| Playwright 1.62.0 and Debian Chromium Headless Shell 156.0.8078.129 | Sandbox enabled. Two fresh offline contexts, workspace separation, task and note persistence, shortcut search, export, restore, invalid URL, malformed backup and stale-tab conflict passed |
| Dashboard layout | Checked overflow at 375, 768, 1024 and 1920 CSS pixels. No page HTTP requests in the offline fixture |
| Graphical Chromium | Blocked by the runner's socket restrictions during display and process startup. No sandbox bypass used |

The Playwright Chromium download returned 403 in this environment. The working headless test supplied a Debian executable using --chromium. The standard Playwright download path is unverified here.

## Outstanding

- Native Windows, WSL integration on the target machine, interactive first launch, extension loading and signed packages.
- MCP interoperability in an installed coding assistant, beyond the independent Python SDK check.
- No production identity, password manager, account migration, request approval window, real external writes, managed enterprise deployment or independent security assessment.
- The upstream Chromium patch rehearsal and supported update channel are required before daily use. The preview does not ship an engine or update installed software.
