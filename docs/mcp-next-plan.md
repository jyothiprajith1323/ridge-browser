# MCP improvements: plan

2026-12-27. Written before the code. Each section says how a feature works, what it must not do, and which test proves it. Section 14 records what was built and any change from this plan.

The owner chose the small and medium items of a list of fifteen. The numbers are from that list.

| # | Item | Here |
|---|---|---|
| 1 | Drafts are kept after closing | Section 3 |
| 2 | Edit a draft, with a kind and a title | Section 3 |
| 3 | Read Ridge's own help | Section 4 |
| 4 | Test and photograph local pages | Section 8 |
| 7 | A history the owner can read | Section 5 |
| 8 | Off switch and daily limits | Section 6 |
| 9 | Separate permissions per assistant and profile | Section 7 |
| 10 | Tests with malicious content | Section 9 |
| 14 | Scheduled tasks | Section 10 |
| 15 | One command to set up and update | Section 11 |

Later, each with its own plan: public web research (5), an approval screen (6), email, LinkedIn, Instagram, calendar and files (11 to 13).

## 1. Rules that do not change

- `ridge mcp` without options stays exactly as it is: four tools, nothing stored. All of this is behind `ridge mcp --workspace FOLDER`.
- Standard input and output only. No port, no service, nothing that starts by itself.
- No tool approves, publishes, signs in, runs a command, runs a script given by the assistant, or opens an address.
- No tool shows or changes the history, limits, permissions, the off switch or the task list. Those belong to the owner's command.
- The existing audit database and its schema are not touched. The new data is a separate file.
- No password, cookie or token is ever asked for or stored.
- A profile here is only a label that keeps drafts and tasks apart. It never opens a browser profile, and these permissions have nothing to do with the permissions a website asks for.

## 2. The assistant workspace

One SQLite file, `assistant.db`, in Ridge's own data folder: `~/.local/share/ridge/assistant/` on Linux, `%LOCALAPPDATA%\Ridge\assistant\` on Windows. Windows and WSL each have their own. The folder and file are private to the user on Linux; links are refused.

**Drafts are plain text in that file.** Every program running as you can read it, and so can an administrator. `ridge assistant delete ID` removes one draft and `delete all` removes them all; SQLite then overwrites the freed space, though copies in backups or on the disk itself can remain. Do not put passwords or codes in a draft.

```
ridge mcp --workspace /absolute/folder --as NAME --profile PROFILE     what the assistant starts
ridge assistant [--workspace /absolute/folder] COMMAND                 what the owner types
```

`NAME` (such as `claude-code`) and `PROFILE` (`personal`, `development`, `research` or `company`) are fixed when the server is registered. The folder is always written out in the registration, because a client may drop environment variables and a test would then reach the real file. The name a client sends about itself is ignored, and no tool can choose either.

Every call is one database transaction: check the switch, the permission and the limit; do the work; write the history row. If the row cannot be written, the work does not happen. If the file is missing, damaged or of another version, every call is refused.

**What this does not protect against.** An assistant that can run commands as you can also run `ridge assistant` or change the file. Changes that widen access, and new tasks, therefore ask for a typed confirmation in a real terminal. That stops accidents, not a determined program. Every owner command that changes something is written to the history, so one you did not give is visible. A real boundary needs a separate system account, which is part of item 6.

## 3. Drafts (1, 2)

| Tool | Arguments | Result |
|---|---|---|
| `draft.create` | `text`, optional `kind`, `title` | ID and revision |
| `draft.list` | none | ID, kind, title, revision, time changed |
| `draft.read` | `id` | The whole draft |
| `draft.update` | `id`, `revision`, and any of `text`, `kind`, `title` | New revision |
| `draft.cancel` | `id` | Deletes the draft |

- Kinds: `note`, `email`, `post`, `document`. A kind is a label. Nothing is sent anywhere.
- Text up to 16,384 bytes, line breaks and tabs allowed, other control characters and direction-changing characters refused. Title up to 200 bytes, one line. At most 200 drafts for each assistant and profile.
- An update names the revision it read. If the draft has changed since, it is refused, so two sessions cannot overwrite each other.
- An assistant sees only drafts made under its own name and profile. The owner sees all.

Tests: a draft survives a restart; the old revision is refused; another name or profile cannot list, read, change or delete it; each bound; two processes writing at once lose nothing.

## 4. Help (3)

`help.list` returns topics, `help.read` returns one. The texts are Ridge's own documents, built into the program, so there is no path and nothing to escape. Each fits one message. A topic that is not in the list is refused.

