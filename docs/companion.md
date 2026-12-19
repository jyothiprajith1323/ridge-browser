# Workspace companion (0.9 synthetic preview)

An optional Chromium extension in [apps/companion](../apps/companion) that adds a vertical sidebar, two workspaces, a personal reading list and a local new-tab page. It is a step toward the workspace described in [architecture](architecture.md). **It is not a browser**, and it does not replace the standalone Windows goal. Use synthetic data only.

It is separate from the permission-free [dashboard](../apps/dashboard), from the broker and from the MCP adapter. Deleting `apps/companion` and `workers/*companion.py` removes it.

## Run it

You need Chromium or Chrome for Testing 116 or later. `python -m playwright install chromium` provides one. Branded Chrome may not honour the switch that loads an unpacked extension.

```sh
python3 workers/companion.py --offline --chromium /absolute/path/to/chrome
```

This creates a new temporary directory, starts a separate browser there with the sandbox on, and prints two more commands:

```sh
python3 workers/companion.py --offline --chromium /absolute/path/to/chrome --reuse DIR   # relaunch
python3 workers/companion.py --cleanup DIR                                               # delete
```

After updating the checkout, relaunch with the launcher: Chromium caches the extension's background script, so the launcher clears that cache (not your notes or links) before it starts. Loading the folder by hand would keep running the old script.

The launcher reuses or deletes only directories it created, refuses to run as root, opens no debugging port and never touches an existing profile or the default browser. `--offline` points the browser at a proxy that does not exist. Without it, Chromium itself may contact its vendor, although the companion's own pages cannot.

## Use it

| Action | How |
|---|---|
| Search pages, workspaces and notes | Type on the new-tab page, ↑ ↓ and Enter. `/` returns to the box |
| Switch workspace | The two buttons, or Alt+1 and Alt+2 |
| Open the sidebar | **Open sidebar** on the new-tab page, or the toolbar's extension button |
| Collapse the sidebar | **»**, or the panel's own close button |
| Move between page and sidebar by keyboard | F6, repeatedly |
| Close a tab from the sidebar | **×**, or Delete on the focused entry |
| Bring it back | **Restore closed** |

Back, forward, reload, the address bar and its security indicators are Chromium's own.

## Reading list

