# Run 18: not usable, the PC was short of memory

28 December 2026, commit `53a324f`, exit 1. **No check of Ridge's behaviour ran.** It is neither a pass nor evidence of a fault.

- The first page was not ready after 120 s, so the event harness stopped. In run 17 it needed 17 s.
- Asked to close, the window went after 7 ms, but removing the web view then hung, and the new limit ended the program after 15 s.
- The next start showed no window within 20 s, so the script stopped.
- After the checks the Sandbox took three minutes to list its own processes. In run 17 that took about a second.
- On the PC, shortly after: the disk was busy all the time while moving about 1 MB/s, and in Linux some program was waiting for the disk 87% of the time.

Starved memory is the likely cause; it is not proven, because nothing measured the PC during the run. A leftover code analyser that held 1.6 GB was stopped. The next run waits until the disk is quiet and records the load while it goes on.
