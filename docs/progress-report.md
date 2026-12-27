# Ridge progress report

27 December 2026, 19:32. Written by Session 1 (engine, Windows testing, speed, joining the work).

## In short

- Ridge is a working **test version**, not yet a browser for real websites. General browsing is off on purpose.
- The newest version passed **48 of 48** security checks in Windows Sandbox.
- The work of all three sessions is joined in one draft, and GitHub's tests pass on it. The new design is **not connected to the web engine yet**.
- A speed test is running now. Its early numbers are below.
- No code from this work has been merged into your main version, signed or released. Only this report was added there.

## 1. Done

### The browser itself (Session 1)

| Change | What it means for you | State |
|---|---|---|
| Tabs start when first selected | Unopened tabs use no page process | Passed the Sandbox checks |
| Release compiled ahead of time | Less work for Windows at each start | Passed the Sandbox checks, speed being measured |
| Engine starts before the window is built | Two slow steps overlap | Passed the Sandbox checks, speed being measured |
| Window disappears at once on close | Cleanup continues out of sight | Passed the Sandbox checks, speed being measured |
| Tabs sleep after 15 minutes | A tab playing sound, or on screen, stays awake | Passed the Sandbox checks, memory measured below |
| Safer cleanup of temporary data | Owner and links are checked again before deleting | Unit tested |
| Tab and memory model (`TabSet`) | The base for the new design and for unloading tabs | Unit tested, not connected to the window |

### Testing and measuring (Session 1)

| Work | Result |
|---|---|
| Sandbox run 12 | 43 passed, 0 failed, 1 could not run |
| Sandbox run 13 | 44 passed, 0 failed. First run in which every check ran |
| Sandbox run 14, the faster version | 48 passed, 0 failed, including 4 new sleeping-tab checks |
| Client certificate check | A test certificate is trusted only inside the Sandbox. The request was refused and no certificate was sent |
| Unit tests of the engine | 49 of 49 passed |
| Fair comparison with Edge | Same number of pages, and an order that favours no program |
| Tab benchmark, 1 to 20 tabs | Written, not run |
| Rust window experiment | Built, and being timed now |

### Research and documents (Session 1)

- [Performance research](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/engine-s1/docs/performance-research.md): why Ridge is slow, and what can be changed.
- [Technical stack and future work](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/engine-s1/docs/future-work.md): every part compared with its alternatives.
- **Decision: keep Microsoft's WebView2 engine.** Microsoft delivers its security fixes. With the usable alternatives, we would have to.

### The design (Session 2)

- New browser layout with vertical or horizontal tabs. Vertical is the default.
- Undo for deleting a workspace, changeable shortcuts, small sums, tidying old tabs, and simpler settings.
- Session 2 reports 90 of 90 model tests passed and 89 screens drawn without a failed check. It has not been tried by hand, or with a screen reader.

### Profiles, accounts and assistants (Session 3)

- Profiles and a simulated account move. This part is in the joined draft.
- Assistant workspace, approvals, website reading, mail, LinkedIn and Instagram, calendar and files. All use **pretend services only**, and none is in the joined draft.
- I tested an earlier version of the assistant workspace (`28391c9`). All four checks passed, one only on a rerun. It has changed since.

## 2. Running now

The speed test opened at 18:46 in Windows Sandbox. It compares old Ridge, new Ridge, the Rust window and Edge, eight times each. It should finish at about 20:15 to 20:45.

### Opening: early numbers, 4 of 8 rounds

Medians. **These can still change.**

| | Old Ridge | New Ridge | Rust window | Edge |
|---|---|---|---|---|
| Window appears | 1.18 s | 1.06 s | 0.09 s | 1.01 s |
| Page drawn | 2.74 s | 2.39 s | 1.80 s | 2.38 s |
| Window gone after closing | 0.48 s | 0.02 s | 0.02 s | 0.01 s |
| Private memory | 108 MiB | 110 MiB | 84 MiB | 225 MiB |

