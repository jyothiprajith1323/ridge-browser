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

## 0.3 storage preview

Local Linux verification passed 23 Rust checks in each of debug and release, formatting, strict Clippy, three Python launcher tests, the independent MCP SDK check, and the documented storage command sequence. The eight new storage tests cover scoped labels, no-clobber behavior, snapshot restore, rollback of an uncommitted transaction, corrupt and future stores, content redaction, retention with separate sessions, and unexpected schema objects. This does not simulate power loss or authenticate an agent. The dashboard and graphical launcher are unchanged.

# 0.3 baseline re-run

WSL2 Ubuntu (IronKV), Linux 6.18 x86-64, Rust 1.100.1, Python 3.14.4, Node 24.24.0, 4 cores, builds limited to two jobs.

| Check | Observed |
|---|---|
| Rust, debug and release | 23 tests each: the earlier 15 plus 8 storage tests. fmt, Clippy with warnings denied, and the demo passed |
| Python launcher tests, `node --check` | 3 tests passed. Dashboard script syntax OK |
| scripts/check_mcp.py | Passed with mcp 1.29.0 (pinned in scripts/requirements.txt). mcp 2.4.0 renames `protocolVersion` and the script fails on it. Porting the script is outstanding |
| Headless check | Passed with Playwright 1.62.0 and Chrome for Testing headless shell 160.0.8195.19, supplied with --chromium. Playwright's expected build (1234) is not in the local cache |
| Graphical launch, extension, assistant adapter | Not yet run |

# 0.4 job recovery verification

Same platform as the baseline above (Linux 6.18 x86-64 on WSL2, Rust 1.100.1, Python 3.14.4, Node 24.24.0, builds with two jobs).

| Check | Observed |
|---|---|
| Rust tests, debug and release | 45 in each mode: 3 library and unit, 14 jobs, 6 migration, 8 policy, 4 stdio, 8 storage, 2 compile-fail. fmt, Clippy with warnings denied, release build and demo passed |
| Process termination | A child worker is killed. Its job stays running until the lease lapses, then reconcile marks it interrupted once, and a second reconcile changes nothing |
| Live job protection | Repeated reconcile across more than one lease period leaves a heartbeating job running |
| Simultaneous launches | Six workers start on one job. Exactly one claims it and the rest exit with an error. One running event |
| Concurrent readers | Six threads, eight status reads each, run during worker writes with no failure |
| Fencing | Stale, duplicate, wrong-job, expired and cancelled authority is rejected. Retry lands in awaiting_approval |
| Migration | Dry run leaves the file byte-identical. Real run makes a verified backup first. Foreign, modified, damaged, future and existing-backup cases change nothing. Injected failure after each step rolls back |
| Redaction | Owner token never printed. Database bytes hold neither the test path nor URL text. Only fixed event names exist |
| scripts/check_mcp.py (mcp 1.29.0), launcher tests, headless Chromium 160.0.8195.19, node --check | Passed. MCP tool list unchanged |
| Graphical launch, extension new-tab, installed coding assistant | Not run. Blocked: no graphical session was set up here |

Timing-based tests use leases of 100 ms to 5 s and bounded waits of 15 to 20 seconds. A heavily loaded runner could still produce a false expiry. Windows results come from CI, not from this run.

# 0.5 local review verification

Same machine as above (Linux 6.18 x86-64 on WSL2, Rust 1.100.1, Python 3.14.4, Node 24.24.0, two build jobs).

| Check | Observed |
|---|---|
| Rust tests, debug and release | 76 in each mode: 11 library and unit, 17 jobs, 8 migration, 8 policy, 18 review, 4 stdio, 8 storage and 2 compile-fail. The Windows-only refusal test compiles to nothing on Linux. fmt, Clippy with warnings denied, release build and demo clean |
| Review with real child processes | Approved run, denial, retry after denial, wrong pid, wrong secret, replay, six changed binding fields, injected-clock expiry, late decider, cancellation during review, lapsed lease and fence change, reviewer restart, eight malformed or oversized frames, accept and silence timeouts, worker death, reviewer death, no-terminal refusal |
| Mutation check | Disabling the binding comparison, the pid check or the HMAC check each made at least one test fail. Code restored |
| Redaction | The database holds neither the session secret, the payload text, the operation name, the endpoint name nor a path. Only fixed event names exist |
| MCP | Exactly the same four tools. Review and job tool names are errors. scripts/check_mcp.py passes with mcp 1.29.0 and 2.4.0 |
| Windows | Review disabled. CI runs the portable unit tests and the refusal test, and records the result |
| Graphical launch, extension, installed assistant | Not run |

