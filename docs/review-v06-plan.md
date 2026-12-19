# 0.6 trust boundary and test plan

## Trust boundary after this milestone

- **Reviewer** (operator terminal): the only process that opens SQLite for the reviewed route. It claims the job, holds the owner token, renews and releases the lease, and performs the one transition into `running`.
- **Worker**: no database path, no handle, no owner token. It reads a bootstrap frame from its private stdin pipe, hardens itself, authenticates to the reviewer and can only send four messages: `request`, `execute`, `finish` and nothing else. Anything it learns about the job (id, fence, revision) comes from the reviewer.
- **Transport**: Linux Unix socket in a 0700 directory, verified by SO_PEERCRED. Windows local-only named pipe, first and only instance, remote clients rejected, protected DACL for the current user only, effective ACL read back and compared, client pid, token user and logon session verified against the live spawned child.
- **Session**: HMAC-SHA256 challenge and response in both directions over a fresh 256-bit secret delivered on the worker's private stdin pipe.

## OS-enforced isolation, by platform

- Linux: new session so there is no controlling terminal, non-dumpable so same-user processes cannot ptrace or read its memory, and Landlock (hard requirement, fail closed) denying every filesystem access, plus TCP bind and connect where the kernel supports it. The reviewer is also non-dumpable.
- Windows: no console (DETACHED_PROCESS), std-only handle inheritance. Filesystem isolation is not enforced. Windows review stays disabled by default and runs only behind the `windows-review` feature in CI.

## Test plan

Each Linux review test has a Windows equivalent with the same name, enforced by scripts/check_expected_tests.py, which fails when an expected case did not run or did not pass. Isolation probes run only where the OS mechanism exists. Parity gaps are listed in docs/verification.md, not hidden.
