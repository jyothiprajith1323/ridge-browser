# Profile API

For the shell (Session 1) and the profile page (Session 2). The class is `ProfileService` in `apps/native-shell/src/Ridge.Profiles`: net10.0, no WPF, no Windows, no package. The rules behind it are in [profile management](profile-management.md).

**Not available yet**

- **Kept profiles must not be opened in the shell.** The 0.11 engine accepts disposable sessions only. The library does not enforce this: the shell must not call `SwitchAsync`, or pass an ID to `StartAsync`, until 0.11 is accepted.
- **Real accounts are off** by a constant. The checklist runs with pretend sign-ins only.
- Nothing is encrypted. A separate profile keeps data apart; it is not a wall against other programs of the same user.

## One rule to remember

Between start and exit **exactly one session is current**. A switch takes the next profile's place first, then stops the current engine, then hands over the next folder. If any step fails, the current session is still current.

## Making one

```csharp
var profiles = new ProfileService(root, ownedByThisUser);
```

- One for each window. Two windows may use the same root.
- `root` is Ridge's own folder. It gets `profiles`, `guests` and `agents` inside it. A folder of another browser, one reached through a link, or one that belongs to someone else is refused.
- `ownedByThisUser` says whether a folder belongs to the person running Ridge. The shell already has this check.
- `closeLimit` is optional: how long `closeViews` may take. It is 30 seconds. The engine's own limit is 10.

## Values

| Record | Fields |
|---|---|
| `BrowserSession` | `Id`, `Name`, `Persistence` (Disposable or Persistent), `BrowserData`, `Kind` (Profile, Guest, Automation) |
| `ProfileSummary` | `Id`, `Name`, `Kind`, `Avatar`, `Settings`, `Current`, `Damaged` |
| `Progress` | `Total`, `SignedIn`, `Skipped`, `Failed`, `Remaining`. Numbers only |
| `Started` | `Current`, `NotOpened`, `Profiles`, `NotTidied`, `SessionsRemoved`, `SessionsKept` |
| `Switched` | `Current`, `LeftFiles` |

`BrowserData` is the only path anywhere. It is for the engine. Never show it, log it or pass it to the page.

A damaged profile has only an `Id`. Its name, kind, avatar and settings are null.

## Members

"Common" errors are listed after the table.

| Member | Meaning | Its own errors |
|---|---|---|
| `Current` | The current session. Null before start and after exit | none |
| `List()` | Every kept profile. Never a path, a label or a guest | `Busy` |
| `Changed` | The list or the current session changed in this window | |
| `StartAsync(id?)` | Finishes what an earlier run left, then opens the profile. Without an ID, or if it cannot be opened, a guest is current and `NotOpened` says why | `NotAllowed` if already started |
| `SwitchAsync(id, closeViews)` | Makes a profile current. If it already is, nothing happens and `closeViews` is not called | `EngineRunning`, `InUse`, `Damaged`, `Unknown`, `Redirected` |
| `SwitchToGuestAsync(closeViews)` | Makes a new, empty guest current. From a guest, that is a fresh one | `EngineRunning` |
| `Create(name, kind, avatar?)` | Adds a profile. It does not open it | `BadName`, `NameTaken`, `TooMany` (32) |
| `Rename(id, name)` | Also for the current one. `Current.Name` follows | `BadName`, `NameTaken`, `Damaged`, `Unknown` |
| `SetAvatar(id, avatar)` | From the fixed lists | `Damaged`, `Unknown` |
| `SetSettings(id, settings)` | Sidebar, tab discarding, tab restoring. No security setting exists | `Damaged`, `Unknown` |
| `Repair(id, name, kind)` | Gives a damaged profile a new description. Its browser data stays | `NotAllowed` if it is not damaged, `BadName`, `NameTaken` |
| `DeleteAsync(id, typedName)` | Deletes it for good. False: gone from the list, but some files are still held, and the next start finishes | `NotConfirmed`, `InUse` (also for the current one), `Linked`, `Unknown` |
| `Progress(id)` | The checklist in numbers, for any profile, open or not | `BadFile`, `Unknown` |
| `Checklist()` | The current profile's `MigrationPlan`, with labels. The same object until the profile closes | `NotAllowed` for a guest, `BadFile` |
| `StartAutomation()` | A new, empty session beside the current one. It takes no profile, so it can never have one | `NotAllowed` before start or after exit |
| `CloseAutomationAsync(id, closeViews)` | Closes it and removes its folder. False: some files are still held | `EngineRunning`, `Unknown` |
| `ExitAsync(closeViews)` | Closes everything. Nothing can be opened or changed afterwards. False: some temporary files are still held | `EngineRunning`, `NotAllowed` before start |

**Common errors**

- `Changing`: this window is already changing something. Wait for it.
- `Busy`: another window is changing profiles. Try again.
- `Disk`: a file could not be read or written.
- `NotAllowed`: the step does not fit, for example anything after the exit.