Timing: review tests use bounded polling of at most 20 seconds, with leases of 1.5 to 120 seconds and decision windows of 2 to 60 seconds. Expiry logic is tested with an injected clock, not sleeps.

# 0.6 reviewer-owned storage and isolation verification

Local: Linux 6.18.58 x86-64 on WSL2 (IronKV), Rust 1.100.1, Python 3.14.4, Node 24.24.0, Chrome for Testing headless shell 160.0.8195.19, two build jobs, Landlock ABI 7 available. CI: GitHub `ubuntu-latest` and `windows-latest` (see the pull request checks for the exact runs). Local and CI results are reported separately below.

| Check | Local Linux | CI |
|---|---|---|
| fmt, Clippy `-D warnings` (workspace, locked, offline) | Pass | Both runners. Windows also runs Clippy with `ridge-policy/windows-review` |
| Linux, debug and release | 82 tests each: 11 library, 5 isolation, 17 jobs, 8 migration, 8 policy, 19 review, 4 stdio, 8 storage, 2 compile-fail | Linux runner runs the same guard |
| Windows default build | n/a | 63 expected names (the 11 library, 17 jobs, 8 migration, 8 policy, 4 stdio, 8 storage, 5 winpipe, 1 normalized compile-fail name and 1 refusal test): `review` and `worker-session` refuse. No review tests compile |
| Windows with `windows-review`, debug and release | n/a | 19 review tests with real child processes plus the 5 `ridge-winpipe` tests, in addition to the common set. No isolation tests: nothing is enforced there |
| Expected-case guard | `python scripts/check_expected_tests.py linux [--release]` | Fails on a missing, skipped, failed or unlisted case. Doc-test names are normalized, so two compile-fail tests count as one name |

Commands: `cargo fmt --check`; `cargo clippy --workspace --offline --locked --all-targets -- -D warnings`; `python scripts/check_expected_tests.py <linux|windows-default|windows-review> [--release] [--features ridge-policy/windows-review]`; `cargo run --offline --locked -- demo`; `python scripts/check_mcp.py` in venvs with mcp 1.29.0 and 2.4.0; `python -m unittest discover -s workers`; `node --check apps/dashboard/app.js`; `python workers/check.py --chromium <headless shell>`.

**Linux to Windows test map** (all 19 review tests in `tests/review.rs` are platform neutral and run on both, through the `Listener`, `Stream`, `spawn_worker` and `hold` abstraction): approved, denied, retry, wrong pid, wrong secret, replay and changed fields, injected-clock expiry, late decider, cancellation, fence and lease change, reviewer restart, database tampering, malformed frames, timeouts, worker death, reviewer death, no-terminal refusal, legacy labels, MCP tools unchanged. Transport specifics map to `ridge-winpipe` tests: first-instance refusal, ACL read back, expected and unexpected client pid, deadline and cancelled-read recovery, accept timeout. The five Linux isolation tests (inherited handles, terminal, database and sidecar denial, TCP, same-user memory read) have no Windows equivalent because Windows isolation is not enforced. This is a recorded gap.

**Mutation checks** (restored afterwards): without Landlock two isolation tests fail, without `setsid` the terminal test fails, without non-dumpable the same-user test fails. In CI, disabling the Windows client pid comparison failed `the_expected_process_is_accepted_and_others_are_not` on the Windows runner (run 50453146613), then the change was reverted.

**Regression, local:** MCP check passed on mcp 1.29.0 and 2.4.0 with the four tools unchanged; launcher tests (3), `node --check` and the headless Chromium check (two clean contexts, four widths, no page HTTP requests) passed.

**Performance, local, release:** binary 3.4 MB. The approved review test with a real worker takes 0.04 s of test time (about 0.15 s wall including process start, 29 MB peak). The whole 19-test review suite takes about 5 s, mostly deliberate timeout tests.

**Flake fixed:** the 0.4 heartbeat test failed once on the Windows release runner because a 2 s lease lapsed under load. The lease is now 4 s and the observation period longer. The test still proves that a live job is never reconciled and a dead one is.

**Not run:** graphical launch, extension new-tab behavior and an installed coding assistant (no isolated graphical session). Windows worker filesystem isolation does not exist.

# 0.7 desktop windows verification

Local: same WSL2 machine as 0.6. CI results are on the pull request.

