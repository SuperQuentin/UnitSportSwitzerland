# Mono on the phone: huge methods cost minutes to compile (#2137)

## What happened

The Android build runs on **Mono**, which compiles a method the first time it runs, whole and optimised, with no quick
first tier. Its optimiser is far worse than linear in a method's locals. Desktop .NET (CoreCLR) compiles a quick tier
first and never showed it.

Measured on a Mi 8 (Adreno 630, release APK of v0.291.1 + instrumentation, `RuntimeMethodHandle.GetFunctionPointer`
timed one by one):

| method (source-generated, `FootPlayer`) | IL | locals | compile on the phone |
|---|---|---|---|
| `InvokeGodotClassMethod` | 28 KB | 531 | 21.6 s |
| `GetGodotClassPropertyValue` | 31 KB | 670 | 155 s |
| `SetGodotClassPropertyValue` | 21 KB | 519 | 2.6 s |
| `HasGodotClassMethod`, the method/property lists | | | < 1 s |

- `new FootPlayer` (the server's spawn of the local player, inside the network poll) compiled
  `InvokeGodotClassMethod`: the main thread stood **20-25 s**, so ENet (30 s at most then) dropped the phone. The log
  was silent; the server's snapshots then came in a burst.
- A few seconds later the player's synchronizers read its properties through `GetGodotClassPropertyValue`: **160 s**
  more (seen once the first freeze was gone).
- The client world's build (`ClientWorld._Ready`, one async method of 39 KB of IL and 410 locals) is most of the
  phone's 50-60 s "building the world"; a debug APK (Mono unoptimised) built it in about 25 s.
- `RuntimeHelpers.PrepareMethod` does nothing on Mono (0 ms); `RuntimeMethodHandle.GetFunctionPointer` compiles.

## The fix (`Core/JitWarmup`, Android only, `--jitwarmup` forces it on desktop)

- Started in `Main._Ready`, on its own background thread: compiles `FootPlayer`'s bridge members, then every other
  script class's bridge members of 4 KB of IL or more, largest first. Logs `[jit] ... compiled ahead in N s: <the
  slow ones>`. About 190 s of one core on the Mi 8.
- **A join waits for the player's members** (`JitWarmup.HoldsJoin`; `ClientWorld.TrackLoading` shows "Getting ready to
  join", at most 300 s): no compile freeze falls while connected. Offline play never waits. A second join in the same
  run does not wait.
- A method the main thread needs while the warm-up compiles it is waited for, not compiled twice. While the warm-up
  runs, the main thread's frames are slower (shared runtime locks): the world build took up to twice as long.
- The real cure is a smaller `FootPlayer` (fewer members the generators expose: every instance field and property of a
  Variant type, private ones too, ~640) or AOT for Android. Neither was done here.

## Still open: a hang a few seconds after going on foot

On the Mi 8 the game then hangs for good about 4 s after `[world] on foot`, behind the loading screen ("Finding solid
ground"), each time beside an Adreno `Failed to link shaders ... PSEUDOIMUL32` line (4 of 4 runs once the join
survived; debug and release; also before this fix, in debug runs where the join survived). Every thread waits on a
futex: the main thread (`VkThread`, `GodotLib.step`) in Godot waiting for a worker task, one `WorkerThread` in
`mono_threads_attach_coop` → `mono_thread_info_attach` waiting to be resumed, a `.NET TP Worker` stopping the world
for a collection (`sgen` stop-world, waiting for pending suspends). The lldb dump of one is in the PR description.
Attaching every engine worker thread to the runtime at boot (a countdown task on each) did not
prevent it. Not fixed here (#2137's PR says so).

## The stall line (`Core/StallWatch`, every client)

`[stall] the main thread stood N ms between two frames: ...` for any frame gap over a second: the time in the process
pass, deferred calls, draw, script frame (other C# continuations), `physics_frame` awaits, the physics nodes, the
physics step and network poll (RPCs and spawns), `process_frame` awaits (`ClientWorld.Breathe`); the main thread's own
CPU time (Android/Linux: much less than the gap means it waited); the garbage collections; and the longest gap between
two nodes entering the tree, with their names (which node took the time to build). It found the culprit above:
"physics step and network poll 24786 ... longest wait 20242 ms ... before 730996609 (FootPlayer) entered the tree".

## Measuring on a phone without root

- A release APK with the instrumentation (`core/android-emulator`'s recipe, arm64, a throwaway keystore; `adb install
  -r` keeps the tile cache when the key is the same). The freeze needs the **release** export: the debug template runs
  Mono unoptimised and hides it.
- `adb shell run-as <pkg>` works on a debug export: `cat /proc/<pid>/task/*/wchan` for thread states, and `lldb-server
  platform --server --listen unix-abstract:///<pkg>/dbg.sock` copied into the app's directory, then the NDK's `lldb`:
  `platform select remote-android`, `platform connect unix-abstract-connect:///<pkg>/dbg.sock`, `process attach --pid`,
  `process handle SIGSEGV -n false -p true -s false` (ART's null checks), `thread backtrace all`, `detach`. A plain
  `gdb-remote` attach without the platform killed the app on detach.
- `simpleperf record --app <pkg> -e task-clock` (cpu-clock is refused); the output lands in `/data/local/tmp`. On
  Android the engine's main thread is `VkThread` (`GodotLib.step`).
