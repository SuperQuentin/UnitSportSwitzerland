# Bots (`src/Bots/`)

Index only: one line per note in `docs/notes/bots/<name>.md`. Read a note only when the task touches
its topic; search with `grep -ril <word> docs/notes/bots`. Every new action, item, mount or
interactable is decided for bots too: `docs/notes/general/new-feature-bots.md`.

- `architecture` — server-run FootPlayer (authority 1, `npc_1_n`, id -(1000+n), `BotData`), layers: body seams (`WalkControls`, `FootActions`, facing), `BotHands`, `Bot.Inventory`, `IBotBrain` per mode (`WanderBrain`), `BotProfile`, `BotDirector` (LOD, `Died`/`Downed`), `BotTag`, relay filters on server-run bodies
- `server-collision` — `ChunkManager.CollisionByRadius`: collision within 300 m of a bot (look-ahead, none in the air, released at 400 m), proxies plain anchors, roads/holes/trees on the server; per server region since #1456 (`net/server-regions`); interiors still open
- `brain` — BrBrain (phase 2): BotSenses (sight cone + ray, hearing, memory), BrTactics scores (pure), BotSkills (MoveTo with wall following, crate takes), streets (RoadNetwork.Path, GoTo), fighting (reaction, aim error, bands, strafing), the drop (board, jump 0.7 s apart, wingsuit, canopy), play-out
- `vehicles` — phase 3: VehicleManager.Park/ServerClaim on the server, br_v names kept, BotDriving (spot, get in, RaceRoute.BuildAsync, AutoPilot, get out), BrBrain trips over 350 m, `/bot drive`, botcheck's drive; junction rules through the traffic's own step (#2248, `BotJunctions`, `tools/botjunctioncheck.sh`)
- `hits` — players hit bots (targets, server applies `ShotHit`), bots fire (`BotHands`, `PlayerHits` sink, `ItemEvents.ServerHit`/`ServerSend`), PvP lets bots be hit anywhere, never `RpcId` a bot id
- `battle-royale` — `/br bots`, top-up at GO in the first circle, server does death box/down/zone/revive for bots, `BotKills` "10 kills (3 bots)", `[bot]` marks, no careers, ends when no player is left
- `squads` — phase 4: ServerRevive/ServerPing/ServerRecall, team drops (PlanTeamDrops, JumpWith), leader and followers, Revive/Recall/Assist/Ping/Regroup goals, dogtags to a stop inside the circle, `tools/brsquadcheck.sh`
- `server-cost` — the server builds no figure mesh for its bodies (0.8 ms and 180 KB a bot a frame before); 20 bots 17.2 -> 2.5 ms busy; `--botprofile` per-block costs (#842)
- `commands` — `/bot add|arm|fire|clear|list`, `--bots`/`--botsat`/`--botlog`/`--brbots`, `tools/botcheck.sh`, `tools/brbotcheck.sh`, unit tests
- `bot-capability-map` — the living table: every action, item, mount, vehicle and interactable, its seam, server path, sense, skill and status (ok / gap / n/a)
- `interiors` — #1330: bots inside buildings on the server: `InteriorManager.BotWantIn`/`BotCross` (interior collision in the bot's region, freed after 20 s, the door's map, the space broadcast), `BotDoorsNear` (doors from tile data), `InteriorNav` (rooms and doorways as a graph), `BotVisit`, `WanderBrain` visits, `--botsindoors`, `tools/botindoorcheck.sh`
- `offline` — bots run offline too: `ClientWorld.SetUpOfflineBots` (a `Players` container, the world's spawner, `BotDirector.CreateOffline`), torn down when a network game starts; the player is the human (`BotDirector.Local`, `BotWorld.Bodies`); `/bot` offline; free roam only (BR/Versteckis/Aura/Schwingen stay server modes); `tools/botindoorsolo.sh`
- `shuttle-pilot` — a bot flies the shuttle (#1498): `/bot shuttle [moon] [orbit] [km] [turns] [pad=]`, `ShuttleBrain` (to the parked shuttle, the airport's runway, `FlyControls` reading `ShuttlePilot.Input`, parked and out by the hatch), the pilot's trip between bodies (`Clear`/`AimFor`/`Cruise`) and pad landing (`Approach`/`Jets`), offline vs server, `--shuttlebotcheck [moon]`
- `versteckis` — `VersteckisBrain` (#1268): hider spots by kind and cover, flee/moo/decoy/objective; a seeker on honest senses (`VsSuspicion`: moved, out of place, heard, puffs), ring sweep, `tools/versteckisbotcheck.sh`
- `paint-arena` — #2590: server-run bots fill a paint match 4 v 4 (`PaintSquad`, `PaintBrain`, `PaintNav`), same `PaintMatch` verdicts as a client, `/paint bots`, `tools/paintbotcheck.sh`, `tools/paintsim.sh`
