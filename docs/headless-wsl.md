# Headless work in WSL

`integrations/headless/headless.ts` opens one packaged Ridge page in a disposable Chromium, reads its title or takes a picture, and removes everything. It needs Linux, Node 22.18 and a Chromium that Playwright installed (or `RIDGE_CHROMIUM` with an absolute path). It is not for daily browsing and has no option for a profile, an address or a script.

```sh
node integrations/headless/headless.ts title dashboard
node integrations/headless/headless.ts screenshot dashboard --out "$PWD/dashboard.png" --timeout 20
node integrations/headless/headless.ts sweep
```

## One job

1. A private folder is made in the temporary directory, marked with the owner's process ID, start time and PID namespace.
2. Chromium starts in its own process group with that folder as profile, home and temporary directory, an almost empty environment and its sandbox on.
3. It is driven through a pipe. **There is no debugging port**, and Chromium ends when the pipe closes.
4. Only the files listed for that page may load. Everything else is refused and counted. As a second layer no name resolves and the proxy does not exist.
5. Whatever happens, the group is ended and the folder removed before the result is given.

| Limit | Value | How |
|---|---|---|
| Time | 30 s, at most 120 s | Timer in the owner, then the whole group is killed |
| Jobs at once | 2 per user and temporary directory | Counted from the marked folders |
| Memory | 1.5 GB, sum over the job's processes | Looked at once a second, so a short peak can pass |
| Processor | Not limited | |
| Disk | Not limited | The folder is removed afterwards |

Ctrl+C and a stop signal cancel cleanly. If the owner is killed outright, Chromium ends by itself and the next job or `sweep` removes the folder. A folder made in another PID namespace cannot be judged, so it is kept for ten minutes, which is longer than any job.

This is not a safe place for untrusted pages, and it is not a firewall. Do not run it as root; it refuses.

`check_headless.ts` runs all of this with a real Chromium. The first start on a cold disk took 16 s, so keep the default limit there.
