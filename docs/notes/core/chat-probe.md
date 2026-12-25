# Chat probes and the tool dispatch table (#221)

## Rule

- A multiplayer probe whose clients talk through chat lines derives from `Core/ChatProbe`. Never copy
  `Until`, `Seconds`, `Expect`, `Fail`, `Say`, `Heard`, `Shot`, `SlotOf`, `CountOf`, `Float`, the
  `Role` parser or the `Chat`/`Me` lookups into the probe again.
  - `base(items, "<log tag>", "<chat prefix>", "<png prefix>")`; `public static string? Role => RoleArg("--xcheck");`
  - `_Ready`: `_role = Role ?? "A"; if (!await Joined(150, () => <extra ready condition>)) return;` ...
    `await Finish(<seconds before quit>);`
  - override `Shot` to log the path, `EchoSay => false` to keep `Say` out of the log, `Dash => "-"`
    only to keep an existing failure line byte-identical.
- A self-check that builds no world and quits with an exit code (`--xcheck` → `int Run()`) is one
  row in `Core/Probes/QuickChecks`. Not an `if` block in `ClientWorld._Ready`, not in `Main`.
- A probe that is a scene of its own (no terrain, no server) is one row in `Core/Probes/StandaloneProbes`:
  `new(() => X.Requested ? new X { Name = "X" } : null)`.
- A tool that places the camera itself (a `--shot`/`--probe`-style run) is one row in `Core/Probes/WorldTools`:
  `new(() => X.Requested(), ToolAnchor.AtTarget|Dropped|Own, w => new X(w.Ground!, w.Origin))`.
  `placedByTool` is derived from that table. Never add to a hand-kept OR list again.
- A probe that plays the local player (`Requested` or a net check's `Role`) is one line in `Core/Probes/PlayerProbes`,
  in the method of what it needs: the player, the transit services or the items. It gets a scratch inventory by its
  name in `WantScratchInventory`. The ones of a feature with a service of its own start beside that
  service, in its area's start file (`area-starts`; farming's still in `ClientWorld`).
- All of them take what they need from `ProbeContext` (`w`), never from `ClientWorld`'s private fields: a value that is
  made late or replaced is a function there. `ClientWorld` only says when each table runs (#2801, it lost 750 lines).

## Why

#221 PR 1: 8 probes lost ~430 lines of copied scaffolding; `ClientWorld`/`Main` lost a 17-term OR
list that had to match 24 hand-written `if` blocks (one forgotten term = a spawn drop fighting the
probe for the camera height).

Second PR: `BankProbe`, `BrProbe`, `PvpProbe`, `BirdNetProbe` −296 / +70 lines, same log lines.

## Same logic, preserved

- Log lines, chat prefixes, PNG names and RESULT lines are byte-identical: the `tools/*check.sh`
  scripts grep them (`placedcheck.sh` waits for `A] say planted`, i.e. the `Say` echo).
- Tool order in the table is the old `if` order: the first requested tool wins.
- `ToolAnchor.AtTarget` = the old "spectator at `--at` E,N, 1200 m"; `Dropped` = `RemoveAnchor(spectator)`;
  `Own` = the tool positions things itself (Cinema, Hitbox, Tunnel, Flight, ShotRunner).
- An entry with `Start: null` still counts for `placedByTool` but starts elsewhere (TrafficProbe:
  it needs its own camera before the items exist).
- `--interestcheck` and `--beatcheck` now go through `GameShell` (no title, `Direct`) before quitting:
  same RESULT line, same exit code.

## Migrating old code / open branches

- **A branch from before #2801** that added a probe to `ClientWorld`: take `main`'s `ClientWorld` at the conflict and add the
  same line to its table in `Core/Probes/` (`_spectator`, `chunks`, `origin`, `() => LocalPlayer`, `items` become
  `w.Spectator`, `w.Chunks`, `w.Origin`, `w.Player`, `w.Items`).
- Conflict in `ClientWorld._Ready` near the top (`if (Array.IndexOf(scArgs, "--xcheck") >= 0) { GetTree().Quit(X.Run()); return; }`
  or `if (X.Requested) GetTree().Quit(X.Run());`): drop the block, add
  `(() => X.Requested, X.Run)` (or `(() => Has("--xcheck"), X.Run)`) to `QuickChecks`.
  (`WheelProbe`, `BrCheck`, `OutfitCheck` and `RoadPerfProbe`, merged meanwhile, were moved into the tables.)
- Conflict on `bool placedByTool = ...` or on the `if (XProbe.ParseArgs() is ...) { _spectator.Position = ...; AddChild(...); return; }`
  chain: add one `ToolRun` to `WorldTools` instead, in the same place in the order.
- A probe of your own with `private async Task<bool> Until(` + `_heard` + `Chat?.Send($"XX {_role} ...")`:
  derive from `ChatProbe` and delete those members (grep `private async Task<bool> Until(` in `src/`).
  `BankProbe`, `BrProbe`, `PvpProbe` and `BirdNetProbe` were migrated in a second #221 PR; none is left on main.
- A probe that follows its own body rather than the camera (`BrProbe`: spectating) overrides `Me`; one whose
  failures count and carry on instead of quitting (`BirdNetProbe`) overrides `Fail` with `Expect(false, why)`;
  one whose `Fail` must also count (so a later `_failures == 0` check sees it, `BrProbe`) overrides `Fail` with
  `_failures++; base.Fail(why);`.
- A tool in `WorldTools` gets the scratch inventory by itself (#932); a player probe that moves items goes in
  `PlayerProbes.WantScratchInventory`.

## How to check

`dotnet build`, then the two-client scripts touched (`tools/plantcheck.sh`, `gunshotcheck.sh`,
`placedcheck.sh`, `useanimcheck.sh`, `lootsynccheck.sh`, `locksynccheck.sh`; on Windows with
`GODOT=<exe>`, `APPDATA=<abs>/test_output/appdata` to keep real saves untouched): every RESULT ok.
One quick check (`--interestcheck`) and one tool (`--hitboxcheck`) must still start.
