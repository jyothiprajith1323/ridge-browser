# Decision record: how a human could approve

Status: **decided for 0.8. No graphical approval, no authenticator code, no new dependency.** The window from 0.7 stays deny-only, the terminal example stays synthetic-only, and Windows review stays off. Sources were read on 19 December 2026.

## The question

A reviewer must learn that a person chose to allow *this* operation, while programs running as the same user may be hostile. That needs several different things, and one mechanism rarely gives all of them.

| Property | Meaning |
|---|---|
| Presence | Somebody physically acted |
| Verification | A particular enrolled person unlocked the act (PIN or biometric) |
| Exact binding | The proof covers this operation and no other |
| Trusted display | The person saw this operation, on a surface software of the same user cannot alter |
| Intent | The person meant to allow it. Needs trusted display plus an act |
| Injection resistance | Software of the same user cannot produce the proof alone |

## What the sources establish

- **User presence** is "a simple form of authorization gesture" such as a touch, and yields a yes or no ([WebAuthn L3, test of user presence](https://www.w3.org/TR/webauthn-3/#test-of-user-presence), a W3C Recommendation). It identifies nobody.
- **User verification** is where the authenticator "locally authorizes" an operation, for example by PIN or biometric ([WebAuthn L3, user verification](https://www.w3.org/TR/webauthn-3/#user-verification)). On Windows, Windows Hello asks for a PIN or biometric and signs with a key the TPM protects when one exists ([Microsoft Learn, Windows Hello](https://learn.microsoft.com/en-us/windows/apps/develop/security/windows-hello)). Native programs can call WebAuthn through `webauthn.h`, supplying the client data themselves ([WebAuthNAuthenticatorGetAssertion](https://learn.microsoft.com/en-us/windows/win32/api/webauthn/nf-webauthn-webauthnauthenticatorgetassertion)).
- **Binding.** The relying party chooses the challenge and verifies it in the signed client data, together with type, origin, the RP ID hash and the UP and UV flags ([verifying an assertion](https://www.w3.org/TR/webauthn-3/#sctn-verifying-assertion)). Challenges need enough entropy to be unguessable ([cryptographic challenges](https://www.w3.org/TR/webauthn-3/#sctn-cryptographic-challenges)).
- **Display.** A search of the Level 3 text found no transaction confirmation or transaction display extension. CTAP 2.1 authenticators that have a screen show the relying party and user, not an operation ([CTAP 2.1](https://fidoalliance.org/specs/fido-v2.1-ps-20210615/fido-client-to-authenticator-protocol-v2.1-ps-errata-20220621.html#sctn-getAssert-authnr-alg)). So neither Windows Hello nor a security key shows the person what they are signing.
- **Counter.** The signature counter helps detect cloned authenticators ([signature counter](https://www.w3.org/TR/webauthn-3/#sctn-sign-counter)). It says nothing about who asked for a signature.
- **Secure desktop.** The UAC prompt can use a desktop that "only Windows processes can access" ([Microsoft Learn, UAC](https://learn.microsoft.com/en-us/windows/security/application-security/application-control/user-account-control/how-it-works)). It is Windows's surface for its own elevation prompt. The pages read here document no way for an application to draw its own approval text there.

## Comparison

| Option | Presence | Verification | Exact binding | Trusted display of the operation | Intent | Resists same-user injection |
|---|---|---|---|---|---|---|
| Terminal phrase (today) | No | No | Yes, by the reviewer | No | No | **No** |
| Window button or typed code | No | No | Yes | No | No | **No** |
| Windows Hello through `webauthn.h` | Yes | Yes | Yes, as the challenge | **No** | Partial: a person approved *something* | Cannot sign alone, but can change what is shown, or ask first |
| External security key | Yes | With PIN or biometric | Yes | **No** | Partial | Same as above |
| Separate device that displays the operation | Yes | Depends | Yes | Yes | Yes | Yes, if enrollment is safe |
| OS secure desktop | Yes | Yes with a password | Not offered to us | Not offered to us | Not offered to us | Not usable |

A key touch or Windows Hello stops software from approving by itself. It does not stop software from showing one operation and submitting another for signature, or from raising its own prompt while the person expects a real one. Linux has no platform authenticator API and no secure desktop that this project can use.

## Enrollment decides it

The reviewer can verify a signature only against an enrolled public key. That key is stored somewhere the reviewer reads. Today that would be a file or the SQLite database of the same user, neither authenticated. A same-user program can replace the key with one of its own, implement an authenticator in software and approve everything. Attestation at enrollment does not help if the stored result can be rewritten afterwards.

**So no option here is safe while the reviewer and its credential store sit inside the user's own write access.** That is the first thing to change, before any authenticator work.

## The design, if it is ever built

- **Relying party.** A fixed RP ID owned by the project, verified as the RP ID hash on every assertion. A native caller supplies the client data itself, so the origin string proves nothing about which program asked.
- **Challenge.** The existing binding digest: SHA-256 over reviewer session, job, owner digest, fence, revision, operation, payload digest, policy, expiry and a random 128-bit approval id. The approval id makes it unguessable and unique per request.
- **One use.** Unchanged: the approval leaves the in-memory table before anything is compared. An assertion for a consumed, expired or unknown id is refused.
- **Required flags.** UP and UV. UP alone is rejected.
- **Denial.** Cancel, timeout, wrong challenge (substitution), unknown or wrong credential, wrong RP ID, missing flag, replay, parse failure and any platform error all deny. Nothing falls back to the terminal or to a weaker factor.
- **Enrollment and replacement.** Performed by a principal the agent cannot act as, into storage only that principal writes. Keep at least two credentials. Replacing or removing one needs an assertion from an existing one, or the same out-of-band administrator step as first enrollment. Losing all of them means re-enrollment by the administrator, never an automatic bypass ([credential loss](https://www.w3.org/TR/webauthn-3/#sctn-credential-loss-key-mobility)).

## Remaining trust assumptions, desktop and terminal together

| Assumption | Terminal review | Graphical window | Any future authenticator |
|---|---|---|---|
| No hostile program of the same user is running | **Required** | Not needed to deny. Would be required to approve | Required for the displayed text to be true |
| The kernel, OS account and compositor or console are honest | Required | Required | Required |
| The reviewer binary and database are unmodified | Required | Required | Required, plus the credential store |
| The person reads the operation | Required | Required | Required |

The terminal is the weakest point: anything that can type into it, including terminal multiplexers, remote control tools and the same-user programs that can use the WSL interop or the X session, can approve. It remains only as a way to exercise the protocol with **synthetic jobs**, and its prompt says so.

## What would change this decision

1. The reviewer runs as a separate OS principal, with the credential store and database outside the agent user's write access.
2. The operation is shown by something the agent user cannot alter, ideally a second device.
3. Then add a user-verifying authenticator that signs the binding digest, with a tested denial for every failure above.

## Note, 2026-12-27

The owner asked for approval of assistant drafts. The [plan](mcp-large-plan.md) adds a typed code in the terminal for the destination `practice`, which writes nowhere. This record is unchanged: it is no protection against a program of the same user, there is no graphical approval, and nothing real may be sent until the approving side runs as a separate principal or on a second device.
