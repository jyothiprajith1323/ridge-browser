# Ridge development instructions

Read README.md, SECURITY.md, docs/architecture.md and docs/development.md first. Work in this checkout. Inspect git status and preserve unrelated edits. Do not access browser data, use live credentials, change WSL settings, publish, push or create a remote service.

## First task

Implement the next milestone described in docs/development.md on a local feature branch. Start by reproducing all baseline checks. Add failing tests before refactoring.

- Model an immutable session identity separately from its role. Two editors must not share access to each other's proposals.
- Split agent and reviewer interfaces. A caller with only the agent interface must be unable to grant approval or construct a reviewer. Verify with compile-fail doctests. This is API separation only, not an OS trust boundary.
- Bind handles to one broker lifetime and one session, and test restart, wrong owner, rejection, revocation, deadline, replay, stale base revision and emergency stop. Use no wall-clock sleeps.
- Preserve the simulated demo and offline operation. No real browser, provider, socket, shell tool, network connector, secret storage or deployment.
- Run cargo fmt --check, cargo clippy --locked --offline --all-targets -- -D warnings, cargo test --locked --offline, cargo test --release --locked --offline and cargo run --locked --offline.
- Update the limitations and development notes. Review the diff for sensitive data. Commit the scoped changes locally and report the tests, commit ID and unresolved risks.
