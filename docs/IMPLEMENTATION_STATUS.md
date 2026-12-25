# Implementation status

- 0.2 introduced process-local policy, the isolated fixture MCP interface, dashboard, desktop launcher and headless checks.
- 0.3 added local workspace metadata, explicit backup and restore, schema validation and an opt-in MCP event log.
- 0.4 added restart-safe synthetic jobs, leases, fencing, reconciliation and the schema 2 migration.
- 0.5 adds local human review on Linux ([review](review.md)): separate reviewer process, uid and pid peer checks, HMAC session authentication, SHA-256 bound single-use in-memory approvals and a transactional resume. Schema 3 adds review events, content-free stale-attempt events and bounded terminal-job retention (`job prune`). v0.4 simulations are isolated as legacy. The MCP tools and permissions are unchanged. scripts/check_mcp.py runs on mcp 1.29.0 and 2.4.0.
- Outstanding: Windows review (named pipe, ACL and client token checks), isolation from same-user attackers (separate account or sandbox for the worker, no shared terminal), an authenticated database, a reviewer window instead of a terminal prompt, connecting review to real operations, native desktop and extension verification, an installed-assistant check, upstream patch rehearsals and security review. The company pilot remains blocked.

See [next task](NEXT_TASK.md) and [architecture gates](architecture.md).
