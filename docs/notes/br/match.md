# Battle Royale match (#183, part 2 of #177)

- **Node**: `src/BattleRoyale/BrManager.cs` (server) + `BrManager.Client.cs`, at `World/BattleRoyale`
  on both sides (RPCs route by path). Created in `ServerWorld` (it also feeds `InterestService.Together`
  with `br.Together`, so everyone in a running match sees everyone else in it) and in
  `ClientWorld.StartNetworking`. There is no offline mode.
- **State**: `BrState`, sent whole as JSON (`SetState`) on every change and to a joining peer
  (`SendTo`). It holds the phase, the area, seed, pace, `CountdownEnds`/`Started` (simulated
  seconds, `ClockSync.SimNow`, so `/speed` paces the whole match, #855), the winner and the entrants. Each `BrEntrant` has peer, name, `Team` (0 = solo),
  alive, kills, damage, place and seconds survived.
- **Phases**: `Idle -> Lobby -> Countdown -> Playing -> Ended -> Idle`, ticked in `ServerTick`.
  - Lobby: the countdown starts once 2 have joined (60 s); `/br start` shortens it to 10 s.
  - Go: waits (30 s at most) for the server's terrain lattice, for the plane's altitude. Entrants who left are
    dropped from the list. The rest get `Board()`: into the cargo plane (`plane` note). The zone's clock
    (`Started`) starts when the plane's doors close; `FlightStart` is GO.
  - Playing ends when at most 1 is alive, or when the zone has been over for 120 s.
  - Ended: results shown for 20 s, then `Release` to every entrant.
- **Client at Board** (`EnterMatch`):
  - Stores where it stood (LV95).
  - `Inventory.BeginMatch()`, then a knife + 3 bandages.
  - Sets `FootPlayer.StayDown` (an eliminated player stays down) and `FootPlayer.Regenerates` → false
    (#455: no 12 HP/s regeneration after 6 s unhurt; bandages and kits are the only way back, so a
    fight or the zone leaves its marks). Also sets `PvpRules.Override` on the client, for aerial rounds.
  - `Permissions.SetInMatch(true)`: no admin or free-roam advantage, admin or not (#425):
    - `RideUi.Open` refuses, so you ride only what you find (also no pigeon, paraglider, wingsuit from the menu).
    - The fly camera (T) is refused (walking back from it would drop the body where it flew); a player on it
      at Board is put back into its body where it stands (`ClientWorld.OnPermissionsChanged`).
    - `Permissions.AdminTools` is false: no debug menu (hidden ground is a wallhack), no item catalogue.
    - Server side, for a living entrant (`BrManager.Playing`): `/spawn` (sender), `/give`, `/money`,
      `/clear <player>` (target), `/tp` and `/bring` (either side) are refused (`ChatManager.RefusedInMatch`),
      `/tpall` skips entrants, and `VehicleManager.MayPark` refuses an admin's conjured vehicle.
    - These ask `Core/Rounds` since #1268 (`core/rounds`): the BR registers first and keeps its words; a Versteckis
      entrant is refused the same way, and a BR lobby refuses an entrant of another mode's round.
  - Is carried in the plane's hold until it jumps (`plane` note).
- **Client at Release**: undoes all of that. `Inventory.EndMatch()`, `Respawn` if eliminated, then
  teleport back. Cash is never lost to a knockout in a match.
- **Inventory lending**: `BeginMatch` saves the free-roam pack, puts it aside and empties the
  slots. `Save()` is a no-op while lent, so a crash mid-match reloads the free-roam pack.
- **Death**: the owner's `FootPlayer.Died(killer, cause)` -> `ReportDeath(killer, BrOut)` to the server.
  - `Eliminate` sets the placing and credits the killer if they are a living entrant.
  - It broadcasts a chat line and the `Eliminated` RPC (the kill feed, "ELIMINATED X" / "YOU PLACED #n" banners).
  - A disconnect or `/br leave` mid-match counts as an elimination.
- **PvP**: `Combat.PvpRules.Override` while Playing allows hits only between two living entrants
  (and not team-mates once teams exist). Anyone outside the match is left to `PvpRules.Enabled`.
  `PvpRules.HitRelayed` adds up damage dealt.
- **Spectating**: once out, `Ui/FollowCam` (#1268, `ui/follow-cam`) follows a living entrant (the killer first) from behind.
  Its node is added as a chunk anchor. Left / right (`ui_left` / `ui_right`) switch who is followed.
- **HUD** (`BrHud`, CanvasLayer 10, drawn), from top to bottom:
  - phase line (timer, alive, kills) and the area name;
  - in the plane: when the doors open / close, the jump keys, how many are aboard;
  - out-of-zone red edge + warning (only where the zone hurts, never in the plane);
  - arrow and distance to the safe zone (the next circle once shown);
  - kill feed top right (9 s);
  - armour + held gun's rounds bottom left;
  - "Spectating X";
  - results table.
- **Server flags**: `--brpace f` scales every match's timing (the loopback check runs at 0.13, short: 0.104; its 2-player zone runs at half the timetable).
  `--brseed n` gives every match the seed n (checks, #873). A test pace races the zone against the drop: the
  bots take 80-140 s from the ramp to the ground, so a check with bots runs at the real pace (`bots/commands`).
  `user://br/history.json` holds the last 5 region centres.
- **Careers** (#479, `BrStats`, plain C#, unit-tested): at `End` the server folds every entrant into
  `user://br/stats.json` (by player id, #1359 `net/player-ids`; the name shows live, `Name` is the backup; an old name-keyed record is claimed on `Identified`: matches, wins, top 5s, kills, damage, best place,
  time survived; saved with `JsonStore.SaveAsync`) and tells each entrant their record in a private line.
  `/br stats [name]`, `/br top` (10 by wins, then kills, then fewest matches). `BrState.Leaders` (top 3
  when the lobby opens) shows on the lobby HUD. Names are not accounts: a renamed player starts afresh.
- Not yet: teams, spectating for players who were never in the match, a warm-up in the hold during the lobby.
- Start flow (menus and phone close at the takeover): see `ui/activity-flow`.
