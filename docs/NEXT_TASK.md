# Next task

Build the trusted reviewer as a separate local process that follows the identity design in docs/storage.md. Start with a synthetic, in-memory approval service reachable only over an owner-only local endpoint, with deterministic tests for peer identification, exact-operation binding, single use, expiry and voiding on fence change. Add stale-attempt audit events and job retention. Port scripts/check_mcp.py to mcp 2.x. Run the graphical launcher and extension checks in an isolated session. Keep the MCP tool list unchanged until that review.
