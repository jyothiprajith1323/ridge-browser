# Ridge design system

Ridge looks like an instrument: near-black surfaces, off-white text, one red, dot-matrix lettering and nothing decorative that costs time or attention. This page is the reference; [`design/tokens.json`](../design/tokens.json) holds the values, and `node scripts/check_tokens.mjs` fails CI when a token pair loses contrast or when a listed file uses a colour that is not a token: the companion and dashboard stylesheets, the native XAML and `logo.svg`. It does not see inline styles in HTML, the dashboard's illustration (`ridge.svg`), the native fixture pages or colours written in C#.

Applied to the [dashboard](../apps/dashboard), the [companion](../apps/companion), the 0.11 prototype window and the native browser chrome described at the end.

## Colour

| Token | Value | Use | Contrast |
|---|---|---|---|
| `bg` | `#0B0B0D` | Window and page background | |
| `surface` | `#111113` | Panels, cards, list rows | |
| `surface-2` | `#18181B` | Controls, selected rows | |
| `hover` | `#232326` | Hover, the active tab's fill | |
| `divider` | `#303034` | Lines between things, **decoration only** | 1.5:1 on `bg`: never the only edge of a control |
| `control-border` | `#6A6A72` | Edges of fields | 3.3 to 3.7:1 |
| `text` | `#F5F5F5` | Text, active indicators | 14.4 to 18.0:1 |
| `text-muted` | `#A7A7AD` | Secondary text | 6.6 to 8.2:1 |
| `accent` | `#FF3B30` | The wordmark's stop, marks, progress | 5.0 to 5.5:1; 4.4:1 on `hover`, so never small text |
| `accent-text` | `#FF6B63` | Red words: BLOCKED, problems, the preview label | 5.6 to 7.1:1 |
| `on-accent` | `#0B0B0D` | Text on a red fill | 5.5:1 (white on red is 3.55:1 and fails) |
| `focus` | `#F5F5F5` | Keyboard focus ring | 14.4:1 or better |
| `tint-amber`, `tint-green`, `tint-teal`, `tint-blue`, `tint-violet` | `#E3B341`, `#8CC084`, `#5FBFB3`, `#7FA7F0`, `#B79CED` | Workspace pictures | 4.5:1 or better, checked |

The palette asked for was kept, with one change: `#303034` was meant as a border, but at 1.5:1 it cannot mark a control's edge, so fields use `control-border` and `#303034` became `divider`.

**Red has one meaning.** It marks the wordmark, the "preview" label, a refusal or a problem. Active tabs, selected rows and pressed workspace buttons are off-white, so the red in a BLOCKED origin line is never confused with selection.

## Type

- Interface: `system-ui, "Segoe UI Variable", "Segoe UI", Ubuntu, sans-serif`. Body 14 px, small 12 px, titles 20 px.
- Developer information (hosts, addresses, labels in capitals): `"JetBrains Mono", ui-monospace, "Cascadia Mono", Consolas, monospace`. Ridge ships no font files; JetBrains Mono is used when installed.
- Section labels: 11 px, capitals, 0.12 to 0.14 em tracking, `text-muted`.
- The wordmark is drawn from 5 × 7 dot glyphs (SVG in the companion, ellipses in WPF) with a red stop. The dashboard's large clock uses the same dot texture. No decorative face for body text.

## Space, shape, motion

- Spacing steps: 4, 8, 12, 16, 24, 32 px.
- Radius: 4 px for controls, 6 px for panels. No pill shapes, no nested cards.
- One picture: the dashboard's ridge illustration. No gradients elsewhere, no blur, no animated backgrounds.
- Transitions of 120 to 160 ms on hover and focus only; none while idle. `prefers-reduced-motion` turns them off.

## Components

| Component | Rule |
|---|---|
| Button | `surface-2` fill, `divider` edge, `hover` on hover. Its label identifies it, so the faint edge is allowed |
| Field | `control-border` edge, always visible |
| Workspace switch, tab | Off-white edge and underline (companion), off-white edge on `hover` (native); never red |
| List row | `surface`, `divider` edge, 6 px radius; actions as small buttons under the text |
| Origin line (native) | Drawn by the host outside every web view, monospace, from the view's source only |
| Empty state | One muted sentence saying what would appear and how |
| Error | `accent-text`, one sentence, no stack or path |
| Focus | 2 px `focus` outline, 2 px offset, on every control |

