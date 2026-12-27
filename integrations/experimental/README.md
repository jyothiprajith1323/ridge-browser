# Experimental browser adapter

Off by default. It answers one question for an assistant: does a packaged Ridge page open?

```sh
RIDGE_EXPERIMENTAL_BROWSER=1 node integrations/experimental/ridge_browser_mcp.ts --enable-experimental
```

Add `--allow-screenshots` for `fixture.screenshot`, and `--audit /absolute/file.jsonl` for a log of fixed words. Without both the variable and the first switch it exits with code 3.

Not implemented: reading public documentation or any other address (the 0.12 gate allows no network path), local servers, workspace search. Absent on purpose: scripts, clicks, typing, forms, cookies, profiles, shell commands, approval. See [MCP integration](../../docs/mcp-integration.md) and [headless work](../../docs/headless-wsl.md).
