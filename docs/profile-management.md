# Profile management

A library (`apps/native-shell/src/Ridge.Profiles`), not yet used by the shell. The shell uses it through one class, described in the [profile API](profile-api.md). The [v0.12 gate](V0_12_REQUIREMENTS.md) allows policy code with unit tests before 0.11 is accepted, and nothing here opens a window or a connection. It differs from that draft in three ways: it is a library of its own beside `Ridge.Shell.Policy`, it names five kinds of profile, and it adds guest and agent sessions. Opening a profile looks for links in the folders it hands out, not in everything the engine has written; deleting looks at everything.

## What exists

| Kind | Kept | Class |
|---|---|---|
| Personal, Development, Research, Company, Custom | Yes, until deleted | `ProfileStore` |
| Guest | No, removed on close | `TemporarySessions` |
| Agent | No, removed on close | `TemporarySessions` |

A kind is a label with a default avatar. It changes no rule. The engine should look at `Persistence` (disposable or persistent) and nothing else. For 0.11 the engine accepts disposable sessions only.

Each kept profile has a folder with a random name:

```
profiles/profile-<id>/ridge-profile    marks the folder as Ridge's
                      lock             held while the profile is open
                      profile.json     name, kind, avatar, settings
                      browser/         the engine's user data folder
                      shell/           Ridge's own state, such as the migration checklist
```

## Workspaces are not profiles

A **workspace** groups tabs, notes and links inside one profile. Every workspace in a profile shares the same cookies, sign-ins, storage and permissions. A **profile** has its own browser data folder and its own engine process group. Use a profile, not a workspace, to keep two accounts apart.

A separate folder is still not a security boundary: any program running as the same user can read every profile, and nothing is encrypted.

## Rules

- Names are 1 to 40 visible characters and never part of a path. Control and direction-changing characters are refused.
- Avatars come from a fixed list. No picture is read or fetched.
- Settings are the sidebar, tab discarding and tab restoring. No security setting exists there.
- A profile can be open once. A switch takes the next profile's place, stops the current engine, then hands over. A failure at any step leaves the person where they were.
- Deleting needs the profile's exact name, and is refused while it is open, while an engine still runs in it, or when it contains a link.
- A backup holds the name, kind, avatar and settings. Browser data, sign-ins and the migration checklist are never in it, so a restored profile starts signed out.
- If another program holds some files, deleting says so. The profile is already gone from the list, and `Recover` finishes at the next start.
- Files read back are capped, then parsed strictly. An unknown field makes the whole file invalid.
- A root inside another browser's folder, reached through a link, or owned by someone else is refused.
- `TemporarySessions` takes no profile ID and refuses a root that overlaps the profiles. Automation gets agent sessions only.

## Interrupted operations

| Stopped during | What is left | `Recover()` |
|---|---|---|
| Create | `staging-<id>`, never listed | Removes it, if it holds only what create makes |
| Edit | `profile.json.new` beside the old file | Removes it; the old description stands |
| Delete | `trash-<id>`, never listed | Finishes the deletion |
| Damaged description | The profile, marked damaged | Keeps it; `Repair` gives it a new name and keeps its data |
| Damaged marker | A folder that is not listed | Keeps it and counts it as `Kept`, so the person can be told |

## Trying it, with synthetic data

```sh
cd apps/native-shell
dotnet build src/Ridge.Profiles.Tool -c Release
alias rp='dotnet src/Ridge.Profiles.Tool/bin/Release/net10.0/ridge-profiles.dll --root /tmp/ridge-try'
rp create "Research" research
rp list
```

## Checking separation on Windows

`apps/native-shell/live-profiles` checks the rules with a real WebView2 and made-up values. It runs only inside Windows Sandbox, as a throwaway user, without a network, and refuses to run anywhere else. It ran on 28 December 2026 at `bb14663` with WebView2 159.0.4402.78: 40 passed, 0 failed, 0 not proven. It tests the profile library with a real engine, not the Ridge window. CI only builds it and checks that it refuses.

1. On Linux: `apps/native-shell/live-profiles/sandbox/prepare-input.sh COMMIT NEWFOLDER`.
2. Put the official offline Evergreen installer into `NEWFOLDER/webview2/` and copy the folder to `C:\RidgeLive\input-s3`. Make an empty `C:\RidgeLive\results-s3`.
3. Close any other Windows Sandbox. Open `sandbox/ridge-profiles.wsb`.
4. Read `exit-code.txt` in the new folder under `results-s3`: 0 all passed, 1 failed, 2 could not run, 3 a row proves nothing.
