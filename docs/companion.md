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
| Search pages, workspaces and notes | Start typing on the new-tab page, ↑ ↓ and Enter. The box is not focused until you type; `/` also moves to it. Input methods that compose text need a click or `/` first |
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
- Stored unencrypted in the preview profile. Workspaces organise; they do not isolate. There is no sync. Deleting the preview deletes the list, so export it first if you want to keep it.

**With `--offline`, Open creates the tab but the site cannot load**; you will see a connection error. To visit a saved link, start without that flag, accepting that Chromium may then contact its vendor, and only for sites you trust.

Why links are typed rather than captured: [decision record](reading-list-decision.md).

## Export and import

**Export…** shows how many links will be saved and warns that the file is plain text; **Save file** hands `ridge-reading-list.json` to the browser's ordinary download. It holds a format name, a version, and each link's name and address under its workspace. No notes, tabs, identifiers, removed links or paths.

**Import…** opens the browser's file picker. The file is checked whole and nothing is written until you confirm the preview, which lists what would be added to each workspace with its host, how many duplicates are skipped, and conflicts: an address you already have under another name **keeps your name**. If the list changes while the preview is open, confirming shows a new preview instead. A failed write changes nothing.

Refused: over 1 MiB (not read), not UTF-8 JSON, another version, unexpected or missing fields, a name or address that would not be stored exactly as written, or more than 100 links in a workspace. One bad entry refuses the file. It is not a browser bookmark or profile importer, and a file proves nothing about who made it.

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
node --test apps/companion/tests/background.test.js apps/companion/tests/core.test.js apps/companion/tests/links.test.js apps/companion/tests/manifest.test.js apps/companion/tests/portable.test.js
python3 -m unittest discover -s workers
xvfb-run -a python workers/check_companion.py
xvfb-run -a python workers/check_reading.py
xvfb-run -a python workers/check_transfer.py
xvfb-run -a python workers/check_cleanup.py
```

The last four drive a real, sandboxed browser with disposable profiles. The first two click the sidebar page in an ordinary tab; the reading-list one sends all traffic to a logging proxy inside the test. The native side panel and screenshots were checked separately in a private virtual display, by scripts that are not in the repository.

## Screenshots

Real windows in a private virtual display, synthetic reserved example domains.

| | 1366×768 | 1920×1080 | 1366×768 at 200% zoom |
|---|---|---|---|
| Saved list | ![](screenshots/reading-saved-1366.png) | ![](screenshots/reading-saved-1920.png) | ![](screenshots/reading-saved-1366-zoom200.png) |
| Add link | ![](screenshots/reading-add-1366.png) | ![](screenshots/reading-add-1920.png) | ![](screenshots/reading-add-1366-zoom200.png) |
| Search | ![](screenshots/reading-search-1366.png) | ![](screenshots/reading-search-1920.png) | ![](screenshots/reading-search-1366-zoom200.png) |
| Narrow sidebar | ![](screenshots/reading-sidebar-1366.png) | ![](screenshots/reading-sidebar-1920.png) | ![](screenshots/reading-sidebar-1366-zoom200.png) |
| Add link in the sidebar | ![](screenshots/reading-sidebar-add-1366.png) | ![](screenshots/reading-sidebar-add-1920.png) | not captured |

Export and import (0.10):

| Import preview, 1366×768 | Narrow window, 500 px | 200% zoom |
|---|---|---|
| ![](screenshots/transfer-preview-1366.png) | ![](screenshots/transfer-preview-500.png) | ![](screenshots/transfer-preview-1366-zoom200.png) |

| Export warning in the sidebar | Export warning at 200% zoom |
|---|---|
| ![](screenshots/transfer-sidebar-export-1366.png) | ![](screenshots/transfer-export-1366-zoom200.png) |

The sidebar picture was taken by clicking Export on the private display. The sidebar's file picker was not driven; the browser test uses the same page in a tab.

### The horizontal scrollbar at 1366×768

With the sidebar open, a scrollbar appears under Chromium's footer on extension pages. It is **browser UI, not Ridge's page**: the page measured 964 pixels wide with a 964-pixel scroll width, and a blank tab beside the same sidebar had no scrollbar. The footer says which extension owns the page, so Ridge does not try to hide it. What Ridge did fix: at 200% zoom the sidebar is about 180 pixels wide and its own header and switcher were clipped.

## Performance

Measured for 0.10. Chrome for Testing 159.0.8154.6, sandbox on, network blocked, private Xvfb at 1366×768 (software rendering), WSL2 with 2 logical CPUs. Each run relaunched an identical copy of a seeded profile with eight tabs. One uncounted warm-up, then five rounds, reversing the order each round. After the dark page appeared: 12 s settle, set up the condition, about 13 s more settle, then 20 s of sampling, each process followed once a second. Medians, with the range:

| Condition | Time to dark page, warm relaunch | Idle CPU, % of one core | Memory, summed PSS |
|---|---|---|---|
| Clean Chromium | 1.18 s (1.13–1.29) | 0.55 (0.45–0.75) | 485 MiB |
| Companion, 0 links, sidebar closed | 1.40 s (1.37–1.53) | 1.20 (1.15–1.25) | 489 MiB |
| 40 links, sidebar closed | 1.42 s (1.32–1.52) | 1.25 (1.20–1.40) | 494 MiB |
| 0 links, sidebar open | 1.43 s (1.32–1.65) | 0.65 (0.60–0.70) | 504 MiB |
| 40 links, sidebar open | 1.37 s (1.27–2.33) | 0.60 (0.45–0.65) | 511 MiB |
| 40 links, sidebar closed, focus clicked away | 1.49 s (1.41–2.05) | 0.65 (0.60–0.90) | 494 MiB |

### Cause of the higher idle CPU

**In the table above, the new-tab page focused its search box on load, and Chromium redraws the blinking caret.** The number of links does not matter. Taking focus away, by clicking elsewhere or opening the sidebar, brings the figure next to clean Chromium, where no text field has focus. A separate traced run (not used for CPU figures) recorded 35 frames in 20 s with the box focused and none without, and no paints, layouts or timers in the focused case. The background service worker stopped about 30 s after start and did not restart in 55 s of observation. The extension's only timers are a 300 ms note-save delay and a 30 s cleanup after export.

**Fixed.** The page no longer focuses the box on load. The first printable key typed on the page moves there and is kept, so type-to-search still works; `check_companion.py` covers both. One change in behaviour: Tab from a fresh page now starts at the top of the page. The figures come from software rendering and may differ on a real display.

After the fix, same method, three conditions, five rounds in a later session:

| Sidebar closed | Idle CPU before | Idle CPU after | Memory after |
|---|---|---|---|
| Clean Chromium (control) | 0.55 (0.45–0.75) | 0.50 (0.45–1.00) | 485 MiB |
| Companion, 0 links | 1.20 (1.15–1.25) | 0.65 (0.55–0.85) | 487 MiB |
| Companion, 40 links | 1.25 (1.20–1.40) | 0.60 (0.55–0.75) | 494 MiB |

Time to the dark page after the fix: 1.22, 1.40 and 1.45 s, unchanged. The sidebar-open rows were not re-measured; focus was already away from the box there.

**The 0.9 performance figures are withdrawn.** That sampler subtracted the lifetime CPU of any process that exited during the window, which lowered some figures, including the 0.00% for the open sidebar.

Limits: one machine, five samples, warm disk cache only, so nothing here is a cold start. The clean baseline shows a `file://` page, not Chromium's own new tab. A process that exits loses at most its last second. The sidebar is opened after the time is taken, so that column does not reflect it.

## Not verified

- Screen readers and high-contrast mode. Checked automatically: every control has an accessible name in Chromium's accessibility tree, text colours reach 4.5:1 and field borders 3:1 against Ridge's backgrounds, and pages do not scroll sideways at 200% zoom. That is not an accessibility review.
- Windows: the launcher's unit tests and the cleanup check run in CI; no one has used the interface there. Wayland: not run. Physical keyboard and mouse: not used.
- It is not a security boundary. A program running as the same user can read the preview directory.
