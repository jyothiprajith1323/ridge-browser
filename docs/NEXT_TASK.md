# Next task

Make the workspace usable for real reading without widening what Ridge can see. Decide on paper first how a person adds their own pages: the companion has no `tabs` or host permission today, and saving the current address needs at least `activeTab` on an explicit click. Compare that with starting the standalone shell described in [architecture](architecture.md). Either way: no history or cookie access, no content script, synthetic tests, and a permission audit that fails on any addition.

Also open: a screen-reader and contrast review of the companion and the desktop windows, a human check on real Windows and Wayland desktops with a physical keyboard, and Windows worker isolation. Approval stays as decided in [approval-decision](approval-decision.md). Keep Windows review disabled and the MCP tool list unchanged.
