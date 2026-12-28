# Ridge interaction model

How the native shell behaves: what is on screen, what each action does and where the keyboard goes. The behaviour comes from `apps/native-shell/src/Ridge.Experience`; `ShellModel` holds the state and runs every command. It was read from the code, not observed in a running window.

Unmarked text is in that code or in the views of `Ridge.Presentation`. **Layout** marks the arrangement of the window and the preview. The rules in the model have automatic tests; focus movement, dragging and screen-reader output have been compiled and read, not tried by hand. See [visual acceptance](visual-acceptance.md) for what was looked at.

## Surfaces

| Part (layout) | Contents |
|---|---|
| Sidebar, 256 px, full height, left | Wordmark, workspace button, pinned tiles, new tab, groups and tabs; at the foot recently closed, bookmarks, reading list, history, settings |
| Rail, 56 px | The collapsed sidebar |
| Tab row, 48 px, above everything | Replaces the sidebar with horizontal tabs: workspace button, pinned tiles, groups and tabs, new tab, search tabs, window buttons |
| Top bar, 48 px | Back, forward, reload or stop, address field with origin chip and save button, permissions, settings, window buttons. With horizontal tabs also a button for the lists |
| Content cell | One surface at a time |
| Status line | A refusal appears directly under the top bar, any other message under the content |

The surfaces are the page, settings, bookmarks, reading list, history, downloads and recently closed tabs. Running a list's command again returns to the page. The home screen, settings and lists are drawn by WPF; they are not web pages (layout). While settings or a list is open, commands that change the open tab are refused, and Ctrl+W closes the settings or list instead.

## What hides the web view

The web view is a separate native window and would cover anything WPF draws in the same place. The host may show it only when all of these are true: the page surface is selected, no overlay is open, the tab has an address, the tab is awake, and its state is Ready. The model names the tabs that may be shown, none, one or two, and the engine may still keep it hidden. Loading therefore hides it, including a reload that the engine reports as loading.

The overlays are drawn in the content cell: the palette (Ctrl+K), tab search (Ctrl+Shift+A), the choice of a second page (Ctrl+Shift+B), the workspace editor (Ctrl+Shift+N, or Edit workspace), the name of a profile, the question before a profile switch and the delete confirmation. One is open at a time. A command closes the palette or tab search first. While the workspace editor or the delete question is open, commands are refused and the sidebar and toolbar do not respond until it is finished or cancelled, so nothing typed is lost. The origin stays readable and the window buttons keep working. Small menus are separate popup windows and leave the page visible (layout).

## Two pages

**Split view** shows two tabs of one workspace side by side. Each keeps its own checks and its own line with the origin the engine reports. That line and the page get their places from one function, `PaneLayout`, so no web view can cover it. The active page has the brighter line; the address field is always about that one. The divider moves with the mouse or the arrow keys, from a quarter to three quarters. The pages can be swapped, either can be closed, and one command goes back to a single page. Both tabs have a mark in the tab list. When the page area has no room for two pages of 320 units, one is shown and the pair is kept.

**Quick Look** opens a link with Shift+click beside its page. It is in no list and leaves no history. Escape closes it and its view. "Open as tab" keeps the same view, so nothing loads again. Only a request the engine reports as a real Shift+click opens it; every other window a page asks for stays refused.

Both are unavailable, with the reason, until the page engine reports `Split` and `Peek`.

**Page widths** lay one page out 390, 820 or 1280 units wide in the middle of its area, or at full width. The bar for it is under the page and is opened from Ctrl+K. Closing it gives the page all its room back. The page is told nothing and gets no rights: only its edges move. It is not available beside a second page.

## Vertical or horizontal tabs

Settings > Tabs > Tab layout chooses, and so does "Switch between vertical and horizontal tabs" in Ctrl+K. Vertical is the default. It is the same list in both: order, groups, pins, dragging, menus and keys do not change.

- Horizontal tabs share the row, from 208 units down to 140 each. The open tab, and one that plays sound, has at least 184, so that its site can be read beside its buttons. After that the row scrolls, with the wheel or by moving through the tabs, and a line at either end says that more tabs are out of view. New tab and the button for searching all tabs stay at its end. Tabs keep their width while the pointer is on the row, so the next close button comes under it.
- A line under a group's name and its tabs shows where the group ends. The open tab has its bar on top.
- The lists at the sidebar's foot are in one button in the toolbar. Collapsing the sidebar is unavailable, with that reason.
- Under 1100 units the wordmark and the workspace's name go. The workspace's picture stays.
- Focus mode hides the row, and the window buttons move to the toolbar.

## Tab life cycle

Each workspace holds up to 200 tabs and always has at least one. Closing the last tab replaces it with a new one; it does not close the window.

"Word" is what the row's spoken text adds after the title and host.