## Accessibility

Every token pair used for text meets 4.5:1 and every non-text indicator 3:1; the check enforces the table above. Keyboard paths and accessible names are covered by the companion checks (`check_reading.py`: every control named, add and cancel from the keyboard, no sideways scrolling at 200 % zoom or in a 160 px sidebar). The dashboard has a `forced-colors` rule for its dotted heading. The native shell's contrast colours have been drawn offscreen with one light theme; it has **not** been tried in Windows with a contrast theme on.

## Screenshots

Real renders of the application's pages with synthetic data, Chrome for Testing 159 under Xvfb, before and after this pass. The capture used a throwaway script (TypeScript on bun with `playwright-core`), not kept in the repository. Each size and scale had its own browser context with that viewport and device scale factor, and the script checked every image's pixel size against its label. An earlier capture did not apply its sizes and scales; an independent review caught that, and those images were replaced.

| Before | After |
|---|---|
| ![Before: new tab](screenshots/design/before-newtab-1366x768.png) | ![After: new tab](screenshots/design/after-newtab-1366x768.png) |
| ![Before: dashboard](screenshots/design/before-dashboard-1366x768.png) | ![After: dashboard](screenshots/design/after-dashboard-1366x768.png) |
| ![Before: sidebar](screenshots/design/before-sidebar-360x768.png) | ![After: sidebar](screenshots/design/after-sidebar-360x768.png) |

Also: [the sidebar at 160 px](screenshots/design/after-sidebar-160x768.png), [the new tab at 1920 × 1080](screenshots/design/after-newtab-1920x1080.png), [the new tab at 200 %](screenshots/design/after-newtab-1366x768-200pct.png) (2732 × 1536 pixels) and [the dashboard at 150 %](screenshots/design/after-dashboard-1366x768-150pct.png). Keyboard focus is not shown in any of them. The native shell's screenshots, on the 0.11 branch, predate this pass.

## Browser layout

The native chrome in `apps/native-shell/src/Ridge.Presentation` follows this. It runs in the [design preview](visual-acceptance.md) with a simulated page engine. The 0.11 prototype window does not use it yet, and general browsing stays off.

- **Sidebar, 256 units, or a 56-unit rail:** mark and wordmark, workspace, pinned tiles, new tab, groups and tabs, then the lists and settings. The site's name is under each title, because pages write their own titles.
- **Tab row, 48 units, instead of the sidebar if chosen:** workspace, pinned tiles, groups and tabs side by side, new tab, window buttons. The open tab has its bar on top. A line under a group ends where the group does.
- **Top bar, 48 units:** back, forward, reload or stop; the address field, which starts with the origin as the engine reported it and ends with Save; site permissions and settings; window buttons.
- **Content:** the page, or one of the surfaces Ridge draws: home, settings, a list, or the reason a page is not shown.
- **Status line:** never over the page. A refusal goes directly under the top bar, any other message under the page.

How it behaves is in the [interaction model](interaction-model.md); the keys are in [keyboard shortcuts](keyboard-shortcuts.md).

### Native parts

| Part | Rule |
|---|---|
| Mark | One ridgeline repeated below itself, in dots, with a red summit. `logo.svg` is for dark surfaces only |
| Icons | 16-unit grid, one line weight, drawn in `Icon.cs`. No icon font |
| Dot pictures | 7 × 7, for workspaces and states. Sharpest at multiples of 7 units |
| Workspace colour | `tint-*`, on the picture only. The name is always there too. None is red |
| Primary button | Off-white fill, one per view. Danger: `accent-text` words and edge |
| Setting | A control only when it works; a fixed fact shows its value; the rest says NOT BUILT |
| Tooltip | The command, its key and, when it is off, why |
| Home background | Dots or lines in `control-border` at low strength, still. Optional, and absent in a contrast theme |
| Chosen and focused | Chosen is a fill with a bar or a tick. The off-white ring outside a control is for keyboard focus |
| Contrast theme | Windows' own colours replace every brush |
