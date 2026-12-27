# Claude Code setup

Needs Claude Code, Node 22.18 or later and a release build. The script registers one server, `ridge`, for your user.

```sh
cargo build --release --locked
node integrations/register/register.ts status  claude
node integrations/register/register.ts install claude --binary "$PWD/target/release/ridge" --dry-run
node integrations/register/register.ts install claude --binary "$PWD/target/release/ridge"
node integrations/register/register.ts verify  claude
```

Then **start a new session**. A running one does not see the server, and `/mcp` reconnect does not find it.

## What it does

1. Starts the program and checks that it offers exactly the four restricted tools.
2. Copies it to `~/.local/share/ridge/mcp/<hash>/` (Windows: `%LOCALAPPDATA%\Ridge\mcp\<hash>\`), so a rebuild does not break a session.
3. Copies `~/.claude.json` to `~/.local/share/ridge/backups/`, private to you. **The backup can hold tokens of other servers**: delete it when you are satisfied.
4. Runs `claude mcp add-json ridge … --scope user`.
5. Checks that every other server, the account entry and the settings file, which holds your hooks, are unchanged. If not, it takes its own entry back, or puts the earlier one back.

Running it again changes nothing. With a newer build it replaces its own entry, unless you added settings to that entry by hand: then it stops and says so, because the replacement would drop them. A server called `ridge` that the script did not add is left alone.

## Going back

```sh
node integrations/register/register.ts uninstall claude
```

or `claude mcp remove ridge --scope user`. Do not copy the backup over `~/.claude.json` while any session runs: sessions write to that file all the time. Use the backup to compare.

## Permissions

Claude Code writes the dots as underscores. To allow the reading tools without a question, or to block the server in one project:

```json
{ "permissions": { "allow": ["mcp__ridge__guide_read", "mcp__ridge__draft_list"] } }
```
```json
{ "permissions": { "deny": ["mcp__ridge__*"] } }
```

## Windows

Windows and each WSL distribution have separate homes, so register in each one you choose. The script does not look for others. On Windows run the same commands with a `ridge.exe` built there and `claude.exe` on the path. If Claude Code is installed only as a script, use `claude mcp add ridge --scope user -- C:\absolute\ridge.exe mcp`. Claude Code 2.1.357 on Windows registered and connected on 2026-12-27.