Every error is a `ProfileException`. `Problem` is the code. `Message` is one plain sentence without a name or path, and can be shown as it is.

## closeViews

`Func<Task<bool>>`, supplied by the shell. It closes every view of the session and waits for the browser process, at most 10 seconds.

- **True** means the process has gone. Nothing else may return true.
- False, an exception, a cancelled task and more than 30 seconds all mean the engine may still run. The service then hands out nothing, deletes nothing, frees the next profile and throws `EngineRunning`.
- It is called once for each attempt. After a failure the person may try again, so **it must be safe to call again** with the views already closed.
- After a failure the current session is still current, but its views may be gone. The shell makes new ones on the same `BrowserData`, or offers the switch again.
- The service does not pass on what `closeViews` threw. The shell logs its own errors.
- For `CloseAutomationAsync` it stops that session's engine only. For `ExitAsync` it stops every engine of the window.

## Threads

- Call from the interface thread. `closeViews`, `Changed` and the result come back there.
- The async members do their file work on another thread.
- The other members read or write small files. They can wait up to two seconds for another window.
- `Current`, `List`, `Progress` and `Checklist` always work, also during a switch. Every other change of the list or the current session is refused with `Changing`.
- Automation sessions do not hold up the person, and a switch does not hold up them.

## Order of calls

**Start**

1. Make the `ProfileService`.
2. `await StartAsync()`. For 0.11 without an ID, so a guest is current.
3. If `Started.Profiles.Kept` is above 0, say that some profile data could not be recognised and was left alone. If `NotOpened` is set, show its sentence with `new ProfileException(problem).Message`. `NotTidied` means that leftovers could not be looked at; the start goes on, and the next one tries again. `SessionsKept` also counts another window's sessions, so do not warn about it.
4. Make the engine on `Current.BrowserData`. Then show the list.

**Switch**

1. `await SwitchAsync(id, closeViews)`.
2. On success, make a new engine on `Switched.Current.BrowserData`.
3. On an error, show the sentence and keep the current session.

**Exit**

1. `await ExitAsync(closeViews)`.
2. On `EngineRunning`, try again or end the program. Locks end with the process, and the next start removes what is left.

A crash at any point needs nothing special. No file says which profile is current, so none can be wrong.

## What the engine must do

- Use one `CoreWebView2Environment` and one user data folder for each open session, with `ExclusiveUserDataFolderAccess`. Never two sessions in one folder, and never WebView2's own multiple profiles in one folder.
- Read only `Id`, `Name`, `Persistence` and `BrowserData`. The kind of profile a person chose changes no rule.
- **Stop the engine before the session is released.** With this service that means: return true from `closeViews` only after `BrowserProcessExited`.
- Refuse `Persistent` sessions until 0.11 is accepted.
- Keep no path of the previous session after a switch.
- Fill `ProfileContext` with `Id`, `Name` and `Persistence == Disposable`.

## What the profile page needs

| Place | Fields | Interaction |
|---|---|---|
| Profile button | `Current.Name`, avatar from the current row of `List()`, a "Temporary" mark from `Persistence` | Opens the list |
| List | `Name`, `Avatar`, `Kind`, `Current` | Choose one to switch. "Guest" starts a guest |
| While changing | | Disable switching, editing and deleting. The engine may take 10 seconds. Say so |
| New profile | Name, kind, avatar | Show `BadName` and `NameTaken` beside the name |
| Edit | Name, avatar, three settings | Saved at once |
| Delete | A box for the exact name | Off for the current profile: "Switch to another profile first" |
| Damaged | The first letters of `Id` | Offer repair (new name and kind) and delete (type the ID, so show all of it) |
| Accounts | `Progress`: "3 of 5 signed in" | Labels only on the current profile's own page, from `Checklist()` |

- A person may name a profile "Guest". Use the "Temporary" mark, not the name, to tell them apart.
- Call `List()` again when the menu opens. Another window may have changed it, and that raises no event.
- After `DeleteAsync` returns false, say: "Deleted. Some files are still in use and are removed at the next start."
- After `LeftFiles`, say the same about the guest session.
- For a sign-in step show `Guidance.For` and `Guidance.After`. For undo show `Guidance.Rollback`.

## Not in this class

- Which profile was used last. The shell can keep the `Id`; `StartAsync` copes with one that has gone.
- Whether another window has a profile open. `SwitchAsync` says `InUse`.
- Backup and restore: `ProfileStore.Export` and `Import`, used by the developer tool only.
- Encryption, sync, passwords, moving cookies, and anything from Edge.
- Any access from MCP.

## What was checked

`tests/Ridge.Profiles.Tests` covers the rules above with ordinary files, on Linux and in CI on Windows. That says nothing about WebView2. The check with a real one is `apps/native-shell/live-profiles`: see [profile management](profile-management.md#checking-separation-on-windows). It ran on 28 December 2026 at `bb14663` with WebView2 159.0.4402.78: 40 passed, 0 failed, 0 not proven.