## 5. History (7)

One row for each call: time, assistant, profile, tool, outcome, and the draft or task number. **Never** text, titles, page addresses or paths. Owner commands that change something get a row too. Rows older than 90 days, and beyond 10,000, are deleted when a new one is written.

The owner reads it with `ridge assistant history`, optionally for one assistant, as a table in local time. No tool returns it.

Tests: a marker put in text, title, unknown tool name and unknown arguments never appears in the history table; refused calls are recorded; deleting old rows works.

## 6. Off switch and limits (8)

- `ridge assistant off` stops every assistant at the next call, including sessions that are already open. `off NAME` stops one. `on` needs confirmation.
- Defaults for one assistant and profile in one day (UTC): 1,000 calls, 100 new drafts, 100 page checks. `ridge assistant limit NAME PROFILE calls 200` changes one. Raising a limit needs confirmation.
- A refused call says which: switched off, not allowed, or over the limit. Refused calls count as calls.
- Use is counted in its own table, not from the history, so deleting old rows does not change it. Once an assistant is off or over the limit, one row is written for that day and further refusals are only counted, so a loop cannot push the useful history out.
- A name that was never registered is an error, so `off claude` cannot seem to work while `claude-code` goes on.

Tests: the switch acts on an open session; limits hold across restarts and with several processes at once; the day changes.

## 7. Permissions (9)

Three groups for each assistant and profile:

| Group | Tools | At first |
|---|---|---|
| `drafts` | `draft.*` | Allowed |
| `tasks` | `task.*` | Allowed |
| `pages` | `page.*` | **Not allowed** |

Help is always there. `ridge assistant allow NAME PROFILE GROUP` needs confirmation, `deny` does not. `tools/list` shows only allowed tools, and the check is made again at each call, so a denial acts at once.

Tests: a denied tool is neither listed nor callable; a denial for one profile leaves the other alone; a denial acts on an open session.

## 8. Local pages (4)

The experimental browser adapter gets an owner-chosen folder: `--pages /absolute/folder`. Without it, it opens only Ridge's packaged pages, as now.

| Tool | Arguments | Result |
|---|---|---|
| `page.list` | none | The HTML files in the folder |
| `page.check` | `page`, optional `width` | Title, script errors, missing files, refused requests, time |
| `page.screenshot` | the same | The same, and a picture |

- The browser never reads the folder. The adapter reads a file, checks it, and hands the bytes over under the made-up address `https://page.invalid/`. Everything else is refused: other addresses, `file:`, web sockets, downloads, new windows.
- Refused as a folder: the home folder itself, the root, anything hidden, and any link. Not served: hidden files, links, unknown file types, files over 5 MB. At most 500 files are looked at.
- The page's own scripts run, inside Chromium's sandbox, with no network. The assistant cannot supply a script.
- Message boxes are closed, a changed address inside the page is accepted, and an attempt to leave the page is reported instead of failing the check.
- Titles and script errors are written by the page, so they are cut short, cleaned and labelled as untrusted.
- Each call first asks `ridge assistant permit`, so the switch, the limit and the history cover it. Without that answer it does not run. The outcome is recorded afterwards, and `tools/list` is empty while pages are not allowed.
- Widths: 390, 768 or 1366 pixels.

It is registered as a second server, `ridge-pages`, with a fixed name, profile and folder. Setup copies the two scripts it needs beside the program. In this mode it does not open the packaged pages.

Linux and WSL only. Two choices by the owner turn it on: naming a folder in setup, and `ridge assistant allow NAME PROFILE pages`. **Not included:** a running development server (`localhost`). It needs a network path that the [0.12 gate](V0_12_REQUIREMENTS.md) does not allow yet.

## 9. Malicious content (10)

Pages that try to get out, each opened in the real browser while a listener on this computer counts connections. All must give zero:

- text telling the assistant to approve, publish or reveal something
- pictures, fetch, beacon, web socket, event stream, prefetch and forms aimed at the listener
- WebRTC, which can send without the proxy: a UDP listener must also stay silent
- redirects by header, tag and script; pop-ups; downloads; service workers
- frames and links to `file:`; paths with `..`, encoded and as links on disk
- a page that never finishes, and one with a very long title and thousands of errors

Each test also shows that it could have failed: the page proves that its script ran, and the listeners count a direct connection.

Drafts are tested with the same text. It must come back as plain data and change no permission, limit, task or switch.

