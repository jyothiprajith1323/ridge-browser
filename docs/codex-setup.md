# Codex setup

As for [Claude Code](claude-code-setup.md), with `codex`:

```sh
node integrations/register/register.ts install codex --binary "$PWD/target/release/ridge"
node integrations/register/register.ts verify  codex
```

Then start a new Codex session.

Differences:

- The file is `~/.codex/config.toml`. `auth.json` is never opened.
- `codex mcp add` replaces an entry of the same name without asking, and `codex mcp list` says "enabled" without starting anything. The script therefore looks before it adds, and `verify` asks Codex's app server to connect. That needs no sign-in and calls no model. The app server is marked experimental and leaves state files in the Codex folder.
- Codex asks before each call unless a tool is marked read-only. `guide.read` and `draft.list` now are. To set it yourself:

```toml
[mcp_servers.ridge.tools."draft.create"]
approval_mode = "prompt"
```

  An update stops when it finds such a rule, so that the rule is not lost. Note it, uninstall, install, and add it again.
- Going back: `node integrations/register/register.ts uninstall codex`, or `codex mcp remove ridge`.
- On Windows the file is `%USERPROFILE%\.codex\config.toml`. **Not tested on Windows.**
