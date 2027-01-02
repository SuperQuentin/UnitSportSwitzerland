# UnitSportSwitzerland

Godot 4.7 C# multiplayer game: real swissALTI3D/swissTLM3D/GWR data -> `tools/TerrainPreprocessor` ->
tiles in `terrain_chunks/` -> streamed by `src/Terrain/ChunkManager` -> low-poly Switzerland in the Cartoon
style by default (PS1 and Realistic one setting away; new visuals are built in Cartoon first, `styles/style-kit`),
on foot, mounted, driving or flying, over ENet multiplayer.

## Notes: read on demand, never up front

Knowledge lives in ~180 micro notes, `docs/notes/<area>/<name>.md`, one topic each. Each code
directory's `CLAUDE.md` (auto-loaded when you touch files there) is only an **index**: one line per
note. Read a note only when the task needs it; find one with `grep -ril <word> docs/notes`.
Areas: tools, terrain, net, player, vehicles, avatar, audio, gpx, movie, world, combat, br, bots, birds, items, crafting, build, loot, trailer, concert,
occasions, adventure, core, ui, xr, styles, farming, npc, general. New knowledge goes in a new or existing note plus one index line — never in this file.

`docs/notes/general/`: `subagents` (model choice, fan-out limits), `agent-waits` (never a fixed sleep for a run: `tools/wait-for.sh`, the hook that refuses it),
`never-lookat-data-driven`,
`invariant-culture-floats` (French locale), `gdignore-data-dirs`, `godot-ai-mcp-tips`,
`headless-exit-139` (read the RESULT line), `godot-exe`, `graphify` (optional),
`worktrees` (main checkout stays on `main`), `local-release` (`tools/release.sh` builds and uploads a release, run by hand),
`build-features` (`UNITSPORT_FEATURES`: an export leaves out the dev tools it does not list, e.g. the trailer studio; `#if TRAILER` at its call sites; the editor has all),
`release-on-merge` (**off since Nov 29 2026**, owner's account billing-locked: release by hand with `tools/release.sh` or `gh workflow run Release`),
`feature-clips` (`/clip`, `tools/record-clip.sh`: GIFs of a feature, shown in the next release),
`linux-deploy` (`tools/deploy-linux.sh` builds and deploys the Linux server over SSH; the earth leaves, and the D2 protocol 96 runbook),
`twoclient-checks` (server + two-client `tools/*check.sh` go through `tools/lib/twoclient.sh`),
`testing` (unit tests: `tools/unit.sh`, last in the queue, go on meanwhile; test tiers, `tools/test.sh unit|quick|net|full`, path-to-check map, resource guard; every tier side by side, longest first, admitted by each check's measured peak RAM, `TEST_JOBS`/`TEST_QUICK_JOBS`),
`gaming-guard` (a Windows service: while a person plays a video game, one worktree at a time, 6 GB in all, nothing new when RAM is short; a run it stopped is a 137, `gaming_guard.py status`),
`regression-net` (before a coordinate or rendering change: `tools/test.sh coords` + `results.csv` + `tools/test-compare.py` against a `main` baseline; reference screenshots on D: with `tools/refshots.sh` and `tools/refshot-diff.py`, noise floor first),
`fast-checks` (the quick tier runs `--fixed-fps 60`: time waits with `GameClock.Now`, wait for threads on the wall clock; net checks at `/speed` with `--checkspeed`),
`check-waits` (wait for the event, never a fixed time: `Until`, `LogIn`, `Finish` ends with the peers, 0.2 s polls, `REAL=1` for the flat-world scripts),
`dead-code-and-shared-helpers` (use `Terrain.Format.SwissGeodesy`, `TileId.ReadList`; prove a member unused before deleting it),
`test-systems-optin` (every probe declares `--world flat|fixture` / `--systems`, the lightest that works; driving checks run on fixture courses),
`perf-no-per-frame-allocations` (static `StringName`, no LINQ/strings/lists per frame, UI text and shader params only on change),
`no-mesh-rebuild-per-frame` (what moves never rebuilds its mesh: figures skinned, rigid parts as nodes, cloth and patterns in shaders; #1202),
`perf-221-migration` (**read before merging main into a branch started before Oct 2026**: every #221 rule note and the rebase order),
`new-action-three-devices` (every new key or interaction: keyboard, gamepad and VR decided together),
`new-feature-bots` (every new action, item, mount or interactable decided for server-run bots: intent seams, a server path, senses, server collision, a row in `bots/bot-capability-map`; #837),
`plans-on-main` (up-front plans commit on `main`; their status updates ride the feature branch),
`uid-files` (commit a script's `.uid` with it; never `git add -A` after an import),
`dotnet-sdk-pin` (`global.json` pins SDK 9: C# 14 binds `array.Reverse()` to the void Span overload),
`zfight` (`--zfightcheck` baseline, viewer `--zfight`/`--flicker`, F9 z-fight overlay and flicker shot),
`playtest` (`tools/playtest.sh`: scenarios a person judges in one game, in batches or with Claude live through the in-game MCP server, committed ledger in `tests/playtests/`),
`human-test-list` (`tests/TO-TEST-BY-HUMAN.md`: what a PR could not verify itself — clicks, pad, VR, real-size regions — added in the same PR, deleted once tested),
`playtest-recorder` (`--playtest-record`: a session's bundle in `test_output/playtest/sessions/`, `report.md` first; F12 notes),
`topview` (a recorded session from above over its terrain, cover, buildings and roads: `tools/playtest.sh topview`, Shift+F12 live, server-vs-client offsets),
`collision-matrix` (`--collidecheck` rams every vehicle, prop, piece and door with a car and a walker; `--collidesandbox` to drive into them; the known-gaps table),
`session-length` (token cost grows with context: one session per task, `/compact` around 200k; measured breakdown),
`flat-lv95-ratchet` (#1443: hand-written LV95 distances and tile-corner arithmetic in `src/` may only shrink; `FlatLv95RatchetTests`),
`working-during-g2` (until G2's flip: `GlobalPos` Earth maths and `IWorldGround`, no LV95-keyed stores, build-tool data in both builds, ask before touching what C rewrites).

## Rules

- **English only** in the repo: code, comments, docs, issues, PRs, commits.
- **Feature workflow** (several people work in parallel):
  1. Search issues and PRs first (`gh issue list --state all --search "<kw>"`, `gh pr list`); if work
     overlaps (same feature, files or system), coordinate on that issue instead.
  2. `gh issue create` before coding: what it does, which files and systems it touches.
  3. Branch from up-to-date `main` as `feat/<issue#>-name`, in a **worktree**
     (`../UnitSportSwitzerland-<issue#>`): the main checkout stays on `main`
     (`docs/notes/general/worktrees.md`). Never commit features on `main`; `Closes #N` in the PR.
     **Always push a commit as soon as you make it, on every branch**, so others can build on it
     and a local crash loses nothing.
     **Open the PR as a draft together with the branch** (`gh pr create --draft`), as soon as the
     first commit is pushed: an open draft is how parallel workers see the feature exists in
     step 1. It stays a draft for the whole of the work; mark it ready (`gh pr ready <N>`) only
     once the feature is complete and the tier of step 4 has been run and recorded in it.
     **Flipping it ready is the worker's own call, never the reviewer's**: the bar above is
     objective, so whoever finishes the work runs `gh pr ready <N>` themselves rather than asking
     anyone. Merging it is the reviewer's.
  4. **Test the cheapest tier that can catch the bug** (`docs/notes/general/testing.md`):
     `tools/test.sh quick` on every change; **tier 2 (`tools/test.sh net`) when the change touches
     network/authority/replicated state**, checking the feature on the **remote** peer (replication,
     authority, animation, damage). The PR says what was and was not verified. Network model:
     `src/Net/CLAUDE.md`.
- **Every new action or interaction is designed for keyboard, gamepad and VR together**: before
  coding a new key, decide its pad button and its VR way (grip the thing, or the pad through
  `XrPad`), show it with `InputHints`, and add its row to `xr/vr-action-map`
  (`docs/notes/general/new-action-three-devices.md`).
- **Every new thing a player can do, use or meet is decided for bots too** (server-run players, #837):
  gameplay acts on an intent (`WalkControls`, `RideControls`, an item entry taking the player), never a
  raw `Input` read, every client RPC action has a server method a bot can call, and its row goes in
  `bots/bot-capability-map`; the PR says what a bot would need (`docs/notes/general/new-feature-bots.md`).
- **Every new or reworked interface follows `ui/ux-guidelines`** (menus, HUDs, popups, VR panels): run
  its self-review checklist before finishing, and its look comes from `ui/style-guide`.
- **Every new procedural model is in the model viewer**: tag its builder `[Showcase("Category")]`,
  or extend the set that already covers it (a new enum value or catalog row usually shows by
  itself), and check it with `--models,test_output/models` (`docs/notes/avatar/model-viewer.md`).
- **A hand and an object follow `avatar/hand-object-rules`**, for anything held, used or touched: choose the real grip
  first (pictures of the thing in use), one description builds the fingers and places the object, they touch and never cross,
  the working part stays free, the wrist stays human. Check with `--gripcheck` and close pictures from three sides.
- **A generated texture, pattern or surface follows `styles/generated-surfaces`**: cheapest carrier first, sizes in metres, no two
  same-facing surfaces under 9.5 mm apart, what is covered is not drawn, and pictures beside `main` of every combination before it is done.
- **Every feature that changes a building, its doors or its rooms follows `terrain/building-feature-rules`**:
  who decides the building, pure plans, version and protocol numbers, doors, checks.
- **Nothing that moves rebuilds its mesh**: a mesh is built when what it is changes, never per
  frame or per pose. A human figure is a `SkinnedFigure` posed by its bones, a moving rigid part is
  its own node (turned, scaled or sheared), cloth and patterns go in a shader
  (`docs/notes/general/no-mesh-rebuild-per-frame.md`; 24 walking figures cost 131 ms a frame
  rebuilt, 18 ms skinned). `MeshRebuildDisciplineTests` fails on a build in a per-frame path.
- **Every new synthesised sound is in the sound player**: a static `SfxBank`/`AudioStreamWav` shows by itself;
  a sound built per call (surface, species, voice) gets a `[SoundShowcase]` set; check with
  `--sounds,check` (`docs/notes/audio/sound-player.md`).
- **Simple tasks** (docs/notes tweaks, one-line fixes) skip the workflow: commit straight on `main`
  in the main checkout and push. No issue, branch, worktree or PR.
- **Never wait a fixed time for a run** (`sleep 180`, a loop on the clock): run it in the foreground (timeout up to
  600000 ms), or in the background and go on, or wait for its end with `bash tools/wait-for.sh <log>`
  (`docs/notes/general/agent-waits.md`).
- Check and probe output goes in `test_output/` (gitignored), never the repo root.
- **A scratch script used for a second task, or named by a note or another session, is a tool: commit it** under `tools/`
  (`docs/notes/general/worktrees.md`).
- **In conversation, issues and PRs are always links**, e.g.
  [#346](https://github.com/SuperQuentin/UnitSportSwitzerland/issues/346), never a bare `#346`
  (on GitHub itself, in issue/PR/commit text, `#N` already links).

## Commands

- Build: `dotnet build UnitSportSwitzerland.csproj`
- Server: `<godot> --headless --path . -- --server [--port N] [--generated-world]`; client: `<godot> --path . -- --connect 127.0.0.1`
  (no args = offline). `<godot>` is `godot` on WSL; Windows path: `docs/notes/general/godot-exe.md`.
- Area-specific commands and checks: the `commands` note of that area.
- **Godot MCP** (`godot-ai` tools: scene, nodes, run game, screenshots, logs): available only while
  the Godot editor has the project open, and it acts on whatever project that editor loaded. In a
  worktree, make sure the editor has that worktree's project open (not the main checkout) before
  trusting it. Tips: `docs/notes/general/godot-ai-mcp-tips.md`.

## graphify (optional)

Only if `graphify` is installed and `graphify-out/graph.json` exists locally (it is not in the repo):
`graphify query "<question>"` can orient you before grepping. Otherwise search as usual. Details:
`docs/notes/general/graphify.md`.
