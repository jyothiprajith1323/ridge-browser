# Development and verification

Use stable Rust with Cargo, Clippy and rustfmt. On WSL2 clone into the Linux filesystem under ~/dev. Work in one distro at a time on memory-constrained machines. Use CARGO_BUILD_JOBS=2 if needed. Keep personal projects, company repositories and training environments separate. Never share target directories between Windows and Linux.

## Rust

```sh
cargo fetch --locked
cargo fmt --check
cargo clippy --offline --locked --all-targets -- -D warnings
cargo test --offline --locked
cargo test --offline --locked --release
cargo run --offline --locked -- demo
```

The first fetch requires a registry connection. The demo uses no authentication or network. For an isolated Python launcher test with no third-party packages, run from the root with Python 3.11 or newer.

```sh
python3 -m unittest discover -s workers
```

## Browser tests

```sh
python3 -m venv .venv
. .venv/bin/activate
python -m pip install -r workers/requirements.txt
python -m playwright install chromium
python workers/check.py
```

For an existing trusted runtime pass --chromium with its absolute executable path. The fixture reads a local file, checks seven groups, edits, notes, task persistence, export and import, invalid URLs, malformed backups, stale tabs, responsive widths and context separation. It checks requests at page level only. Use --screenshot with a new local PNG path if needed. Keep browser packages and user directories out of Git. If your runner blocks browser sandboxing, move the test to a supported runner.

## Desktop preview

Run the launcher in a graphical session with a compatible full Chromium runtime. The optional Playwright package discovers the executable only. The launcher starts it directly with a dedicated data directory and no debugger flag. A user-supplied absolute path to a trusted Chromium binary via --chromium works without Playwright.

```sh
python workers/desktop.py --profile development
python workers/desktop.py --profile research
```

The separate third profile is testing. Linux stores these under ~/.local/share/ridge-preview/profiles and Windows under %LOCALAPPDATA%/ridge-preview/profiles. Close preview windows before removing a test directory. A browser update or a file move may change storage behavior. Export before moving files. On Windows use native Python and a separate checkout for the GUI. Use WSL2 for headless tests or WSLg if available. A full Chromium source build is not required for these previews.

## Before a desktop release

Measure comparable workloads and rehearse upstream patch delivery. Test a signed Windows build with no debug flags, installer verification, dedicated profile selection and rollback in a disposable machine. The current launcher is a development convenience. No password migration, default-browser switch or automatic account access is supported.
