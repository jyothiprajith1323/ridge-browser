# Windows engine decision (0.10)

Status: recommendation recorded; **no owner is assigned**, and nothing here commits the maintainer to anything. Sources were read, and prices retrieved, on **19 December 2026**. "Sourced" means a linked document says it. "Estimate" and "unmeasured" mean what they say.

## Recommendation

1. **Build a small WebView2 developer prototype in 0.11** ([architecture](native-prototype-v011.md)), using the Evergreen runtime.
2. Keep the companion and the Linux headless workflow exactly as they are.
3. **Do not fork Chromium.** Reconsider only if a named person accepts patching within days and a paid build trial has been approved and measured.
4. **No public distribution of anything yet**, in any option.

| | Developer prototype | Public distribution |
|---|---|---|
| A. Chromium companion | **Go** (it exists) | **No-go**: unpacked extension in a browser the person supplies; no update or support story |
| B. WebView2 Evergreen shell | **Go**, with the stop conditions in the prototype document | **No-go** until owners, signing, an update channel, incident response and legal review exist |
| C. Chromium fork | **No-go** | **No-go** |

## The options

- **A. Companion.** An extension in the person's Chromium. Tabs, address bar, security indicators and updates are the browser's.
- **B. Native shell on [WebView2 Evergreen](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/evergreen-vs-fixed-version).** Ridge draws the window, tabs and address display; Microsoft's Edge-based runtime renders pages and is updated by Microsoft. It is **not** a Chromium build of ours and has no browser UI of its own.
- **C. Upstream Chromium fork.** Ridge ships the whole browser and every fix in it.

## Comparison

