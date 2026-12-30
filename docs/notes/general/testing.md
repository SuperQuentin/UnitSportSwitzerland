# Testing: light by default, heavy only when needed (#221)

Run the cheapest tier that can catch the bug. Heavy tiers only when the change needs them.

## Rule

- **Pure logic goes in tier 0 with a unit test.** New logic with no Godot in it (math, parsing,
  formats, rules, tables) lives in a plain C# file with no `using Godot`, linked into
  `tests/UnitSportSwitzerland.Tests/UnitSportSwitzerland.Tests.csproj`
  (`<Compile Include="..\..\src\<Area>\X.cs" Link="Game\%(Filename)%(Extension)" />`), with an xUnit test
  beside the others. Do not add a new `--xcheck` Godot flag for logic a unit test can cover.
  Never add a Godot package or `Godot.NET.Sdk` to the test project.
- **Every new check gets a `tools/lib/checkmap.txt` line**: `<path prefix> <tier> <check>`.
  The check must end by itself (quit with an exit code) and print `[name] RESULT: ok` or
  `[name] RESULT: FAILED ...` (the runner fails on `FAIL` in the last `RESULT` line). Tier
  `quick` = one headless Godot, no map; `net` = needs a server; `full` = windowed / two clients / load.
- **Heavy runs only through `tools/lib/guard.sh`**: (a script the runner calls sees `GUARD_LOCK_HELD=1`: it must not take the lock again) run a check with
  `tools/test.sh quick|net|full [area]`. A new multi-process script sources `guard.sh` and runs each
  process through `guard_run <timeout_s> <log> cmd...`, after `guard_lock` + `guard_wait_ram <GB>`
  for a server or several clients, and `guard_unlock` in its `EXIT` trap. No bare
  `godot ... &` without a timeout. A server + clients check sources `tools/lib/twoclient.sh`
  instead, which does all of that (`twoclient-checks`).
