# Ridge v0.12 requirements (draft)

Status: **draft for review, nothing here is implemented.** Written 2026-12-25 against `feature/ridge-core-v0.11`. The baseline is the 0.11 WPF and WebView2 prototype in `apps/native-shell`, described in [native shell](native-shell.md) and the [acceptance matrix](ACCEPTANCE_MATRIX.md). "Must" marks a requirement. "Baseline (0.11)" describes what the code does today; it makes no claim about v0.12.

## 1. Gate

**v0.12 work may start on design documents and on policy code in `Ridge.Shell.Policy`, with its unit tests. Live general browsing stays disabled until every 0.11 native row in the acceptance matrix is PASS in an isolated run.**

An isolated run means `live-check.ps1 -Isolated` completed end to end, as a standard user, on a disposable Windows desktop. Results marked "PASS (owner's desktop)" do not count.

| 0.11 row | State today | What makes it PASS |
|---|---|---|
| Locked build, no warnings | PASS (CI) | Already PASS |
| Unit tests | PASS | Already PASS |
| Refuses to start elevated | PASS (CI elevated runner) | Already PASS |
| Event rows against a hostile page | PARTIAL: 27 passed, 6 not run, owner's desktop | All rows run, isolated, 0 failed, 0 not run |
| External protocol, download, Save As, screen capture, client certificate | BLOCKED | Each run, isolated |
| External-protocol handler itself (`mailto:` tab) | BLOCKED, never run | Run, isolated |
| Origin line cannot be changed or covered | PASS (owner's desktop) | Rerun, isolated |
| Renderers below host integrity | PASS (owner's desktop) | Rerun, isolated |
| Temporary folder removed (close, killed host, two instances) | PASS (owner's desktop) | Rerun, isolated |
| `live-check.ps1` completes | BLOCKED, never completed | Exit 0 on a disposable desktop |
| DPI change, screen reader | BLOCKED | Both tried and recorded |
| Startup, memory, idle CPU against Edge | PARTIAL, measured before 0.11's startup changes | Remeasured with equal milestones, five runs each |
| Host updates | Owner named: the repository owner, through GitHub Releases. Updater designed, not built | Signing chosen, and the updater built and tested as in the [draft design](update-design.md), before any distribution |
| Written go/no-go for 0.12 | PASS, **as a no-go** | A new written GO that cites the isolated results |

These are also unverified and need their own isolated row before any live browsing: browser-process failure (only renderer failure has been tried); SmartScreen blocking (today only the setting is read back); the `window.close()` listener check added on 2026-12-24.

**Until the gate passes, the application build must contain no reachable network path.** Network-backed policy may be written and unit-tested, but the app must not be able to select it. A test must check this, for example that the shipped origin table holds only `.ridge.invalid` entries.

Standing invariants for the whole milestone:
- MCP keeps exactly four tools (`guide.read`, `draft.create`, `draft.list`, `draft.cancel`), held by `tests/stdio.rs`. No browser, tab, profile, permission or session state is reachable from MCP.
- Graphical approval stays disabled, per the [approval decision](approval-decision.md). A site permission prompt is not an approval path and must never become one.
- Windows review stays off by default; the `windows-review` Cargo feature is not in the default build.
- The shell refuses to run elevated. No sandbox, site isolation or renderer-integrity switch is weakened.
- Synthetic data only. Ridge never reads, imports or points at a real browser user-data directory.

## 2. Native navigation controls

**Baseline (0.11).** Two fixed tabs, switched with Ctrl+1, Ctrl+2 and Ctrl+Tab. No toolbar. The origin line is drawn by the shell from `TabGate.Origin`, which reads only the view's `Source`.

- **User-visible.** A toolbar drawn by the shell: back, forward, reload or stop, the address field and the origin line. Every control works from the keyboard and has an accessible name.
- **Security.** The toolbar and origin line are WPF chrome, outside the web content, so a page cannot draw over them, resize them or change their text. Fullscreen does not hide them; the window is never resized for a page. Browser accelerator keys stay off, and the shell handles its own keys before the page sees them.
- **Unit tests.** A pure toolbar state model in the policy library: which buttons are enabled for a given gate state. A blocked gate shows `BLOCKED` and disables reload.
- **Live-window tests.** A hostile page tries to cover the toolbar, steal focus and send shell shortcuts; the toolbar keeps its text and keys. The screen reader reads the controls. Checked at 100, 125 and 150 % DPI.
- **Out of scope.** Toolbar customisation, extension buttons, a bookmarks bar.

## 3. Address and search field

**Baseline (0.11).** No address input. A destination is allowed only if it matches `FixtureTab.MayNavigate` exactly.

- **User-visible.** Typing an allow-listed address and pressing Enter navigates the current tab. Anything else shows a local message ("Not on the allow list"); the typed text stays and nothing else happens. The field shows the origin taken from `Source`, never the page title.
- **Security.**
  - Before the gate, the allow list resolves only to packaged `.ridge.invalid` origins. A network documentation origin may be designed, but stays unreachable until the gate passes and a separate decision record approves general browsing.
  - Matching follows the 0.11 rule: https only, exact scheme, host and port; no userinfo, IP literals or IDN and homograph forms. `127.0.0.1` only under the harness's loopback flag, never in the app.
  - **No search provider is contacted by default.** Text not on the list triggers no DNS lookup, suggestion request, network autocomplete or "did you mean" fetch. Prefetch and preconnect are disabled. (This deliberately differs from the dashboard, whose search goes to a web search engine.)
  - Pasted text is validated like reading-list input: control characters refused, the 0.9 length limits apply.
- **Unit tests.** A table of accepted and refused inputs (other schemes, `http`, userinfo, IP literals, punycode lookalikes, trailing dots, ports, case, whitespace, control characters, over-long input). Refused input produces no navigation request. The app-build origin table holds only `.ridge.invalid` entries.
- **Live-window tests.** A refused address produces no request and no DNS query in a capture on the disposable desktop. The origin line never shows typed text that was not navigated to.
- **Out of scope.** General browsing, any search provider, history suggestions, omnibox keywords.

## 4. Back, forward, reload

**Baseline (0.11).** None exist. A failed process keeps the tab hidden and does not reload it.

- **User-visible.** Back and forward (buttons, Alt+Left, Alt+Right) and reload (F5, Ctrl+R), each disabled when it has nothing to do.
- **Security.** Every history step and reload goes through `NavigationStarting`, `TabGate.Starting` and `Serving.Decide`, like a fresh navigation; an entry the current allow list refuses is refused even though it is in history. The content gate hides the view until the step completes on an allowed `Source`. Swipe navigation stays off.
- **Unit tests.** A history entry allowed earlier but since removed from the list is refused. Stale completions leave the view hidden (extends the existing case).
- **Live-window tests.** Whether a back-forward cache restore raises `NavigationStarting` is **unverified**: a harness row must prove it, or the shell disables the cache. Rapid back, forward and reload never show content under the wrong origin line.
- **Out of scope.** A history list, persistent history, reopening closed tabs across launches (see section 11).

## 5. Tab lifecycle

**Baseline (0.11).** Two views created at startup; the second waits up to 5 s for the first. A failed renderer stays hidden. Browser-process failure not tried.

- **User-visible.** Create (Ctrl+T, sidebar button), switch (click, Ctrl+Tab, Ctrl+1 to Ctrl+8), close (Ctrl+W, close button), discard of idle tabs under memory pressure (marked as discarded), and a shell-drawn crash page with a Reload button.
- **Security.**
  - Only shell chrome creates tabs. `NewWindowRequested` stays handled with nothing opened.
  - Every new view gets `BrowserRules.Apply` and the `window.close()` protection before it loads anything. Tab lifecycle work is tied to retiring the reflection workaround with a self-hosted `CoreWebView2Controller`; while the workaround remains, each extra view must pass the listener read-back or start fails.
  - A discarded tab keeps only its URL, re-checked against the allow list on reload. A tab with edited fields, active media or an open dialog is never discarded.
  - After a crash nothing reloads automatically. A browser-process failure closes all views with one shell message; the engine is not silently restarted.
  - Closing the last tab closes the window, and the session folder is removed as today.
- **Unit tests.** A tab model in the policy library (create, close, switch, discard; active index after close), a tab cap, a failed gate stays failed until reload, discard refused with edited state.
- **Live-window tests.** Each of 10 new tabs refuses a popup, a permission request and `window.close()`. Killing the renderer, then the browser process, hides content with no automatic reload. Discard then restore lowers memory and re-runs the allow-list check.
- **Out of scope.** Tab groups, pinned tabs, multiple windows.

## 6. Vertical sidebar

- **User-visible.** A collapsible vertical tab list drawn by the shell (title, origin host, crash or discard marker) with a Disposable or Persistent profile badge.
- **Security.** WPF chrome, not a WebView. The title is page-controlled text, shown truncated beside the host from `Source`; it never sets the origin line. No favicons fetched from the network.
- **Unit tests.** Titles sanitised (control and bidi-override characters stripped, length capped). The host label comes from `Source`.
- **Live-window tests.** A title made to look like another origin or a shell message is still shown with its real host. The screen reader reads the entries.
- **Out of scope.** Workspaces and the reading list inside the shell (each needs its own decision record).

## 7. New-tab experience

- **User-visible.** A packaged local page listing the allow-listed origins and the keyboard shortcuts.
- **Security.** A `.ridge.invalid` page served by `Serving.Decide` with `default-src 'none'` or stricter, running no script. No remote content, feed, telemetry or search box that sends text anywhere.
- **Unit tests.** The new-tab origin is on the packaged list; its headers include `connect-src 'none'`, `nosniff` and `no-store`.
- **Live-window tests.** Opening a new tab produces zero network requests in a capture.
- **Out of scope.** Wallpaper, the dashboard's workspaces, importing companion data.

## 8. Profile management

**Baseline (0.11).** One throwaway profile per launch under the temporary folder, locked while in use, swept by `SessionStore`.

- **User-visible.** **Disposable** (default, removed on close) and **Persistent synthetic** profiles, which can be created, named and deleted by the shell. The badge is always visible.
- **Security.**
  - Persistent profiles live under a separate root that `SessionStore.SweepStale` never enumerates; each is created only by Ridge, carries its marker, is owned by the person, has no links and has one writer under a lock. Before this code is reused, fix technical debt 4: re-check for links after taking the lock and skip reparse points while enumerating.
  - Persistent data is **unencrypted** at rest; the UI and SECURITY.md say so.
  - **Never import real browser data**: no Edge, Chrome or Firefox paths, no import flags, no access to cookies, passwords, history or bookmarks.
  - Password saving and general autofill stay off. A separate profile is not a security sandbox.
- **Unit tests.** Name validation, redirected roots refused, the sweep never touches the persistent root, delete removes only a marked folder, known real-browser paths refused as roots.
- **Live-window tests.** A canary stored in profile A is absent from profile B and from disposable sessions, including after a forced kill. No files remain after deletion.
- **Out of scope.** Sync, account sign-in, importing, encryption at rest (needs its own decision).

## 9. Browser settings

- **User-visible.** A shell-drawn settings page: default profile type, sidebar collapsed, discard on or off, session restore on or off; read-only lines showing SmartScreen on and permissions denied.
- **Security.** No setting may weaken a security property (SmartScreen, default-deny permissions, `connect-src`, DevTools, the sandbox, autofill and password saving, the allow list). The allow list is not editable from the UI in v0.12. The settings file is untrusted on load: size cap before reading, UTF-8 JSON, exact version, no unknown fields, whole file refused if invalid (falling back to defaults). Stored per profile, in plain text, with no secrets.
- **Unit tests.** The parser rejects unknown fields, oversized files, wrong versions and any forbidden field.
- **Live-window tests.** A tampered settings file falls back to defaults with one shell message.
- **Out of scope.** Enterprise policy, a proxy setting, choosing a search engine.

## 10. Permission architecture

**Baseline (0.11).** Every `PermissionRequested` is denied with `SavesInProfile = false` and reported to the shell.

- **User-visible.** A toolbar indicator ("Camera request denied for &lt;host&gt;"). No prompt.
- **Security.** Denied by default for every kind, never saved. A prompt for a given kind on a given origin may be added only after its own decision record (what it shows, how the shell draws it outside the content, how long a grant lasts, how it is revoked); none exists, so v0.12 ships deny plus the indicator. Permission state is never exposed to MCP or stored where MCP or the broker database can read it. A permission prompt is not the "graphical approval" of the approval decision and never approves broker jobs.
- **Unit tests.** Every permission kind returns Deny without saving; the indicator uses the host from `Source`.
- **Live-window tests.** Geolocation, camera, microphone, notifications, clipboard read and MIDI are denied and nothing is saved, checked again after a restart.
- **Out of scope.** Any grant, a per-site settings UI, prompts.

## 11. Session recovery

- **User-visible.** In a persistent profile, the next launch reopens the previous tab list, loading only the active tab until others are selected. Disposable profiles restore nothing.
- **Security.**
  - **Restored:** tab order, active index, each tab's URL with query and fragment removed (the reading-list precedent).
  - **Not restored:** form data, scroll state, history, cookies, permission state.
  - **Stored:** one versioned JSON file in the persistent profile's folder, outside the WebView data directory, in plain text; the UI and SECURITY.md warn that paths can carry private identifiers.
  - **Redaction:** query, fragment and userinfo removed before writing; a URL not on the allow list is never written.
  - **On restore:** the file is untrusted, checked like an import, and each URL is re-checked against the current allow list; failures are dropped and counted.
  - Writes are atomic (temporary file then replace, under the profile lock).
- **Unit tests.** The redaction table; restore with a removed URL, an extra field, an oversized file, the wrong version; disposable profiles write nothing; a crash between write and replace leaves a valid file.
- **Live-window tests.** Kill the host with several tabs, relaunch: only allowed, redacted tabs return and only the active one loads. A canary in a query string is absent from the file.
- **Out of scope.** Cross-machine restore, restoring disposable sessions, closed windows or history.

## 12. Threat model

| Asset | Threat | Control |
|---|---|---|
| Origin line and toolbar | A page spoofs the origin by drawing over chrome, fullscreen or its title | WPF chrome outside content; origin from `Source` only; window never resized for a page; titles sanitised beside the real host |
| Host machine and network | Typed text or page content reaches the network before the gate | No network path in the app build; every request through `Serving.Decide`; `connect-src 'none'`; packaged pages run no script |
| Typed queries | Leaked to a search or suggestion provider | No provider, no suggestion fetch, no DNS lookup for unlisted text |
| Other applications and files | Protocol handler, download, Save As, screen capture, client certificate | Each cancelled in `BrowserRules`; live rows required by the gate |
| Shell window | A page closes or hangs the window or opens windows | `window.close()` protection on every view; popups handled with nothing opened; tabs only from chrome |
| Profiles | Leaks between profiles; a link turns a sweep into deletion elsewhere | Separate roots, marker and owner checks, links refused, re-check under the lock, canary tests |
| Real browser data | Accidental import or pointing at a real profile | No import code; real-browser paths refused as roots |
| Session file | Private paths kept on disk; tampering restores a hostile URL | Redaction, plain-text warning, untrusted-load checks, re-check against the current allow list |
| Permissions | A page gets the camera or location; a prompt mistaken for approval | Default deny, not saved; no prompt without a decision record; separate from broker approval and MCP |
| Broker and agent | Browser state exposed to MCP | Four tools only, held by `tests/stdio.rs`; graphical approval disabled; Windows review off |
| Crash state | A crashed tab reloads into an unexpected state | Content hidden on failure; reload only on request; browser-process failure closes the views |

## 13. Test placement

- **Unit tests** go in `apps/native-shell/tests/Ridge.Shell.Tests/Cases.cs` and run on Linux and Windows in CI; each new case joins that file's expected list.
- **Live-window tests** are new rows in `live-check.ps1` and the `Ridge.Shell.Live` harness. Rows that could touch anything else on the machine run only with `-Isolated`.
- A row that cannot run counts as not run, never as passed.

## 14. Open questions

- How to treat a 0.11 row that proves untestable (client certificate and the external-protocol handler are the first candidates). ROADMAP requires a written decision; until then the row is not PASS and the gate stays closed.
- Whether to self-host `CoreWebView2Controller` before or alongside dynamic tab creation.
- Whether more views should wait until the 6.7 s startup (non-isolated, earlier milestones) is understood.
- The [design system](design-system.md) is in draft PR #10; visual requirements here stay minimal until it is merged.
