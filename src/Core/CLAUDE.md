# Core: modes, input, settings, diagnostics (`src/Core/`)

Boot, game modes and menu, the input facade, settings, performance tools, teleport and spawn.

Index only: one line per note in `docs/notes/core/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/core`.

## Architecture

- `free-cursor` — Tap Alt in game frees the mouse, MMO style (#654, `Core/CursorToggle`): a tap not a chord, a world click recaptures, never touches a pointer a menu owns
- `modes` — Modes: (`GameMode`, `Core/WorldLaunch`): Explore / GpxReplay / Multiplayer, picked on the title screen or by --connect/--gpx; Esc = pause menu
- `test-worlds` — World picker (#999, `Core/WorldChoice`, `Ui/WorldPicker`): open world or a test world (traffic lights region built in-game, fixture courses) on Play solo and Host; `Active` overrides chunks/course/generated; saves via `WorldChoice.SavePath` under `user://worlds/<id>/`; status `World` + Arrival rules (protocol 45) make joiners follow; `--test-world`, `--worldpickcheck`, `tools/worldpicknetcheck.sh`
- `ground-start` — Explore from the menus starts on foot on open ground (#517, `Core/GroundStart`): waits for building collision, ring search for dry, open-sky, room-to-stand; command-line runs keep the fly camera; a teleport on foot reuses it via `SpawnPoint` (#1342)
- `steering-wheel` — Steering wheel: (`Core/SteeringWheel`, #68): SDL3 wheel and pedals, 1:1 direct steering, force feedback (aligning, soft lock, road, engine, knocks), paddles, H-shifter lever and clutch travel (#290), Godot's copy of the device ignored, versioned presets + Settings → Wheel tab
- `input` — Input: (`Core/PlayerInput`): every gameplay control is a named `InputMap` action registered in code at boot...
- `settings` — Settings: (`Core/GameSettings`, `Ui/SettingsScreen` tabs, `user://settings.json`): render distance in tile rings (6..40,...
- `cost-of-a-part` — what one part of a scene costs on a busy PC: `hide <nodes>` and `measure` in turns in one `--shot-queue` launch (GPU ms, draws, triangles)
- `performance-overlay` — Performance overlay: (`Core/PerfOverlay`, F3 cycles Off / FPS / Detailed, saved as `GameSettings.PerfOverlay`, also...
- `debug-menu` — Debug menu (`Core/DebugMenu`, **F9** / `/debug`, offline or admin, #339): tile boundaries by stride, world origin, terrain layers, wireframe / clay / vertex colours / overdraw, freeze streaming, camera readout, traffic paths and endpoints (#971), green paths, timing movers and trails (#979); bus lines, timetable, departures (#2064); on `--frame earth` the leaves and the globe (leaf edges, layers, freeze, readout, #1743); `--debugview`, `/debug <tools>`; `--debugcheck` (both frames), `tools/debugcheck.sh`
- `alloc-profiling` — #1773: fast flights are GC-bound (~400 MB/s, 7-9 s paused per 40 s): `--creativefly ... --allocs`, `dotnet-trace` allocation stacks summed with TraceEvent, what allocates (heights decoded again and again), the GC knobs (the game's runtimeconfig reaches exports only, gen0 size, server GC); #2334: `HeapKeeper`'s aggressive compaction where a pause is hidden (client world ready / jump landed, empty server, test runs on quiet; `--gcquiet off|play|quiet`), `--memtrace`, `--gcevery`
- `background-fps` — a played game without the focus runs at 30 fps (`Core/FrameCap`, `--bgfps`), the one owner of `MaxFps` caps with the loading screen (#3115)
- `session-perf-log` — Session perf log: (`Core/PerfRecorder`, F4 start/stop, `--perflog [seconds]` from boot, Settings -> "Open folder"):...
- `teleport` — Teleport: (`Core/Teleporter`): resolves *what to move* at the moment of the jump, not at construction. Flying camera...; between bodies through `BodyHandover` and the place search by body with a map of each (#2039, `--bodytravelcheck`)
- `input-conventions` — How Minecraft / ARC Raiders / Valorant / Fortnite / Rust / Tarkov pick keys, inventory gestures, look-at interaction, radio UIs; our rules (E only on the pointed thing, every gameplay key an action)
- `key-hints` — Key hints: (`Core/InputHints`): never type a key into a UI string; bindings named for the device in hand (keyboard, pad, the detected VR controller #435, or the phone's on-screen controls #1054), prompt bar, F1...
- `permissions` — Permissions: (`Core/Permissions`): what the menus may offer; online, spawning a vehicle is an admin's...
- `licenses` — Licenses page: (`Core/Licenses`, Settings > About tab, `--licenses`): every data source and bundled component with its attribution and link, plus Godot's notices...
- `area-starts` — a game area starts itself from `<Area>Client.cs` beside its code, with a `ClientContext` (#2812); a new festival is a row in `FestivalsClient`, never a line in `ClientWorld`
- `chat-probe` — MP probes derive from `Core/ChatProbe`; a new check is one row in `Core/Probes/` (`QuickChecks`, `StandaloneProbes`, `WorldTools`, `PlayerProbes`, #2801), never in `ClientWorld`
- `three-clocks` — Three clocks (#579): env time (`WorldClock`) rides sim speed (`GameClock`/`SimNow`), real time (`Core.RealClock`) bends to neither; read `RealClock.Now` as a deadline, never a delta (there is no `RealClock.Delta` on purpose)
- `cmd-args` — Read the command line only via `CmdArgs.Has/Value/Float/Double/Int/FlagWithShot` (cached, InvariantCulture); never `OS.GetCmdlineUserArgs()` + `IndexOf` again (#221)
- `platform` — `Platform.IsMobile` (Android/iOS or `--mobile`) and `CanSpawnProcesses` gate the phone client (#63): app-storage terrain, no updater/SDL/host/VR/Realistic+/ffmpeg, multicast lock via `AndroidBridge`; emulator renders with an x86_64 test APK on GL Compatibility
- `android-emulator` — running the game on an API 34 emulator without Android Studio: x86_64 test APK, root, args through `GodotApp`, stderr via `wrap.<pkg> logwrapper`, native faults; the two Android-only crashes of #1010 (module initializers, WAV loop ends)
- `mono-jit-phone` — #2137: Mono (Android) compiles a method whole and optimised on first call: `FootPlayer`'s generated `InvokeGodotClassMethod` 21 s, `GetGodotClassPropertyValue` 155 s on a Mi 8; `JitWarmup` compiles them from boot and a join waits for it; a hang after going on foot (Mono GC vs a worker attaching) still open; `StallWatch`'s `[stall]` line; lldb/simpleperf on a phone without root
- `ios-build` — `tools/ios-build.sh` / `ios.yml`: Xcode project + unsigned xcodebuild, macOS only, Xcode 26, device-only by default (`--simulator` adds two ~45 min NativeAOT passes); the game's code has to fit 128 MB under `-ld_classic` (size-optimised, folded), no SDL native on iOS; install from Windows with xtool in WSL (#1025)
- `touch-controls` — `TouchControls` (#63, #1043, editor #1048): a virtual pad (device 8) drawn by mode (`TouchLayout`, mm, tier-0 tested), pills from the prompts, More sheet from F1 (`TouchMore`), hotbar placed clear of the buttons, run/gas locks, 1:1 look drag via `PlayerInput.IsLookMotion`, `--touchcheck` (`--touchshots`), `--mobile` preview
- `data-usage` — Settings → Data (Low data, cache cap + Clear, Android data saver/metered via `DataWatch`), metered warning on join, `ChunkStreamer.SessionBytes`; measured 260 / 70 MB on arrival after the DormantVehicles yard fixes (#63)
- `is-online` — "online?" is `NetLink.Online(this)`; never copy the `not OfflineMultiplayerPeer && Connected` check again
- `floating-origin` — Floating origin (#185): world space follows the camera, online too (each peer its own origin, LV95 on the wire); keep `GlobalPos` or handle `IOriginShiftAware`; containers; `Follow` for shared point lists; Jolt kinematic teleport; the renderer across a shift (SDFGI, shadows, particles, snow); `--origincheck`, `--originstress`
- `back-into-the-body` — T back into the body after a long spectator flight (#1811): `StepInFromSpectator` upright at rest, `FootPlayer.KeepFinite` (no latching NaN in the view), `CameraGlobal.KeepSane` and the raised near plane per camera; `--spacelandcheck [home]`
- `earth-bar-probes` — G2 D's bar (#1710): `ReanchorWatch` (tracks' ECEF across a re-anchor, the ground asked again, frame-diff spikes windowed), `--reanchorcheck`, `--longdrivecheck` (chained `RaceRoute` legs), `--longflightcheck` (A320 Geneva → Brest, `Globe.DrawnLevelAt`); `--treeseatcheck` (trees on the ground after re-anchors, #1776); `FrameReport`'s `[frame]` line, `TEST_FRAME` on every tier; `tools/lib/barprobe.sh`
- `swiss-geodesy` — LV95 to the Earth and back (#1430, H2): `SwissGeodesy` (rigorous, exact round trip) vs `SwissProjection` (approximate, GPX); `EcefPos`, `Geodetic`, `Ellipsoid`, `Core/Planet`, `GlobalPos.ToEcef`; LHN95 → ellipsoidal heights through a 20 km CHGeo2004 grid; REFRAME as the reference (`lv95towgs84` takes Bessel heights)
- `globalpos-earth` — `GlobalPos` holds ECEF (#1502): ENU maths in true north and metres (`OffsetTo`/`Moved`/`+`/`-`/distances), LV95 only as notation (`FromLv95`/`Lv95`); a flat world's vectors are grid ones (convert through the frame); records keep grid yaws (`Lv95Grid`, `*Grid` frame helpers); costs
- `earth-ids` — Ids of what is generated per leaf (#1514, G2 C5): `BuildingId` (footprint centre in 1e-5°, same from the LV95 and leaf builds), `EarthCells` spot ids and lottery cells, what C1 PR 2 wires
- `saves-in-earth-positions` — Saves keep places as `{"x","y","z"}` ECEF (`GlobalPosJson` on `GlobalPos`), headings `yawTrue`, turns in local ENU, a `version`; old LV95 files converted in place on first load (`EarthSaves`, #1503 G2 A2b)
- `earth-stores` — Under `--frame earth` (default since D2, #1726) the LV95-keyed stores live at `user://earth/...` (`WorldChoice.StorePath`), one file per leaf (`LeafTileName.FileStem`), buildings by `BuildingId` (`EarthStores.Building`); flat files untouched for the rollback
- `true-north` — True north is the one system (#1504, G2 A3): `SwissGeodesy.GridConvergence`, `TrueNorth` (north from the frame at a point, `WorldYaw`, `OffsetYaw`, `Near`); readers never use world −Z; stored grid headings read into true north at load (`TrueHeading` views, catalogues at build); grid only as a marked local turn in LV95 maths
- `json-store` — Persist JSON only via `JsonStore.Save` (atomic, `user://` ok, static options); never `FileAccess` Write / `File.WriteAllText`; InteriorManager still to migrate
- `unreadable-stores` — Read a saved JSON file only via `JsonStore.Load<T>` / `JsonStore.Read` (`StoreFile` without Godot): one that does not read is copied to `.unreadable` (never over an earlier copy), saves over it refused while no copy can be made; throw in the lambda for a wrong shape or version (#2679)
- `perf-saves-background` — Gameplay saves (plant, deposit, loot, claim) via `JsonStore.SaveAsync` (one ordered background writer, `SaveQueue`, flushed on quit); never `JsonStore.Save` in an RPC handler
- `collision-matrix` (general) — `Core/Collision`: `CollisionTargets` (every collidable thing from the registries, the known gaps), `--collidecheck` (car + walker vs every target, drawn vs solid: ghost / invisible wall), `--collidesandbox` (#699)
- `mathx` — `MathX.Flat/FlatLength/FlatDistance/Damp/WrapAngle` and `Mathf.SmoothStep`, never a private copy; only where floats stay identical (`-dt / tau` is not `Damp`); tier-0 tested (#221)
- `rounds` — `Core/Rounds` (#1268): one "in a round" registry for BR and Versteckis behind the adventure gate, chat refusals, teleports, structures and parking; BR registered first keeps its words

## Commands

- `commands` — Commands: --at, --chatcheck, --debugcheck, --debugview, --fakewheel, --ffbcheck, --ffblog, --origincheck, --originshift, --originstress, --goto, --licenses, --menu, --nohud, --origin, --path, --probe, --settings wheel, --shot, --shot-queue (g, i and l heights, frame=), --clip / --clip-quit / --clip-hq, --title, --wheelcheck, --wheellock, --wheelwatch

## Gotchas

- `never-capture-thing-player-controls` — Never capture "the thing the player controls" at startup
- `footplayer-spectatorcamera-read-physical-keys` — `FootPlayer` and `SpectatorCamera` read PHYSICAL keys every frame
- `held-keys` — `PlayerInput.HoldOff()` at a switch (Shift of Shift+T no longer sinks the spectator camera); Windows stuck keys released against `GetAsyncKeyState` by scan code (#1002), the key-up on the key-down's device and keycode (#1283); a Shift repeat Windows hands over after its key-up released (#1805); a view opened by E takes its keys through `FreshPress` (#1813)
- `mode-owns-screen-drop-anchors` — A mode that owns the screen must drop the anchors of the mode it replaced
- `never-default-world-origin-lv95` — Never default the world origin to LV95 0/0: Switzerland is 2.6 million metres from there, so float precision...
- `menu-refuses-close-still-consume` — A menu that refuses to close must still CONSUME the key
- `driving-settings-panel-through-godot` — Driving the Settings panel through the godot-ai MCP changes real settings
- `macos-launch-steals-focus` — Every Godot launch (and editor play) steals focus on macOS; --headless draws nothing; use --shot-queue
- `windows-launch-focus` — Windows: game windows may open but never in front or on top; no --always-on-top, a `no_focus` test window is sent behind the others (`BackgroundWindow`), no editor play while the user works
- `perf-no-per-frame-allocations` (general) — `PlayerInput` reads use static `StringName`s (`ActionName`); `InputHints.Label`/`Format` are memoised, anything changing the `InputMap` calls `InputHints.Invalidate()`
- `perf-no-tree-walk-per-frame` — never `FindChildren` over the tree per frame (it visits every tile node): walk once, follow `SceneTree.NodeAdded` (`ShotRunner.HideHud`)
- `instance-uniform-buffer` — `instance uniform` shaders (terrain photo_slot, the face, interiors) take 16 vec4s a node; the buffer is 262 144 (the default 65 536 overflowed in spectator flight: "Too many instances using shader instance variables")