| State | Word | Look | Action |
|---|---|---|---|
| Home (no address) | None | Home screen | Type an address or choose a saved one |
| Restored, not opened | None | Row only | Selecting the tab opens it |
| Loading | "loading" | Progress mark; panel drawn by Ridge | Stop |
| Ready | None | The web page | Reload |
| Blocked | "blocked" | Reason on a panel, in the refusal colour | Reload tries again |
| Failed, Offline | "stopped", "not reachable" | Reason on a panel | Reload tries again |
| Asleep (a flag on any page) | "asleep" | Quiet row; panel drawn by Ridge | Selecting it, or Reload, opens it again |

- The spoken text also says "pinned", and "muted" or "playing sound". Muted wins when both apply.
- A restored or sleeping tab opens when it becomes the active one, however that happens. Other restored tabs stay unopened. A blocked, failed or offline tab is not tried again until Reload.
- Closing the active tab selects the next tab in the list, or the previous one if it was last.
- Closed tabs with an address go to that workspace's recently closed list: 25, newest first, in memory only. Reopening puts the tab back where it was, with its pin and with its group if that still exists.
- Close other tabs keeps pinned tabs.
- An engine with a sleep timer says how long it waits, and settings show that time. A tab on screen never sleeps by itself, and one that plays sound stays awake.

**Old tabs.** Off by default. Settings > Tabs can offer to close tabs not used for 7, 14 or 30 days. The offer appears when Ridge starts or the setting changes; nothing closes until it is accepted. Pinned tabs, new tabs and the tab open in each workspace stay. "Undo" puts all of them back where they were, without opening them. While this is on, the time each tab was last used is saved in the session file.

## Tab order

1. Pinned tabs come first, then each group in the order it was made, then ungrouped tabs. Within a section the order is the person's.
2. A pinned tab cannot be in a group: pinning ungroups it, and grouping unpins it.
3. New tabs open at the end or, if that setting is chosen, after the current tab and in its group.
4. A duplicate follows the original in the same group. A pinned tab's duplicate is not pinned.
5. Empty groups disappear.
6. Next and previous go round the whole list, including collapsed groups, and open the group they land in. Ctrl+1 to Ctrl+8 go by position and Ctrl+9 to the last tab.

## Drag and its keyboard equivalent

A tab dropped beside another takes its place, pinned or not, and its group. A drop beside a tab in another workspace does nothing.

| By pointer | By keyboard |
|---|---|
| Move within a section | Ctrl+Shift+Page Up, Ctrl+Shift+Page Down; stops at the section's edge |
| Move into or out of Pinned | Ctrl+Shift+P |
| Move into a new group, or out of one | Ctrl+K, or the tab menu |
| Move to another workspace (menu, not drag) | The tab menu |
| Reorder workspaces | Ctrl+K, the workspace menu, or Settings > Workspaces |

## Profiles

Another profile or a guest session takes the place of this one only after a question that says what closes. No tab, note or saved page goes along. While the old pages close, the question stays and no command runs. When it fails, this profile stays.

## Workspaces

A workspace is a named set of tabs, groups, shortcuts, recently closed tabs and one note. There can be 20, with unique names of up to 40 characters. The first start has Personal, Development, Research, Study and Projects.

**Workspaces are not a security boundary.** They separate work, not data. Every workspace uses the same profile, so a site sees the same cookies and sign-ins in all of them.

Bookmarks, the reading list and history belong to all workspaces. Saved links lose everything after `?` or `#`. The message says so when something was cut. Ctrl+Alt+Down and Ctrl+Alt+Up go round them. Deleting asks first and removes the tabs, shortcuts and note. The message has an Undo button, and "Undo the last delete or tidy" stays in Ctrl+K until Ridge closes or something else is deleted. Its pages load again. The last workspace cannot be deleted.

## Address field

Enter reads the text on this computer. **No search engine is contacted**, and nothing refused is sent anywhere.

| Typed | Result |
|---|---|
| Nothing | Nothing happens |
| An https address, or a name with a dot | Opens in the current tab if the engine allows it; `https://` is added when missing |
| Words, or a name without a dot | Refused: it is not an address, and nothing was sent |
| Another scheme, such as `http://` or `mailto:` | Refused: only https |
| A user name or password, a numeric address, or international characters in the name | Refused, with the reason |
| Control characters, spaces in an https address, or more than 2,048 characters | Refused, with the reason |

A refusal goes to the status line as an alert, under the address field, and leaves the current page alone. The typed text stays in the field while it is being corrected. Saved links and palette addresses open in the current tab only if it is on the home screen, otherwise in another tab.

**Origin chip.** While settings or a list covers the page, the field names that screen and shows no origin, because the page is not what is on screen. Otherwise it shows only the origin and connection the engine reports: none, local, secure or a problem. It never shows typed text or a page title. The origin is cleared when Ridge starts opening an address and stays empty until the engine reports.

