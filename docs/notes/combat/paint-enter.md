# Paint arena: the arena in the sky, entering and leaving (#2408 phase 2, step 10)

Behind `--paintmatch`. The server runs one `PaintMatch` per game from its countdown (`PaintManager.Match.cs`), the client is sent in and out
(`PaintManager.Enter.cs`). The player's own body plays, as in the sandbox; shots, shared paint and hits are in `paint-fight`.

- **Site** (`PaintSite`, pure): the anchor is the server's default spawn (`SpawnPoint.DefaultLv95E/N`) at **6000 m**, slot `n` is `400 m * n` east of it,
  8 slots, the lowest free one per match, freed when the match ends. The arena's axes are the ENU frame at the anchor (`FrameAxes.Enu`), so "up" is exact
  whatever the frame; on a flat world the arena is turned a few degrees from the grid, which is why every direction is converted
  (`FootPlayer.PaintB`, `PaintYaw`: intents, velocities and the aim ray are arena-local).
- **Sent in** (`Enter` RPC, authority, reliable): at Countdown the server keeps the **return place** (the body's `NetGlobal`; indoors or riding, the ground under it,
  as a sleeper's), writes it to `user://paint_returns.json` (`JsonStore`, per identity key), and tells the client the layout, slot, team, anchor, return place, spawn
  and the phase stamps. The client (idempotent, validated: finite numbers, radius of the Earth): gets off a ride, leaves an interior, `Inventory.BeginMatch`,
  `Permissions.SetInMatch(true)`, fades, shifts the origin to the anchor, builds the `ArenaNode` from `origin.SinceAnchor`, `PaintPlay.Attach(..., PaintMatchSource, spawn)`.
  A rider is refused at Countdown (`/paint leave` and told to get off). `PaintEnter` sets `_placed` and does no terrain wait; `RescueFromVoid` never runs in a match.
- **The way back**, one order, idempotent (`Leave`): `PaintLeave` (match mode off, dive and climb reset), the `PaintPlay` freed, `EndMatch` (pack back, cash was never touched),
  `SetInMatch(false)`, then `Teleporter.TeleportTo(returnPlace)` behind the fade, the arena freed on `Teleporter.Arrived` (or after 40 s). A lost link only runs the local
  half (the server has laid the body down). The server releases at the game's end (after the results, when the game is back at Lobby or closed), on `/paint leave`, on a leave
  from the roster and on a disconnect.
- **Disconnect / crash**: `ServerWorld.OnPeerDisconnected` asks `PaintManager.ReturnPlaceOf(peer)` BEFORE `Sleepers.PeerLeft`, which lays the sleeper there
  (`Sleepers.Lay`), never in the sky. A killed server leaves `paint_returns.json`; `PaintManager.UseSleepers` reads it at boot (`PaintReturns.Parse`: at most 256 entries,
  key 1..128 chars, finite numbers, a radius of the Earth, no key twice; anything else is dropped), lays those players down and deletes the file. A process killed in the sky
  wakes at its start place with its free-roam pack because nothing was saved mid-match.
- **Who sees whom** (`PaintManager.Withheld/Together`, combined with the versteckis' in `ServerWorld`): a body is withheld unless both are in the same match; two in one match are
  together at any distance. `FarMarkers` skips a withheld body. Remote bodies of the local match are not solid (`FootPlayer.PaintGhost`). The map and live map show the return place
  (`PaintManager.ReturnPlace`, `ReturnPlaceOf`).
- **Commands**: the server's `Rounds.Playing(peer)` is true from the countdown until the arena is left, so `/tp`, `/goto`, `/city`, `/fly` and admin tools are refused the way they are in
  the other rounds; `Permissions.InMatch` (client) closes the ride menu, the fly camera and admin tools.
- **The sky**: the audit found the valley's ambient sound (it follows the ground height under the player: now off while `PaintManager.InArena`), far markers (withheld bodies are skipped),
  and nothing else to suppress: snow (`OccasionPrecip`) is altitude-gated and its cloud deck lies below, there is no rain, no wind field a walking body feels, `GuidingWind` is off in a match.
  Chunk streaming still loads the real terrain 5500 m below.
- **Tests**: `PaintSiteTests` (slots, returns file, `Observe`, `Counts`), `--paintcheck --paintturn 37`, and `tools/paintcheck.sh` (lobby; two matches at once with a leave mid-match and a
  normal end; a process killed in the sky; the server killed in the sky and restarted). Run it with `TEST_FRAME=flat` and `earth`.
- **Lessons**: `ServerTick` runs `_lobbies.Tick` BEFORE `MatchTick`: `PaintMatch.Tick` advances the phase clock too, and a phase it moved first never set the lobbies' changed flag, so no client ever heard of the
  Reveal, the Results or the way back to Lobby. The arena takes no shadows from the world's lights (`ArenaNode.SetShadowShare(0)`; the sandbox keeps its tuned sun): the world's cascades striped its thin
  boxes black. A probe that waits for a peer's word and then reads its own copy must wait for the copy (`Until`), not read it once. The pictures need `--systems ...,sky` to show the sky.
- **Verified** (Windows, one heavy job at a time, retried on RAM-floor stops): `tools/paintcheck.sh` lobby, arena, kill, crash and pictures in the flat frame; kill, crash, arena and lobby in `--frame earth`
  (the first earth lobby run failed one probe race and passed after the fix). `--paintcheck`, `--paintturn 37`, `--voidcheck`, `--ownbodycheck`, `versteckisnetcheck.sh`, `adventurenetcheck.sh`.
  Not run: the pictures in the earth frame, `moonnetcheck`/`orbitnetcheck`.

- **Build cost of an entry** (#2408): `[paint] entered match N ... (built in 85 ms: shift, arena, into the tree, play)` in the client log; the layout is prebuilt off the main thread
  (`ArenaLayout.Prebuild`, see `paint-lobby`). The Match probe's Z leaves in the reveal BEFORE it waits for the others' numbers: a leave after the results began shows no "(left)".
