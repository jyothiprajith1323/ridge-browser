# Next task

Run `apps/native-shell/scripts/live-check.ps1` as a standard user on an isolated Windows test desktop with no real accounts, fix what it finds and record the results in [native-shell](native-shell.md). Decide how to treat the rows that cannot be tested there. Until then 0.12 is a no-go: add no features to the prototype.

Keep it local: no general browsing, accounts, agent bridge, approval integration, signing or release. Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the MCP tool list unchanged.

Also open: a screen-reader review; a human check of the companion on real Windows and Wayland; Windows worker isolation; the cause of the one companion startup timeout seen in 0.10.
