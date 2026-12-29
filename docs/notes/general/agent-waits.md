# Waiting for a run (#2682)

**Never wait a fixed time.** Claude sessions spent 252 h in three weeks in waits like `sleep 178` or
`end=$((SECONDS+174)); until [ $SECONDS -gt $end ]; do sleep 5; done; tail log`, which go on after the run has ended.

- Short enough: run it in the foreground, timeout up to 600000 ms.
- Longer, or other work remains: `run_in_background`, and go on; its end notifies you.
- Waiting for a run's end: `bash tools/wait-for.sh [-t seconds] [-p pid] <log> [regex]` returns at the log's end
  line (`RESULT:`, `[test] results:`, `exit N`). Give the call a 600000 ms timeout and each run a
  new log (an old one matches at once). 124 after 540 s: call it again. 3: the `-p` process ended
  without one (in Git Bash, give the shell's `$!`, not a Windows PID).
- `tools/claude-hooks/no_blind_wait.py` (a PreToolUse hook, registered in `.claude/settings.json`) refuses a
  foreground sleep of 30 s or more, a `$SECONDS`-only loop and `python -c` with such a `time.sleep`. Short sleeps
  in a loop that waits for an event pass. It also refuses a bare `dotnet test`, in the background too (`tools/unit.sh`, `testing`). Check: `python tools/claude-hooks/selftest.py`.
- A loop that waits for something hours away (a queue place) polls every 5 s or slower, not 0.2 s: each `sleep` is a
  new process that Windows Defender scans. 77 process starts a second kept it at 4.2 of 16 threads (Dec 24 2026).

Also measured: a one-file rebuild takes 81 s without the shared C# compiler and about 41 s with it, so
`tools/test.sh` uses it when RAM allows (`testing`).
