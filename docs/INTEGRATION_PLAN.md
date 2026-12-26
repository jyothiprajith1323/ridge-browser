# Integration plan for the open pull requests

**Done on 2026-12-25, with the owner's approval:** #1 to #8 were merged bottom-up with merge commits, after confirming each head's CI was green; each next PR was retargeted to `main` by hand (branch auto-delete is off, so GitHub does not retarget). `main` then matched `feature/ridge-core-v0.10` exactly; #11 (the companion cleanup fix) was merged after it, so `main` is now 0.10 plus that fix. #9 is retargeted to `main` and stays a draft, and carries the same fix as separate commits. The companion and dashboard design work was split from #10 into #12 against `main`; #10 has merged #12 and keeps the native colours, stacked on #9. Version branches were not deleted. The rest of this page is the plan as written before the merge.

## The stack, checked on 2026-12-24

| PR | Head | Base | State |
|---|---|---|---|
| #1 | `feature/ridge-core-v0.3` | `main` | merged 2026-12-25 |
| #2 to #8 | `feature/ridge-core-v0.4` … `v0.10` | the previous version's branch (retargeted to `main`) | merged 2026-12-25 |
| #9 | `feature/ridge-core-v0.11` | `main` (retargeted) | draft, live checks blocked |
| #10 | `feature/ridge-design-system` | `feature/ridge-core-v0.11` | draft |

Each branch contains the one below it (`git merge-base --is-ancestor`, all nine pairs), and `v0.3` contains `main`. So the stack is one straight line of 72 commits above `main`, plus the design branch.

## Recommended order

1. Decide where 0.11 stops. #9 is not accepted; it can wait while #1 to #8 merge, or merge as a documented developer preview. Either is consistent with the project's claims, which already say "not accepted".
2. Merge bottom-up with **merge commits**, not squash or rebase. Squashing #1 would give `main` new commit IDs, and every branch above would then need a rebase and a force-push, which this project avoids.
3. For each PR in order: confirm its CI run on the current head is green; merge; GitHub retargets the next PR to `main` when its base branch is merged (check that it did, or retarget by hand); let CI run on the retargeted PR before merging it.
4. Do not delete a version branch until the PR above it has been retargeted.
5. #10 last, after #9.

Because the stack is linear, merging #1 to #9 in order leaves `main` with exactly the content of `feature/ridge-core-v0.11`. The per-PR route keeps each milestone's review history, which is why it is recommended over one large merge.

## Before any merge

- No secrets, user paths or private data in the merged range (the 0.11 commits were scanned; earlier ones were reviewed when written).
- The licence is still pending (README). Merging to `main` is not a release, but the owner may want the licence settled first.
- No signing, binaries, release or deployment follows from merging.
