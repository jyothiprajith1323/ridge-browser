# Manual checks: screen reader and display scale

For the owner, in Windows Sandbox only, after an automated run has finished (the `ridgelive` user is gone by then; these run as the Sandbox's own account, which is fine for looking, not for the security rows). About 15 minutes. Synthetic pages only; nothing to sign in to.

Start Ridge without administrator rights (it refuses to start elevated, and the Sandbox's account is an administrator). In the Sandbox, open Command Prompt and run:

```
runas /trustlevel:0x20000 "C:\RidgeLive\input\bin\Shell\Ridge.Shell.exe"
```

If Ridge still refuses, write that down; it is a finding about the refusal, not a failed check.

## Narrator

1. Ctrl+Win+Enter starts Narrator.
2. Press Tab repeatedly. Expected, in order: the Alpha tab, the Beta tab, the window buttons, then the page.
3. On each tab button Narrator should say its name ("Alpha", "Beta") and that it is a button or tab.
4. Move into the page (Tab or Narrator's scan mode, Caps Lock+Space). The origin line should be read as "Local fixture, alpha.ridge.invalid".
5. Reach "This outside link is refused." and press Enter. Expected: nothing opens, and the status line at the bottom says it was blocked; Narrator may read it.
6. Ctrl+Win+Enter stops Narrator.

Write down: anything not announced, announced twice, or announced with a wrong name.

## Display scale

1. Settings (Win+I) > System > Display > Scale: choose 150%.
2. With Ridge open, check: tab buttons are not cut off, the origin line stays above the page, the status line is visible, text is sharp, not blurred.
3. Switch tabs once. Then drag the window to its smallest size: the page stays below the origin line.
4. Set the scale back to 100% while Ridge is open, and check the same again.

Write down: anything clipped, overlapping, blurred or misplaced. A phone photo of a problem is enough.

Report both to the maintainer; the results go into `ACCEPTANCE_MATRIX.md` as observed by hand.