| Check | Local Linux | CI |
|---|---|---|
| Core tests (`linux`), debug and release | 88 tests: the 0.6 set, 6 read-only viewer tests and 1 escaping test | Linux, default Windows and windows-review guards |
| Desktop tests (`linux-desk`), debug and release | 18: 5 state machine, 1 command line, 7 session tests with a real reviewer and worker, 5 headless UI | `desk` job. Windows runs 11: no session tests, review is disabled |
| Real windows | Private Xvfb only, at 1366×768 and 1920×1080, 100%, 125% and 150%. Enter and Escape deny, expiry, outside cancellation and close observed, with matching events | Not run |
| GUI descriptors | A running `ridge-desk view` in Xvfb had no descriptor above 2 without close-on-exec (`/proc/PID/fdinfo` flags), so a child inherits none of them. One observation on this driver stack, not a guard | Not run |
| Launcher, Chrome for Testing 159.0.8154.6, sandbox on, temporary HOME | Launch, clean exit, relaunch keeps the note, the research profile does not have it | Not run |
| Unpacked extension, same browser | Ctrl+T shows the Ridge page. A `chrome://newtab` passed at startup is not overridden | Not run |

Commands: `cargo test -p ridge-desk --locked`; `python scripts/check_expected_tests.py linux-desk --package ridge-desk [--release]`; `cargo clippy -p ridge-desk --all-targets -- -D warnings`. The graphical checks were driven by throwaway X scripts outside the repository and are manual.

Session and UI tests simulate the human. They say nothing about real input.

# 0.8 workspace companion verification

Local: same WSL2 machine. CI results are on the pull request.

| Check | Result |
|---|---|
| Companion unit and permission tests (`node --test`) | 10 |
| Launcher tests (in `workers` unittest) | 6, one POSIX only |
| `workers/check_companion.py`, Chrome for Testing 159.0.8154.6, sandbox on, network blocked | 12 checks: tab operations, unmanaged tabs, stale ids, navigation away, permissions, search, notes, relaunch twice, two profiles |
| Native side panel and real keystrokes, private Xvfb, X11 test events, manual | Open sidebar, open a page, F6 back, Delete, restore enabled, collapse, Alt+2, search with arrows and Enter |
| Screenshots at 1366×768 and 1920×1080 | [companion](companion.md) |
| Worker environment | New isolation test; removing `env_clear` made it fail |

Not verified: see the list in [companion](companion.md).

# 0.9 reading list verification

Local: same WSL2 machine. CI results are on the pull request.

| Check | Result |
|---|---|
| Companion unit, parser, permission and contrast tests (`node --test`) | 20 |
| `check_companion.py` (0.8 behaviour), sandbox on | 12 |
| `check_reading.py`, sandbox on, all traffic to a logging proxy | 16 |
| Real upgrade: profile written by the 0.8 code, files replaced at the same path, relaunched | Manual. Notes, workspace and open page kept |
| `check_cleanup.py`, live preview refused then removed | Linux locally; Linux and Windows in CI |
| Native side panel and screenshots, private Xvfb, 1366×768, 1920×1080 and 200% zoom | Manual, see [companion](companion.md) |

Three defects were found and fixed during testing: one failed redraw froze the sidebar for good; the sidebar clipped its own header at 200% zoom; and after an update a reused preview kept running the 0.8 background script. Not verified: see [companion](companion.md).


# 0.10 verification

Local: same WSL2 machine. CI results are on the pull request.

| Check | Result |
|---|---|
| fmt, strict Clippy (core and desktop) | Clean |
| Expected Rust cases, debug and release | 90 Linux, 18 Linux desktop |
| `check_mcp.py`, mcp 1.29.0 and 2.4.0 | Pass |
| Launcher unit tests (`workers`) | 10 |
| Companion unit, import, permission and contrast tests (`node --test`) | 27 |
| `check.py` dashboard, headless shell 160.0.8195.19 | Pass |
| `check_companion.py`, `check_reading.py`, sandbox on, Chrome for Testing 159.0.8154.6 | 12, 16 |
| `check_transfer.py`: real download and file picker, two fresh profiles, logging proxy | 8 |
| `check_cleanup.py` | Pass |
| Idle CPU, five samples per condition | Cause found and fixed; re-measured, see [companion](companion.md) |
| Screenshots, private Xvfb: narrow window, sidebar and 200% zoom | Manual |

Defects found and fixed during testing: the file panel's key handler cancelled Enter, Space and Tab; a follow-up edit left a syntax error that no unit test would have caught; and confirming an import twice quickly raised an error. Each now has a test. Not verified: a screen reader, the sidebar's own file picker, Windows or Wayland use, physical input, a real upgrade from 0.9 by hand, and the 0.11 prototype, which does not exist.

# 0.11 verification

