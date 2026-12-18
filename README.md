# Ridge Browser

A proposed standalone browser with a Rust policy broker for agent workflows. Ridge is a working name.

**Current milestone: offline authorization model.** This repository runs a small, deterministic demo. No browser, service, MCP server, authentication or network access is included. Do not connect this prototype to real accounts.

## Try it

Use stable Rust with Cargo. No third-party crates or browser downloads are required.

```sh
cargo run --locked --offline
cargo test --locked --offline
cargo fmt --check
cargo clippy --locked --offline --all-targets -- -D warnings
```

The demo simulates a public read, denied private read, denied write, an approved one-time edit, replay rejection and an emergency stop. The in-memory fixture resets on exit.

## Design

- [Architecture, threat model, diagrams, release gates and 24 references](docs/architecture.md)
- [Development setup and next milestone](docs/development.md)
- [Security limitations](SECURITY.md)
- [Claude Code handoff](CLAUDE.md)

The intended desktop target is a minimally modified Chromium build. That decision is subject to upstream patch and performance rehearsals. The human's signed-in profile stays outside the agent control path.

## Project status

Pre-alpha. Source is public for review. License and redistribution terms are pending. Do not submit third-party code or confidential information.
