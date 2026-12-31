# Terrain scan (`src/Items/TerrainScan.cs`, `TerrainScanner.cs`, #3292)

Use with the smart binoculars in hand, outdoors: a ring runs to 80 m and leaves marks for 8 s; recharge 6 s. Refused
indoors and in a tunnel. No new item; the workbench recipe for the binoculars already existed (`Recipes`).

## Classes (`TerrainScan.Classify`, pure, `TerrainScanTests`)

The limits are the walk's own constants, never copies: `Player/WalkRules` (read by `PlayerWalk` and `FootPlayer`) and
`Wading.SwimEnter` (read by `PlayerSwim`). Change one and the marks follow.

| Mark | Class | Rule |
|---|---|---|
| green dot | easy | the rest |
| yellow triangle (tip uphill) | steep | average slope past `WalkRules.SlowestClimbDeg` (38.7°: climbing at its slowest), or a facet alone past `StandMaxDeg` |
| red cross | too steep | facet and ±2 m average past `StandMaxDeg` (52°), as `PlayerWalk.TooSteep`, or a facet past `FacetFloorDeg` (a wall) |
| blue waves | deep water | more than `SwimEnter` (1.35 m) of still water; the mark floats on the surface |
| violet jagged bar | crevasse | a strip of `Crevasses.At`, only where `TogetherService.CrevasseCanOpen` (setting and server on, glacier cover, bridge not broken) |

**Shallow water is walkable ground**, on purpose: up to `SwimEnter` (1.35 m over the bed, against the still level) a player wades,
so the mark keeps its class (mostly a green dot) and floats on the surface. Green dots on a lake next to blue waves are the
wading strip along the shore (measured in Geneva: 0.3 to 1.3 m).

## Drawing

- One `MultiMesh` of flat quads (`shaders/scan_marks.gdshader`; shape and colour by `INSTANCE_CUSTOM.x`), tilted to the
  facet, lifted 7 cm and pulled toward the eye along the view ray (no z-fighting, no screen shift), curved with the world.
  Lattice fixed to LV95: every 2 m to 30 m, every 4 m to 80 m; crevasse strips every 1.2 m on their own.
- The ring (`shaders/scan_ring.gdshader`) is a box that paints a band from the depth buffer: it follows whatever is
  drawn, bridges included, with no mesh to build.
- Built once, nearest first, at most 1 ms a frame (`[scan]` log line: total, frames, worst). Well ahead of the ring.
- A child of `ItemEvents` (plain Node), so an origin shift carries it; heights are asked in the scanner's own frame.
- **Bridge decks** get their own marks over the ground's (which the deck hides from above): a ray down on the collision
  (`TerrainScanner.Deck`; ground and road bodies, up-facing, 0.6 m over ground or water, two side probes so no pole or wall
  cap), flat and earth worlds alike. So only where this client has collision (near its own player): a distant peer's pulse
  marks the ground only. `RoadSurfaces` (#3280) answers in plan, without a deck's height, so it is not used.
- **First pulse:** `TerrainScanner.Warm` (world load) makes one scanner and its resources on the main thread (the node class
  cost 3 to 13 ms, the materials 6 ms on first use) and JITs the pulse's methods on a worker; the lattice is listed on a worker too (1.4 to 2.4 ms on first use). Before: worst frame 5 to
  50 ms; after: about as a later pulse.
- Same unshaded look in every style.

## Network

`ItemEventKind.ScanPulse = 15` (protocol 140): position and direction only. Each peer builds its own marks from its own
ground (`ItemEvents.Ground`), with its own crevasse setting. The server relays and builds nothing. A peer's pulses faster
than half the recharge are ignored; at most 4 on screen, one per peer.

## Checks

`--scancheck --chunks fixture:scan --systems ui,terrain,physics,adventure` (quick), `tools/scannetcheck.sh` (net).
`--scancheck shots` windowed on any ground: `test_output/scan_{ring,marks,above,close,bridge}.png` (bridge where a deck was marked). Fixture: `Fixture/FixtureScan.cs` (it has a bridge).
