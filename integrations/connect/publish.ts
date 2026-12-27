// For the owner: publishes one request that was approved in `ridge assistant review`, once.
//
//   node publish.ts --ridge /absolute/ridge --workspace /absolute/folder ID
//
// Prints one line, such as `sent ok`. Exit 0: sent. 1: failed. 2: wrong use. 3: refused by Ridge. 4: unknown.
// Real accounts are off in fetch.ts, so whatever Ridge hands over here ends as `failed real_off`.
import { isAbsolute } from "node:path";
import { Refused, ridgeDesk } from "./desk.ts";
import { FetchError, REAL_ACCOUNTS, realNetwork } from "./fetch.ts";
import { noAccount } from "./service.ts";
import { deliver } from "./social.ts";

const [a, ridge = "", b, workspace = "", id = "", ...more] = process.argv.slice(2);
if (a !== "--ridge" || b !== "--workspace" || !isAbsolute(ridge) || !isAbsolute(workspace) || !/^[1-9]\d{0,14}$/.test(id) || more.length > 0) {
  console.error("usage: publish.ts --ridge PROGRAM --workspace FOLDER ID");
  process.exit(2);
}
// A stop still tells Ridge what became of the request. After a kill, Ridge makes it `unknown` by itself.
const stop = new AbortController();
for (const signal of ["SIGINT", "SIGTERM", "SIGHUP"] as const) process.on(signal, () => stop.abort());
try {
  const { outcome, code } = await deliver(ridgeDesk(ridge, workspace), realNetwork(REAL_ACCOUNTS), noAccount, Number(id), { signal: stop.signal });
  console.log(`${outcome} ${code}`);
  process.exitCode = { sent: 0, failed: 1, unknown: 4 }[outcome];
} catch (error) {
  // Only the claim ends here, so nothing was sent.
  if (error instanceof Refused) { console.log(`refused ${error.word}`); process.exitCode = 3; }
  else if (error instanceof FetchError && !error.doubtful) { console.log(`failed ${error.code}`); process.exitCode = 1; }
  else { console.log("unknown not_claimed"); process.exitCode = 4; }
}
