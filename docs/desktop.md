# 0.7 · Desktop windows

Two optional native windows in `crates/ridge-desk` (egui, no embedded browser, no external assets, no network, no tray service). Cargo's default members leave this crate out, so `cargo build` of the CLI and MCP server pulls in no GUI dependency.

## Run it

```sh
cargo build --release --locked -p ridge-policy -p ridge-desk
dir=$(mktemp -d)/demo                                  # must not exist yet
python3 scripts/desk_fixture.py "$dir"                 # synthetic jobs
./target/release/ridge-desk view "$dir/demo.db"        # read-only activity
./target/release/ridge job "$dir/demo.db" new          # prints a job id
./target/release/ridge-desk review "$dir/demo.db" ID   # ID from the line above
```

`ridge-desk review` starts the worker from the `ridge` binary beside it. `--ttl 5..600` sets the decision window (60 s by default).

## Activity viewer

Pending (queued, awaiting approval, running, interrupted), History (completed, failed, cancelled) and Activity (events), 50 per page, with a detail panel. It reads when opened, when you change tab, page or selection, and on F5 or R. It never refreshes on a timer. Keys: `1` `2` `3` tabs, Up and Down select, Page Up and Page Down page, Tab moves focus (Refresh, tabs, paging, rows), Enter or Space activates.

The database is opened read-only with `query_only`. The viewer never creates, migrates, reconciles or writes, and never selects the owner token or session labels. No path is shown. Missing, foreign, older, newer, damaged, busy and needs-recovery files each have a message. After a failed refresh the old rows stay, marked STALE. The history is local and **not authenticated**.

## Review window: it can deny, it cannot approve

The window is the reviewer process. It owns the database, lease, clock and approval table exactly as `ridge review` does, and runs the unchanged 0.6 protocol with a separate worker. It shows the bound operation and the whole payload (escaped), the job, revision, fence, policy, digest and time left. The only control is Deny.

**Approval is disabled on every display system**, because none of the supported ones lets the window establish that input came from a human:

| Display | Why input cannot be trusted | Evidence here |
|---|---|---|
| X11, XWayland | The XTEST extension lets any client of the session inject input. The toolkit exposes nothing that separates it | Observed: keys injected by a separate client denied requests and drove the viewer in a private Xvfb |
| WSLg | XWayland or Wayland behind a remote desktop bridge from Windows | Not tested by injection from Windows |
| Wayland | Input events carry no origin. Virtual keyboard and remote desktop paths exist | Not run |
| Windows | Same-user programs can synthesize input. Review is disabled anyway | Not run |

There is no hidden approve path: the desktop crate has no approve event, no approve argument and no `Verdict::Approve`, and a test checks the source for it. Approval stays with `ridge review` in a terminal. That path is **not** proven safe against injection either: a program that can type into your terminal can approve there.

Deny, Escape, Enter or Space on the focused Deny button, closing the window, silence, outside cancellation, a changed job and a dead worker all end without approval, and late or repeated events are discarded. If the window cannot be shown, the program exits and nothing is approved; it never falls back to the terminal. If the process is killed outright, the job stays `awaiting_approval` until its lease lapses and `ridge job DB reconcile` marks it interrupted.

On Linux the review window is non-dumpable like the terminal reviewer. On Windows and macOS `review` only explains that it is disabled.

## Screenshots

Taken from release builds in a private Xvfb display with the fixture above. The window was resized and keys were injected by a separate X client, so these show rendering and state, not human input.

| | |
|---|---|
| ![Pending](screenshots/pending-1366x768.png) | ![History](screenshots/history-1366x768.png) |
| ![Review](screenshots/review-1366x768.png) | ![Expired](screenshots/expired-1366x768.png) |
| ![Review at 150%](screenshots/review-150pct-1366x768.png) | ![Activity at 1920x1080](screenshots/activity-1920x1080.png) |

## Measurements

Release build on WSL2 (Linux 6.18, 2 build jobs), inside Xvfb at 1366×768 with Mesa software rendering, which raises CPU and memory compared with a GPU. Start is process launch to the first painted wordmark over five warm-cache launches (cold disk start not measured). Idle CPU is `utime+stime` over 30 s after 5 s of settling. Memory is `VmRSS`.

| Window | Start, median (range) | Idle CPU | RSS |
|---|---|---|---|
| Viewer | 185 ms (175–201) | 0.00% | 120 MB |
| Review, countdown running | 173 ms (151–211) | 5.7% of one core | 119 MB |

`ridge-desk` is 16 MB, `ridge` 3.4 MB.

## Known limits

- No screen reader support: accessibility export is not enabled.
- Wayland, WSLg on the real desktop, Windows and real human input were not exercised. Windows is compiled and headless-tested in CI only.
- At 150% on 1366×768 the lower fields of a request need scrolling. The payload and Deny stay visible.
- Glyphs outside the bundled fonts do not render.
- Since 0.8 the worker starts with an empty environment, so it is not given `DISPLAY`, `WAYLAND_DISPLAY` or `XAUTHORITY` (tested by `isolation::the_worker_inherits_no_environment`). Its Landlock rules restrict files and TCP; a display socket it could find by other means is not covered.
