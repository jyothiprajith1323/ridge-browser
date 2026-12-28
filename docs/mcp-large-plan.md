# Large MCP items: plan

2026-12-27. Follows the [first plan](mcp-next-plan.md). One pull request for each item, each on top of the one before.

| Order | Item | Branch | What it can prove without a real account |
|---|---|---|---|
| 1 | Approval of one exact action (6) | `campaign/ridge-approvals` | Everything except a wall against programs of the same user |
| 2 | Research on public websites (5) | `campaign/ridge-research` | Everything, against test servers |
| 3 | Email: read and draft (11) | `campaign/ridge-email` | The whole path against a pretend Gmail |
| 4 | LinkedIn and Instagram: approved posts (12) | `campaign/ridge-social` | The whole path against pretend services |
| 5 | Calendar and files (13) | `campaign/ridge-calendar-files` | The whole path against pretend services |

**No real account or website is used, and none can be.** Two constants in the code, `REAL_ACCOUNTS = false` and `REAL_WEBSITES = false`, refuse every real host. Project rules say "no live connector", and the [0.12 gate](V0_12_REQUIREMENTS.md) forbids a network path until the browser passes its safety tests. Turning either on is the owner's later decision, listed in section 7.

**Where the network code is.** The Rust program keeps none. Each connector is a separate Node program like the page tools. It asks `ridge assistant permit` before each call and reports the result. Tests give the resolver, the connection and the test certificate to the library directly. There is no option or variable for them in the program, certificates are always checked, and proxy variables are ignored.

**The file.** Permissions, limits and use become rows for each group, once, so that a new group needs no new version. A workspace of the first version is upgraded in one transaction, with a test.

## 1. Rules for all of them

- Off at first: a new permission group for each, which the owner allows in a terminal.
- An assistant never sees a password, a token or a code, and no tool asks for one.
- Reading and drafting need permission. **Anything another person can see needs an approval of that exact content.** Nothing is approved in bulk or in advance.
- What comes back from a service is content written by others. It is cut to size, cleaned and labelled, and can start nothing.
- Fixed hosts over HTTPS only, no redirects for services, a time limit and a size limit for each answer.
- The history gets words and numbers, never a subject, an address or a text.
- When a service does not say clearly what happened, the state is `unknown`. Nothing is sent again by itself.

## 2. Approval (6)

```flow
draft -> request -> owner reads it ->|types the code| approved -> sent once
```

| Who | Can do |
|---|---|
| Assistant | `request.create` from one draft revision, to one destination; `request.list`; `request.cancel` |
| Owner | `ridge assistant requests`, `review ID`, which shows everything and asks for a code; `refuse ID` |
| Connector | Claims an approved request once, then reports `sent`, `failed` or `unknown` |

- The request keeps its own copy of the text and a SHA-256 over service, account, destination, kind, title, text, assistant, profile and a random number. Changing the draft later changes nothing in the request.
- `review` shows the whole text with hidden characters made visible, then a random code of six characters. Typing it approves. Anything else refuses.
- If the program ends between claiming and reporting, the request is `unknown` after five minutes. The owner looks at the service and settles it with `ridge assistant settle ID sent|failed`. It is never sent again.
- When a request ends, its text is erased and the digest stays. `delete all` covers waiting requests too.
- An approval lasts ten minutes, works once, and ends when the assistant or everything is switched off.
- At most 20 requests wait. A request not reviewed within seven days ends.
- The only destination in this step is `practice`, which writes nowhere.

**What it is not.** The [approval decision](approval-decision.md) of 0.8 holds: while the assistant runs as the same computer user as the owner, a program can type the code or change the file. So this is protection against mistakes and tricked models that use only the tools. The wall needs one of two things, and both need the owner: a separate Windows account for the approving side (a second Linux account is no wall on WSL, where `wsl -u root` needs no password), or a second device that shows the text. This plan prepares for the first by keeping approval in one small command and one file. **Until then no real posting may be turned on for an assistant that has a shell.**

There is no window. The same decision keeps the graphical reviewer able to refuse only.

## 3. Research (5)

`research.read` takes one address and returns its text, the links and where it came from. `research.sites` lists the sites the owner allows.

