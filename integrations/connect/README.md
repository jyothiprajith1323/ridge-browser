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

## Reading websites

The owner lists each website with `ridge assistant site add PROFILE HOST` and allows it with `ridge assistant allow NAME PROFILE research`. Both ask for confirmation in a terminal.

- Exactly the listed host names, over HTTPS on port 443. A subdomain is another host. Each redirect is checked in the same way, at most five.
- The name is looked up once. If any of its addresses is not public, it is refused. The connection goes to the address that was checked.
- No cookies, sign-in, scripts, forms or downloads. HTML and plain text only: 2 MB are read, 40,000 characters returned, in 20 seconds at most.
- An address may have 500 characters. Still, **an address can carry information to a listed website**, so list only websites you trust with that.
- Hidden text is left out where the page's own attributes show it. Text hidden by a style sheet is not recognised.
- The history holds the tool and a fixed word such as `not_listed`, never the address.

```sh
node --test integrations/connect/research.test.ts
```