- **Every tier in a frame** (#1683 net, #1710 the rest): `TEST_FRAME=earth|flat tools/test.sh <tier>`. Every Godot of
  every row plays in it: a direct row gets `--frame <it>` unless it has its own (then it is held to its own, and a
  `--frame flat` row fails an earth run), a `tools/*.sh` script passes it to its Godots (`twoclient.sh` does,
  `guard_frame_args` for the others), and a log not stating the frame fails its row. Every run says it once
  (`Core/FrameReport`): `[frame] earth|flat` from the world that decided it (client, server, `TestWorld`), `[frame]
  none (...)` at exit from a process that built no world. `TEST_FRAME=earth tools/test.sh full` is G2 D's dry run;
  the earth net bar alone is `TEST_FRAME=earth TEST_ONLY=net tools/test.sh full`. The unit tier has no frame.
- **A row longer than `TEST_TIMEOUT`** (600 s) starts with `@timeout=<s>` (the long drive and flight, `core/earth-bar-probes`).
- **A test window never takes focus or the mouse and never makes a sound (#1378), and opens behind
  the other windows (#2747, `core/windows-launch-focus`)**: a person works at
  the machine while a tier runs. Every windowed Godot a check starts runs in a fresh `user://` of its own
  (`guard_test_userdata <dir>`, or `twoclient.sh`'s `tc_userdata`) holding `test_window.cfg`, which
  `project.godot`'s `application/config/project_settings_override` reads before the window exists:
  `display/window/size/no_focus=true`, the `Dummy` audio driver (it still mixes, as headless) and
  `unitsport/test_window=true` (`MouseCapture.TestWindow`: no probe captures the pointer, listed in
  `ClientWorld` or not). A player's own `user://` never has the file. A new windowed launcher uses one of
  the two helpers, never the real `user://` (it also carries the player's settings: an H-pattern truck
  gearbox failed four checks). **A probe run by hand goes through `tools/probe.sh [godot args] -- <game
  args>`** (#2338), never `$GODOT` directly or the godot-ai MCP's `project_run`: both use the real
  `user://`, so the window took focus and the game captured the mouse. `refshots.sh` writes `no_focus`
  alone (its pinned render profile stays), and a test window never warps the pointer either
  (`Input.WarpMouse` moves the OS cursor). Only `playtest.sh`, `run-worktree.sh` and the filming scripts
  (`record-clip.sh`, `shuttlefilm.sh`) keep focus, mouse and sound: a person plays or watches those.
- **No check runs on the real `user://` (#1403)**: `tools/test.sh` starts every quick-tier Godot (and
  `@netsmoke`'s two) in `test_output/tests/userdata/<check>`, fresh each run (`ud` in `run_one`); the
  `tools/` scripts isolate themselves. The real one carried the player's settings, CDs and placed objects
  into the checks: an H-pattern truck gearbox failed seven quick checks on one machine and passed on the
  next. `TEST_USERDATA=real` runs them on the real one, to debug a check against your own data.
- **Every check plays on one fixed, minimal profile, at low priority (#1411)**: in a test run (the test
  `user://`'s `unitsport/test_window`) `GameSettings` never reads or writes `settings.json`; it starts from
  `GameSettings.TestProfile()` (code defaults, versioned with the repo; 6 rings, horizon off, detail Low,
  render scale 0.5, no AA, 256 px concert screens, no mirrors, 640x360), the same on every machine, and
  the process runs below normal priority (a player's windowed game runs above it, Godot sets that: a stall of a
  test run on a full PC may be no player's, `world/airport-terminals`). A check that needs more says so on its command line (`--rings`,
  `--horizon`, `--detail`, `--render-scale`, `--aa`, `--mirrors`), never by changing the profile.
  The calendar is pinned too: a test run is on `Calendar.TestDate` (Wed 2026-06-17, outside every
  occasion, #1501), so a season never breaks a check (Christmas snow under the tyres, Nov 2026). A check
  of an occasion or a season passes its own `--date YYYY-MM-DD` (`--huntcheck --date 2026-11-15`);
  `--date today` keeps the real date.
  `lootsynccheck` on real terrain: 978 MB per client, 2.4 GB in all (3.4 GB per client on the defaults).
- **A windowed check by hand** (a session running one probe straight from Godot) gets none of that on
  its own: `. tools/lib/guard.sh; guard_test_userdata test_output/userdata_<x>` first (then
  `${GUARD_GODOT_ENV[@]+"${GUARD_GODOT_ENV[@]}"} <godot> --path . -- --<x>check ...`), or headless when it
  can be. `--nocapture` alone keeps only the mouse.
- **Never kill by name or pattern** (`taskkill /im`, `pkill`, `Stop-Process` on a match): other
  agents run Godot at the same time. Only the PIDs you started; `guard_run` already does it.
- **Stopping a run: `tools/test.sh stop`** (#1409), never by stopping the shell that started it (that left
  `test.sh` and its checks running). It kills the tree from `test_output/tests/test.pid`, then every
  process still carrying the run's exported `TEST_RUN` id (`/proc/*/environ`: late forks, orphans).
- **A run that died goes on**: every result is appended to `test_output/tests/results.tsv` as it lands
  (time, check, verdict, seconds, log); `TEST_RESUME=1 tools/test.sh <tier>` skips what it holds as PASS,
  the 10 min unit stage included. A full run once died after 5 h with only an in-memory table.
- **A unit suite that passed on exactly these files does not run again** (#2846, `tools/lib/unit_passed.sh`): the key is a git tree of everything git sees in the checkout, committed or not, untracked files too, so committing what was tested keeps the pass and any edit or merge ends it. The table says "passed on these same files" and when; `TEST_UNIT_AGAIN=1` runs it anyway. Kept per checkout in `test_output/tests/unit-passed.tsv`.
- **On an unchanged test program only the tests that read the repository run** (#2848): after the build, `tools/test.sh` hashes `tests/UnitSportSwitzerland.Tests/bin` (assemblies and fixtures). When that program passed before, only the tests with `[Trait("Reads", "Repo")]` run: the source rules, the docs tables, the shipped data. **A test that reads a file of the repository carries that trait**, or it is skipped when only such a file changed; `RepoReadersTests` fails on one that reaches for the repository without it.
- Network, authority or replicated state changed: `tools/test.sh net` before the PR (root `CLAUDE.md`).

## Why: the tiers and what they cost (PR #232)

Before, every check was a full Godot launch and the multiplayer checks started several windowed
clients (6-10 GB): parallel agents ran the machine out of RAM. Measured now:

| Tier | What | Command | Measured (Windows, 4.7.1) |
|---|---|---|---|
| 0 unit | `tests/UnitSportSwitzerland.Tests`: xUnit, plain .NET, **no Godot** | `tools/test.sh unit` | ~4,650 tests in ~70 s, ~90 s with the build (#1716) |
| 0.5 quick | unit + the headless checks on `--world flat` (TestWorld) or `--systems ui`: no map, no generated world | `tools/test.sh quick [area]` | most 1-25 s at 170-430 MB; `--synccheck --world flat` 56 s / 210 MB |
| 1 quick | the same runner: checks on a fixture world or course (`--world fixture`, `--chunks fixture:<course>`) | `tools/test.sh quick [area]` | `--leavecheck --world fixture` 23 s / 540 MB; `--drivecheck --chunks fixture:hairpin` 94 s / 690 MB; `--huntcheck` 10 s / 770 MB, `--lootchancecheck` 20 s (no world flags yet) |
| 2 net | quick + a headless dedicated server and a headless `--leavecheck connect` client that joins it twice, both `--world fixture` | `tools/test.sh net [area]` | `@netsmoke` 41 s, client 750 MB + server 210 MB |
| 3 full | all of the above for every area, plus the windowed two-client `tools/*check.sh` and `loadtest.sh` | `tools/test.sh full [area]` | not measured yet: needs real terrain (`CHUNKS=`) and a display |

- `GODOT` must point at the editor executable. On Windows use the full path of
  `Godot_v4.7.2-stable_mono_win64_console.exe` (the winget `godot` link hangs), see `godot-exe`.
- **The quick tier runs on game time** (`--fixed-fps 60`, #461): ~4.5x faster in all (38 -> 8.6 min
  for the 55 checks); the rules for timing in checks, `@realtime`, `TEST_REALTIME=1`: `fast-checks`.
  The measured times in the tables below are real time, from before.
- One PASS/FAIL table at the end; every log in `test_output/tests/`. Exit code 0 only if all passed.
- Verdict: the check's last `RESULT` line (`FAIL` in it fails; exit 139 at shutdown is ignored,
  see `headless-exit-139`), else its exit code. A timeout (`TEST_TIMEOUT`, 600 s) is `TIMEOUT`.
- The quick/net tiers build `UnitSportSwitzerland.csproj` first, and import once if `.godot/` is missing.

## Tiers 0.5 and 1: each check boots only what it tests (#221 part 2)

Every check in the map carries its world flags; the rules for new probes (lightest world first,
fixture courses for driving, switchable systems, migrating a probe) are in `test-systems-optin`.

- `--world flat`: `Core/TestWorld`, a 20 km box at y 0, a fixed sun, no `ChunkManager`, physics
  only, and the one probe that supports it (`--hitboxcheck`, `--synccheck`, `--ride`).
- `--systems a,b`: the client world with only those of `terrain generated traffic trains npcs
  birds physics audio network sky interiors loot occasions ui` (`Core/Systems`). Without `terrain`
  it streams the one-tile flat fixture; without `physics` the physics server is off; without `sky`
  no clock (the style's fixed sun); without `network` a connect fails. `ui` is the baseline (menus,
  HUD, chat, inventory screen are always built on a client). The server honours the fixture only.
- `--world fixture` = every system but the map and the generated fill, on `--chunks fixture:<course>`
  (`flat` by default). Courses (`Terrain/Fixture/FixtureCourse`): `flat` (three fields, a 12 m paved strip at x 130 m and a 15 % ridge from x 170 m, `--tractorcheck`, #494), `straight` (3 km),
  `hairpin` (6 legs, 15 m hairpins, 7 % down), `narrow` (4 m, a trunk every 5 m on both edges),
  `junction` (9 m road, a T and a crossroads), `verge` (two bends, 6 m of grass, then trees), `lake`
  (#299: beach, shelf, drop-off, a river, a slipway; `--watercheck`). A
  course starts at the spawn (`--at`), so `--drivecheck` runs on it unchanged.
- Absent flags: today's boot, for players and every old command line.

Measured back to back under the lock (Windows, 4.7.1 headless, no real terrain; before = the same
check with no flags, i.e. on the generated world with every system):

| Check | Before | After |
|---|---|---|
| `--synccheck` → `--world flat` | 64.5 s, 2 318 MB | 55.5 s, 210 MB |
| `--hitboxcheck` → `--world flat` | 7.9 s, 403 MB | 1.3 s, 175 MB |
| `--ride bike,20` → `--world flat` | 31.3 s, 1 306 MB | 23.4 s, 210 MB |
| `--menucheck` → `--systems ui` | 13.3 s, 887 MB | 11.9 s, 430 MB |
| `--leavecheck` → `--world fixture` | 25.9 s, 1 333 MB | 22.6 s, 537 MB |
| `--drivecheck --traffic 0` → `--chunks fixture:hairpin` | 70.7 s, 2 225 MB (straight generated road) | 93.8 s, 693 MB (2.9 km, six hairpins) |
| `@netsmoke` client / server | 48.4 s, 1 418 / 318 MB | 40.6 s, 749 / 210 MB |

`--drivecheck` with the AE86 (car 0) fails on both: "no drift car held a planned drift". The map
row uses `--car 4` (BNR32, grip). `narrow` and `verge` pass with it since #3401 (bends read at half their curvature before).

## Tier 0: unit tests

- Pure code only. `tools/TerrainFormat` is referenced; game files with no Godot in them are linked
  by path (`<Compile Include="..\..\src\...\X.cs" Link=...>`, as `tools/BlendCheck` does), e.g.
  `src/World/TimeCommand.cs`. To test more game logic, move it out of the `Node` into plain C#
  and link the file.
- Covered: LV95 tiles and projection (swisstopo reference point, round trips; outside Switzerland
  the inverse drifts ~1.5 m), `.terr` full and coarse round trips, legacy stride 0, bad magic,
  truncation, bilinear vs mesh height, cover, holes, trees, buildings, horizon, manifest JSON,
  `/time` parsing (also under a French locale), the fixture courses (`FixtureCourseTests`: tile
  splits, valid tiles, ground under the road, hairpin grade).
- The game csproj excludes `tests/**`; `tests/.gdignore` keeps it out of the Godot import.
- **The game's Debug build is optimized too (#2813)**, with `TerrainFormat`, `MapCore` and `TerrainPreprocessor`: Godot's SDK
  leaves Debug unoptimized, so every check ran slower code than a player's. DEBUG and its asserts stay. To step through it in
  a debugger: `dotnet build -p:Optimize=false`. A test run prints on exit what .NET spent compiling (`[jit] ...`).
  `guard_run` turns .NET's profiling off for headless and picture runs (`DOTNET_TieredPGO=0`): 7-13 % less CPU, they end before it pays.
  It also gives a Godot 256 MB to allocate before .NET collects its young objects (`GUARD_GEN0`, #2853; an Earth launch stood 51 s
  for collections instead of 99 s, with a lower peak) and the memory setting exports have (`DOTNET_GCConserveMemory=7`,
  `GUARD_GAME_CONSERVE`, #3518: a headless check peaks at 2.0 GB instead of 2.5, a
  picture run over two Earth places at 5.5 instead of 7.0, same pictures and CPU time), but not one that measures (`--perf*`, `--bench*`, `--allocs`, `--memtrace`).
- **`dotnet test` under `guard_run` runs on 4 processors** (#2853, `GUARD_TEST_CORES`): with a thread for each of the 16 it left
  the queued games a tenth of what it got. It starts with 2.8 GB free (`GUARD_TEST_NEED_MB`, #2865; a short `--filter` run with 2.5), or after 30 min all the same (10 with `--now`).
- **Unit tests go last, at low priority (#3379)**: `bash tools/unit.sh [dotnet test arguments]`, in the background, wherever you would type
  `dotnet test`. It builds in the builds' queue, then runs the tests in one of their own: one whole suite (~15 min) at a time on the machine, and
  beside it one `--filter` run (up to 5 min, #3480: 32 s in the median, they had waited up to 73 min behind suites), below-normal priority. **Go on with other work meanwhile.** Only when a feature has nothing else left to
  develop and waits for them: `tools/unit.sh --now "<what waits>" ...`, or `tools/unit.sh now "<what waits>"` for this checkout's that are
  already queued or running: normal priority, before the others (one at a time too). `tools/unit.sh status` shows the three queues.
  - `guard_run <s> <log> dotnet test ...`, `tools/build.sh -- dotnet test ...` and `tools/test.sh` go there by themselves; for `tools/test.sh`,
    `TESTS_NOW="<what waits>"` in front is `--now`. Under a heavy-run slot, or after 2 h in the queue (`TESTS_WAIT`), they go as if waited for.
    A timeout given to `guard_run` (`TEST_UNIT_TIMEOUT`, 2400 s) counts three times at low priority.
  - They run with `DOTNET_GCConserveMemory=7` (#3463): the whole suite peaks at 2.1 GB instead of 3.6 and holds 1.2 instead of 1.7
    (median), for 8 % more CPU, 9704 tests passed: that memory was garbage. The suite is as long as its longest class, since xunit runs
    the tests of one class one after another: `RampPoolTests` took 547 of 719 s, the last 150 alone; now three classes. Split
    the next one the same way (nested public classes) when a `.trx` shows a class running on after the others.
  - They run with `VSTEST_TESTHOST_SHUTDOWN_TIMEOUT=30000`: `dotnet test` otherwise kills its test process 0.1 s after the last test, in the
    middle of what `ProcessExit` deletes (each suite left three test regions of 157 MB in the temp folder, for the next run after 3 h).
  - The command hook refuses a bare `dotnet test`: on Dec 28 2026 three at once had half of the 16 processors, and 32 of the 75 of 12 hours had
    taken no turn. A long job that only uses `dotnet test` as its host puts `TESTS_QUEUE=0` in front, and is in no queue.
  - Scripts too: the test projects refuse a `dotnet test` without a turn in Claude's shells (`tests/Directory.Build.targets`, #3420), since a
    script of a session's own still ran two side by side. People and CI are not asked.
  - Checked by `tools/lib/guard_tests_test.sh` (20 s) and `tools/claude-hooks/selftest.py`.
- Fast because optimized (#1716): the test project and `tools/RoadGen` build with `<Optimize>true</Optimize>` in Debug
  too (DEBUG asserts kept). Unoptimized, the signal test region took 175 s to build against 29 s, and the stage
  319 s against ~90 s (4,655 tests, 16 threads). A fixture several classes read is built once per run through a
  static `Lazy` (`TestRegionBuilds`), never an `IClassFixture` per class: seven classes built that region seven times.
  Each region is ~150 MB in the temp folder; a killed run leaves its own behind, so a run first deletes those over 3 h old
  (`TestRegionBuilds.DeleteLeftovers`, #2593). A new region prefix goes in its `RegionFolder` pattern.
  Profile with `dotnet test ... --logger "trx;LogFileName=x.trx"`: each test's start and end show what waits on what.
- Work several tests share is done once a run (#2804), in one more static `Lazy` each: `PlannedTerminals.Airport("LSGG")` and
  `.Sample("yxu")` for the airports' planned terminals, `GameSources.Files` for a rule held over all of `src/` (36 MB: read it
  once; `.Text` as written, `.Bare` without comments and strings). Only for what no test changes.
- `Assert.True(ok, $"...")` builds its message only when it fails (`LazyAssert.cs`, the test project's `Assert`), so an
  assertion in a simulation's loop is cheap however much it says. A `{hole}` must therefore not do anything the test needs.
- **A test that waits on timers or `Task.Run`, or measures a speed, joins `[Collection(TimingTests.Collection)]`** (#2789):
  that collection runs alone after the others. Beside them the suite's computing tests hold the thread pool: on Dec 24, 2026 an
  empty `Task.Run` waited up to 38 s for a thread, longer than the 30 s the NPC talk tests allow. Still wait for the event, never
  a time (`check-waits`); a fixed sleep only where nothing shows ("no third request"). Zips compared byte for byte need a fixed
  `LastWriteTime`: a zip stores it to 2 s.

## Path-to-check map: `tools/lib/checkmap.txt`

- `<path prefix> <tier> <check>`: a prefix matched against the files changed since
  `origin/main` (`TEST_BASE`), plus uncommitted and untracked ones (`.uid` files ignored).
  `[area]` (e.g. `Loot`, `src/Player/`) replaces the diff: every row whose prefix contains it.
  `full` without an area takes every row.
- `@rpc` matches a diff that adds or removes `[Rpc`, `Rpc(`/`RpcId(`, `ReplicationConfig`,
  `MultiplayerSynchronizer` or `MultiplayerSpawner` lines: that turns the net tier on.
- Only list checks that end on their own and print a `RESULT` line or exit non-zero.
  Verified to do so headless, without a map: `--interestcheck --beatcheck --meshcheck --chatcheck
  --invcheck --lootchancecheck --setupcheck --motocheck --truckcheck --driftcheck --spincheck
  --cockpitcheck --tuningcheck --occasioncheck --huntcheck --origincheck --synccheck --leavecheck`,
  and with world flags `--hitboxcheck --synccheck --ride` (flat), `--menucheck` (`--systems ui`),
  `--leavecheck` and `--drivecheck` (fixture).
- Traffic lights without real data (#386): the synthetic region of `RoadGen --test-region`
  (`tools/signal-test-region`) is built and checked in tier 0 (`SignalTestRegionTests`, ~2 s:
  designed lanes, valid plans); for a look or a traffic run point the game at it
  (`--chunks test_output/signal-region --generated off`, VS Code `run: signal test region`), not
  at a Geneva copy. Not in `quick`: the game runs on it are windowed and a minute each.
- Traffic lights (#353): `net tools/signalnetcheck.sh` for `src/World/SignalNetProbe`,
  `src/Terrain/SignalLamps`, `src/Net/ClockSync` and `tools/TerrainFormat/SignalPlan`. A headless
  server (`--world fixture`) and two clients (`--systems network`) log every group's aspect
  (`SignalPlan.State` on `ClockSync.ServerNow`) every 0.5 s of server time; the script compares
  them per instant and measures each client's clock error through the machine's wall clock
  (fails over 0.1 s). No map: a crossroads plan built in code; `CHUNKS=<dir> JUNCTION=E,N` reads
  the real record nearest E,N instead (tier 3). ~45 s.

## Resource guard: `tools/lib/guard.sh`

- Sourced by the runner, usable by any script: `guard_wait_ram <GB>`, `guard_lock`/`guard_unlock`,
  `guard_run <timeout_s> <log> cmd...`. Windows (Git Bash) and Linux.
- **Shared C# compiler (#2682)**: `test.sh` turns it on when `guard_shared_compiler` finds 10 GB free (3 GB when the
  server, 6 GB, already runs from a build by hand) and no game
  (`UseSharedCompilation` or `GUARD_SHARED_COMPILER_MB` override). By hand leave it alone: with `-p:UseSharedCompilation=false`
  the game took 188 and 198 s, with the shared one 138 and 186 s (Dec 25 2026). Waiting for a run: `agent-waits`, never a sleep.
- **While a person plays a video game** `guard_lock` and `guard_run` wait for the gaming guard's room (`gaming-guard`, #2611).
- **Auto lock (Dec 12 2026)**: a `guard_run` whose command names a Godot binary takes a heavy-run slot for
  its script (owner `$$`, shared by that script's sibling runs, freed when the script exits) unless one is
  held already (`guard_lock`, `GUARD_LOCK_HELD`) or `GUARD_AUTO_LOCK=0` (`tools/test.sh` sets it: it admits
  its own jobs). Before, scripts calling `guard_run` without `guard_lock` (earthcheck, shot queues, probes)
  ran beside locked checks; with ~10 sessions on 16 GB a two-client check died at the RAM floor 14 times.
  A Godot started by hand, outside `guard_run`, still takes no slot: wrap it in `guard_lock`.
- **Before queueing a game build**: `tools/quickcs.sh <changed .cs files>` compiles only those against the last built game, in
  seconds and with no turn. Builds waited two hours to stop on a wrong namespace, an ambiguous `Timer` and an unfinished `?:`.
- **Builds take turns (#2611, #2700, Dec 23 2026)**: `tools/build.sh [dotnet build arguments]` (default the game's csproj;
  `-- cmd...` for another command that compiles, `status` for who builds and who waits), whichever session or worktree
  starts it, in one of two lanes; 75 when its turn or the RAM never came. The game's leave .NET's own analysers out (the CA rules,
  #2862: 15 % of its CPU) and keep Godot's; `RunAnalyzers=true` runs all. **Use it instead of a bare `dotnet build`, in
  the background.** The game: one at a time, with `BUILD_NEED_MB` (6144) free. **Small builds**, a `dotnet` command on
  a project that does not compile the game (a tool, the unit tests, a probe in any folder): two at a time beside it,
  without a compiler server left behind or the code analysers (#2809: 40 % of the unit tests' build; `RunAnalyzers=true tools/build.sh ...`
  shows their warnings), with 2.5 GB free on top of `BUILD_SMALL_MB` (2300, a tool's 1300: `BUILD_TOOL_MB`, #3506; the unit tests' build peaks at
  2.2 GB) and on top of what its neighbour has still to take (#3282's promises; a whole build for each held slot blocked both, #3493). `_guard_build_is_small` reads the project and all it references: the game's
  project, a glob over its whole `src`, a project in the repo root or `src/`, a solution, an `<Import>`, AOT, or a path
  it cannot read for sure mean the game's lane (so give a probe a folder and a .csproj of its own, with plain paths);
  `BUILD_LANE=small|game` says it. One lane only while a person plays or under 24 GB of RAM; a small build that waits in it goes to its own when the video game ends (#2770). A build gets 6 processors at most (`BUILD_CORES`, #2787): as fast, and test runs keep their CPU. A rule "wait for 6 GB free,
  then build" does not hold: sessions waiting together all see the same free memory, and a compiler grows to 4-5 GB only
  later (eight at once left 0.6 GB). A `dotnet test` keeps no build slot: its build waits here, its tests in
  their own queue (`guard_unit`, #3379). Checked by `tools/lib/build_selftest.sh` and
  `tools/lib/build_lanes_test.sh` (~1 min each).
- **A waiter keeps its place (#3427, Dec 29 2026)**: builds were thrown out after 2 h, other runs after 25-60 min, and started again at the back of
  20. Every queue waits 12 h now (`GUARD_WAIT`; `guard_lock "" <hold>` in a script), since one whose process died is taken out anyway. `tools/test.sh`
  says `NO-TURN`, not `FAIL`, for what never started (exit 75); it is no pass either.
- **A run that only waits is not killed (#3416, Dec 29 2026)**: a `guard_run <s> <log> bash tools/build.sh ...` was killed at the RAM floor while its
  build still queued, which freed nothing and lost its place. Whatever waits (a build, unit tests, a heavy slot, RAM, the end of a video game) now
  tells every `guard_run` above it (`GUARD_QUEUE_MARKS`): such a run stays unless it holds over 1 GB itself (`GUARD_QUEUED_MB`), and its timeout
  stands still. From its turn on both count as ever. `guard_watch` does not know it. Checked by `tools/lib/guard_wait_test.sh` (~45 s).
- **A build of the game gives way when RAM runs short (#2865, Dec 25 2026)**: it takes 5-6.5 GB and had no floor of its own, so the runs beside
  it were stopped at theirs (small jobs 2.5 GB free, long runs 1.5) after hours in the queue. Under `BUILD_FLOOR_MB` (a sixteenth of the RAM,
  2 GB of 32; at 2.7 a build that started with just its 6 GB was stopped twice) a plain `dotnet build` in the game's lane is stopped, waits for its 6 GB with its turn kept and starts over, twice at most
  (`BUILD_GIVE_WAY`). The compiler server is not a leak: 5.5 GB for most of a minute after a build, then 1.5-2.5.
- **The game's build has first claim on the RAM (#3420, Dec 29 2026)**: its one slot was held ~137 s per build waiting for RAM and ~120 s compiling, with 22
  builds behind it, since the 5 GB each build gave back went to whoever had asked earlier. Now runs, small jobs and tests leave it what it needs even
  if they asked first (5 min at most), and it waits only for jobs already let in.
  A small build only 1 min (`BUILD_SMALL_HOLD_S`, #3500): it stood 320 s in its slot to run 82.
  One with nothing to compile starts with 3 GB free (`BUILD_DONE_MB`, #3422): one held the slot 292 s for 6 GB, then took 12 s.
- **A running game build counts its compiler as used (#3433)**: the compiler is the shared server (VBCSCompiler), under nobody, so a build counted 36-210 MB
  of its 5000 and the rest was held back twice, taken by the server and promised to the build. `_guard_hold_mb <pid> compiler` adds the server.
- **The compiler's server GC stays (measured Dec 29 2026)**: csc alone on the game's own arguments, 6 processors: 86-93 s and 4.4 GB as it is; workstation GC 127 s and
  4.5 GB; not concurrent 155 s and 4.1 GB; with `GCConserveMemory=5` 120 s and 4.2 GB. The memory is what the game's code needs, not slack: no GC setting makes room for a second lane.
  Nor for the unit tests' project (Dec 30 2026, two builds each): 2.2 GB as it is, 1.9 with the workstation GC for 9 % more CPU, `GCConserveMemory=7` changes nothing.
- **Jobs that start together do not count the same free RAM (#3282, Dec 28 2026: 186 runs killed at the floor by 10:45)**: long runs, small jobs
  and builds start only when the free RAM also covers what those let in during the last 5 min (`GUARD_GROW_S`) said they need and do not
  use yet; "N of it for jobs that just started" in the log is that. It fades: gone in 150 s
  (`GUARD_GROW_FADE_S`), but a quarter of what the job said until the 5 min are over (#3506: whole, 4.1 GB stood reserved and unused). A long run promises its `GUARD_NEED_MB` (5500 since #3511: 11 of 17 took 4.3-5.9 GB and said 4000): **say the real peak when
  it is more, or much less**, the next job then leaves room for it. What the others use is one look, shared for 5 s (`GUARD_USED_S`, #3521), every 5 s while the free
  RAM alone would do: it was one PowerShell a job and 20 s, and 29 % of the slots' waiting was after there was room. Windows is asked directly, from Python (#3537):
  0.6 s a look instead of 2.1 and a tenth of the CPU; PowerShell where there is no Python (`GUARD_HOLDS_PS=1` forces it). A build through a script of its own never gives way (only `dotnet build`, also behind
  `timeout N`): prefer `tools/build.sh`. After a game build with under 6 GB free the compiler server is ended at once. `tools/lib/guard_ram_test.sh`.
- **The game compiles without the source generators nothing uses (#2877)**: `DropUnusedGenerators` in the csproj (WinRT, Windows Forms, COM,
  JavaScript, logging, LibraryImport): 320 -> 300 s of CPU, the assembly byte-identical. Using one of them means taking its line out.
  Tried and dropped: a 256 MB gen0 budget and no concurrent GC for the compiler (313 s each, within the noise).
- **A library is compiled once, whichever lane builds it (#2896, Dec 25 2026)**: the lanes set the analysers differently, and MSBuild compiles again
  when that changes, so each change between a test build and a game build compiled TerrainFormat, RoadGen, TerrainPreprocessor and MapCore again
  (57 and 31 s; now 7 and 8, nothing compiled). `tools/Directory.Build.props` gives them one setting: a new switch for one lane only belongs there too.
- **A commit compiles nothing again (#2896)**: .NET writes the commit hash into every assembly, so any commit, even one of notes only, compiled
  the game and its 7 libraries again (138 s; 104 of a day's 357 commits held no code). `Directory.Build.props` leaves it out; for a build's commit, ask git.
- **A game build prepares while it waits (#2896)**: it reads the sources and compiles its out-of-date libraries in the small lane
  (`_guard_build_warm`, `BUILD_WARM=0` not), so its turn is mostly the game's own compile.
- **Build before you take a slot (#2700)**: a script of its own that calls `guard_lock`, then `tools/test.sh` or a build,
  holds a heavy slot while it waits in the build queue (47 min on Dec 23 2026, with 16 runs behind it). Run
  `tools/build.sh` first, then `guard_lock`: the build inside finds nothing to do. A build under a slot goes to the front
  of its lane, so the slot stands idle for one build at most, and says so.
- **One guard.sh for every worktree (#2700)**: a checkout whose `tools/lib/guard.sh` is a version main once had runs
  origin/main's instead (as of the last `git fetch` in any worktree; kept in `.git/unitsport-guard/`), so a queue fix
  reaches a session without merging main. A branch that changed the file runs its own; `GUARD_OWN=1` forces that (the
  self-tests set it). So older scripts run with the newest guard.sh: never remove or rename a function or variable they
  use. A worktree from before Dec 24 2026 gets this once it merges main; a run already waiting keeps what it loaded.
  `tools/lib/guard_copy_test.sh`.
- **Small-job slot (#2611, Dec 23 2026)**: `GUARD_SMALL=1 bash my-script.sh` declares the script's hold a small job
  (one import, one light check; not `tools/test.sh`, which ignores it). It may use one more slot, number 4 (ports +4000),
  so it does not wait behind 60-80 min runs; it still takes a normal slot when its turn comes first. The declaration is
  enforced in either slot: **3 GB for all its processes together and 10 min from its first run**, else its programs are
  killed and `guard_run` returns 137 or 124, the reason in its log. 414 of the 431 checks in `unitsport-check-peaks.tsv`
  fit, each alone; a two-client script counts as its sum. It starts with 5.5 GB free and is stopped under 2.5 GB free
  (others 1.5), so it gives way before a long run does. No extra slot while a person plays, or under 24 GB of RAM.
  `touch $TEMP/unitsport-heavy.lock.nosmall` turns the slot off for the machine. guard.sh from before does not know
  it. A third slot for everyone failed twice (runs grew to 6-7 GB after launch). `tools/lib/guard_small_test.sh`.
  **Short ones first (#2823)**: the turn goes to the lowest queue time + 6 x the duration the job says, so a `~40 s` bench
  passes the 8 min checks that came up to ~45 min earlier, and none waits for ever. Say it in `GUARD_WHAT` as `(~40 s)`,
  `(~3 min)` or `(~6-12 min)` (the upper one counts), or `GUARD_SMALL_S`; a job that says nothing counts as 5 min.
  **A second small slot**, number 5 (ports +5000), opens when the first is taken and 8.6 GB are free: both jobs at their
  limit plus the floor (Dec 24 2026: 39 runs waited, up to 171 min, many of 3-10 min, with 11 GB free).
  `GUARD_SMALL_SLOTS=1` keeps to one; `.nosmall` turns off both. A run that starts to wait undeclared is told of them.
  **The whole unit suite in the small slot (Dec 29 2026)**: whole, it needs 3.1-3.2 GB, and so does its half M-Z. Build it first,
  then run `dotnet test --no-build --filter` four times, **each in its own hold**: the 10 min counts from a hold's first run, so
  three parts in one hold ran out. Filters: `FullyQualifiedName~UnitSport.Tests.A|...|FullyQualifiedName~UnitSport.Tests.L`,
  the same for M-R and for S-Z, then `FullyQualifiedName!~UnitSport.Tests.` (the `UnitSportSwitzerland.Tests` namespace).
  They took 3, 8, 2 and 3 min, each under 3 GB, and ran all 9,128 tests.
- **No process per row in a script's loop (#2798, Dec 24 2026)**: on Git Bash a `$(...)`, a pipe or a `grep` costs 50-300 ms on a
  loaded PC. `tools/test.sh` took over 90 s to choose its checks from `checkmap.txt` that way; one `awk` over the table
  takes under 1 s of CPU. `TEST_LIST=1 tools/test.sh quick` prints the choice and stops: time it after a change there.
- **A poll must be cheap (Dec 23 2026)**: each waiter judged every ticket, three processes apiece, every 2 s; with 12
  waiting that was ~40 process starts a second, each scanned by Defender. The CPU stood at 100 % and builds, at low
  priority, crawled (a 6 s restore took 78 s). A waiter now stops at the first live tickets ahead of it and polls every
  2 s only when next (5 s after 20 polls), else up to `GUARD_QUEUE_NAP` (30) s, and reads a heartbeat's or a ticket's age only
  once it could be stale, with one `stat` (Dec 24 2026). A poll starts one process, its `sleep` (5-8 ms instead of
  0.8-2.3 s under load): keep `$(...)`, `date`, `cat` and `stat` out of it (`_guard_slot_held`, `_guard_seen_live`). A waiter keeps the guard.sh it started with: to load a
  newer one, `git fetch && git checkout origin/main -- tools/lib/guard.sh`, start the run again with
  `GUARD_KEEP_PLACE=<PID of its ticket>` (its place in the queue stays), then stop the old one. In `test.sh` a compile may take `TEST_BUILD_TIMEOUT` (2400) s.
- **Short runs first in the long queue (Dec 28 2026)**: over 36 h, runs that said 5 min or less had waited as long as those over
  40 min (37 and 38 min in the middle). The order is now the time a run queued plus **twice the time it says it takes**, so
  **write it in `GUARD_WHAT`: "... (~8 min, 5 GB)"**, the whole hold, never "~4 min a place" (that counts as not said).
  Not said = 20 min, over 60 counts as 60: a long run is passed only by what queues within 2 h of it. Simulated with those
  36 h: a quarter less waiting on average, two thirds less under 10 min, about twice as much over 40 min; a heavier weight
  starves the map builds. Say the true time: a run that says 5 and holds 60 delays everyone. The build lanes stay first come, first served, and a waiter on a guard.sh from before goes by its age.
  `tools/lib/guard_order_test.sh`.
- **Fair queue (#2280, Dec 13 2026)**: `guard_lock` and the auto lock wait in a queue, first come, first served but for the line above.
  A waiter drops a ticket in `$TEMP/unitsport-heavy.queue/<ns time>-<pid>` and takes a free slot only when fewer
  live tickets are before its own than there are free slots, so a loop that releases and retakes at once gets
  a new ticket behind everyone waiting (one such loop once won three releases in a row from a waiter of 4 h). A
  ticket whose PID is gone or that no poll touched for `GUARD_STALE` s is removed by the next waiter. Code sourced
  before the change leaves no ticket and races as before. **Re-entrant**: a slot held by this process or a parent
  (walked through `/proc/<pid>/ppid`) counts as held: a script holding the lock that runs `tools/refshots.sh` or
  `tools/test.sh` no longer waits on itself (53 slot minutes lost); the child owns nothing and its `guard_unlock`
  does nothing. The auto lock holds **2700 s at most** (`GUARD_AUTO_HOLD` only lowers it). `bash tools/lib/guard.sh
  status` (or `tools/test.sh lock`) prints the holders, then the queue in order. `tools/lib/guard_queue_test.sh`
  checks it all (~40 s, a private lock).
- **A slot's runs die with it (#2280, Dec 14 2026)**: `guard_run`'s timeout kills the whole Windows tree (every
  `/proc/<pid>/winpid` read first, leaves first, `taskkill /T` each: a Godot behind `env ... | tee` ran 1h40 past
  its timeout), and `guard_unlock` and a slot lost past its max kill the Godots the holder still runs. **RAM before
  the launch**: holding a slot, the first `guard_run` of the hold waits up to `GUARD_NEED_WAIT` (600) s for
  `GUARD_NEED_MB` (5500) free, the slot kept, and returns 75 unstarted if it never comes (runs waited 85 min for
  the slot, then died at startup on the RAM floor). `tools/test.sh` sets `GUARD_NEED_MB=0` (it admits by RAM
  itself). `tools/lib/guard_killtree_test.sh` (~50 s, a fake Godot, a private lock).
- **A dip under the RAM floor stops nothing (#3458, Dec 29 2026)**: a run goes after 20 s under it (`GUARD_FLOOR_GRACE`; a game build 10), or at once 500 MB
  under it (`GUARD_FLOOR_HARD`). One reading was enough before: 397 stops in 3 days, 75 % of them within 250 MB of the floor, while free RAM swings
  by up to 2 GB in 5 s. "the run went on" in a run's log is a dip it got through.
- **A slot's later launches check the RAM too (#3446, Dec 29 2026)**: with nothing else of the hold running, each waits for `GUARD_NEED_MB` and promises
  it again, up to 5 min (`GUARD_LATER_WAIT`; 10 in all its hold, `GUARD_LATER_MAX`), then starts anyway. Only the first did, and the RAM one
  launch gave back was gone before the next: 5 of 9 stops at the floor that afternoon. No loop on the free RAM in a script is needed for it.
- Free RAM: `/proc/meminfo` (`MemAvailable` on Linux; in Git Bash `MemFree` is Windows' free
  physical memory, read in ~30 ms), PowerShell only as a fallback. A check never measured waits for
  `TEST_RAM_GB` (3) in the quick tier, `TEST_HEAVY_RAM_GB` (6) in tiers 2/3; a measured one for its last
  peak and a quarter (below).
- **Every check's peak RAM is measured (#1702)**: every Godot of a test run prints its OS peak working set
  (`[mem] peak N MB`, `GameSettings.PrintTestPeakMemory`: as it grows by 64 MB, checked every 5 s, and as it
  quits; a killed server never quits). `guard_run` appends its log's last line to `GUARD_PEAK_FILE`, which
  `test.sh` sets per check, so a two-client script's server and clients add up. The sum and the seconds go to
  `results.tsv`, `results.csv` (`peak_mb`), the table, and the machine-wide `$TEMP/unitsport-check-peaks.tsv`
  (`TEST_PEAKS`), which every worktree's next run reads. Works on Windows, where `_guard_mem_mb` reads 0.
- **RAM watchdog, so a run can never take Windows or WSL down.** Waiting for RAM before a run is not
  enough: a run can grow during execution (WSL died several times that way). `guard_run` reads free
  RAM every `GUARD_MEM_EVERY` (2) s while its command runs. When free RAM falls under
  `GUARD_MIN_FREE_MB` (1500), it kills that command's process tree, and only it, and returns 137.
  For a process started some other way, `w=$(guard_watch <pid> [floor_mb])` watches it in the
  background; stop the watchdog with `kill $w`. **Every Godot, server, client, bot or preprocessor run
  goes through `guard_run` or under `guard_watch`.** Exit 137 means "rerun later with more free RAM",
  never "raise the floor".
- **Memory cap per run**: `guard_run` also sums its own run's memory every `GUARD_MAX_EVERY` (10) s and
  kills it over `GUARD_MAX_MB` (10240). On macOS that is the footprint (`top`'s MEM, compressed and
  swapped pages too). Free pages alone hid a leak there: compression and swap kept them above the floor
  while a Battle Royale client grew to 128 GB (#837). A 137 with `[guard] PID … uses … MB` is a leak to
  find, not a cap to raise.
- Process trees on Windows: `taskkill /T` follows Windows parentage only, and a process that Git
  Bash forked is not the Windows child of its bash. So the kill walks the Git Bash tree (`ps -ef`
  pid/ppid) and runs `taskkill /T` on each process, which also takes the real Godot under its
  `_console.exe` wrapper. The old version left a script's `sleep`, or a Godot started inside a
  script, running after a timeout.
- Machine-wide lock for tiers 2/3: a `mkdir` lock dir, `$TEMP/unitsport-heavy.lock` (`GUARD_LOCK_DIR`),
  with the owner's PID, `info` (start time, `max_hold`, what runs) and a `beat` file. Two `test.sh net`
  started together ran one after the other (46 s each, 104 s in all). The lock is per OS user temp
  dir: Git Bash and WSL do not see each other's lock.
- **Slots: the net and full tiers run side by side (#1008).**
  - The lock is `GUARD_SLOTS` directories: `unitsport-heavy.lock` is slot 0, then `.1`, `.2`. The default
    is one slot per 14 GB of RAM, from 1 to 4 (2 on 32 GB). One per 10 GB gave 3 on 32 GB, and a full
    run with real terrain hit the RAM floor 6 times (#1407); tried again on Dec 15 2026 with the wait for
    `GUARD_NEED_MB` before launch (#2305), city-scale shot runs (6-7 GB, growing after launch) still died at
    the floor within hours. Stay at 14.
- **A full run wastes nothing it can see coming (#1407)**:
  - A `--collidecheck` row whose targets another selected row covers, in the same world, is skipped
    ("[test] skipped …"): with every area selected the 11 runs become 3 (the two combined, `castles/`),
    1,014 s → ~600 s; a narrow change still runs its own folder's row.
  - A check that needs Docker asks `guard_docker_up` (15 s): with Docker Desktop's engine down it fails
    at once with the reason, where `docker info` hung it into the 10 min timeout.
  - `tools/loadtest.sh` finds the terrain as the game does: `CHUNKS`, else `terrain_location.json`.
  - `guard_lock` takes the first free slot and sets `GUARD_SLOT`. A script from before #1008 only knows
    slot 0.
  - **Ports:** `tc_server`, `tc_client` and `tc_godot` move `--port N` and `127.0.0.1:N` by
    `GUARD_SLOT * 1000`. Slot 0 keeps the scripts' own ports, and no `PORT=` line changes. A script that
    starts Godot itself adds the offset (`buildnetcheck`, netsmoke).
  - **`tools/test.sh net|full`** runs the heavy checks up to `TEST_JOBS` at once (default `GUARD_SLOTS`; in
    `test.sh` one slot per 8 GB, 1 to 4, since #1702 admits each job by its peak), each job in its own slot.
    A job starts when its need (peak and a quarter, else `TEST_HEAVY_RAM_GB`, 6) is free over the floor,
    counting every job started less than `TEST_JOB_STAGGER` (40) s ago at its full need: it has not grown to
    its size yet. **Machine-wide**: every job started leaves `start grow_s need_mb` in
    `$TEMP/unitsport-check-peaks-reserved/<runner pid>.<n>` (`TEST_RESERVED_DIR`), and `admit` also subtracts the
    jobs of other runners (worktrees, sessions) still inside their grow time; a runner with nothing running waits
    only while such a job grows. Without it, a Player net run beside another session's checks had 11 of 36 checks
    fail or stop at the floor (some run alone), 3,666 s instead of ~2,900 s serial (Nov 10). A job the RAM
    watchdog stopped runs again alone at the end; a **TIMEOUT** is not run again (its own budget ran out, which
    load does not explain: a 3700 s flight timed out twice in a row, #1761) unless it also hit the floor.
    **The peak** is the median of the check's last 5 nonzero peaks, so one bloated run (21 GB beside 2-3 GB)
    does not lock a row out. **The need is capped** at `guard_ram_cap_mb`: total RAM less the floor and
    `GUARD_RAM_RESERVE_MB` (total/4, at least 3 GB; ~22 GB on 32 GB). A row at the cap runs **alone**, as soon as
    this runner's other jobs are done, without waiting for free RAM it would never see (a 27 GB need waited
    1800 s twice, #1761); the watchdog's floor still guards it. A first try at 4 GB and no stagger had 10 checks killed at the floor beside
    another session's run, a qemu VM (8 GB) and an idle dotnet build server (3 GB). The table keeps the map's
    order. Two scripts logging under one twoclient name never run together (`rampalongnetcheck` execs
    `rampnetcheck`), and `loadtest.sh` / `trailer.sh` run alone.
  - `TEST_JOBS=1` is the old serial run, holding one slot throughout. `TEST_ONLY=net tools/test.sh full`
    runs every net row and nothing else.
- **The quick tier runs side by side too, longest first (#1702).**
  - Up to `TEST_QUICK_JOBS` headless Godots at once: 3/8 of the cores and one per 5 GB, 1 to 8 (6 on
    16 threads and 32 GB). Admitted like the net tier, by need, counting jobs younger than `TEST_QUICK_GROW`
    (15 s). Quick checks are small (Nov 2026: 250-480 MB the self-checks and `--world flat`, ~630 MB
    `--world fixture`, ~1.1 GB the lake), so the CPU, not the RAM, sets the count: on the Avatar area 6 jobs
    took 678 s, 4 jobs 809 s, for 10 % more CPU seconds per check.
  - Any row runs beside any other: with one flag at a time the rule, two `--collidecheck` rows (which write
    nothing) held 361 s in a row, and dropping the rule took the Avatar area from 1,363 s to 835 s (4 jobs).
    Flags whose rows must not overlap go in `TEST_QUICK_SERIAL`. `@netsmoke`
    (ports) and the quick `tools/` scripts run one at a time after. A check that fails beside others runs
    again alone (a TIMEOUT does not); a pass alone says "passed alone, failed beside others": that is how a clash shows.
  - **Longest first**: each check starts in the order of its last seconds in the peak store (never run:
    `TEST_UNKNOWN_SECONDS`, 120), the first one the RAM admits; the net tier likewise, so a long check never
    starts last and runs on alone (`orbitnetcheck`, 250 s, came last in map order). The store's path goes to
    awk through `ENVIRON`: `awk -v` reads backslash escapes, mangled `C:\Users\...`, and until Nov 10 every
    check counted as unknown, so the order was the map's on Windows.
  - **A long check is split, not waited for**: `--zfightcheck` (502-629 s) runs as four `--zfightshard` parts.
    A new check over ~5 min in the quick tier gets a shard flag the same way.
  - **The unit stage runs beside the Godot checks**, started once the game is built (the two builds never
    meet): its 4-5 min no longer come first. `TEST_UNIT_BESIDE=0` puts it first again. Its own critical path
    is shared fixture builds (the lane and junction region tests finish at 250 s with ~0 s of their own; 553 s
    of test time in 267 s on 16 threads, Nov 2026).
  - `TEST_QUICK_JOBS=1 TEST_UNIT_BESIDE=0` is the old serial run.
  - **Never edit `tools/test.sh` while it runs**: bash reads the script as it goes, and the run dies on a
    syntax error mid-file.
- **Stale locks are taken over at once, never waited out.** An ad-hoc lock once kept two agents
  waiting 20 min behind an owner that had died. Now a waiter takes the lock over when:
  - the owner PID is gone (`kill -0`);
  - the heartbeat, which a helper touches every `GUARD_BEAT` (10) s and which dies with its owner, is
    older than `GUARD_STALE` (45) s. This covers a hung owner and a reused PID;
  - it has been held longer than the owner's `guard_lock <max_wait> <max_hold>` + 120 s. This covers
    a live shell that forgot to unlock.

  `tools/test.sh lock` (`guard_status`) shows who holds it, for how long, the last heartbeat and
  whether it is stale. A waiter prints the same when it queues, then every 10 min;
  the listing starts one `stat` whatever the queue's length (#2740: nine processes a ticket cost each new waiter 20 s and more, and
  a program start is ~0.1 s on a busy Windows: in code that waits, read files with builtins, never `$(cat ...)`). `tools/lib/guard_selftest.sh` (in
  `quick` for `tools/lib/`) checks the four cases (dead, stalled heartbeat, past max, live) and that a second run takes slot 1 at once.
  Never write your own `mkdir` lock loop: source `guard.sh`.
- Timeouts kill only the run's own process tree: `taskkill /T /PID <its winpid>` on Windows (the
  `_console.exe` wrapper starts the real Godot as a child), its process group on Linux. Never by name.

## Same logic, preserved

- The checks themselves are unchanged: the runner only launches them (`--headless --path . -- <flag>`)
  and reads their output. A check that passes by hand passes in the runner.
- The verdict is the last `RESULT` line, so a check must print it **after** everything it tests.
  Traps: a check that prints `RESULT` and then keeps running, or never quits, ends as `TIMEOUT`;
  a failure printed without the word `FAIL` in the `RESULT` line counts as a pass; a check that
  prints no `RESULT` is judged by its exit code only (exit 139 then fails).
- Unit tests link the game's own source files, never copies: a copy would test code the game no
  longer runs. A linked file that gains `using Godot` breaks the test build: move the Godot part out.
- The game csproj excludes `tests/**`; a test file there never ends up in the game assembly.
- The lock is held by the runner's PID: a crashed runner's lock is taken over, never deleted by hand
  while its PID lives.

## Migrating old code / open branches

- Rebasing a branch made before #232: no conflicts expected in `src/`. Possible conflicts:
  - root `CLAUDE.md`, the general notes list and rule 4 ("Test in multiplayer" is now "Test the
    cheapest tier"): keep both sides' lines;
  - `UnitSportSwitzerland.csproj` `DefaultItemExcludes` (now has `tests/**`): keep `tests/**` and your change;
  - `UnitSportSwitzerland.sln`: keep both project entries.
- Then, for each `--xcheck` / probe your branch added (`git diff --name-only main... | grep -E 'Probe|Check'`,
  `grep -rhoE '"--[a-z]+check"' src` against `tools/lib/checkmap.txt`): add a checkmap line for it,
  and make it print `RESULT: ok|FAILED` and quit by itself if it does not yet.
- A `tools/<x>check.sh` your branch added: list it as tier `net` (headless) or `full` (windowed) in
  the map; inside it, replace `timeout N "$GODOT" ... &` + `kill $SERVER` with `. tools/lib/guard.sh`,
  `guard_lock`, `guard_wait_ram 6` and `guard_run N <log> "$GODOT" ...` (see `netsmoke` in `tools/test.sh`).
- Pure helpers your branch added inside a `Node` class: move them to a plain file and give them a
  unit test (Rule above).
- Open PRs when #232 was opened that add checks or check scripts: #148 (`WheelProbe`, csproj),
  #169 (`DeckProbe`, `PassengerProbe`, `ExitProbe`), #180 (`PvpProbe`, `tools/pvpcheck.sh`),
  #188/#191/#197/#201/#223 (`BrCheck`, `BrProbe`, `tools/brcheck.sh`; #188 also `CLAUDE.md`),
  #219 (`BankProbe`, `LootProbe`, `tools/bankcheck.sh`), #220 (`CrashNetProbe`, `RideProbe`,
  `tools/crashnetcheck.sh`), #230 (`RoadStandProbe`, `WallOffProbe`, `TrafficProbe`),
  #233 (`tools/loadtest.sh`, already wired as a `full` row).

## Results kept, and a baseline (#1429)

Every run writes `results.csv` (`TEST_LEDGER=`); `tools/test-compare.py` compares two.
`tools/test.sh coords` is the set to baseline before a coordinate or rendering change, beside the
reference screenshots: `regression-net`.

## How to check

- `tools/test.sh unit` (3 s): the tier-0 project builds and passes.
- `tools/test.sh quick <area>` for the area you touched; a new check shows up as a row in the table.
- Guard: start two `tools/test.sh net Net` at once; the second prints `[guard] another heavy run holds
  the lock`, and both pass one after the other.
