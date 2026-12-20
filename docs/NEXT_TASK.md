# Next task

Run `apps/native-shell/scripts/live-check.ps1 -Isolated` as a standard user on a disposable Windows test desktop with no real accounts, to cover the rows still blocked in [native-shell](native-shell.md) and to complete the script for the first time. Then look into the prototype's startup time. Decide how to treat any row that cannot be tested.

Keep it local: no general browsing, accounts, agent bridge, approval integration, signing or release. Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the MCP tool list unchanged.

Also open: a screen-reader review; a human check of the companion on real Windows and Wayland; Windows worker isolation; the cause of the one companion startup timeout seen in 0.10.
