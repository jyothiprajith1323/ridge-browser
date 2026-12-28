# Keyboard shortcuts

The keys of the browser chrome in `apps/native-shell/src/Ridge.Presentation`. They come from one list, `Commands.cs`, which also feeds the buttons' tooltips, the palette and Settings > Keyboard shortcuts.

**Changing a key.** In that settings page choose a command's key and press the new one. Backspace removes it, Escape cancels, and "Reset all to default" undoes every change. A key needs Ctrl or Alt, or is a function key. Refused, with the reason: a key another command has, keys for editing text, keys with a fixed meaning (F2, F5, F6, Ctrl+1 to Ctrl+9, Shift+F10, Alt+F4), and Ctrl+Alt with a letter, digit or sign, which types a character on some keyboards. This page lists the defaults.

The chrome is used by the design preview today. The 0.11 prototype window does not use it. The WPF web view raises the keys pressed inside a page on the window as well, and the window's own handler is the only place that acts on them. A key that is held down runs its command once, except those that move along: next and previous tab or workspace, moving a tab, and the size of the page. That a key held inside a page is recognised as held is not verified yet.

## Tabs

| Keys | Action |
|---|---|
| Ctrl+T | New tab, with the caret in the address field |
| Ctrl+W | Close tab |
| Delete | Close the focused tab in the tab list |
| Ctrl+Shift+T | Reopen closed tab |
| Ctrl+Shift+D | Duplicate tab |
| Ctrl+Tab, Ctrl+Shift+Tab | Next, previous tab |
| Ctrl+1 to Ctrl+8 | Go to tab by position |
| Ctrl+9 | Go to last tab |
| Ctrl+Shift+A | Search tabs in every workspace |
| Ctrl+Shift+P | Pin or unpin |
| Ctrl+M | Mute or unmute |
| Ctrl+Shift+Page Up, Page Down | Move tab earlier, later within its section |

## Navigation

| Keys | Action |
|---|---|
| Ctrl+L | Edit address |
| Enter in the address field | Open it. Words are not sent anywhere |
| Alt+Left, Alt+Right | Back, forward |
| Ctrl+R, F5 | Reload |
| Alt+Home | Show home screen |
| Ctrl+=, Ctrl+-, Ctrl+0 | Page larger, smaller, at 100%. Unavailable until the page engine reports that it can |

## Two pages

Unavailable until the page engine reports that it can.

| Keys | Action |
|---|---|
| Ctrl+Shift+B | Open another tab beside this page |
| Ctrl+Alt+Right | Go to the other page |
| Shift+click on a link | Quick Look |
| Left, Right on the divider; Enter | Move it; put it in the middle |

## Workspaces

| Keys | Action |
|---|---|
| Ctrl+Alt+Down, Ctrl+Alt+Up | Next, previous workspace |
| Ctrl+Shift+N | New workspace |

## View and lists

| Keys | Action |
|---|---|
| Ctrl+K | Commands and search |
| Ctrl+B | Collapse or expand the sidebar. Not with horizontal tabs |
| Ctrl+Shift+F | Focus mode |
| Ctrl+, | Settings |
| F1 | Keyboard shortcuts |
| Ctrl+Shift+O | Bookmarks |
| Ctrl+Shift+E | Reading list |
| Ctrl+H | History |
| Ctrl+J | Downloads |

## Saving

| Keys | Action |
|---|---|
| Ctrl+D | Bookmark this page |
| Ctrl+Shift+S | Add to the reading list |

## Moving around

| Keys | Action |
|---|---|
| F6, Shift+F6 | Sidebar, toolbar, page and the second page when there is one, in a circle. Focus mode has no sidebar |
| Tab, Shift+Tab | Next, previous control. Pinned tabs are one stop and the tab list another |
| Up, Down in the tab list; Left, Right with horizontal tabs | Next, previous tab |
| Home, End in the tab list | First, last tab |
| Shift+F10 | Menu of the focused tab, group or workspace |
| F2 | Rename the focused group |
| Up, Down, Page Up, Page Down in the palette | Choose a row. The caret stays in the field |
| Esc | One step: restore the address, leave the address field, close what is on top, leave settings or a list, close Quick Look, clear the message, end focus mode. Inside a page Escape is the page's own, unless Quick Look or a panel is open |

Typing a letter while the home screen has focus starts a search with it.

## Without a key

Find on this page is not built. Swap the two pages, show only one, keep or close Quick Look, open profiles or assistants, stop assistants, switch between vertical and horizontal tabs, undo the last delete or tidy, close tabs not used for a while, put tab to sleep, close other tabs, put a tab in a new group or take it out, stop loading, edit, delete or move the workspace, recently closed tabs, add to workspace shortcuts, clear history and forget closed tabs are in Ctrl+K. Adding a tab to an existing group and moving it to another workspace are in the tab menu (Shift+F10).
