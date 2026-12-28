# The assistant workspace

`ridge mcp --workspace` gives an assistant drafts that are kept, tasks you set, and Ridge's help. You control it with `ridge assistant`. The reasons are in the [plan](mcp-next-plan.md). The plain `ridge mcp` with four tools and no memory still exists.

## Setting it up

```sh
node integrations/setup/setup.ts                       # Claude Code and Codex, profile "personal"
node integrations/setup/setup.ts --profile company     # another profile
node integrations/setup/setup.ts --check
node integrations/setup/setup.ts --remove
```

Run it again after a new build. It keeps the profile that is registered unless you give `--profile`. It backs up each assistant's configuration first, and changes only its own entries. An assistant is registered for one profile at a time. A profile is a label that keeps drafts and tasks apart; it opens no browser profile.

**Windows.** Make a folder with `node integrations/setup/setup.ts --pack NEWFOLDER --binary /path/to/ridge.exe`, copy it to a local Windows folder and open `setup.cmd`. Windows and WSL have separate workspaces.

## Moving to a new build, and back

`setup.ts` adds and updates entries. `upgrade.ts` only moves entries that exist, all together, and can take them back:

```sh
node integrations/setup/upgrade.ts --check --binary /path/to/ridge     # says what would happen
node integrations/setup/upgrade.ts --binary /path/to/ridge
node integrations/setup/upgrade.ts --rollback
```

- An entry that keeps nothing goes on keeping nothing. Only `--keep-drafts PROFILE` moves it to the workspace ([comparison](draft-storage-decision.md)).
- It checks that the registered program is unchanged and has no settings added by hand, backs up each configuration, installs, and lets each assistant connect. If a step fails, everything is taken back. If it is cut short, the next run takes that back first. A rollback also removes entries that `setup.ts` added since, and leaves out what you removed.
- A newer Ridge can bring the workspace to a new form that an older one refuses. **A rollback turns it back and keeps your drafts and tasks as they are now.** Open requests end. The first version knows no requests, listed websites or folders, or newer permissions, so with it those are gone. If you had used read-only or switched single tools off, everything is switched off, because the older Ridge does not know them. Limits it does not know, such as the one for requests, start again at their first value. It is refused while an assistant is connected.
- End open sessions afterwards. They keep the old program, which does not know read-only, single tools or `disconnect`. `off` and `stop` do reach them.

## Your command

Setup prints its full path. In short:

```
ridge assistant status
ridge assistant drafts                      show 3, delete 3, delete all
ridge assistant history                     history claude-code
ridge assistant off                         off claude-code
ridge assistant on
ridge assistant allow claude-code personal pages
ridge assistant deny claude-code personal tasks
ridge assistant limit claude-code personal calls 200
ridge assistant task add claude-code personal weekdays 09:00 "Update" "Draft a short update"
ridge assistant task list                   task remove 2
ridge assistant requests                    review 4, refuse 4, send 4, settle 4 sent
ridge assistant page                        everything about each assistant, as JSON for the window
ridge assistant read-only claude-code personal on
ridge assistant tool claude-code personal draft.cancel off
ridge assistant disconnect claude-code personal
ridge assistant stop                        emergency stop
```

`off` works from the next call, also for open sessions and for page checks that still wait their turn. One that is already open may finish. `off NAME` also covers a profile that is set up later. `on`, `allow`, a higher limit, a new task and `delete all` ask you to type `yes` in a terminal. So do `read-only … off` and `tool … on`.

- **Read-only** hides and refuses every tool that changes something, for one assistant in one profile. Its approved requests end.
- **`tool … off`** takes away one tool and leaves the rest of its permission.
- **`disconnect`** ends the Ridge programs of an assistant within about two seconds. Drafts stay. Its program may start Ridge again, so use `off` to keep it out.
- **`stop`** switches off every assistant of this workspace and ends their Ridge programs. Windows and WSL have separate workspaces, and the plain four-tool server has none, so `stop` does not reach it.

