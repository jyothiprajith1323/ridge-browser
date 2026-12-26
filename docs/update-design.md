# Updates for the native app: draft design

Status: **on hold, design only. Nothing here is built, and nothing is published.** The owner decided on 2026-12-26 to spend no money for now and to work on the app itself, so there is no signing and no release. Owner's decisions, 2026-12-26: updates are automatic, and the repository owner publishes them through GitHub.

## Who updates what

| Part | Updated by |
|---|---|
| WebView2 Runtime (the page engine) | Microsoft, automatically; Ridge asks for a restart |
| Ridge, the WebView2 SDK and the bundled .NET runtime | The repository owner, through GitHub Releases |

There is no backup publisher. If the owner is away, .NET security fixes do not reach users.

## Publishing

1. The owner pushes a version tag. The tag is the approval; an ordinary merge never publishes.
2. A separate GitHub Actions workflow runs every check at that commit, builds with the locked restore, signs, and creates the release. Only that workflow gets write access; `checks.yml` stays read-only.
3. A failed check, a missing signature or a version that is not higher than the last release stops it.

## Installing

- A small updater, separate from the browser process, checks GitHub Releases. The app itself keeps **no request path to the network**, so the 0.12 gate is unaffected.
- It installs only a file whose signature is valid and names the expected publisher, and whose version is higher than the installed one. HTTPS alone is not enough: whoever controls the GitHub account could replace a file.
- It never installs while Ridge is running, and never asks for administrator rights.
- It keeps the previous version. If the new one does not start, it goes back to that one.
- A bad release is withdrawn by publishing a higher version with the old code, never by lowering the number.
- It sends no identifier. GitHub still sees the address of each computer that checks.

## Needed before building it

1. A signing choice: about $9.99 a month or $150–300 a year ([sources](windows-engine-decision.md)), subject to eligibility. Unsigned builds would show Windows warnings and cannot be verified as above.
2. A licence for the repository; there is none today.
3. Two-factor sign-in on the publishing account, and rules that protect version tags.
4. Tests: a bad signature, another publisher, an older version, a cut-off download and a version that fails to start are each refused or undone.
5. 0.11 accepted, and the owner's separate approval for the first release.
