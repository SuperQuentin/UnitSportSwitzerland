# Gaming guard: the project shrinks while a person plays (#2611)

`tools/gaming-guard/gaming_guard.py`, a small Windows background service (Python and psutil, ~20 MB, ~0.1 % of a
core). On Dec 22 2026 parallel sessions beside a video game ran a 32 GB PC out of memory and froze it.

**Why not only `guard.sh`**: it limits a run that goes through it, in the copy that worktree has (~90 worktrees), and
two watchdogs each polling every 2 s lose against a game that takes 1 GB/s. The service sees every process whatever
started it, and its memory cap is a Windows job object: the kernel refuses the memory, nothing has to react in time.

## Commands

    python tools/gaming-guard/gaming_guard.py status      what it sees, its last actions
    python tools/gaming-guard/gaming_guard.py on [min]    act as if a game ran (240 min), for one it does not see
    python tools/gaming-guard/gaming_guard.py off [min]   leave everything alone, game or not
    python tools/gaming-guard/gaming_guard.py auto        end on / off
    python tools/gaming-guard/gaming_guard.py install     from the MAIN checkout, once per machine (needs `pip install psutil`)
    python tools/gaming-guard/gaming_guard.py stop | uninstall
    python tools/gaming-guard/selftest.py                 ~30 s, sandboxed: never sees real runs

`install` makes a scheduled task started every 5 min and ignored while the service runs, so it is back after a logon or
a crash. After a change to the script: `stop`, then `install`. Files are in `~/.unitsport-gaming-guard/`: `guard.log`
(every action with its reason), `state`, `killed`, and `config.json` for overriding `DEFAULTS` (read at start).

## What it does

| Level | When | What |
|---|---|---|
| idle | no game | map tools, project scripts and Godot imports run at below-normal priority, level with the test Godots, so the person's own programs and the builds go first; builds, test hosts and other Godots keep theirs (#2743, #2751: builds put behind took 30 min each with 23 waiting; `tools/build.sh` lets three run at most) (`off` leaves new ones alone); only under 1 GB free for 3 s is the largest project Godot stopped |
| game | a game runs | **one worktree at a time** (the longest going), **3 Godots at most** (a server and two clients), the others stopped; all project processes together capped at **6 GB**, at idle priority; after it each gets its own priority back, and what a capped one started gets its parent's, never the idle it was born with (#2769) |
| tight | under 5 GB free | nothing new starts; Godots stopped one by one, largest first; compiler cache stopped. Ends 2 GB above, after 30 s |
| critical | under 3 GB free | every Godot stopped, tools over 300 MB (terrain, builds) **paused** and moved out of RAM; they go on when the game ends |
| last resort | still under 1.5 GB | paused tools stopped, largest first |

Free is the smaller of free RAM and what is left of RAM and page file together.

**Never touched**: the game, the Godot editor, a Godot window the person uses (in front now, or for 10 s in all; a new
window gets 8 s to become it), anything outside the project's folders, the Claude sessions themselves.

**What is a game**: Steam says one runs, or a process over 150 MB from a library folder (Steam, Epic, `XboxGames`,
`Games*`, `GamesLibrary*`, `Emulators`... on any drive), or an exe Windows recorded as a game once it has been in front.
Launchers and helpers are left out by name. It must be gone 45 s to count as over. Missed: `on`, or `game_exes` /
`game_roots` in `config.json`; taken for one wrongly: `not_games`.

## For scripts and sessions

- `guard_lock` and `guard_run` (`tools/lib/guard.sh`) read `state`: they wait for room, up to `GUARD_GAME_WAIT` (3600) s,
  then fail with 1 / 75 and "a person is playing". A service silent for 60 s is not obeyed.
- **A build of the game waits for the end of the video game** (#2764): it needs about 5 GB of the 6 the whole project has then, and
  its compiler died of the limit with "The paging file is too small" (0x800705AF) or exit -1073741819. It waits outside the build
  queue, so small builds go on; after `GUARD_GAME_WAIT` s it returns 75, and `wait.sh` (below) tells when to build again. One
  that was already running when the video game started may still die, and says so.
- A run the service stopped returns **137** with "[guard] stopped by the gaming guard" in its log: not a verdict,
  `tools/test.sh` runs it again alone at the end. Do not retry it in a loop: do work that starts nothing heavy.
- A Godot started past `guard_run`, or by a worktree without this change, is not told: it is just stopped.
  `~/.unitsport-gaming-guard/guard.log` says so. The hook below is what tells a Claude session.

## The Claude Code hook

`claude_hook.py`, a `PreToolUse` hook on Bash, PowerShell and Monitor in the user's `~/.claude/settings.json`, so it holds
for every session and every worktree. While a game runs it refuses a command that starts a Godot (directly, or a script that
does) when the guard has no room for it, and a `dotnet` build when RAM is short; the session gets the reason and is told to do
light work. Where the guard has room (the worktree whose turn it is), the launch goes through. No game: one `grep`, no Python.
It reads the command's own words, so a grep, a commit message or a heredoc naming Godot goes through; a launch it cannot
read (a variable not named `*GODOT*`, a Python script) goes through too, and the service stops it. Any error lets the
command through. The entry (the main checkout's path; `|| exit 0` because a missing script would exit 2, which blocks):

    "hooks": { "PreToolUse": [ { "matcher": "Bash|PowerShell|Monitor", "hooks": [ { "type": "command", "timeout": 15, "command":
      "grep -qs '^game=.' \"$HOME/.unitsport-gaming-guard/state\" || exit 0; python \"<main checkout>/tools/gaming-guard/claude_hook.py\" || exit 0"
    } ] } ] }

The same script on `PostToolUse` and `PostToolUseFailure` tells a session, once, that a run of its own was stopped (no crash, no
failed check) and how to go on. The service writes each stop to `stops` with the session it belongs to: the nearest `claude.exe`
above the process, taken when the process first appears. With no such parent left, whoever works in that worktree is told. A
background run is told of at the session's next command. Its entry, under both events, with the same matcher:

    [ -n "$(find "$HOME/.unitsport-gaming-guard/stops" -mtime -1 2>/dev/null)" ] || exit 0; python "<main checkout>/tools/gaming-guard/claude_hook.py" || exit 0

**After the game** each session restarts its own work: the refusal gives it `bash <main checkout>/tools/gaming-guard/wait.sh` to
run as a background command. That looks at the state file once a minute, costs no tokens, and ends when the game is over, which
wakes the session. The minutes differ per session, so they do not all wake at once. It needs the Claude app to stay open.

The queue's small-job slot (`GUARD_SMALL=1`, note `testing`) gives no extra room during a game: a small job then waits
for the guard's room like any other.

## Limits

- One job per run, not one for all: Windows refuses to put processes that are already in different jobs into the same one.
  The 6 GB are shared out again every second.
- A service killed outright leaves its limits on the processes it had capped, until they end (`stop` lifts them). Tools
  it had paused are resumed at its next start.
- A paused tool keeps its place in the page file, so pausing helps RAM and not the commit limit: that is what the last
  resort is for.
