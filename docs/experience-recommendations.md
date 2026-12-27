# What to add, change or remove next

27 December 2026. Suggestions, with the owner's answers of the same day.

## Decided

The owner accepted every pick below and asked for one more: **horizontal and vertical tabs, as a choice**.

| Answer | Items |
|---|---|
| Yes, written in this branch | 1 undo, 2 changing keys, 3 sums, 4 old tabs, 13 settings headings, 14 one Save button, 15 downloads button, 16 profile button, tab layout |
| Yes, needs the page engine first | 5 split view, 6 quick look, 7 developer bar |
| Yes, needs real websites first | 8 site panel, 9 ad and tracker blocking |
| Yes, Session 3's area | 18 newer MCP version, 19 assistants page, 20 read-only switch |
| Yes, only after a security review | 21 sharing a page with an assistant |
| Later | 10, 11, 17 |
| No | 12, 22 |

**Size** compares the items with each other: S is one screen or rule, M is several, L crosses into the engine or security work.

**When** says what an item needs first:
- **Now**: works with Ridge as it is.
- **Engine**: needs Session 1's page engine connected to the new window.
- **Websites**: matters only once real websites are allowed, after the 0.11 security acceptance.

## Add

| # | Feature | What you would get | Seen in | Size | When | My pick |
|---|---|---|---|---|---|---|
| 1 | Undo for deleting a workspace | "Deleted. Undo" for a while. Today it cannot be undone | Our own gap | S | Now | **Yes** |
| 2 | Change keyboard shortcuts | Pick your own keys, with a warning when two clash | Dia | M | Now | **Yes** |
| 3 | Small sums in Ctrl+K | Type `18*42`, press Enter to copy the answer. Nothing leaves the computer | Vivaldi 8.2 | S | Now | **Yes** |
| 4 | Tidy old tabs | Offers to close tabs unused for a chosen number of days. They stay reopenable. Off until you turn it on | Our idea | M | Now | **Yes** |
| 5 | Split view | Two pages side by side, each with its own site name always visible | Zen, Chrome, Firefox 149, Vivaldi | L | Engine | **Yes** |
| 6 | Quick look | Shift+click opens a link in a panel over the page. Keep it as a tab or press Esc | Zen | M | Engine | **Yes** |
| 7 | Developer bar on local pages | On `localhost`: inspector, console, network and common screen sizes | Zen 1.26, Polypane | L | Engine, and a decision to allow `localhost` | **Yes** |
| 8 | One panel for each site | Permissions, zoom, sound, blocking and stored data for this site in one place | Top wish in a Mozilla survey | M | Websites | **Yes** |
| 9 | Ad and tracker blocking for each site | Off, light or strong, changed from the address bar | Vivaldi 8.3 | L | Websites | **Yes** |
| 10 | Search one site from the address bar | Type a site's name, press Tab, then the words | Zen 1.27 | S | Websites | Later |
| 11 | Small window from any app | A shortcut opens a little Ridge window for one quick lookup | Zen 1.25 | M | Websites | Later |
| 12 | Lock a workspace with Windows Hello | Hides its tabs until you unlock | Zen 1.26 | M | Now | **No** |

**Why no to 12:** all workspaces share one profile and the saved file is not encrypted. A lock would look like protection that is not there. It belongs on profiles, later.

## Change

| # | Change | Why | Size | When | My pick |
|---|---|---|---|---|---|
| 13 | Group the 14 settings sections under four headings | Fourteen equal rows are slow to scan. Search stays | S | Now | **Yes** |
| 14 | One Save button with a choice of place | Bookmark, reading list and workspace shortcut are three separate commands for "keep this page" | S | Now | **Yes** |

## Remove or hide

| # | Remove | Why | Size | When | My pick |
|---|---|---|---|---|---|
| 15 | Downloads button, until downloads work | Every download is refused, so it always opens an empty list. Settings still explains it | S | Now | **Yes** |
| 16 | Profile button, until profiles can be switched | There is only one temporary profile to show | S | Now | **Yes** |
| 17 | Workspace shortcuts, using pinned tabs instead | Both keep a site at hand in one workspace. Existing shortcuts would need converting | M | Now | Later |

If 17 is a yes, 14 has two places to choose from instead of three.

## Assistants and MCP

