# Native window experiment

Not part of Ridge, and not a candidate for release. It answers one question: how much sooner could a page
appear, and how much memory would be saved, if the window were written in Rust instead of C# with WPF?

It opens 1 to 20 local pages in WebView2 with the same refusals as the application, and prints the same
timing lines as `Ridge.Shell.Bench`:

    ridge-native-window <folder with tab1, tab2 ...> --tabs N --load N

A tab's engine starts when the tab is first selected. `--load` starts that many tabs at once, unselected.

## State

The first version, with one page and no controls, was built and timed in Sandbox run 15. **The controls,
tabs, keyboard and screen-reader support described here have not been compiled or run yet.** Run 15's
numbers are not theirs.

## What it has

- Its own title bar inside a normal Windows frame, so snapping and maximising stay Windows' own work.
- A tab strip. All tabs stay reachable: they get narrower, down to 20 tabs at the smallest window size.
- An origin line drawn by the host. It says BLOCKED unless the view's own source is the tab's page.
- A status line for refusals, spoken at most every 3 seconds.
- Scaling for each monitor, and the person's own colours in high contrast.

| Key | Does |
|---|---|
| Tab, Shift+Tab | Next or previous control; the tab strip is one stop, and the page is the last |
| Left, Right, Home, End | Move in the tab strip without selecting, because selecting starts an engine |
| Enter, Space | Press the button or select the tab |
| Ctrl+Tab, Ctrl+Shift+Tab, Ctrl+1 to 9 | Select a tab, also from inside the page |
| F6 | Between the page and the tab strip |

## Screen readers

The window draws its controls itself and describes them to UI Automation (`src/access.rs`). Windows' own
controls would give names, roles and actions for free, tabs included. They were not used because the
Windows 11 snap menu needs the window itself, not a child control, under the mouse at the maximise button,
and because one layout then serves drawing, the mouse and the screen reader's rectangles. We expect this
to be the smaller way too, but the other way was not built.

To check by hand on Windows, with Accessibility Insights and Narrator: whether Windows also lists the
hidden system title bar's buttons, so that each appears twice; and whether the page follows the controls.

## What it leaves out

Session lock and sweep of old data, the check of the engine's data folder, tab sleep, the message about a
newer runtime, the dotted wordmark, a taskbar that hides itself over a maximised window, and the live
checks that the WPF window passes.

## Build and test

`cargo test --locked` runs the rules, layout and keyboard tests on any system. They do not touch Windows.

For Windows: `cargo build --release --locked --target x86_64-pc-windows-gnu`. The program needs Microsoft's
`WebView2Loader.dll` (x64) beside it. On Linux the first version was linked with Zig 0.17.1 from PyPI, in a
scratch folder.
