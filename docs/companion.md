# Workspace companion (0.8 synthetic preview)

An optional Chromium extension in [apps/companion](../apps/companion) that adds a vertical sidebar, two workspaces and a local new-tab page. It is a step toward the workspace described in [architecture](architecture.md). **It is not a browser**, and it does not replace the standalone Windows goal. Use synthetic data only.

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
| `storage` | Selected workspace, open and recently closed page references, notes |
| `sidePanel` | The sidebar |

There is no `tabs`, `sessions`, `history`, `cookies`, `scripting`, `nativeMessaging` or host permission, and no content script. Without `tabs`, other tabs' addresses and titles are not readable; ownership comes from `runtime.getContexts()`, which lists only the extension's own pages. The content security policy sets `connect-src 'none'`. `apps/companion/tests/manifest.test.js` fails if any of this changes.

Notes are stored unencrypted in the preview profile. Do not type anything real.

## Tests

```sh
node --test apps/companion/tests/core.test.js apps/companion/tests/manifest.test.js
python3 -m unittest discover -s workers
xvfb-run -a python workers/check_companion.py
```

The last one drives a real, sandboxed browser with disposable profiles through a private Playwright pipe. It clicks the sidebar page in an ordinary tab. The native side panel, real keystrokes and the screenshots were checked separately with X11 test events in a private virtual display, by scripts that are not in the repository.

## Screenshots

| | 1366×768 | 1920×1080 |
|---|---|---|
| New tab | ![](screenshots/companion-newtab-1366.png) | ![](screenshots/companion-newtab-1920.png) |
| Build workspace | ![](screenshots/companion-build-1366.png) | ![](screenshots/companion-build-1920.png) |
| Research workspace | ![](screenshots/companion-research-1366.png) | ![](screenshots/companion-research-1920.png) |
| Sidebar beside the new tab | ![](screenshots/companion-newtab-sidebar-1366.png) | ![](screenshots/companion-newtab-sidebar-1920.png) |

At 1366×768 with the panel open, the browser frame shows a horizontal scrollbar. The Ridge pages themselves do not overflow at any width measured (320 to 980 pixels).

## Performance

Chrome for Testing 159.0.8154.6, sandbox on, network blocked, private Xvfb at 1366×768, WSL2 with 2 logical CPUs and 6.8 GiB. Each run relaunched an identical copy of a seeded profile with eight tabs: six fixture pages plus two more (two blank tabs for clean Chromium; one blank tab and the Ridge page for the companion). Clean Chromium opens the same six HTML files over `file://`. One warm-up run per kind, then three alternating sequential runs; medians:

| | Clean Chromium | Companion | Companion, sidebar open |
|---|---|---|---|
| Time until the dark page is on screen | 1.14 s | 1.33 s | 1.29 s |
| Idle CPU, one core = 100%, 15 s window | 0.13% | 0.13% | 0.20% |
| Memory, summed PSS | 485 MiB | 488 MiB | 503 MiB |
| Memory, summed RSS (counts shared pages repeatedly) | 1925 MiB | 1509 MiB | 1527 MiB |
| Processes | 21 | 18 | 16 |

Limits: warm disk cache only, so nothing here describes a cold start from the mechanical disk. The extension pages share a renderer process while the `file://` pages do not, which explains the lower process count and RSS and is not a saving Ridge can claim. The sidebar figure is taken after opening it, so its paint time is the same measurement as without it. CPU is sampled from `/proc` and is within noise of zero; it misses the time of processes that exit during the window, which is why one run read slightly below zero. Process counts include Chromium's spare renderers, so they vary with timing and are not a saving. Three runs on one machine.

## Not verified

- Screen readers, high-contrast mode, measured colour contrast and 200% zoom. Controls have names, focus is visible and motion can be reduced, which is not an accessibility review.
- Windows: only the launcher's unit tests run there. Wayland: not run. Physical keyboard and mouse: only synthetic X11 events.
- It is not a security boundary. A program running as the same user can read the preview directory.
