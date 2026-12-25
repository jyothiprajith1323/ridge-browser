# Ridge 0.6 • Windows review parity and worker isolation

Start from PR #3 at 5126d4f. Read CLAUDE.md, SECURITY.md, docs/NEXT_TASK.md, docs/storage.md, the actual reviewer, launch code, tests and workflow. Record the trust boundary and a test plan before coding. Implement and test in focused commits. Keep all operations synthetic and offline at runtime. No user profiles, real accounts, browser control, network listener, new MCP tools or changes to machine policy.

## 1. Establish Windows parity

- Share the existing protocol, binding, approval lifecycle and transactional checks. Factor platform-specific transport and process launch behind a small interface. Use maintained OS bindings and review each unsafe boundary.
- Use a local-only Windows named pipe with an explicit restricted DACL for the intended principals, minimum rights, first-instance protection and remote clients rejected. Check the effective ACL. See [Microsoft pipe access guidance](https://learn.microsoft.com/en-us/windows/win32/ipc/named-pipe-security-and-access-rights).
- Validate the connecting token and logon session and match the live spawned child using a retained process handle and OS-reported client identity. Always revert any impersonation correctly. Preserve fresh authenticated session bootstrap via a narrowly inherited private handle. No decision input, unrelated handles, database handles or secrets in arguments, environment or logs. Close handles and cancel pending I/O on every exit. Refuse on any failed check.
- Keep Windows review disabled by default during implementation. Run the actual candidate path in Windows CI with real child processes behind a test configuration. Preserve a separate default refusal check until parity is proven. Never ship simulated decisions in the normal binary.

## 2. Reduce worker privileges

- Map every connection to SQLite. For the reviewed route move ownership of storage and transitions into the trusted reviewer. Workers get a narrow operation channel. Preserve transactional lease, cancellation, fence, revision, single-use and crash semantics. Keep legacy simulation separate.
- Use OS-enforced worker isolation where feasible without administrative setup. Test denial of direct database and sidecar access and decision-input access using disposable fixtures. Verify no shared controlling terminal or inherited console. Record what is enforced on each platform and what a separate process with the user's privileges can still do. Reviewer-owned code alone does not prove OS isolation.
- Keep unsupported isolation modes fail-closed. Do not create accounts, elevate, alter WSL settings or introduce homegrown encryption. Document any unresolved database tampering or rollback exposure.

## 3. Acceptance and delivery

- Map all 18 Linux reviewer tests to Windows equivalents. Exercise genuine success and denial, unexpected peers, child exit, cancellation, invalid frames, session mismatch, replay, changed bindings, timeout and resource cleanup. Make CI fail when expected platform cases are absent or skipped. Report per-platform counts for debug and release. Keep unsupported-platform refusal tests.
- Preserve format, strict Clippy, locked builds, launcher, SDK 1.x and 2.x, sandboxed headless and dashboard checks. Distinguish local results from CI. Run graphical launcher and extension tests only in an isolated session. Leave actual user windows alone.
- Fix the stale 0.2 heading in SECURITY.md. Update threat model, storage, verification, implementation status and next task. Record exact commands and evidence. Keep a trusted graphical decision window and read-only audit viewer as the next milestone after the process boundary passes. No production claims.
- Push scoped commits on feature/ridge-core-v0.6. Open a PR against feature/ridge-core-v0.5 while #3 is open. If merged, check ancestry before choosing the integrated base. Monitor both runners, fix regressions and report links, remaining gaps and feature defaults. No force push, merge, release or deployment.
