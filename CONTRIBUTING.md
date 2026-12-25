# Contributing

Ridge is a developer preview. Read [SECURITY.md](SECURITY.md), [architecture](docs/architecture.md) and [project status](docs/PROJECT_STATUS.md) first. The licence is still pending, so outside contributions cannot be accepted yet. Do not submit third-party source or confidential information.

## Ground rules

- Synthetic data only. No real accounts, profiles, browsing history, credentials or personal paths in code, tests, logs or screenshots.
- Keep the boundaries: the companion's permissions stay `storage` and `sidePanel`; the MCP tool list stays `guide.read`, `draft.create`, `draft.list`, `draft.cancel`; Windows review stays off by default; graphical approval stays disabled. Changing any of these needs a written decision record first.
- Never weaken a sandbox, add a debugging port, or relax a production check to make a test pass. Never delete or skip a test to get a green run; `check_expected_tests.py` and the native test runner fail on a missing case.
- No retries that hide a failure. Use a readiness condition with a bounded wait, and print diagnostics without addresses, titles or paths.
- Say what was verified and how. A screenshot must be of the running application; a mock-up must be labelled as one.

## Workflow

1. Work on a feature branch. Stage files by name.
2. Run the checks in [development](docs/development.md): Rust format, Clippy, `check_expected_tests.py` (debug and release), the Node and Python unit tests, `node scripts/check_tokens.mjs` (on branches that have the design system), and the browser checks under Xvfb. For the native prototype, a locked restore, build and `Ridge.Shell.Tests`. On small machines use `CARGO_BUILD_JOBS=2` and `-m:2`.
3. Open a pull request against the branch it builds on. Describe what was verified and what was not.
4. Live Windows checks follow [the next task](docs/NEXT_TASK.md) and run only as a standard user on a disposable desktop.

No merge, signing, binary, release or deployment happens without the owner's explicit approval.