**Add link** is on the new-tab page and in the sidebar. Type or paste an `https://` address, check the host and the exact address shown, give it a name, choose a workspace and Save. Saving opens nothing. **Open** creates an ordinary tab. **Rename**, **To Research**/**To Build** and **Remove** act on the saved entry only; **Undo remove** brings back the last removal until the browser closes. Search matches names, hosts and paths.

- The query (`?…`) and fragment (`#…`) are not saved. **A path can still contain private information.**
- Hosts with non-Latin letters are shown in their `xn--` form, which is what the browser contacts.
- Nothing is fetched for a saved link: no title, icon, preview or check.
- A tab opened from a link is never listed, focused, closed or restored by Ridge.
- Up to 100 links per workspace, names up to 80 characters. A link appears once per workspace.
- Entries that cannot be read are counted and kept. If the whole list is unreadable, adding is disabled and nothing is overwritten.
- Stored unencrypted in the preview profile. Workspaces organise; they do not isolate. There is no export, import or sync, so deleting the preview deletes the list.

**With `--offline`, Open creates the tab but the site cannot load**; you will see a connection error. To visit a saved link, start without that flag, accepting that Chromium may then contact its vendor, and only for sites you trust.

Why links are typed rather than captured: [decision record](reading-list-decision.md).

## Behaviour to expect

- A tab is Ridge's only if Ridge opened it and it currently shows a bundled page. Every other tab is left alone. If one of Ridge's tabs goes elsewhere, it leaves the list until it comes back.
- Chromium cannot hide tabs. A workspace filters the sidebar and the shortcuts. From the sidebar, switching also focuses a tab of that workspace.
- On start, the tabs that were open are recreated once each, the Ridge page opens in its own tab, and the initial blank tab stays. No existing tab is rewritten.
- A tab opened with Ctrl+T shows the Ridge page, but Chromium leaves the keyboard in the address bar.
- No global shortcut is assigned for the sidebar. A suggested key was not registered in the tested setup, so none is claimed. Chromium's `chrome://extensions/shortcuts` page lists the command; assigning it there was not tested.
- Workspaces organise one profile. They are **not** an isolation boundary. Separate preview directories are separate profiles, and that is what the separation test checks. It is still the same operating-system user.

## Permissions

| Manifest entry | Why |
|---|---|
| `storage` | Selected workspace, open and recently closed page references, notes, saved links |
| `sidePanel` | The sidebar |

There is no `activeTab`, `tabs`, `sessions`, `history`, `cookies`, `scripting`, `nativeMessaging` or host permission, and no content script. Without `tabs`, other tabs' addresses and titles are not readable; ownership comes from `runtime.getContexts()`, which lists only the extension's own pages. The content security policy sets `connect-src 'none'`. `apps/companion/tests/manifest.test.js` fails if any of this changes.

Notes are stored unencrypted in the preview profile. Do not type anything real.

## Tests

```sh
node --test apps/companion/tests/core.test.js apps/companion/tests/links.test.js apps/companion/tests/manifest.test.js
python3 -m unittest discover -s workers
xvfb-run -a python workers/check_companion.py
xvfb-run -a python workers/check_reading.py
xvfb-run -a python workers/check_cleanup.py
```

The last three drive a real, sandboxed browser with disposable profiles. The first two click the sidebar page in an ordinary tab; the reading-list one sends all traffic to a logging proxy inside the test. The native side panel and screenshots were checked separately in a private virtual display, by scripts that are not in the repository.

## Screenshots

Real windows in a private virtual display, synthetic reserved example domains.

| | 1366×768 | 1920×1080 | 1366×768 at 200% zoom |
|---|---|---|---|
| Saved list | ![](screenshots/reading-saved-1366.png) | ![](screenshots/reading-saved-1920.png) | ![](screenshots/reading-saved-1366-zoom200.png) |
| Add link | ![](screenshots/reading-add-1366.png) | ![](screenshots/reading-add-1920.png) | ![](screenshots/reading-add-1366-zoom200.png) |
| Search | ![](screenshots/reading-search-1366.png) | ![](screenshots/reading-search-1920.png) | ![](screenshots/reading-search-1366-zoom200.png) |
| Narrow sidebar | ![](screenshots/reading-sidebar-1366.png) | ![](screenshots/reading-sidebar-1920.png) | ![](screenshots/reading-sidebar-1366-zoom200.png) |
| Add link in the sidebar | ![](screenshots/reading-sidebar-add-1366.png) | ![](screenshots/reading-sidebar-add-1920.png) | not captured |

### The horizontal scrollbar at 1366×768

With the sidebar open, a scrollbar appears under Chromium's footer on extension pages. It is **browser UI, not Ridge's page**: the page measured 964 pixels wide with a 964-pixel scroll width, and a blank tab beside the same sidebar had no scrollbar. The footer says which extension owns the page, so Ridge does not try to hide it. What Ridge did fix: at 200% zoom the sidebar is about 180 pixels wide and its own header and switcher were clipped.

## Performance

Measured for 0.9. Chrome for Testing 159.0.8154.6, sandbox on, network blocked, private Xvfb at 1366×768, WSL2 with 2 logical CPUs and 6.8 GiB. Each run relaunched an identical copy of a seeded profile with eight tabs: six fixture pages plus two more (two blank tabs for clean Chromium; one blank tab and the Ridge page for the companion, which also held 40 saved links). Clean Chromium opens the same six HTML files over `file://`. One warm-up run per kind, then three alternating sequential runs; medians:

| | Clean Chromium | Companion | Companion, sidebar open |
|---|---|---|---|
| Time until the dark page is on screen | 1.29 s | 1.42 s | 1.57 s |
| Idle CPU, one core = 100%, 15 s window | 0.27% | 0.80% | 0.00% |
| Memory, summed PSS | 485 MiB | 494 MiB | 509 MiB |
| Memory, summed RSS (counts shared pages repeatedly) | 1933 MiB | 1511 MiB | 1536 MiB |
| Processes | 21 | 18 | 16 |

Idle CPU with the panel closed was higher than clean Chromium in all three runs (0.4 to 0.8%). The cause was not identified. The 0.8 companion had the same focused search box and measured a 0.13% median, with one run also at 0.8%, so three runs cannot separate this from noise. The first warm-up launch of the companion took 3.2 s.

Limits: warm disk cache only, so nothing here describes a cold start from the mechanical disk. The extension pages share a renderer process while the `file://` pages do not, which explains the lower process count and RSS and is not a saving Ridge can claim. The sidebar is opened after the paint time is taken, so differences in that column are run-to-run noise. CPU is sampled from `/proc` and misses processes that exit during the window. Three runs on one machine.

## Not verified

- Screen readers and high-contrast mode. Checked automatically: every control has an accessible name in Chromium's accessibility tree, text colours reach 4.5:1 and field borders 3:1 against Ridge's backgrounds, and pages do not scroll sideways at 200% zoom. That is not an accessibility review.
- Windows: the launcher's unit tests and the cleanup check run in CI; no one has used the interface there. Wayland: not run. Physical keyboard and mouse: not used.
- It is not a security boundary. A program running as the same user can read the preview directory.