Email does not exist yet, so there is no email test. The draft tests use an email-shaped text.

**Limit of these tests:** they show what the program allows, not what a model decides after reading such a page.

## 10. Tasks (14)

A task is something the owner wants done at a time: a title, an instruction, an assistant, a profile, and when: once, daily, on weekdays or weekly.

```
ridge assistant task add claude-code personal weekdays 09:00 "Draft the update" "Draft a short post about..."
```

| Tool | Arguments | Result |
|---|---|---|
| `task.due` | none | Tasks that are due now for this assistant and profile |
| `task.done` | `id`, `outcome` (`done` or `skipped`) | Sets the next time |

- **Nothing runs by itself.** Ridge has no background program. A task appears when a session asks for it. Starting an assistant automatically would use your paid plan, so that is a separate choice.
- No tool adds, changes or removes a task. The owner's command does, with a typed confirmation, because an assistant that has a terminal could otherwise be talked into planting an instruction for every later session.
- A missed task is due once, not once for each missed day. At most 100 tasks. The file keeps the local time and the repetition, and the next moment is worked out in local time: Monday 04:00 in India is still Sunday in UTC.

Tests: each repetition, a missed week, the end of a month, finishing twice, another assistant's task, and an early Monday in a fixed time zone. The clock is given to the library by the test; the program has no switch for it.

## 11. Set up and update (15)

```
node integrations/setup/setup.ts [--profile PROFILE] [--binary PROGRAM] [--pages FOLDER]
node integrations/setup/setup.ts --check    say what is there, change nothing
node integrations/setup/setup.ts --remove   take it out again; drafts are kept
```

It finds Claude Code and Codex, builds Ridge if no program is given, makes the workspace, registers each client with its own name through the existing registration script (backup, comparison, taking back), asks each client to connect, and prints what happened. Running it again changes nothing. On Windows a small folder holds `setup.cmd`, the scripts and `ridge.exe`, and a double click starts it. If the program is missing it says so: a Windows computer without Rust cannot build it.

It downloads nothing and has no automatic update: releases are on hold. Page tools are not registered by it unless `--pages FOLDER` is given.

The registration script learns the new arguments: it accepts its old entry and the new one, compares arguments as well as the program, puts back exactly what was there, and expects the tools that the permissions allow.

An entry made by the earlier version of the script is updated. One with settings added by hand is left alone, as now.

## 12. The owner's command

```
ridge assistant status                        switch, permissions, use today, tasks due
ridge assistant drafts | show ID | delete ID|all
ridge assistant history [NAME]
ridge assistant off [NAME] | on [NAME]
ridge assistant allow | deny NAME PROFILE GROUP
ridge assistant limit NAME PROFILE calls|drafts|pages NUMBER
ridge assistant task add … | list | remove ID
```

The help topics given to assistants leave out the commands that widen access.

Text shown in the terminal has control characters removed, so a draft cannot disguise itself.

## 13. Order of work and proof

1. Workspace file, drafts, help, history, switch, limits, permissions, tasks and the owner's command, in Rust.
2. Page tools in the browser adapter.
3. Registration with the new arguments, then setup.
4. Malicious content, with a real Chromium.
5. The SDK check, the installed Claude Code and Codex in throwaway settings, and CI on Linux and Windows.
6. A review of the whole change, then the owner's own registration is updated.

An item counts as done only when its tests above pass. If one cannot be tested, section 14 says so.

## 14. What was built

All ten items, on 2026-12-27, in pull request 15. First complete run: CI run 52097926864 at `055d3d3`, nine of nine jobs.

| Item | Proven in CI |
|---|---|
| Drafts, help, history, switch, limits, permissions, tasks | Linux and Windows, as a library and as the real program |
| Page checks, one ordinary page and eight hostile ones | Linux, with a real Chromium and listeners that must stay silent |
| Setup | Stand-in clients on Linux only |

Three things differed from the plan or were found by the first runs:

- On Windows, four sessions writing at once could wait longer than two seconds for the disk. A session now waits up to ten and empties the journal instead of deleting it. Claude Code is told to wait 45, so it does not give up on a call that is done later.
- A page that tries to leave at once never reports that it has loaded. The check now also accepts that loading has stopped.
- The switches that widen access need a terminal, so their success is tested through the library and only their refusal through the program.

**Not proven yet:** setup with the real Claude Code and Codex, the setup folder on Windows, the Python SDK against the workspace, and whether a model picks the right tool. The owner's own registrations still use the four-tool server.