**Ridge controls only what Ridge provides.** None of this limits what an assistant does through its own commands or through other servers.

## Approving a text

This is off until you run `ridge assistant allow NAME PROFILE requests`. An assistant can then ask you to let one draft go.

1. `requests` lists what waits.
2. `review ID` shows all of it, with hidden characters as codes, and asks you to type six characters. That approves exactly this text, for ten minutes and one use.
3. `send ID` lets it go. `refuse ID` ends it, and `off` ends every approval.

**For now the only open destination is `practice`, which goes nowhere.** It lets you try the steps. `linkedin`, `instagram` and `calendar` exist but are refused, because real accounts are off. Once they are on, `review` first asks you for the number of the account, and for Instagram the picture: its web address and the same file on this computer. The approval covers the account, the address and the content of the picture. For the calendar it covers the times, the place and which event is changed.

If a program stops in the middle of sending, the request becomes `unknown` and is not sent again. Look at the destination yourself, then run `settle ID sent` or `settle ID failed`.

The code protects against mistakes and against an assistant that has only these tools. An assistant that can run commands as you could type the code itself. Real destinations have to wait until approval runs as another system user or on a second device ([decision](approval-decision.md)).

## Websites, mail, calendar and files

These belong to separate programs in `integrations/connect` that setup does not install. **They cannot reach a real website or account in this version.** You can already see their permissions, all off at first: `research`, `mail`, `calendar` and `files`.

- `ridge assistant site add PROFILE HOST` lists a website that may be read.
- `ridge assistant folder add PROFILE ID` lists a Drive folder. The ID is the last part of the folder's web address. Only files directly in it count. `tree add` lists a folder with everything below it. Google itself would allow the whole Drive, so this limit is kept by Ridge.
- `remove` takes one away and `list` shows them. `add` asks you to type `yes`.

## What is stored, and who can read it

| What | Where | For how long |
|---|---|---|
| Drafts and tasks, **as plain text** | `~/.local/share/ridge/assistant/assistant.db`, or `%LOCALAPPDATA%\Ridge\assistant\` on Windows | Until you or the assistant deletes them |
| The copy of a text in an open request, **as plain text** | The same file | Until the request ends. A digest of it stays for 90 days |
| History: time, assistant, tool, result, number. No text, title or address | The same file | 90 days, at most 10,000 rows |
| Which Ridge programs run now: assistant, kind, start and last use | The same file | Until the program ends |

Any program that runs as you can read the file, and so can an administrator. `ridge assistant delete ID` or `delete all` removes drafts and overwrites the space in the file; copies in your backups remain. To remove everything, run setup with `--remove` and delete the `assistant` folder. `backups` holds copies of the assistants' own configurations, without drafts. Never put a password or a code in a draft.

## Limits

| | At first |
|---|---|
| Calls a day, for each assistant and profile | 1,000 |
| New drafts a day | 100 |
| Page checks a day | 100 |
| Requests a day, and open at once | 20 each |
| Calls to websites, mail, calendar and files a day | 100 each |
| Drafts held | 200, each up to 16,384 bytes |
| Tasks | 100 |

A day is a UTC day. Task times are local.

## Page checks (Linux and WSL)

`setup.ts --pages /absolute/folder` adds a second server, `ridge-pages`. It opens the HTML files of that one folder in a disposable Chromium without network, and reports the title, script errors, missing files and a picture. It stays shut until you also run `ridge assistant allow NAME PROFILE pages`. It does not open a development server or a web address, and hidden files and links are never served.

## What this does not do

- It sends and posts nothing, and starts nothing by itself. No tool of an assistant approves. A task waits until a session asks for it.
- It is no wall against an assistant that can run commands as you. Such a program can run `ridge assistant` or read the file. The typed confirmation stops accidents, and the history shows each change made through the command. A real wall needs a separate system account.
- It cannot stop a model from believing a hostile text. It can only make sure that the text itself changes nothing.