- **Closing is clearly faster.** The window goes about 20 times sooner. The program itself ends no sooner: 0.6 s for both.
- **Opening looks faster, but is not proven.** In the fifth round, old Ridge was quicker than new Ridge.
- **The Rust window looks promising.** It is ahead by 0.58 s, and the limit we set was 0.4 s. It has no real controls and no screen-reader support, so this is its best case.
- Edge used 127 MiB in run 14 and 225 MiB here. I have not found out why, so do not rely on either gap yet.

### Sleeping tabs: this part has finished, 8 of 8 rounds

Ten tabs open, then nine put to sleep. Medians.

| | All awake | Nine asleep |
|---|---|---|
| Private memory (reserved for Ridge) | 306 MiB | 299 MiB |
| Working set (in fast memory now) | 815 MiB | 391 MiB |

**This saves less than hoped.** Windows can reuse the memory sooner, but Ridge gives back only about 7 MiB for good. The test pages are very small, so real websites may behave differently. Unloading tabs is the change that could save more.

## 3. Next, in this order

1. Read the finished speed test, and decide whether to continue with the Rust window.
2. Run the 1 to 20 tab benchmark against Edge.
3. Connect Session 2's design to the web engine.
4. Run the security checks again on the joined version.
5. Update the documents and pull requests, and write the final readiness report.

## 4. Planned for later

| Item | Waits for |
|---|---|
| Unload tabs when memory is low | A safe way to know that a page holds typed text |
| Split view, quick look, developer bar | The design being connected |
| Site panel, ad and tracker blocking | Real websites being allowed |
| Permanent profile | Session 3's work and the security checks |
| Newer MCP version, assistants page, read-only switch | Session 3 |
| Sharing a page with an assistant | A security review |
| Google sign-in | Your discussion with the other session |

The full list is in [future work](https://github.com/jyothiprajith1323/ridge-browser/blob/campaign/engine-s1/docs/future-work.md).

## 5. Not finished, or in the way

- **0.11 is not accepted yet.** Still to test: Narrator by ear, display scaling and SmartScreen. The file chooser, printing, clipboard and tall pop-ups have no checks yet.
- An earlier problem, Narrator repeating tab names, was reported by hand and has not been reproduced.
- Real websites and real accounts stay off until those checks pass and you decide.
- The temporary disk filled up at 17:40 and stopped one build. My build files are now on the main disk.

**Waiting for you:** Session 3 asks whether to switch your real Claude Code and Codex to the version that keeps drafts.

## 6. Pull requests

All are open drafts. GitHub's checks pass on the latest version of each.

| Number | What it holds |
|---|---|
| **22** | **All three sessions joined** |
| 21 | Design (Session 2) |
| 13 | Engine (Session 1) |
| 14 | Profiles and account move (Session 3) |
| 15 to 20 | Assistant workspace, approvals, research, mail, social, calendar and files (Session 3) |
| 10 | Design system |
| 9 | The 0.11 Windows prototype |

## 7. Engine commits

| Commit | What it did |
|---|---|
| `06381db` | Sandbox installs WebView2 from its own disk and records how busy the PC is |
| `1a669ed` | Safer cleanup |
| `2ef7302` | Tab and memory model |
| `b7abd69` | Tabs start when first selected |
| `2106791` | Fair Edge comparison and the tab benchmark |
| `698a1a7` | Documents matched to the recorded runs |
| `2e3f535` | Certificate trusted only in the Sandbox |
| `33cfd5e`, `63846fa`, `3626b34` | Results of runs 12, 13 and 14 |
| `8f5ca48` | Performance research |
| `4fe478d` | Documents updated for runs 12 and 13 |
| `56aa083` | Faster start and close, sleeping tabs |
| `223729d` | Four-way speed test and the Rust window |
| `447a4cf`, `3566ccd` | Joined Session 3's and Session 2's work (integration branch) |

All of these commits and this report are on GitHub, in the branches `campaign/engine-s1` and `campaign/integration`.