| Concern | A. Companion | B. WebView2 shell | C. Fork |
|---|---|---|---|
| Engine security updates | Browser vendor | Microsoft, automatic; applied when the app restarts | **Ridge** |
| Ridge's own security surface | Small: two permissions | Medium: trusted UI, navigation, permissions, downloads, host messaging | Very large |
| Maintenance | Low | Medium: test against a moving runtime | Continuous rebasing |
| Build infrastructure | None | Free standard CI runners for this public repository | Large paid or owned machine |
| RAM / CPU / disk to build | None | Ordinary .NET build; **unmeasured** | At least 8 GB RAM and 100 GB disk; 64 GB and 20+ cores are "not excessive" ([upstream](https://chromium.googlesource.com/chromium/src/+/main/docs/windows_build_instructions.md)) |
| RAM at run time | Measured: about 4–26 MiB PSS above clean Chromium ([companion](companion.md)) | **Unmeasured** | **Unmeasured** |
| Profile isolation | Separate user data directory | Separate [user data folder](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/user-data-folder), or profiles within one | Full control |
| Password manager | The browser's own | Autosave exists and is [off by default](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2settings.ispasswordautosaveenabled); Ridge would own the decision and the prompts | Chromium's code without Google sync by default; Ridge owns it |
| Extension compatibility | Native | Unpacked extensions [can be added](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2profile.addbrowserextensionasync); support for side panel, new-tab override or a store is **not established**. Assume the companion does not run | Native, minus store arrangements (not researched) |
| AI agent integration | None today, and the MCP adapter stays separate | Possible through [host messaging or DevTools protocol](https://learn.microsoft.com/en-us/microsoft-edge/webview2/how-to/chromium-devtools-protocol); each is a new trust boundary. **None in the prototype** | Deepest, and the largest boundary to defend |
| WSL / Linux headless | Works today | Windows only; the Rust broker and MCP stay as they are on Linux | Upstream supports Linux headless; a second build to maintain |
| Licence and distribution | Ridge's own licence undecided | SDK is under a [BSD-style licence](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.4402.50/License); the bootstrapper or offline installer [may be shipped with an app](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution); accepting the runtime licence terms [acknowledges diagnostic data collection](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/data-privacy); **full licence text not reviewed** | Chromium notices; codecs, API keys and names to resolve ([feasibility](standalone-feasibility.md)) |
| Long-term commercial fit | Poor: no product identity | Plausible for a Windows product; dependent on Microsoft | Only with a funded team |

## The ten feasibility items

| # | Item | A. Companion | B. WebView2 | C. Fork |
|---|---|---|---|---|
| 1 | Security-update owner and backup | Not needed for the engine; **unassigned** for the extension | **Unassigned**: host app, SDK, .NET | **Unassigned**: everything. Blocks C |
| 2 | Patch-time target | Browser's | Proposed, not agreed: host fix within 7 days; runtime applied within 24 hours of availability by prompting a restart. Blocks public B | Proposed, not agreed: 72 hours. Blocks C |
| 3 | Build host and cost | None | Standard runners, no charge for a public repository ([billing](https://docs.github.com/en/billing/concepts/product-billing/github-actions)) | Costed below |
| 4 | Trial build numbers | Not applicable | Obtained free by the 0.11 prototype | **Not run**: needs paid approval |
| 5 | Patch carried over two milestones | Not applicable | Not applicable; test against preview runtimes instead | **Not run** |
| 6 | Signing | Not applicable | Needed for distribution, not for the prototype | Needed |
| 7 | Update path, rollback, downgrade refusal | Browser's | Runtime: Microsoft. **Host updater not designed.** Blocks public B | Whole updater and server not designed. Blocks C |
| 8 | Legal | Ridge licence and name | Those, runtime terms, telemetry disclosure | Those, codecs, API keys, trademarks |
| 9 | WebView2 compared | Reference | This document | This document |
| 10 | Decision | Keep | **Prototype next** | Do not |

## Updates: the runtime is not the whole product

**Runtime (Microsoft's).** Sourced from [distribution](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution) unless noted:

- A new Evergreen runtime is downloaded automatically but used only after the app restarts. A long-running window keeps a version that may have known holes. The host must watch `NewBrowserVersionAvailable` and ask for a restart.
- The runtime is part of Windows 11 and on the "vast majority" of Windows 10 devices, **not all**. A missing runtime must be detected. The prototype refuses to start and says where to get it; it does not download anything.
- An old runtime is possible: administrators can [control or disable its updates](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/enterprise). The host must state a minimum version and refuse below it. It cannot force an update on a managed machine.
- Edge now ships a major release every two weeks; support covers roughly the last six weeks, or sixteen for the managed-only Extended Stable channel ([lifecycle](https://learn.microsoft.com/en-us/deployedge/microsoft-edge-support-lifecycle)). Updates for Windows 10 22H2 continue until at least October 2028.
- The **Fixed Version** runtime is rejected: it moves engine patching back to Ridge.

**Host application (Ridge's).** The shell, the WebView2 SDK and the .NET runtime do not update with the runtime. .NET 10, the current long-term release, is supported until 14 November 2028 and only when patched ([policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)). Before any public build: a signed updater, refusal to install an older version than the one present, a way to withdraw a release, and a written incident plan (who is told, how users are warned, how downloads stop). **None of this exists, and its owner is unassigned.**

**Configuration that can weaken the host.** For a normal (non-elevated) process, environment variables such as `WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS` and user or machine policy can change the engine's flags ([security guidance](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/security)). The prototype clears `WEBVIEW2_*` variables and reports the runtime it got. It cannot override machine policy.

## Cost of one Chromium build host

Azure `Standard_D32ds_v5`, Windows, East US, pay as you go: **32 vCPU, 128 GiB RAM, 1,200 GiB temporary SSD** ([size](https://learn.microsoft.com/en-us/azure/virtual-machines/sizes/general-purpose/ddsv5-series)). Prices are from the [Azure Retail Prices API](https://prices.azure.com/api/retail/prices), in **USD**, before tax:

| Item | Price |
|---|---|
| Virtual machine, per running hour | $3.28 |
| Persistent 1 TiB premium disk (P30) for the checkout, per month | $135.17 |
| 128 GiB premium OS disk (P10), per month | $19.71 |
| **Stopped (deallocated)**: no machine charge, [disks still bill](https://learn.microsoft.com/en-us/azure/virtual-machines/states-billing) | **$154.88 per month** |

The temporary SSD is lost on deallocation, so the checkout lives on the persistent disk. Monthly totals are **estimates**: the hours are assumptions, because no build has been timed.

| Assumed billable hours a month | Meaning | Total |
|---|---|---|
| 30 | A weekly release build only, about 7 hours each | $253 |
| 60 | Weekly releases plus patch rebasing | $352 |
| 150 | Active development | $647 |

Excluded: network egress, public IP, backups, signing, people. For comparison, a GitHub 32-core Windows larger runner is [$0.162 a minute](https://docs.github.com/en/billing/reference/actions-runner-pricing), about $583 for 60 hours, keeps no checkout and has a [6-hour job limit](https://docs.github.com/en/actions/reference/limits).

**Prototype B costs nothing in infrastructure.** Public distribution of B would add signing, about $9.99 a month or $150–300 a year, subject to [eligibility](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options).

## What would change this

- A required feature that WebView2 cannot do and a user needs: revisit C, with the owner and trial first.
- Runtime telemetry or terms that legal review rejects: B is out for distribution.
- No one to own host updates: B stays a prototype.