**Save.** The button at the end of the field opens a menu: bookmarks, reading list, or this workspace's shortcuts. A tick marks where the page already is.

## Palette

- A sum, such as `18*42` or `(2+3)/4`, shows its answer first. Enter copies it. It uses + - * / and brackets, works on this computer, and is rounded to ten decimals.
- With nothing typed: up to five other tabs from this workspace, then every command that can run now.
- With text: open tabs in all workspaces, workspaces, commands, this workspace's shortcuts, bookmarks, reading list, history (a setting), settings and note lines. Every word must match, and the best title match comes first, up to 40.
- An address is offered as the first row. A refused one shows its reason and cannot be run.
- Commands that cannot run now come last, in a quieter colour, with the reason. Choosing one says the reason and leaves the palette open.
- A setting opens its section. A note line switches to its workspace.
- Tab search lists tabs only. Nothing typed in either leaves the computer.

## Focus movement

The model asks for focus in one case: New tab and Edit address (Ctrl+L) put the caret in the address field. The window does the rest:

| Event | Focus goes to |
|---|---|
| F6, Shift+F6 | Sidebar, top bar, content and the second page when there is one, in a circle. Focus mode has no sidebar |
| Page starts to load | The heading of the loading state, never a button. The page when it is ready |
| Tab key into the tab list | The open tab |
| The page has the focus | It stays there, whatever the engine reports about this or another tab |
| Tab closed from its row | The row that takes its place |
| Tab closed with Ctrl+W | The new active tab's content, or its row when the sidebar had the focus |
| Overlay opened | Its first field; on the delete question, Keep workspace |
| Overlay closed | Cancelled: where focus was before. Used to go somewhere: the content |
| Menu closed | The control that opened it, or the nearest row when the action removed it |
| Anything else that removes or hides the focused control | The nearest row in the sidebar, or what the page area shows |

Shift+F10 opens the menu of the focused tab or workspace, and Delete closes the focused tab.

## Escape

An open menu or panel closes first. In the address field the first press puts the address back and the next leaves the field. After that, one step per press: close the overlay; leave settings or a list; close Quick Look; clear the status line; end focus mode. Escape does not stop loading. While a page has the focus Escape belongs to the page, for its own dialogs, unless Quick Look or a panel is open. Focus mode then ends with its key or its button.

## Screen readers

The model announces every status message, which covers refused input, trouble the engine reports in the active tab, anything a page asked for and was refused, saved links, cleared lists, a deleted workspace, closed old tabs, a changed key and focus mode. It also announces the workspace's name after Ctrl+Alt+Up or Ctrl+Alt+Down.

Tabs say their group, their place ("3 of 12") and whether they are one of two pages shown. Dialogs report themselves as dialogs. Searches in settings and lists say how much they found.

Closing, moving and pinning a tab with a key are announced without filling the status line. A message is cleared when another tab opens.

It does not announce changing, muting or reopening a tab, a page finishing, trouble in a background tab, or a workspace chosen from the menu or palette. The sidebar's tab control does report itself as a tab, and reports when it becomes the open one. Tab and palette rows have full spoken text. Refusals are spoken at most once every three seconds, so that a page cannot flood a screen reader.

## Focus mode

Ctrl+Shift+F turns it on or off, and Escape ends it as its last step. The sidebar goes; the tab and the toolbar stay, so the origin is always in view. On the home screen the clock, the date if it is on, the search field, the note and a button to end focus mode are left.

## Window sizes

| Size | Behaviour |
|---|---|
| Wide | Sidebar or rail, as chosen with Ctrl+B |
| Narrow | Always the rail. The person's choice is kept separately. Below 900 units |
| Short | Pinned tabs scroll with the tab list; the workspace button, New tab and foot stay in place. In a sidebar under 600 units the rail puts its lists in one menu |

"Start with the sidebar collapsed" decides the first state. A change made with Ctrl+B is not saved.

## Real, simulated and not built

| Status | What |
|---|---|
| Real, in the model | Tabs, groups, workspaces, saved links, history in memory, palette, settings values, address reading, and the saved session (plain text, addresses without anything after `?` or `#`) |
| Real in the model, waiting for the engine | Split view, Quick Look, page size |
| Real in the window, waiting for the host | Profiles and assistants. Without a connection the pages explain them and offer nothing. The window can take rights from an assistant and never give them; for that it shows the command |
| Simulated in the design preview (layout) | Pages, sound, sleep, permissions, profiles and assistants. The preview is permanently labelled |
| With no engine connected | Every address is refused. Back, forward, reload, stop, mute and sleep are unavailable, with a reason |
| Stated in settings, enforced by the engine host | Downloads, site permissions and windows opened by pages are always refused |
| Not built | Find on a page, a download folder, memory by tab, updates |

The [0.11 prototype](native-shell.md) is a separate window with two fixed local pages. It does not use this model.
