# Security status

This prototype is a local test harness. Never grant it access to a browser, vault, user profile or production service.

The caller supplies simulated roles. Review and execution share a process. Handles are predictable counters local to one broker lifetime. Approval is per immutable fixture proposal, with no identity authentication, durable logging, crash recovery or external delivery semantics. The demo automatically accepts its synthetic example. It must never be reused as a real approval flow.

Before adding IPC, require distinct authenticated identities, reviewer isolation, session-bound opaque handles, strict request limits, and a test proving a stale handle cannot authorize any operation after restart. See the release gates in docs/architecture.md.

Use GitHub private vulnerability reporting if enabled. If unavailable, request a private reporting channel from the maintainer without including sensitive details. Do not post credentials, personal data or exploit details in public issues.
