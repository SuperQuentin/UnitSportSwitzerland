# Bots inside buildings (#1330)

A bot is a body the server runs (`architecture`), and a dedicated server built no interior: `InteriorManager` presents
nothing headless, and players' proxies collide with nothing. Phase A of #1330 lets a bot go through a street door,
walk the ground floor and come back out. Bowling's partners on real bodies are phase B.

## The server side (`InteriorManager.Bots.cs`)

- **`BotWantIn(bot, door)`**: plans the building (`GetOrCreate`, as for a player), opens the door (`BroadcastDoor`)
  and builds the interior's collision for that bot. It answers Pending, Ready, or Locked (no doorway behind the door:
  #1766, or no interior at all). Call it every thought while heading in: it keeps the interior.
- **The collision** comes from the plan the server already holds: `InteriorMeshBuilder.Build(layout).Collision` on a
  worker, then a `StaticBody3D` with a back-face `ConcavePolygonShape3D` (as `InteriorNode.AddBody`). Each region a bot
  wants it in gets its own body (#1456: its frame and physics space), placed with `PlacementFor(layout, region.Origin)`
  and moved when that placement changes (a re-anchor). Freed `BotRoomKeepSeconds` (20 s) after no bot is inside or
  asked for it (`TickBotRooms`). A house is 1,100-1,900 triangles.
- **Where a body can walk** (`BotPath`): the same faces baked into a `NavigationMesh` on the worker (an agent 0.35 m
  round, over the body's 0.32 m, 1.7 m tall, steps 0.3 m, slopes 50°; cells 0.05 x 0.05 m, which the region's
  navigation map is set to), as a navigation
  region on that server region's map (`World3D.NavigationMap`), placed with the body. `NavigationServer3D.MapGetPath`
  then goes round furniture, over stairs and past holes, on every floor the stairs join. The first navigation use in the
  project: only the server's bots read those maps. A map knows a region a sync or two after it was placed, so a path
  asked at once comes back empty and is asked again.
  - `WayOn` asks for the path with no polygon limit: `MapGetPath` gives up after 4096 and answers with the nearest point so far, half way up a stair in a big hotel (#2342).
  - The bake takes a triangle as floor only from the side it faces, while bodies collide with both: every second half flight of a stairwell (#571) faced down, so no way
    led past the first landing in flats and hotels. `InteriorMeshBuilder.Flight` now turns its ramp up whichever way it runs (#2342); a new sloped or turned floor must too.
  - **A bot standing still at a corner for minutes, the way beside it free** (#2342): Godot's `WallMinSlideAngle` (15 degrees) stops a grounded body instead of sliding it, at the corner of a wall or a sofa for good,
    and a player who keeps walking the same. 0 indoors (`FootPlayer.InteriorKey`), Godot's own outdoors (`player/steep-ground`). Reproduced without the game by `--furconinside --real`: 1490 bodies on the bots'
    ways of both con buildings, 7 stuck with `--wallstop`, none without. It needs the bots' five thoughts a second: steered every frame, none ever stuck. `FloorBlockOnWall`, the safe margin and more slides made no difference.
  - A goal on a piece of furniture leads to the walkable point nearest to it, which can be across the wall: lobby guests walked to the washroom behind the reception desk (#2342).
    `FurconBrain.PlanSpot` keeps off walls and furniture; `--furconinside --real` checks 5760 such spots.
  - The agent's radius: at 0.3 m a path pulled tight round a doorway's jamb let the 0.32 m body catch on it (pressed
    against the wall 7 cm past the jamb, `no headway` logged forever: the same way asked again from the same spot); at
    0.1 m cells 0.35 m rounds up to 0.4 m, which shuts a 0.8 m door, hence 0.05 m cells.
  - Why not the room graph alone: the first version routed on `InteriorNav` with straight legs, and a bot walked
    over a stairwell's hole into the cellar (y −3003.9) and was lost; another one jumped onto a cupboard (MoveTo's
    mantle) and stayed on it.
- **`BotPass(bot, door)`** (`InteriorManager.BotPass.cs`, #2342): within 1 m of the sill and the door's passable width, and once the leaf has swung (`BotDoorWide`), the bot is walked
  over the sill: each physics step `StepBot` (from `AfterMove`) replaces its own move by one of walking pace, and on the sill it changes sides by the door's own map
  (`DoorLink.ToInside`/`ToOutside`, heading and momentum carried), then 0.5 m on. Its space is broadcast as a player's crossing is (`Broadcast(id, plan)`). Both frames' Z point out of the
  building: outside a bot stands at +Z, inside at −Z. It replaced `BotCross`, which put the bot 0.4 m past the sill from up to 1 m before it, in one frame and through a leaf still shut:
  players saw bots teleport in and out. `BotDoorCrowd` measures both in the door's own frame (the same place on either side): no step longer than a runner's, none through a shut leaf.
- **A client's copy through the door** (#2342): the interior lies far from the street, so the copy's states jump there and
  `RemoteInterpolator` took it for a teleport and cleared, drawing the newest state at once: a render delay ahead (0.1 m at
  rest, 0.5-1.5 m when the client or server was loaded and the delay or the stall grew). Now a teleport is a *cut*, drawn when
  the render clock reaches it, bridged by the door's map (`FootPlayer.BridgeDoor`, `InteriorManager.DoorBetween`;
  `net/remote-interpolation`), and eased over the real time between draws. And a bot's copy was carried on its last velocity for 1.6 s
  when the loaded server went quiet (a race NPC's carry: bots are `Npc` too): 3 m through the facade, then pulled back. 250 ms now. The measure counts a copy's time between its own two draws on the
  wall clock (`FootPlayer.DrawnAt`): a loaded client stands 1-3 s inside one frame (`[stall]` lines, "on the CPU 16 ms of it"),
  Godot's delta stops at about 133 ms, and every copy drawn 1.9 m on after such a freeze read as a jump.
- **The last resort** (`BotVisit.LetOut`, #2342): a bot that gives up its way *back* used to start that way again, for hours. Now it is walked out along the walkable surface whatever
  holds it (`BotGlideOut`, at walking pace: no jump to see), and one the surface does not lead out from within 2.5 m is put at the door only when no human sees it there or at the door
  (`BotDirector.Unseen`, rays from every human's eyes, through the door too). `BotVisit.Rescues` counts them. The outdoor hops of a wedged bot (`BotSkills`) wait for `Unseen` as well,
  but for bots playing a round (`Rounds.PlayingIn`: battle royale keeps its own pace).
- **A pass ends in a crowd** (#2342): bodies that walked through each other at the door turned solid again while still pressed together, and the next move threw one 0.4 m aside in a frame.
  `GiveWay` hands such a pair to the easing apart (`FootPlayer.Overlap.cs`).
- **A client sees the bots in its building with every door shut** (#2342): `FootPlayer` asked for the space of a body's multiplayer authority, and a bot's is the server, which is in none.
- **`BotDoorsNear(bot, radius)`**: the server's `DoorIndex` is empty (it builds no building meshes, and one static
  index cannot hold every region's frame), so the doors come from the tiles' own data, `ComputeDoors` on the terrain
  grid as a client's tile build makes them, once a tile, on a worker. Flat-world tiles only; building sites are left
  out (an office is containers up stairs).

## The bot side

- **`InteriorNav`**: one floor's rooms as a graph whose edges are the doorways and arches (≥ 0.6 m), to choose where to
  go. A room's neighbour through an opening is the room half a metre past its centre, so a cut whose `Other` was never
  set still links. Windows and street entries are no ways. `Reachable` (nearest first), `RoomAt`, `Middle`.
- **`BotVisit`** (a skill any brain can run): Find (the nearest door within 150 m not tried) → ToDoor (`MoveTo` the
  doorstep 1.2 m out, or 0.7 m past the foot of its steps (`BotDoorStoop`), from the door's frame once Ready; arrive 0.9 m, a stoop stops a body short) → In (a plain wish
  at the sill: `MoveTo` takes the facade beside a doorway for a wall and follows it away; a body beside the doorway or its steps goes out and round first: straight at the sill it
  pressed against the steps' end until the visit ran out, and every guest for the convention hotel's side door did, #2342) → Walk (to a room as far in as
  the doorways go that the surface reaches, along `BotPath`'s points straight, never `MoveTo`: its 2.2 m wall ray met a
  wall before nearly every corner of a path and followed it off the path, and its jump at a ledge mantled onto tables;
  no headway in 2 s asks the way again from where it stands) → Linger (4-10 s) → Back (`BotPath` to 0.8 m inside the
  door, from any floor) → Out. A phase over 45 s (the walk to the door gets its length at 1.2 m/s on top, the ones inside their way's at 0.6 m/s: the
  convention hostel's canteen is further than 45 s from its door, #2342)
  gives up: the door is not tried again, and a bot inside goes back out. The give-up line prints the plan point, the
  room, the leg and what a knee-high ray meets.
- **`WanderBrain`**: one goal in six, after a pause, is a visit in play; every goal with `--botsindoors`; never in a
  test run otherwise, so `botcheck` and the others keep a stroller. After a visit it strolls 20 s before the next one,
  and a door visited (or given up on) is not taken again: the first version walked straight back in after 2 s, which
  read as a body caught in the door (and failed the check's "it stands on the street").
- **Venues find a bot's body by its id** (`InteriorManager.PlayerBody`: `BotDirector.Get`): a bot's node is `npc_1_n`,
  so `LocalOf`, `NearDoor` and the venues' `Near` checks judged no body for a bot before.

## Check

`tools/botindoorcheck.sh` (net): a dedicated server (`--generated-world`) with one bot and `--botsindoors` at a
generated village (2586561,1115543); two clients each see the bot's space become a house's, its body in the interiors'
space standing (not falling), walking at least 2 m inside, then the street again and standing on the ground. `SHOTS=<dir>`:
client A in a window keeps 5 m behind the bot and saves its last frames before it steps through the door
(`bot_in_NN.png`, `--botindoorshot`), everyone on 15 July at noon without occasions.

`--botindoorsolo --botdoorcrowd` (quick, offline, thirty bots) and `tools/botdoorcrowdcheck.sh` (net, #2342): twelve bots (`--botssamedoor`) go in and out by one door of the town fixture and the player walks in and out among them, as a
client among remote copies (`BotDoorCrowd`). A bot on a visit passes through other bodies (`FootPlayer.PassingDoor`), and the local player through a bot at a street door
(`InteriorManager.BotGivesWay`): solid, a crowd at a doorway one body wide held for ever. `BeforeMove` is the local player's only; a bot crosses by `BotPass`.
The quick one ends with `--botstuck` (alone with that flag): a bot walled in inside is walked out without a jump, and one on a ledge no way leads to stays while the player looks and is put at the door once they are gone.
  Both count that bot's own let-outs (`BotVisit.RescuesOf(id)`): `BotVisit.Rescues` is every bot's, and the crowd's others are let out meanwhile (3-4 during the 90 s on the
  ledge in 2 runs of 8), which read as the ledge bot moved while seen; the first half passed on another bot's let-out too.
- **A way's point is reached at its own height** (`BotVisit.LegHeight`, 1 m, #2342): a way asked from a ledge starts at the surface's point under it; taken as reached at once,
  it set the count of tries back on every new way, and the last resort never came. Seen once the check counted the ledge bot's own let-outs.

`--furconbots --botsoak` (real tiles, by hand, headless with `--fixed-fps 60`: the game's own 1/60 s steps as fast as the machine goes): the convention's crowd of 30 for `--botsoak-seconds` (7200)
of game time while the programme goes round; fails on a bot inside that keeps within 1.5 m for over a minute away from its goal (`JAM`) or is over 300 s on one way (`SLOW`).

## Not yet

- Upper floors and cellars as goals: the surface goes there by the stairs (checked for every room of both convention buildings, `--furconinside --real`), but a visit picks ground-floor rooms. Lifts no.
- Inner doors: the server's interior has no leaves, so a bot walks through a shut flat or washroom door; nav takes
  every doorway as open. In a building with room doors (`terrain/room-doors`, the convention's hotel) it opens them instead: `BotVisit` asks
  `InteriorManager.BotRoomDoor` before each step along its way, which opens the shut door the next 2.6 m go through and has the bot stand clear of the leaf until it has swung
  (time that does not count as no headway).
- Earth leaves' buildings (stand-in tiles) are not found by `BotDoorsNear`.
- Chairs, loot, venues: the seams are there (`bot-capability-map`); no brain uses them yet.
