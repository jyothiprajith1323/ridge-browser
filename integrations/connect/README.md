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
| `pretend.ts`, `pretend_ridge.ts` | The pretend servers and a stand-in for Ridge, for the tests |
| `service.ts` | A signed-in call to one service, and what counts as doubtful |
| `mail.ts` | Search and read mail, and put a draft into Drafts |
| `google.ts` | Reads the calendar and files in picked Drive folders |
| `social.ts` | `deliver`: uses one approval once, for LinkedIn, Instagram or the calendar. No tool reaches it |
| `calendar.ts` | Creates or changes the one approved event |
| `desk.ts` | Asks `ridge assistant` to `claim`, `still` and `finish` |
| `publish.ts` | The owner's program that puts these together |

## Publishing one approval

```sh
node publish.ts --ridge /absolute/ridge --workspace /absolute/folder ID
```

It claims the request, publishes it and tells Ridge what became of it. It prints one line and ends with 0 for sent, 1 for failed, 2 for wrong use, 3 if Ridge refused, and 4 for unknown. **For now nothing goes out and no network is used.** Ridge refuses the claim with `refused real_off`. If it did not, the program would end as `failed real_off`.

- Nothing is repeated. An answer that is not clear is `unknown`, and the owner looks at the service.
- Right before the step that others can see, Ridge is asked whether the request may still go out. Ridge holds no lock after that, so a stop in the same moment comes too late.
- Nothing goes out later than 240 seconds after the start. Ridge gives up after 300.
- A program killed after the claim reports nothing. Ridge turns that request into `unknown`.

**Pictures.** The picture for Instagram is loaded before the container is made and again before publishing: public address, no redirect, JPEG by its first bytes, 8 MB at most, and exactly the approved SHA-256. A gap is left. Instagram loads the picture itself and never says what it got, so a host that answers Instagram differently, or swaps the picture for a moment, is not noticed. Use a host you control.

**Events.** No guests, and Google is asked to tell nobody.

- The ID of a new event comes from the digest of the approval, so a repeat cannot make a second event. After an unclear answer the event is looked up once, and only an exact match counts as sent.
- A change goes through only for the version that was approved. An event with guests, or a whole series, is refused as `shared_event`.
- A change replaces the notes of the event with the approved text. If no place is given, the old one stays.
- Notes with HTML in them are refused, because Google would show them differently from what the owner read.

## Calendar and files

- `calendar.list` reads title, time and place, and the `id` and `etag` that a change needs. Guests and notes are left out.
- `files.search` and `files.read` read plain text and Google documents that lie directly in a folder the owner picked. No upload, sharing or deletion.
- For a folder picked together with its subfolders they go five levels down, through at most 100 folders and 10 requests to find them. `more` says that something may have been left out. Before a file is read, the way up from it to the picked folder is checked, folder by folder.
- Shortcuts are never followed, and shared drives are not covered.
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

## Tests

```sh
node --test "integrations/connect/*.test.ts"
```

`end_to_end.test.ts` runs only if `RIDGE_PRETEND` names a program that prepares approved requests. The file says how it is called.
