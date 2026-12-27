# Account migration

**Moving accounts means signing in again.** Ridge reads nothing from Edge: no cookies, sessions, tokens, passwords, history, bookmarks, favourites or extensions. Edge is not changed, so it stays the way back.

**No real account can be used yet.** `MigrationPlan.RealAccountsAccepted` is a constant set to false until Ridge passes its security acceptance. Only pretend sign-ins run today.

## Decide this first: Google

Google does not allow sign-in in embedded browsers. Microsoft's documentation says this [includes WebView2](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/browser-features), which Ridge is built on, and Google says it [may block browsers embedded in another application](https://support.google.com/accounts/answer/7675428). The approved alternative, opening the system browser, gives an application a token; it does not sign Gmail in inside Ridge. So **Google accounts stay in Edge** unless Ridge's engine changes. Pretending to be another browser is not an option.

## Readiness matrix

Status words: IMPLEMENTED (built, not run where it counts), VERIFIED (tests ran and passed), SIMULATED (tested with pretend accounts), BLOCKED, REQUIRES HUMAN SIGN-IN.

| Way of signing in | What the sources say | Status |
|---|---|---|
| Checklist, progress, failures, resume, undo | Ridge's own | SIMULATED |
| Google | Refused in WebView2 (documented) | BLOCKED by Google |
| Microsoft account, by hand | No statement found either way | BLOCKED until acceptance, then REQUIRES HUMAN SIGN-IN |
| Microsoft or Entra through the Windows account | [`AllowSingleSignOnUsingOSPrimaryAccount`](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2environmentoptions.allowsinglesignonusingosprimaryaccount), off by default. Keep it off: it would sign a profile in without being asked. There are [open reports](https://github.com/MicrosoftEdge/WebView2Feedback/issues/4980) that off is not always honoured, so test it | BLOCKED until acceptance |
| GitHub | [Edge, Chrome, Firefox and Safari](https://docs.github.com/en/get-started/using-github/supported-browsers) are supported; embedded browsers are not mentioned | BLOCKED until acceptance, then REQUIRES HUMAN SIGN-IN |
| Organisation single sign-on | Device rules in Entra list [Edge, Chrome and Firefox](https://learn.microsoft.com/en-us/entra/identity/conditional-access/concept-conditional-access-conditions). Do not assume Ridge qualifies | BLOCKED; the administrator decides |
| Windows-integrated (Kerberos, NTLM) | [Edge's policies do not apply to WebView2](https://learn.microsoft.com/en-us/deployedge/webview2-enterprise); the default is not documented | BLOCKED, untested |
| Passkeys, Windows Hello | No official statement for WebView2, and [an open report of failure](https://github.com/MicrosoftEdge/WebView2Feedback/issues/5663) | BLOCKED, untested |
| Ordinary password sign-in | A normal web page | BLOCKED until acceptance, then REQUIRES HUMAN SIGN-IN |

"No statement found" means the search did not find one. Test each with a throwaway account in the isolated Windows run before any real one.

WAM, the Windows account broker, gives tokens to applications. It does not sign web pages in, so Ridge does not use it.

## The checklist

Each account is a provider and a label, such as "Microsoft, main". A label with an `@` is refused, so no address is stored, and there is no free-text field because people paste passwords into those. The checklist is a plain-text file in the profile.

| State | Next |
|---|---|
| Not started | Sign in, or skip |
| Signing in | The provider's own page is open |
| Interrupted | Ridge stopped part way. The outcome is unknown, so start again |
| Signed in | Later may need sign-in again |
| Needs sign-in | The provider ended the session |
| Failed | A fixed reason and what to do next |
| Skipped | Stays in Edge |

An imported checklist may hold providers and labels only. One extra field, such as `password` or `cookie`, or a browser's CSV export, makes the whole file invalid.

## Second factors and passkeys

- Before starting, check that you have a second factor that does not depend on Edge, and your recovery codes.
- Never turn a second factor off to get through a sign-in.
- Passkeys kept by Windows Hello belong to Windows, not to Edge. Whether Ridge can ask for them is untested. Have an authenticator app or a security key as well.

## Password managers

Ridge has no password storage and does not host a manager's extension: WebView2 takes [unpacked extensions only](https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2profile.addbrowserextensionasync), its makers do [not plan store installs](https://github.com/MicrosoftEdge/WebView2Feedback/issues/3694), and a browser trusted by an unlocked manager can reach the whole vault. Use the manager's own application beside Ridge.

| Manager | Beside Ridge, without an extension | Note |
|---|---|---|
| 1Password | Quick Access, auto-type | Best fit if a paid one is acceptable |
| KeePassXC | [Auto-Type](https://keepassxc.org/docs/KeePassXC_UserGuide), copy and paste | Best local one. Custom browsers are not supported on Windows |
| Bitwarden | Copy and paste | Its application can [read Edge's passwords directly](https://bitwarden.com/help/import-from-chrome/), which avoids a plain-text file |
| Proton Pass | Copy and paste; autotype on paid plans | Check autotype on Windows first |
| Dashlane | None found | Built around its extension |

None was tested with Ridge. Auto-type and pasting skip the check that an extension makes of the site's address: read Ridge's origin line first. A CSV export from Edge is [readable by anyone](https://support.microsoft.com/en-us/edge/export-passwords-in-microsoft-edge); avoid it.

## Going back

One account: sign out on the provider's page in Ridge, then end that session in the provider's security settings, and undo the step. Everything: delete the Ridge profile. Edge needs nothing.

## When Ridge is accepted

1. The 0.11 matrix passes in an isolated run, and a decision record approves general browsing and real accounts.
2. Each provider is tried with a throwaway account in that isolated environment, and this matrix is updated.
3. An `ISignIn` for the shell is written and reviewed. It shows the provider's page and must not read it.
4. The constant changes in a reviewed commit. You then sign in yourself, one account at a time.
