# Decision record: sign-in, token storage and approval

Status: **UNDECIDED until the owner approves.** Nothing here is built. No code, no dependency and no app registration follows from this file. `REAL_ACCOUNTS` stays false. Sources were read on 27 December 2026.

A **token** is the pass a service gives a program after you sign in. Whoever holds it can use it.

## The short answer

| Question | Recommendation |
|---|---|
| Where tokens are kept | Windows Credential Manager, **of a second Windows account**, with "Local" persistence |
| How you sign in | The normal system browser, with a loopback address and PKCE |
| How you approve | In that second Windows account, in its own Windows session. It shows the text, holds the token and does the sending |

**The three belong together.** If the token is in the same account as the assistant, approval protects nothing: an assistant with a shell can read the token and call the service itself. So the approving side must hold the token and send, not only ask.

**A second Linux account inside WSL2 is not a wall.** Microsoft documents [`wsl -u root`](https://learn.microsoft.com/en-us/windows/wsl/setup/environment) as the way to replace a forgotten password, and it asks for none. Programs in WSL can [start Windows programs](https://learn.microsoft.com/en-us/windows/wsl/filesystems), so by our reasoning an assistant in WSL can start `wsl.exe -u root` too. The [plan](mcp-large-plan.md) names "a separate Linux or Windows account". On WSL2 only the Windows half holds.

## 1. Where tokens can be kept

No option in this table stops another program of the same user, once the store is open.

| Store | Protects against | Does not protect against | Facts |
|---|---|---|---|
| Windows Credential Manager | Other users of the computer | Programs of the same user, an assistant with a shell, an administrator | [Read and written by user processes](https://learn.microsoft.com/en-us/windows/win32/secauthn/kinds-of-credentials). Not covered by [Credential Guard](https://learn.microsoft.com/en-us/windows/security/identity-protection/credential-guard/considerations-known-issues). At most [2,560 bytes](https://learn.microsoft.com/en-us/windows/win32/api/wincred/ns-wincred-credentialw) for each entry |
| DPAPI on our own file | Another user; a copied file | The same as above | Bound to [the user's logon and usually the computer](https://learn.microsoft.com/en-us/windows/win32/api/dpapi/nf-dpapi-cryptprotectdata). [All programs of the same user](https://learn.microsoft.com/en-us/previous-versions/ms995355(v=msdn.10)) can open what they know about. An extra secret helps only if it is hidden, and Ridge has no place to hide it |
| GNOME Keyring (Secret Service, libsecret) | A stolen disk, other users, while locked | Same-user programs when unlocked | GNOME says so itself: [any program with the user's rights](https://wiki.gnome.org/Projects/GnomeKeyring/SecurityFAQ) can read an unlocked keyring, and claiming otherwise is ["security theater"](https://wiki.gnome.org/Projects/GnomeKeyring/SecurityPhilosophy) |
| KWallet | A stolen disk, while closed | The KDE wiki says you [control which applications](https://userbase.kde.org/KDE_Wallet_Manager) may use it. No statement found that this resists a hostile program | Now [passes requests to a Secret Service](https://invent.kde.org/frameworks/kwallet/-/raw/master/README.md) provider |
| Linux kernel keyring | A stolen disk: it is [in memory only](https://docs.rs/linux-keyutils-keyring-store/latest/linux_keyutils_keyring_store/) | Same-user programs: it is [shared by all processes of that user](https://man7.org/linux/man-pages/man7/user-keyring.7.html) | Lost at restart. The persistent keyring ends after [three days](https://man7.org/linux/man-pages/man3/keyctl_get_persistent.3.html) without use, by default |

**Roaming.** Credential Manager has [three kinds of persistence](https://learn.microsoft.com/en-us/windows/win32/api/wincred/ns-wincred-credentialw): Session, Local machine and Enterprise. Enterprise can follow the user to other computers. The Rust library [uses Enterprise unless told otherwise](https://docs.rs/windows-native-keyring-store/latest/windows_native_keyring_store/), so **Local must be set**. The newer Credential Locker [roams with a Microsoft account](https://learn.microsoft.com/en-us/windows/apps/develop/security/credential-locker) and is not recommended here.

**Size.** Google allows up to [2,048 bytes for an access token and 512 for a refresh token](https://developers.google.com/identity/protocols/oauth2). LinkedIn says to plan for [1,000 characters](https://learn.microsoft.com/en-us/linkedin/shared/authentication/authorization-code-flow-native). Each fits alone. Microsoft: no size statement found. Keep only the refresh token where there is one.

**WSL2 without a desktop**

| Store | Works? |
|---|---|
| GNOME Keyring | Fragile. The daemon can [read a password from its input](https://manpages.debian.org/trixie/gnome-keyring/gnome-keyring-daemon.1.en.html), so you would type one in each session. The Rust library's own page warns of [problems without a desktop and a missing default collection under WSL](https://docs.rs/zbus-secret-service-keyring-store/latest/zbus_secret_service_keyring_store/) |
| KWallet | No statement found |
| Kernel keyring | Its library recommends it for computers without a desktop. It means signing in again after each restart. Not tested in WSL2 by us |
| Credential Manager, through a Windows program | Yes in principle. Microsoft describes [Git Credential Manager](https://learn.microsoft.com/en-us/windows/wsl/tutorials/wsl-git) doing exactly this for Git in WSL |

| Library | Version | Work |
|---|---|---|
| [`keyring-core`](https://docs.rs/crate/keyring-core/latest) with [`windows-native-keyring-store`](https://docs.rs/crate/windows-native-keyring-store/latest) | 1.1.1, 1.1.0 | Small. Needs [Rust 1.88](https://docs.rs/crate/windows-native-keyring-store/latest/source/Cargo.toml); Ridge states 1.89. **Recommended** |
| [`zbus-secret-service-keyring-store`](https://docs.rs/crate/zbus-secret-service-keyring-store/latest) | 2.0.0 | Medium: unlocking. Needs Rust 1.89. Should also reach KWallet through its Secret Service (untested) |
| [`linux-keyutils-keyring-store`](https://docs.rs/crate/linux-keyutils-keyring-store/latest) | 1.0.0 | Small. Needs Rust 1.85 |
| DPAPI: [`windows`](https://docs.rs/crate/windows/latest) from Microsoft | 0.101.0 | Medium: our own file, and care with old copies |
| [`@napi-rs/keyring`](https://registry.npmjs.org/@napi-rs/keyring/latest) for Node | 2.1.3 | Small, but its [options](https://raw.githubusercontent.com/Brooooooklyn/keyring-node/main/index.d.ts) show no way to choose Local persistence. So the Rust library stores the token and hands it to the Node sender inside the second account |

## 2. How to sign in

| Way | Protects against | Does not protect against | Work |
|---|---|---|---|
| System browser, loopback address, PKCE ([RFC 8252](https://www.rfc-editor.org/rfc/rfc8252)) | Ridge seeing your password. A stolen sign-in code: PKCE makes it useless alone | A program of the same user that reads the token afterwards, or starts its own sign-in under Ridge's public app ID and waits for you to agree | Medium |
| Device code: you type a code on another device ([RFC 8628](https://www.rfc-editor.org/rfc/rfc8628)) | Needs no local listener | **Phishing.** An attacker can start it and send you the code. The standard says it is not meant to replace the browser way on capable computers | Small |
| Sign-in page inside Ridge | Nothing useful | RFC 8252 rejects it, because the program could record what you type | Not offered |

The loopback way opens a port on `127.0.0.1` for the length of one sign-in. It is a listener, so the owner must agree to it. No other computer can reach it, but **every account on this one can**, the daily account included. The `state` value and PKCE must make Ridge refuse whatever such a program sends. A Windows browser [can reach a program in WSL2 through localhost](https://learn.microsoft.com/en-us/windows/wsl/networking).

| Service | Native programs | Result |
|---|---|---|
| Google | [Loopback and PKCE](https://developers.google.com/identity/protocols/oauth2/native-app) for desktop. [Embedded browsers are refused](https://developers.google.com/identity/protocols/oauth2/policies). Device code allows [only a few permissions](https://developers.google.com/identity/protocols/oauth2/limited-input-device), without Gmail, Calendar or `drive.readonly` | Possible. An external app in "Testing" gets tokens for [7 days only](https://developers.google.com/identity/protocols/oauth2) |
| Microsoft | [Loopback, with any port for localhost](https://learn.microsoft.com/en-us/entra/identity-platform/reply-url). Device code exists, but Microsoft [advises blocking it](https://learn.microsoft.com/en-us/entra/identity/conditional-access/policy-block-authentication-flows) as far as possible | Possible. Ridge has no Microsoft connector |
| LinkedIn | [Loopback and PKCE, system browser required](https://learn.microsoft.com/en-us/linkedin/shared/authentication/authorization-code-flow-native). LinkedIn must switch it on for the app | Ask LinkedIn. No statement found that it covers `w_organization_social`. The token lasts 60 days, then sign in again |
| Instagram (Meta) | The exchange [requires the app secret](https://developers.facebook.com/docs/instagram-platform/instagram-api-with-instagram-login/business-login), which must not be in a program. No statement found on PKCE, loopback or desktop programs | **Blocked** without a server that keeps the secret. That is a separate decision |
| Facebook Login (Meta) | Its guide tells desktop programs to [embed a browser](https://developers.facebook.com/docs/facebook-login/guides/advanced/manual-flow) | Not used: it conflicts with RFC 8252 |

**Library.** Ridge's network code is in Node, so [`openid-client`](https://registry.npmjs.org/openid-client/latest) 6.9.1. For Microsoft, [`@azure/msal-node`](https://registry.npmjs.org/@azure/msal-node/latest) 7.2.5. The Rust alternative is [`oauth2`](https://docs.rs/crate/oauth2/latest) 5.0.0, whose last release was in January 2025.

## 3. Proving that you are there

The [approval decision](approval-decision.md) covers this in depth. It still holds.

| Option | Protects against | Does not protect against | Work and library |
|---|---|---|---|
| `UserConsentVerifier` (Windows Hello yes or no) | Somebody at your unlocked computer | A hostile program: it can skip the question. The answer is [a result for the calling program](https://learn.microsoft.com/en-us/uwp/api/windows.security.credentials.ui.userconsentverifier), with nothing another side can check | Small. [`windows`](https://docs.rs/crate/windows/latest) 0.101.0 |
| `KeyCredentialManager` (Windows Hello signs) | Software signing without your PIN or face | Wrong text on the screen; a replaced public key. Microsoft says programs [cannot use each other's keys](https://learn.microsoft.com/en-us/windows/apps/develop/security/windows-hello). No statement found on how that works for programs without a package, like Ridge | Medium. `windows` 0.101.0 |
| Passkey or security key | The same, and the key can be a separate device | The same: it does not show the text | Medium. Windows [`webauthn.h`](https://learn.microsoft.com/en-us/windows/win32/api/webauthn/); [`webauthn-rs`](https://docs.rs/crate/webauthn-rs/latest) 0.6.3 to check, made for websites |
| polkit (Linux) | A program without your password or an administrator's, when a separate service asks | On WSL2, `wsl -u root`. The prompt comes from [your own session](https://www.freedesktop.org/software/polkit/docs/latest/polkit.8.html), so a hostile program there could imitate it (our reasoning) | Large: needs a system service. [`zbus_polkit`](https://docs.rs/crate/zbus_polkit/latest) 7.1.0 |

## 4. A side the assistant cannot act as

| Option | Protects against | Does not protect against | Work |
|---|---|---|---|
| **Second Windows account, own session** | Programs of your daily account, including an assistant with a shell: they cannot read its token, change its screen or type there. Microsoft lists [user and session as security boundaries](https://www.microsoft.com/en-us/msrc/windows-security-servicing-criteria) | An administrator, a flaw in Windows, a text you approve without reading. **Your daily browser:** if you are signed in to the service there, a program of the daily account may use that session | Large: a program for that account, a channel between accounts, and the mail, calendar and file connectors move there. After a restart they work only once that account is signed in |
| Phone or other device that shows the full text | The same, and a fully taken-over computer, if the token and the sending are not on that computer | A bad first pairing; loss of the device | Largest: an app, pairing and a server. No ready product was evaluated |
| Security key alone | Approval without a touch | Shows no text | Medium, but not enough alone |

## Recommendation, in detail

1. **Approval: the second Windows account.** It is the smallest option that both hides the token and shows a text the assistant cannot change. Conditions:
   - Your daily account, where assistants run, is **not an administrator**. Microsoft does not treat the administrator prompt (UAC) as [a security boundary](https://www.microsoft.com/en-us/msrc/windows-security-servicing-criteria).
   - You reach it by **switching user**, not by "run as" on the same desktop.
   - Its program, its file and its tokens cannot be written by the daily account. Requests arrive over a local channel and are treated as hostile text.
   - It sends by itself. The daily account never gets a token, for reading mail either.
2. **Storage: Credential Manager of that account, Local persistence.** Windows provides it, it needs no password of its own and no encryption by Ridge. Linux and WSL keep no token.
3. **Sign-in: system browser with loopback and PKCE,** done in that account. It is the standard way and Google, Microsoft and LinkedIn document it.
4. **Later, if wanted:** Windows Hello in the second account, against somebody at the unlocked computer.

**If the owner does not want a second account,** real accounts stay off for any assistant that has a shell. A keyring in the same account keeps tokens out of plain files. It is not a wall.

## What stays forbidden

- Copying cookies, sessions or saved passwords from Edge or any other browser.
- Pretending to be another browser to get around the block on embedded sign-in.
- Our own encryption, and a token in a file, a log, a draft or an answer to an assistant.

## What the owner must decide

| Decision | Until then |
|---|---|
| Second Windows account, second device, or neither | `practice` is the only destination |
| Daily account without administrator rights | The second account is no wall |
| A short-lived listener on `127.0.0.1` | No sign-in |
| App registration with each service | No sign-in |

**Not tested by us:** everything above. The first test would use two throwaway Windows accounts and a pretend token: can the daily account, and a shell in WSL, read it or approve?