- The owner adds each site: `ridge assistant site add developer.mozilla.org`. Exactly that host. Nothing is allowed at first.
- HTTPS and port 443 only. No cookies, no sign-in, no scripts, no forms, no downloads. A plain text reader, not a browser.
- The name is looked up once, every address must be public, and the connection goes to the address that was checked. Private, local, link-local, multicast and mapped addresses are refused, in IPv4 and IPv6. Each redirect goes through the same checks, at most five.
- Up to 2 MB is read and 40,000 characters are returned. HTML and plain text only.
- An address can carry information out. So: listed sites only, 500 characters at most, no user name in it, and a daily limit of 100.

This is not general browsing and does not touch the Windows application, whose 0.12 gate stays closed.

## 4. Email (11)

`mail.search`, `mail.read` and `mail.draft`. The draft is put into the mailbox's own Drafts folder, and **the owner presses Send there**. There is no send tool.

- First provider: the Gmail API. It asks for `gmail.readonly` and `gmail.compose`. Google counts both as [restricted](https://developers.google.com/workspace/gmail/api/auth/scopes). `gmail.compose` would allow sending as well, so the program has no function that does.
- Text only. Remote pictures are not loaded, attachments are listed by type and size and not opened, hidden text is left out where it can be recognised.
- At most 20 results, 40,000 characters for each message.
- A new message gets no recipient: the owner fills it in. An answer goes only to the address in From, never to Reply-To, unless the owner approves other recipients through a request, because a tricked model could otherwise address someone else.

## 5. LinkedIn and Instagram (12)

`request.create` gets the destinations `linkedin` and `instagram`. No new tool publishes: after approval the owner's `ridge assistant send ID` does.

- LinkedIn: the Posts API with `w_organization_social`. It needs LinkedIn's review of the app, and the company verified ([access](https://learn.microsoft.com/en-us/linkedin/marketing/increasing-access)).
- Instagram: the two-step publishing of the Instagram API. It needs a professional account, and a picture at a public address ([publishing](https://developers.facebook.com/docs/instagram-platform/content-publishing/)). Drafts hold no picture, so the owner gives its address during the review, and the address and the digest of the picture become part of the approval. The service fetches the picture itself, so a later swap at that address cannot be ruled out.
- LinkedIn text is checked for characters that its format treats specially, so that what appears is what was approved.
- Text limits are checked before approval, so that what was approved is what is sent.

## 6. Calendar and files (13)

- `calendar.list` reads events of a period. A new or changed event is a request, because an invitation reaches other people.
- `files.search` and `files.read` read text documents, only in folders the owner picks. No upload, sharing or deletion. Where a service has no permission for single folders, Ridge enforces the choice, and the document says so. Provider and exact permissions are looked up before this step.

## 7. What only the owner can do

| Step | Why |
|---|---|
| Choose how approval is separated from the assistant | Section 2. It comes before any real posting |
| Say where sign-in passes are kept | They must be in the system's own store: Windows Credential Manager or a Linux keyring. Ridge will not make its own encryption |
| Register an app with Google, LinkedIn and Meta, in the company's name | Each service gives its own app ID. With Google Workspace an [internal app](https://developers.google.com/identity/protocols/oauth2/production-readiness/overview) needs no review by Google |
| Turn on real websites, then real accounts | The two constants |
| Sign in, in the normal browser | Google refuses sign-in inside Ridge |
| Agree that company mail may reach an AI provider | Everything an assistant reads goes to the company behind it |

## 8. Proof for each item

Unit tests on Linux and Windows, a pretend service on this computer that also misbehaves (slow, too large, wrong type, redirect, broken answer, doubtful result), hostile content in every field, and a test that a real service is refused. An item is done when CI is green. Section 9 records what was built.

## 9. What was built

Each part is a draft pull request on top of the one before. All were tested against pretend services only.

| Item | Built | Left out |
|---|---|---|
| Approval (6) | Requests, review with a typed code, one use, `practice` | The wall between the owner and an assistant with a shell |
| Research (5) | `research.sites`, `research.read` | Real websites |
| Email (11) | `mail.search`, `mail.read`, `mail.draft` | Sign-in; approval of other recipients |
| LinkedIn and Instagram (12) | Account and picture in the approval; the digest of the picture in the approval; publishing once, tested together with a real approval | `ridge assistant send` does not start `publish.ts` |
| Calendar and files (13) | `calendar.list`, `files.search`, `files.read`, picked folders with or without what is below; new and changed events through an approval | Sign-in; deleting events; guests |
