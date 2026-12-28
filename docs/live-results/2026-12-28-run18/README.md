# Run 18: not usable, the PC was overloaded

28 December 2026, commit `53a324f`, exit 1. **No check of Ridge's behaviour ran.** It is neither a pass nor evidence of a fault.

- The first page was not ready after 120 s, so the event harness stopped. In run 17 it needed 17 s.
- Asked to close, the window went after 7 ms, but removing the web view then hung, and the new limit ended the program after 15 s.
- The next start showed no window within 20 s, so the script stopped.
- After the checks the Sandbox took three minutes to list its own processes. In run 17 that took about a second.
- On the PC, shortly after: the disk was busy all the time while moving about 1 MB/s, and in Linux some program was waiting for the disk 87% of the time.

The cause is not proven, because nothing measured the PC during the run. Two things were seen afterwards: Linux programs waited for memory, and the disk was very slow. At 04:54, with 5.8 GB free and no build running, one disk request still took about 2 s on average. Windows reports the disk as healthy, and its last retried request was on 14 December. The model (ST1000LM035) is believed to be a shingled disk, which can stay slow for a while after large writes; that was not confirmed. A leftover code analyser that held 1.6 GB was stopped. The next run waits until the disk is quiet and records the load while it goes on.
