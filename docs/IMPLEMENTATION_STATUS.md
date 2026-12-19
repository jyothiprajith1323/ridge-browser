# Implementation status

- 0.2 introduced process-local policy, the isolated fixture MCP interface, dashboard, desktop launcher and headless checks.
- 0.3 added local workspace metadata, explicit backup and restore, schema validation and an opt-in MCP event log.
- 0.4 adds schema 2 with a one-way verified migration, a typed job lifecycle enforced in Rust and in the database, leases with fencing, explicit idempotent reconciliation, trusted local job commands and content-free job events. See [storage](storage.md).
- No persistent agent permissions, approvals or review grants. MCP tools are unchanged.
- Outstanding: authenticated reviewer IPC (design in storage.md), job retention and pruning, a process-level audit of non-job rejections such as stale attempts, native desktop and extension verification, an installed-assistant check, porting scripts/check_mcp.py to mcp 2.x, upstream patch rehearsals and security review. The company pilot remains blocked.

See [next task](NEXT_TASK.md) and [architecture gates](architecture.md).
