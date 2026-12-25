# Standalone Chromium: feasibility for 0.10

An assessment, not a decision. Nothing was built. Sources were read on 19 December 2026. Figures without a source are marked as estimates or unknowns.

**Summary.** Building it is possible but not on this laptop. The hard part is not the first build; it is shipping security fixes forever. Do not start a fork until one person owns that and the trial below has real numbers.

## What upstream asks of a Windows build

From Chromium's [Windows build instructions](https://chromium.googlesource.com/chromium/src/+/main/docs/windows_build_instructions.md):

| Need | Upstream | This laptop |
|---|---|---|
| RAM | At least 8 GB, "more than 16GB is highly recommended"; 64 GB "is not excessive" for faster builds | 16 GB, about 7 GB visible inside WSL |
| Disk | At least 100 GB free on NTFS; an SSD preferred | Mechanical disk |
| Toolchain | Windows 10 or newer, Visual Studio 2026 | Not installed for this work |
| Source fetch | "over an hour on even a fast connection, and many hours on slower ones"; a full mirror is about 30 GB | Not attempted |

The laptop is excluded by decision and by the disk.

## Build infrastructure

| Option | What it means | Open questions |
|---|---|---|
| GitHub standard runners | 14 GB SSD, 6-hour job limit ([limits](https://docs.github.com/en/actions/reference/limits), [standard runners](https://docs.github.com/en/actions/reference/runners/github-hosted-runners)) | Too small a disk. Excluded |
| GitHub [larger runners](https://docs.github.com/en/actions/reference/runners/larger-runners) | Up to 64 cores, 256 GB RAM, 2 TB SSD; still 6 hours per job | Paid per minute (price not checked). Whether a clean release build fits in one job is unknown |
| A rented or owned build machine as a self-hosted runner | Keeps the checkout between builds; jobs may run 5 days | It must be patched and protected: it signs, or feeds signing |

Estimate, to be replaced by measurement: budget a machine with 32 or more cores, 64 GB or more RAM and 500 GB or more SSD, holding source, an incremental tree and one release output.

## Security updates: the deciding cost

- Chrome ships a new milestone every **two weeks** and then **weekly** security refreshes ([release cycle](https://chromium.googlesource.com/chromium/src/+/main/docs/process/release_cycle.md)).
- Extended stable moves every eight weeks, is offered to enterprises on Windows and Mac, and receives relevant fixes for embedders, but upstream says riskier security improvements may not be backported.
- The [security FAQ](https://chromium.googlesource.com/chromium/src/+/main/docs/security/faq.md) says upstream supports only the latest stable branch and that embedders are responsible for what they ship and how they compile it. Security bugs become public after their fixes land, so a late fork ships known holes.
- Ridge would therefore need: a watch on releases, a rebase and test of its patches within days, signed builds, and a working updater, with a named person and a backup. A target such as "stable security refresh shipped within 72 hours" should be agreed before any code.

The preview today avoids all of this by using a Chromium the person updates. Chrome for Testing, which the tests use, [does not update itself](https://chromium.googlesource.com/chromium/src/+/main/docs/security/faq.md) and is only for trusted content.

## Maintenance

- Keep patches few and in their own directories; the current extension code could ship as a built-in component instead of patching browser UI.
- Every rebase needs: build, Chromium's relevant test suites, Ridge's tests, and a manual pass on real Windows.
- Unknown until tried: how often patches to the side panel, new-tab page or branding conflict.

## Distribution

| Item | What is known | What to resolve |
|---|---|---|
| Signing | Outside the Microsoft Store, Authenticode signing is needed. [Microsoft's options](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/code-signing-options): Azure Artifact Signing about $9.99 a month (organisations in the USA, Canada, EU and UK; individuals only in the USA and Canada), or an OV certificate at $150–300 a year | Which the publisher is eligible for |
| SmartScreen | New files can warn until reputation builds, even when signed | Acceptable for a preview? |
| Store | MSIX submissions are signed by Microsoft for free | Whether a full browser is accepted was not checked |
| Updates | Chromium contains an [updater](https://chromium.googlesource.com/chromium/src/+/main/docs/updater/functional_spec.md). Inference: a fork would have to configure it and host and secure its own update service | Protocol, hosting, key custody, rollback |
| Google services | A fork needs its own [API keys](https://www.chromium.org/developers/how-tos/api-keys/), which may not be shared and may have little or no quota | Assume no Google sync or sign-in |
| Codecs | H.264, H.265 and AAC are [listed as limited to Google Chrome](https://www.chromium.org/audio-video/); enabling proprietary codecs is a build flag with licensing consequences | Ship without, or take licensing advice |
| Name and notices | Chromium's licence notices must ship; Ridge's own name and licence are still undecided | Legal review |

## Storage

Source mirror about 30 GB (upstream). At least 100 GB per working tree (upstream minimum). Estimate: 300–500 GB with an incremental tree, one release output and a second branch. Release artifacts and symbols also need retention; their size is unknown.

## Alternatives that carry less

| Alternative | Who patches the engine | Cost to Ridge |
|---|---|---|
| Keep the extension | The browser vendor | No standalone identity |
| A Windows shell on **WebView2 Evergreen** | Microsoft, [automatically](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/evergreen-vs-fixed-version) | Not Chromium-the-browser: Ridge must build tabs, address bar, permissions and downloads UI itself, and those are security surfaces. Windows only |
| Chromium Embedded Framework | Ridge, by shipping new CEF builds | Smaller than a fork, same update duty (not researched further) |
| A Chromium fork | **Ridge** | Everything above |

The architecture's goal of a standalone Windows browser stands. WebView2 is worth a paper comparison before committing to a fork, because it removes the largest recurring cost.

## Checklist for 0.10 (paper and one paid trial, no laptop build)

1. Name the person who ships security updates, and the backup. No name, no fork.
2. Agree the patch-time target and what happens when it is missed (withdraw downloads, warn users).
3. Choose a build host; write down its monthly cost from a current price list.
4. One trial build of an unmodified stable tag on that host: record fetch time, clean build time, incremental time after moving one milestone, disk use and cost.
5. Carry one trivial patch across two consecutive milestones and record the effort.
6. Confirm signing eligibility; produce one signed test installer.
7. Design the update path (server, keys, rollback) and test an update and a forced downgrade refusal.
8. Legal: licences, notices, name, codecs.
9. Compare a WebView2 shell against the same list.
10. Decide: fork, WebView2, or stay an extension. Stop if items 1, 2 or 7 have no answer.
