# Decision record: how drafts are kept

Status: **UNDECIDED until the owner approves.** This file describes the storage as of the assistants change (workspace version 3) and compares ways to make it more private. Nothing new is built. Sources were read on 27 December 2026.

## The short answer

- Ridge has two modes. One forgets everything, one keeps drafts in a plain file.
- In both, the AI company behind your assistant receives what the assistant writes or reads, and **the assistant itself may save the conversation on your computer**. Ridge controls neither.
- Encryption helps when a computer or a disk is stolen. It does **not** stop another program that runs as you.
- **Recommended next step: delete old drafts automatically.** Text that is gone from Ridge's file cannot be read there.

## The two modes today

| | Forgetting mode: `ridge mcp` | Keeping mode: `ridge mcp --workspace` |
|---|---|---|
| What is kept | Up to 32 short drafts, one line of up to 4,096 bytes each | Up to 200 drafts, each up to 16,384 bytes. Tasks. A copy of the text in each open request. Permissions and limits. History without text |
| Where | In the memory of the running program | One SQLite file, `assistant.db`, **as plain text**. Linux and WSL: `~/.local/share/ridge/assistant/`. Windows: `%LOCALAPPDATA%\Ridge\assistant\` |
| For how long | Until the session ends | **Drafts and tasks: until somebody deletes them.** Text in a request: until the request ends. History: 90 days |
| Who can read it | A same-user debugger or an administrator, with effort | Any program that runs as you, an administrator, and anyone with a copy of the file. A file in WSL can also be opened [from Windows](https://learn.microsoft.com/en-us/windows/wsl/filesystems) |
| The AI company | Gets what the assistant writes | The same, and every draft the assistant reads again later |
| The assistant's own saved session | Claude Code keeps conversations [as plain text for 30 days](https://code.claude.com/docs/en/data-usage) by default; `cleanupPeriodDays` changes that. Codex has [a setting for its history file](https://learn.chatgpt.com/docs/config-file/config-reference); no time limit was looked up | The same |
| After a crash | Everything is lost | Saved drafts survive. A change that was half done is undone at the next start |
| How to delete | End the session, or let the assistant cancel a draft | `ridge assistant delete ID` or `delete all`. To remove everything: setup with `--remove`, then delete the folder |
| Several assistants and profiles | Each session alone | Kept apart by name and profile. This is a rule inside Ridge, not a lock on the file |

| Feature | Forgetting mode | Keeping mode |
|---|---|---|
| Tools | Four: read the guide; create, list and cancel a draft | Drafts, help, tasks, and requests if you allow them |
| Read or change a draft | No. The list shows numbers only | Yes |
| Tasks, approval requests, daily limits, on and off switch | No | Yes |
| History you can look at | No, unless started with `--audit`, which keeps events without text | Yes, without text |

**Three things that are easy to miss**

1. `delete ID` removes the draft, but not the copy inside an open request. Use `refuse ID` for that. `delete all` empties those copies too, except one that is being sent at that moment. A request in the state `unknown` keeps its text with no time limit, until you run `settle` or `delete all`. A digest of each text stays for 90 days.
2. Ridge asks SQLite to [overwrite deleted text with zeros](https://www.sqlite.org/pragma.html#pragma_secure_delete). That covers the database file. It does not cover backups, copies made by the disk itself, or old contents of SQLite's [journal file](https://www.sqlite.org/tempfiles.html).
3. A request that waits too long is closed the next time Ridge looks at requests, not by a clock. Its text stays until then.

## Ways to make it more private

"Same-user programs" means any program you start, including an assistant with a shell.

| Option | Gain | Same-user programs | Backups and recovery | Work |
|---|---|---|---|---|
| **Short retention:** drafts not changed for some days are deleted | Less text to lose, for every kind of reader | Can read what is still there. **Finds less** | Old backups keep old text. A deleted draft cannot be brought back | Small |
| **Session-only:** drafts are deleted when the session ends | The least text | Can read during the session | Nothing to recover. After a crash, the next start must clean up | Small to medium. Loses drafts between sessions, tasks that build on them, and requests that wait for you |
| **BitLocker or device encryption** (Windows) | A [lost or stolen](https://learn.microsoft.com/en-us/windows/security/operating-system-security/data-protection/bitlocker/) computer | No protection: the disk is open while you work | Keep the recovery key. Files copied to another place are not encrypted by it | None in Ridge: a Windows setting |
| **DPAPI**, user scope, on title and text | A copied file is unreadable [without your Windows logon](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata) | [Can ask Windows to open it](https://learn.microsoft.com/en-us/previous-versions/ms995355(v=msdn.10)) as Ridge does | A backup usually opens **only on the same computer** with the same user | Medium: new file version and upgrade, with Microsoft's [`windows`](https://docs.rs/crate/windows/latest) 0.101.0. Windows only, nothing for WSL |
| **EFS** on the folder | Other users; a stolen disk | Programs with your rights [get the plain text](https://learn.microsoft.com/en-us/windows/win32/fileio/backup-and-restore-of-encrypted-files) | Plan a backup of the EFS key: without it the files cannot be opened (no official page checked). Ordinary backup programs get plain text | Small. [Not in Windows Home](https://support.microsoft.com/en-us/windows/how-to-encrypt-a-file-1131805c-47b8-2e3e-a705-807e13c10da7). Windows disk only |
| **SQLCipher**, key in the system's store | The whole file and its [journal](https://www.zetetic.net/sqlcipher/design/) are encrypted | Can read the key from the store, as in the [sign-in record](authentication-decision.md) | A backup is useless without the key. **Lost key, lost drafts** | Large: see below |
| **SQLite SEE** | The same as SQLCipher | The same | The same | Large, and [2,000 US dollars](https://www.sqlite.org/purchase/see). The source may not be published |
| **fscrypt** (Linux folder) | A disk [copied while it is off](https://www.kernel.org/doc/html/latest/filesystems/fscrypt.html). File sizes and times stay visible | No protection once unlocked. Linux file permissions still apply | Ordinary backups of the open folder are plain | Medium: setup by an administrator. In WSL2: no statement found |
| **LUKS** (Linux disk) | A stolen disk | No protection while open | [Several passwords possible](https://gitlab.com/cryptsetup/cryptsetup/-/raw/main/README.md). Lost password, lost data | None in Ridge. In WSL2 it would need a separate disk that you unlock each time (untested) |

### WSL2 in particular

The Linux files are inside [one Windows file, `ext4.vhdx`](https://learn.microsoft.com/en-us/windows/wsl/disk-space). If that Windows disk uses BitLocker, the file should be covered like any other file on it. That is our reasoning: **no official statement found.** A copy of `ext4.vhdx`, or a `wsl --export`, on another disk holds the drafts as plain text.

### Device encryption is a setting to check

Device encryption exists on [Windows Home too](https://support.microsoft.com/en-us/windows/device-encryption-in-windows-cf7e2b6f-3e70-4882-9532-18633605b7df). It is switched on when you first sign in with a Microsoft, work or school account, but **not automatically with a local account**. Look in Windows Settings, and make sure you can find the recovery key.

### Why SQLCipher is not first

- It is maintained: [version 4.22.0](https://github.com/sqlcipher/sqlcipher/releases) is from December 2026.
- Ridge would switch its database library, [`rusqlite`](https://docs.rs/crate/rusqlite/latest), to the feature `bundled-sqlcipher`. Ridge uses 0.37; the current version is 0.44.0. The change reaches Ridge's other databases as well, and adds OpenSSL to the build.
- The key needs a home. In WSL2 without a desktop there is no good one yet.
- The result stops a thief with a copy of the file. It does not stop a program that runs as you, which is the main worry with assistants.

Ridge will not write its own encryption.

## Recommendation: one next step

**Add automatic deletion of old drafts to the keeping mode.** It is the only change here, next to session-only mode, that leaves less text for *every* reader. It needs no key, no new library and no Windows-only code, and it keeps tasks and requests working.

What it would do, for the owner to approve:

| Point | Proposal |
|---|---|
| Rule | A draft that nobody changed for N days is deleted. **The owner picks N.** 30 is a starting point, not a researched number |
| When | At the start of a session and at each `ridge assistant` command. If Ridge never runs, nothing is deleted |
| Open requests | They keep their own copy and their own limits, as today |
| Before the first run | Say how many drafts would go, and delete nothing until the owner agrees. Existing drafts were saved with the promise "until you delete them" |
| Who may change N | Only the owner, in a terminal. No tool of an assistant |
| History | One row with the draft's number, no text, as with other deletions |
| Tasks | Not included |
| Text to change | [Assistant workspace](assistant-workspace.md), and what the tools tell the assistant about how long drafts last |

**What it does not do.** It does not hide today's drafts from other programs, and it does not clean backups or the conversations your assistant saved. A program that runs as you can copy a draft on the day it is written. Only a separate system account can stop that, as the [sign-in record](authentication-decision.md) explains.

**Until then:** use `ridge mcp` if Ridge should keep nothing (your assistant still may), delete drafts when you are done, and never put a password or a code in a draft.

## What the owner must decide

| Decision | If nothing is decided |
|---|---|
| Automatic deletion: yes or no, and after how many days | Drafts stay until somebody deletes them |
| Is a session-only mode wanted as well? | `ridge mcp` stays the only mode that forgets |
| Is a stolen computer a real worry? | Check device encryption first. Look at SQLCipher only if that is not enough |
