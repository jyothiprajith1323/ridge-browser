# Next task

Build the [0.11 native Windows prototype](native-prototype-v011.md) as specified, and nothing beyond it. First check the unverified assumption: that a standard Windows CI runner can run WebView2 with a window. Respect the stop conditions. Do not distribute, sign or release anything.

Before any public distribution of anything, a person must be named to own security updates and a patch-time target agreed; see the [engine decision](windows-engine-decision.md). No Chromium fork or source build.

Also open: a screen-reader review; a human check of the interface on real Windows and Wayland with a physical keyboard; Windows worker isolation. Approval stays as decided in [approval-decision](approval-decision.md). Keep the companion's permissions at `storage` and `sidePanel`, Windows review disabled and the MCP tool list unchanged.