| Check | Where | Result |
|---|---|---|
| Existing Rust, MCP, launcher, Node and browser checks | Local WSL2 | Pass, same counts as 0.10 |
| Native locked restore and build, warnings as errors | CI Ubuntu and Windows; local Linux | Pass. Compiling is not running |
| Native unit cases | CI Ubuntu and Windows | 14 of 14 each; junction on Windows, symbolic link on Linux |
| Preflight on hosted Windows | CI | Elevated, integrity 0x3000, interactive desktop, runtime 158.0.4370.61 |
| Refusal while elevated, data folder unchanged | CI Windows | Pass |
| Window, event matrix, renderer integrity, live cleanup, screenshots, performance | | **Blocked: no standard-user Windows desktop** |

The first version of the refusal check also compared timestamps and reported a difference it did not print. The check now asserts only names and file contents, which is narrower, and prints metadata differences without failing on them. The next run showed one: the session folder's own timestamp, 2.7 ms later than first read. The programs under test started tens of seconds after the folder was set up, so this is read as the setup writes being reflected late. That is an inference.

**Open: `check_reading.py` is intermittent.** On CI run 50575721547 (commit 20de27b, first attempt) the first click on the start page stayed "outside of the viewport" until it timed out; the 12 companion checks before it passed. It was not rerun. Locally with the same default virtual screen, one batch of 10 had one saved-state mismatch and one run that reached the 90 s limit without output; 12 further runs on this branch and 12 on the 0.10 branch all passed. The extension is unchanged in 0.11; the shared startup helper is not. Cause unknown. The check now prints the window and button geometry, or the differing state, when it fails.

## Live run on the owner's desktop, 2026-12-20

The owner authorised testing on their own Windows 11 laptop as a standard user. This is **not** isolated-environment evidence. The application was cross-built in WSL as self-contained win-x64 and copied to a new temporary folder; nothing was installed and no policy or certificate store was changed. Real app: both pages, tab switching, Ctrl+1/2/Tab, refused outside link, minimum and large window sizes at 125%, close and cleanup, killed host, two instances: all passed. Harness: 27 passed, 0 failed, 6 event rows not run, after two product and three harness fixes. CI run 50609977386 on `61bf8db`, first attempt: all nine jobs passed. Rows, measurements and what stayed blocked are in [native-shell](native-shell.md). Edge was run only with throwaway `--user-data-dir` folders, removed afterwards.

After the fixes, on Linux: `cargo fmt`, both clippy runs, the guard suites (90 and 18, debug and release), demo, release build, `check_mcp.py` (mcp 1.29.0 and 2.4.0), worker and Node tests, dashboard check, and the companion, reading, transfer and cleanup browser checks all passed. CI now aborts a browser check before the job limit so that a hang prints its stack; nothing is retried.

A possible cause of the earlier reading-list state mismatch, **not confirmed**: the extension's `reconcile()` reads the saved state and writes it back on tab events, so it could overwrite the state the test seeds just after the start page appears. It does not explain the "outside of the viewport" failure.


## Audit and stabilization, 2026-12-24

On WSL2 (Linux 6.18, 2 vCPU, 6 GB) with Rust 1.100.1, Node 24, Python 3.14, Chrome for Testing 159.0.8154.6 and .NET SDK 10.0.405 installed from Microsoft's archive after checking its published SHA-512. No Windows program was run.

- `cargo fmt`, Clippy with warnings as errors, and every expected case for `linux` (90) and `linux-desk`, debug and release, passed. Inside this session's command sandbox the six `isolation` tests fail on SQLite's "read-only filesystem" in the sandbox's temporary folder; outside it all six pass. Results here come from runs outside it.
- `check_mcp.py` passed on mcp 1.29.0 against the release binary. 2.4.0 was not run this time.
- **`workers/check.py` was broken and outside CI.** Its string waits use eval, which the dashboard's policy refuses. Replaced with locator assertions; it passes and now runs in CI.
- All four native projects build on Linux without warnings; 15 of 15 unit cases pass, including a new one for request serving.
- Companion checks under Xvfb: companion 12, reading 16, transfer 8 and cleanup 2 passed on most runs, slowly (up to 198 s of the 240 s budget). **Intermittent:** two of the first five `check_reading.py` runs stopped at 240 s before any result. Its results were printed only at the end, so an abort could not say how far it got, or whether the run had hung or was only slow; each check now prints as it passes, and the harness names its start-up steps. With the window and screen sized and the start page brought forward before the first click, six of six runs passed. That narrows the cause; it does not prove it. One `check_cleanup.py` run in five timed out waiting for the profile lock to clear; three repeats passed, and a failure now prints whether the lock remains and whether its process is alive.
- `live-check.ps1` printed an incomplete event matrix but still exited 0; it now exits 3, as its header said.
