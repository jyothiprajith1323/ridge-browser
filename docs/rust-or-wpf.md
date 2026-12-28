# Rust or WPF for the Ridge window

Status: 28 December 2026. **Recommendation: keep the C# and WPF window. Keep the Rust window as an experiment.** It opens a page about two seconds sooner and uses less memory, but it lacks most of the application. The next step is to make the WPF window start faster.

## What was measured

[Run 15](live-results/2026-12-27-run15/README.md): eight rounds in one Windows Sandbox session, one small local page, medians.

| | WPF window (before the new chrome) | Rust window (first version) |
|---|---|---|
| Window appears | 1.12 s | 0.09 s |
| Page drawn | 2.49 s | 1.79 s |
| Window gone after closing | 0.02 s | 0.01 s |
| Private memory | 108 MiB | 84 MiB |

This was the best case for Rust: that version had no tabs, no controls and no screen-reader support.

[Run 20](live-results/2026-12-28-run20/README.md) measured the new WPF window and the larger second Rust version, eight rounds in one session, medians:

| | New WPF window | Rust window, version 2 |
|---|---|---|
| Window appears | 1.52 s | 0.10 s |
| Page drawn | 3.80 s | 1.73 s |
| Private memory | 119 MiB | 85 MiB |

The gap has grown to about 2.1 s, because the new WPF chrome opens about 1.0 s later than the old window did (2.78 s in the same run).

## What is not different

Both use the same WebView2 engine. Each further tab costs about 21 MiB in Ridge ([run 16](live-results/2026-12-27-run16/README.md)), and that belongs to the engine, so a Rust window would not lower it. Most of the time to the first page is also the engine's.

## What the Rust window still lacks

A second version with 1 to 20 tabs, its own title bar, keyboard control, high contrast and UI Automation is on the branch `campaign/rust-window` (2,470 lines, 252 lines of tests). It compiles for Windows (0.5 MB) and its 16 tests pass on Linux. It ran in Windows Sandbox for the first time in run 20: it opened, drew one page and closed in all eight rounds. None of the live checks has been run on it. By its author's own list it has no session lock, no removal of leftover data, no check of the engine's data folder and no sleeping tabs. It has none of the new chrome: no address field, commands, workspaces, groups, settings or dialogs. An editable address field needs text, caret and input-method support written by hand.

It would also have to pass every live check that the WPF window passes.

## When to look again

Reconsider if all of these are true:

1. The second Rust version is still at least 0.4 s faster than the integrated WPF window. **True since run 20**, by about 2.1 s, but with far fewer features.
2. Its accessibility tree passes the same automated inspection, and a person has listened to it with Narrator.
3. The start of the WPF window is still a complaint after its own start has been improved.

A cheaper step comes first: find out why the new WPF chrome is a second slower than the old window, and stays busy for about nine seconds.
