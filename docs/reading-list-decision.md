# Decision: how a person adds their own pages (0.9)

Status: decided before the code. **Choose manual entry.** The extension keeps exactly `storage` and `sidePanel`. Sources were read on 19 December 2026.

## Options

| | Typed or pasted link | `activeTab` on invocation | Standalone Windows shell |
|---|---|---|---|
| New permission | None | `activeTab` | Not applicable |
| What Ridge learns about pages | Only what the person puts in the field | URL, title and favicon of the current tab after a gesture, plus temporary host access to its origin | Everything; Ridge would be the browser |
| Effort to the workflow | One milestone | One milestone, plus a changed entry point | Many months and ongoing |
| Security update duty | The person's Chromium | The person's Chromium | **Ridge's**, for every release |
| Failure if wrong | A bad entry in a local list | A compromised extension can read a page the person invoked it on | Users run a vulnerable browser |

## activeTab

[Chrome's documentation](https://developer.chrome.com/docs/extensions/develop/concepts/activeTab) describes temporary access to the active tab when the person invokes the extension.

- **Gestures.** Executing the action, a context menu item, a `commands` shortcut or an omnibox suggestion. A button inside our sidebar or new-tab page is not in that list, so an "Add this page" button there would not receive a grant.
- **Lifetime.** Access lasts while the person is on that page. Navigating within the same origin keeps it; moving to another origin, or closing the tab, revokes it.
- **What it exposes.** `url`, `title` and `favIconUrl` become readable on that tab ([tabs](https://developer.chrome.com/docs/extensions/reference/api/tabs)), the extension gets host permission for the origin, and with `scripting` it could inject code. No install warning is shown, which is convenient and also means the person is not told.
- **Action conflict.** Ridge binds its toolbar action to opening the sidebar (`setPanelBehavior`). Using that click to also mean "capture this page" would give one gesture two effects. Another gesture would need a context menu permission or a shortcut, and the shortcut Ridge suggested in 0.8 was not registered in the tested setup. Whether an action click that opens the panel also grants `activeTab` was not tested.

It would save one paste. That does not yet justify reading page addresses. It can be reconsidered as its own decision, with its own test that the grant is used only for the address the person confirms.

## Standalone shell

Still the goal in [architecture](architecture.md). It is not a way to ship a reading list: it changes who must deliver security fixes. The cost is assessed in [standalone-feasibility](standalone-feasibility.md), and no Chromium source build happens on this laptop.

## Manual entry: the rules

- Absolute `https://` only, parsed by the platform URL parser. User names, passwords, control characters, spaces, backslashes and other schemes are refused.
- The query and fragment are **not stored**. The exact address to be saved, and the host, are shown before Save. Paths can still hold private information; the form says so.
- No clipboard API. The person types or pastes.
- Nothing is fetched: no title, favicon, preview or check.
- Saving never navigates. Only an explicit Open creates a tab, and Ridge never tracks that tab.
- Links are stored unencrypted in the profile. Workspaces organise; they do not isolate.
