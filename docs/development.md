# Development

Start on Linux or Ubuntu under WSL2. Put the checkout in the Linux filesystem, for example ~/dev/ridge-browser. Use one distro at a time on memory-constrained machines. Install stable Rust, rustfmt and Clippy. Run the commands in the README. On smaller machines use CARGO_BUILD_JOBS=2.

Use a separate checkout with native Windows tooling for Windows-specific IPC, credential services and the eventual desktop build. Share changes through Git. Avoid sharing target directories between platforms. A full Chromium checkout is unnecessary for the policy work.

## Next milestone

Separate simulated agents from the reviewer at the API boundary. Keep the connector in memory. Add compile-fail examples for forbidden methods, two distinct editors with equal roles and different identities, and rejection of cross-session or restarted broker handles. Keep expiry deterministic and the replay/concurrency tests intact. Defer live connectors and MCP until this interface has been reviewed.

## Verification

Run format checks, strict Clippy, debug and release tests and the example. Report the actual platform and commands. Keep real credentials, account names, workstation data, private repositories and browser artifacts out of source control.