| # | Feature | What you would get | Seen in | Size | When | My pick |
|---|---|---|---|---|---|---|
| 18 | Support the July 2026 MCP version beside the old one | Claude Code and Codex already ask Ridge for the newer protocol first, then fall back | MCP 2026-07-28 | M | Now | **Yes** |
| 19 | Assistants page | Who is connected, what they called, and one button to disconnect | Chrome's work log | M | Now | **Yes** |
| 20 | Read-only switch and a choice of tools | You decide which tools an assistant sees at all | GitHub's server | S | Now | **Yes** |
| 21 | Share this page with an assistant | You press the button; it gets the text of that page once. Never cookies, never other tabs | Playwright's text snapshot, but started by you | L | Engine, and its own security decision | **Yes, after a review** |
| 22 | Let an assistant click and type in signed-in pages | It could do tasks for you | Browser Use, Chrome DevTools | L | Websites | **No for now** |

**Why no to 22:** a page can hide instructions that take over the assistant. In Anthropic's own published test the best result still let 1.4% of attacks through, and it says no browser agent is immune. Google's design needs a second checking model, limits on sites, and your approval before payments, messages and sign-ins. Ridge has none of these.

Items 18 to 21 belong to Session 3 and change what MCP offers. The project rule today is exactly four tools, so 21 also needs that rule changed by the owner.

## How other browser MCP servers work

| Server | Reads a page by | Browser it uses | Limits | Sends usage data |
|---|---|---|---|---|
| Playwright | Text snapshot of the page | Its own saved profile; a private one or your open browser as options | Site lists, which it says are not a security boundary | Not mentioned |
| Chrome DevTools | Snapshot, screenshots, console, network | Starts Chrome, or joins yours | A smaller tool set | On by default; can be turned off |
| Browser Use | Python code driving the browser | Your open Chrome with its sign-ins, or a temporary one | Site lists, "not a sandbox" | On by default; can be turned off |
| GitHub (not a browser) | Does not apply | Does not apply | Read-only mode, chosen tool sets, lockdown | Not mentioned in the part read |
| **Ridge today** | Cannot read pages | None | Four tools, no network code | None |

The lesson: the popular servers give wide access and leave safety to the assistant's program. Ridge can differ by deciding inside the browser, with the person starting each share.

## Known limit: Google sign-in

Microsoft documents that Google sign-in is disabled in WebView2, the engine Ridge uses. No item here changes that. It is being decided separately.

## Sources and how far to trust them

Read directly: [Zen release notes](https://zen-browser.app/release-notes) (versions 1.22 to 1.28 only), [Vivaldi 8.3](https://ppc.land/vivaldi-8-3-blocks-ads-and-trackers-at-three-strengths-set-site-by-site/), [Vivaldi 8.2](https://www.thurrott.com/cloud/web-browsers/341094/vivaldi-8-2-for-desktop-adds-pwa-address-bar-improvements), [Chrome's agent security](https://blog.google/security/architecting-security-for-agentic/), [Anthropic's test](https://www.anthropic.com/research/prompt-injection-defenses), [WebView2 features](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/browser-features), [MCP 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/changelog), [Playwright MCP](https://github.com/microsoft/playwright-mcp) and [GitHub MCP](https://github.com/github/github-mcp-server) (both partly through a summary), [Chrome DevTools MCP](https://github.com/ChromeDevTools/chrome-devtools-mcp), [Browser Use](https://github.com/browser-use/browser-use).

Seen only in search summaries: [Chrome's split view](https://www.majorgeeks.com/content/page/chrome_vertical_tabs_split_view.html), [Firefox 149](https://firefox.com/firefox/149.0/releasenotes), [Dia](https://9to5mac.com/2025/11/03/dia-browser-gets-arc-features/), [Polypane](https://www.sitepoint.com/polypane-developer-browser/), the text snapshot in [Chrome DevTools MCP](https://mcp.directory/blog/chrome-devtools-mcp-vs-playwright-mcp-2026), and the [Mozilla survey](https://connect.mozilla.org/t5/discussions/results-from-the-browser-features-survey/m-p/73915) (about 2,850 people, mostly Firefox users, date not shown).

Not covered: Safari, Brave, Opera, and the assistants inside Comet and Atlas. No other browser was installed or tried.
