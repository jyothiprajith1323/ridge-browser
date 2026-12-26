# Ridge developer handoff

Read README.md, SECURITY.md, docs/architecture.md, docs/development.md and docs/mcp.md. Inspect Git status first. Preserve unrelated edits and use a local feature branch. Never open personal browser profiles, extract credentials, modify WSL settings, weaken browser isolation or send external messages.

## Next task: read docs/NEXT_TASK.md, then docs/ENGINEERING_STATUS.md for where work stopped

## Additional desktop verification

1. Reproduce the documented Rust checks, launcher tests and offline headless checks. Report actual platform and browser version. Do not remove tests or disable the sandbox to make a run pass.
2. In an isolated graphical test environment, use temporary synthetic profiles to verify launch, exit, relaunch, separation of notes, and the optional unpacked extension's new-tab behavior. No real sign-ins. Never send keys to a user's existing window. Add repeatable tests where feasible.
3. Re-run scripts/check_mcp.py and exercise the adapter in a local coding assistant. Check version negotiation, queue bounds, cancellation and clean disconnect. Keep MCP separate from all live profile data.
4. Preserve the existing opt-in audit schema and deterministic redaction tests. No raw draft text, URLs, credentials or user paths in events. Keep review inaccessible to the agent. Do not add a live connector or a public network listener.
5. Record results and blockers. Check for private identifiers and commit only scoped changes locally. Publication requires explicit user authorization.
