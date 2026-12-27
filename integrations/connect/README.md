# Connectors

Programs that reach outside this computer. **They are finished against pretend servers only.** Two constants in `fetch.ts`, `REAL_WEBSITES` and `REAL_ACCOUNTS`, are `false` and refuse every real host. There is no option for them, and `setup.ts` does not install anything from here. The [plan](../../docs/mcp-large-plan.md) says what has to happen first.

`ridge mcp` itself still has no network code.

| File | What it does |
|---|---|
| `fetch.ts` | The only way to a network: one HTTPS request to a listed host |
| `text.ts` | Turns a page into plain text |
| `research.ts` | Reads one page of a listed website |
| `server.ts` | The MCP side, and the question to `ridge assistant` before each call |
| `ridge_connect_mcp.ts` | The program an assistant would start |
| `pretend.ts` | The pretend server for the tests |
| `service.ts` | A signed-in call to one service, and what counts as doubtful |
| `mail.ts` | Search and read mail, and put a draft into Drafts |
| `social.ts` | Publishes one approved text once, on LinkedIn or Instagram. No tool reaches it, and `ridge assistant send` is not connected to it yet |
| `google.ts` | Reads the calendar and files in picked Drive folders |

## Calendar and files

- `calendar.list` reads title, time and place. Guests and notes are left out. New or changed events are not built: an invitation reaches other people, so they need the approval step.
- `files.search` and `files.read` read plain text and Google documents that lie directly in a folder added with `ridge assistant folder add PROFILE ID`. No upload, sharing or deletion.
- Google's permission `drive.readonly` covers the whole Drive. **The limit to picked folders is kept by Ridge, not by Google.**

## Mail

Through the Gmail API. `mail.search` and `mail.read` return plain text; attachments are listed and not opened, and pictures are not loaded. `mail.draft` puts a mail into the owner's Drafts. **Nothing sends: the owner presses Send in Gmail.**

- An answer goes only to the address in From, never to Reply-To. A new mail has no recipient; the owner fills it in.
- If Gmail gives no clear reply to a new draft, the result is `doubtful` and it is not tried again.
- The permission Google calls `gmail.compose` would allow sending too. The program has no function for it, and a test looks for one.
- Everything an assistant reads goes to the company behind that assistant.

No sign-in exists yet. Where sign-in passes are kept is the owner's decision ([plan](../../docs/mcp-large-plan.md)).

## Reading websites

The owner lists each website with `ridge assistant site add PROFILE HOST` and allows it with `ridge assistant allow NAME PROFILE research`. Both ask for confirmation in a terminal.

- Exactly the listed host names, over HTTPS on port 443. A subdomain is another host. Each redirect is checked in the same way, at most five.
- The name is looked up once. If any of its addresses is not public, it is refused. The connection goes to the address that was checked.
- No cookies, sign-in, scripts, forms or downloads. HTML and plain text only: 2 MB are read, 40,000 characters returned, in 20 seconds at most.
- An address may have 500 characters. Still, **an address can carry information to a listed website**, so list only websites you trust with that.
- Hidden text is left out where the page's own attributes show it. Text hidden by a style sheet is not recognised.
- The history holds the tool and a fixed word such as `not_listed`, never the address.

```sh
node --test "integrations/connect/*.test.ts"
```
