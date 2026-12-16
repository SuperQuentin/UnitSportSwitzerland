# Building (#274, part 4 of the #270 epic)

- **Hammer** (`ItemId.Hammer` 150, `ItemUse.Build`; workbench: 2 scrap metal + 1 planks; in the Battle Royale
  starting kit with 15 planks). Held: a ghost (`BuildTool.Step`, drawn by `BuildGhost`, see "The ghost explains itself")
  where the view points, with a line naming the piece and its cost. **Use** builds, **Aim + Use** takes back your own piece (full refund),
  **Aim + wheel** picks the piece, **R** turns it, **Aim + R** changes material. R is the travel picker on
  foot: with the hammer in hand `ItemController` takes it first (deeper node, handled), so put the hammer away
  to travel. On a pad: a tap of D-pad up turns (`build_turn`, on release), Aim + D-pad up changes the material, D-pad
  right (Aim +) picks the piece; VR: `xr/vr-action-map`. The **build wheel** (#2414) is the way to pick both: see below.
- **Build wheel** (#2414, `BuildWheel`, drawn on the shared `Ui/Radial` like `player/emote-wheel`, which refuses to open with
  the hammer): hold `emote_wheel` (B; pad D-pad up; VR right stick up, which `XrPad` sends as D-pad up) with the hammer in a
  usable hand. Ring: the 8 `PieceKind`s in enum order, first at the top, each with a `PieceIcons` silhouette, its name and
  `×N` (what the pack pays for in the shown material); one the material does not make (sandbags: walls only) or the pack
  cannot pay for is dimmed with the reason in words under its name, never removed (an unaffordable one can still be picked,
  the ghost then says what is missing; one the material does not make cannot). Middle: the aimed piece (else the current,
  marked "current piece", and a band on its sector) with have / need per item. Under the ring: the 4 materials, the
  chosen one framed, bold and pointed at; the hint comes from `InputHints`. Aim: mouse (virtual stick), right stick, VR right
  hand. Material: mouse wheel, Q / E, `ui_left` / `ui_right` (D-pad, left stick, VR left stick); the counts follow. Letting go picks
  the aimed piece in the shown material (`BuildTool.Pick`, turn kept); nothing aimed keeps the piece and a material it
  allows; Esc / pad B cancels both; putting the hammer away, mounting or losing control closes it as a cancel. Open it
  holds `UiFocus` (no Use, no camera, no walking keys: as the emote wheel). Pad: `ItemController.StepPadTurn` tells a tap
  (turns on release) from a hold (`PadHolsterHold`, opens, no turn) with `TapHold`; keyboard R turns and B opens at once.
  The decisions (counts, reasons, what closing applies, tap or hold) are `BuildWheelLogic`, unit-tested in
  `BuildWheelLogicTests`; `--buildcheck` drives the real input events. Redrawn only on change; closed it does not process.
  The centre HUD line (`BuildTool.HintText`) is rebuilt only when its inputs change, and names the wheel.
- **The ghost explains itself** (#2429, `BuildGhost`, display only; what it decides is `BuildGhostLogic`, unit-tested in
  `BuildGhostLogicTests`). Four things, none by colour alone: (1) **where**: a faint grid of the 2.4 m cells (7 x 7, fading
  with distance, the aimed cell's border stronger) on the aimed storey, a dark band under a light line so it reads on snow
  and grass; (2) **which way**: an arrow painted on the cell's floor only where a turn rotates the piece in place, i.e. the
  stairs' climb and a roof's ridge (double-headed). Edge pieces show none (R picks another edge of the cell, and a window or
  door wall is the same from both sides), nor do floors and pillars (`BuildPick.SlotAt` ignores the turn / a pillar ignores
  `Dir`); (3) **how stable**: `BuildGrid.Check` is `CannotPlace` that also returns the support distance in span units (0 on
  the ground or resting on something that is; up to the material's span: no second support computation, no rule changed);
  `BuildGhostLogic.Level` turns it into Solid (at least half the span's strength left), Weak, or **Last one** (the span's
  end: it stands, nothing more can hang off it). The ghost is green / yellow / orange, and over it a world-space tag with
  the word and a bar; (4) **why not**: red, hatched stripes in the shader, and the tag shows a cross and the reason. The
  reason is shown once: the centre line (`HintText`) keeps it only when there is no ghost (`CentreReason`). Taking back
  (Aim) hides the grid, arrow and tag. The tag is world space (`Label3D` + a billboard shader quad, no depth test), scaled
  to a constant size on screen, so a headset reads it without the VR panel and a phone gets the same proportions.
  Built once (meshes, shaders), a frame only moves nodes; shader parameters, texts and visibility are set on change.
  **Support is cached** (`BuildTool.Judge`, 4 answers, `SupportRuns` for probes) by structure, its `Structure.Rev` (a new
  number whenever a piece is added or taken, in `PutPiece` / `DropPiece`) and the piece, because the aim asks every frame
  and twice when the first slot is no good; the slot alone is not the key. `Structure.Grid` is rebuilt only when `Rev` moves.
- **Aiming** (`BuildTool.Aim`; the pure picking is `BuildPick`, unit-tested in `BuildPickTests`, #2398): the slot is the
  cell of the view ray's end (`BuildPick.SlotAt`), on the structure looked at or one within 4 m, else a new one. So that
  floors chain out in the air, a slot is *attached* when it is free and the structure alone holds it
  (`CannotPlace` with `Grounded=false`: it touches a piece and is within span; the final piece still gets its true
  `Grounded` from `Ground`). Floors: (1) where the ray crosses a storey plane near a piece before its end or hit and that
  cell's floor is attached, that cell, even over the ground hit behind it; (2) looking at a floor already there, the first
  attached cell of the same storey within a cell along the view; (3) looking out level, nothing hit, the furthest attached
  cell of the storey the player stands on within reach, or if the span ends, the cell that only touches, red with
  "Nothing holds it up". Walls, stairs, roofs, pillars keep their slot when valid; with nothing hit and no valid slot,
  the first attached slot walking back from the ray's end. Anything else is as before. A structure is skipped unless a
  piece lies within ray length + 4 m + 2 cells of the eye (no grid list per frame for far ones). Bots do not build.
- **Rules are plain C#** (`src/Build/BuildGrid.cs`, unit-tested in `BuildGridTests`): 2.4 m cells and storeys;
  `Slot` = cell + class (floor, edge, volume); an edge is stored on its cell's −Z (0) or −X (3) side only
  (`Slot.Edge` normalises). Pieces: floor, wall, window wall, door wall (open doorway, no leaf), half wall,
  stairs (45°, the foot limit is 52°), gable roof, pillar. Materials: wood (5 planks, 150 HP, 2 s, span 6),
  stone (8, 300, 4 s, 4), metal (4 scrap + 2 screws, 500, 6 s, 10), sandbags (3 gravel bags, 400, walls only,
  span 2). Half wall / pillar: half the cost (rounded up), 0.6× HP.
- **Support**: pieces touch at points of a half-cell lattice (`Touches`: a floor's edges and centre, a wall's
  foot, top and sides, stairs' low and high edges, a pillar's foot and top). A 0-1 shortest path from the
  grounded pieces: resting on something (a wall on a floor, a floor on a wall's top, stairs on a floor) costs 0,
  hanging off sideways costs 1; past its material's span a piece falls and holds nothing. A wall on the edge
  between two cells carries the floors on both sides. `Fallen` after a break = what collapses (debris).
- **Grounded** (client `BuildTool.Ground`, server `Structures.GroundOk` where it holds the terrain): the foot no
  more than a storey above the highest ground under it, not buried more than 1.2 m, legs at most 6 m
  (`StiltMax`). Grounded pieces get legs down to the terrain (`StructureVisuals.Legs`, retried while the
  terrain streams in, with colliders). A piece a storey or more up must rest on others.
- **Growth**: a piece starts at a tenth of its HP and grows to full over its material's time (`GrownHp`); the
  mesh grows up out of its foot over the same time. A fresh wall breaks easily.
- **Network** (`Structures` at `World/Structures`, the `PlacedObjects` model): server-owned; RPCs `AskBuild`,
  `AskRemove`, `AskHit` → `AddStructure`, `AddPiece`, `SetDamage`, `RemovePieces`, `RemoveStructure`, `Clear`
  + `Answer`; the whole list to a joining peer. Server checks: piece valid, ±48 cells, storeys −4..24, reach
  9 m from the body to the piece's centre, 400 pieces per owner (300 in a match), grounded plausible,
  `CannotPlace` (slot free, material allowed, stands). The builder pays first (`TakePlain`) and is refunded on a
  refusal. Free-roam structures saved to `user://structures/server.json` (offline `offline.json`), kinds and
  materials by name; match ones in memory, swept 2 s after `BrState.Running` ends.
  Owners are player ids (`Net/PlayerIds`, #1359): clients get the name as it is now (`OwnerName` beside the id is only a fallback); an old name-keyed save is re-owned on `Identified` (`ClaimLegacy`); an unproven peer is refused.
- **Damage**: the shooter's own ray (`BuildTool.TryHit`, from `ItemController.Shoot` and the knife) meets a
  piece first → `SendHit` with `DamageAt × pellets × 0.8` (pellets mostly land that close). Server: capped at
  the weapon's `MaxHit` (shotgun 121.5), the owner may always, others only with `/pvp on`; in a match any
  living entrant (`BrManager.Playing`). Player shots already stop at any non-player collider, so cover works.
- **Switchable**: `Systems.Build` ("build"); null-safe users (`Structures.Instance?`).
- **Interest** (#359): a peer is sent a structure (whole) when its body comes within 1.2 km of the structure's
  origin, and it is taken back past 1.5 km (`Structures._known`, swept every 2 s; new structures go to peers
  in range, changes only to peers that have it).
- **Controls**: `build_turn` (R; a tap of D-pad up) turns, Aim + `build_turn` changes the material, Aim + `next_item`
  (wheel, D-pad right) the piece; `emote_wheel` held is the build wheel (above).
- **Not yet**: road / property restrictions in free roam (only "not indoors"), doors that open, building off a
  structure across another structure's grid.
- **Checks**: `tools/test.sh unit` (`BuildGridTests`); `--buildcheck --systems ui,physics,build` (offline:
  real aim/Use path, a hut of every piece and material, refusals, the span row, six floors chained out over a raised
  platform's edge by Use (level look, down past the edge, down at the last floor) and the seventh refused, a capped hit ignored, the grown
  metal wall breaking on the 5th 120 hit and its 8 floors falling, a real shot trace, a refunded pick-up,
  the ghost's stability on each floor of the span (Solid, Weak, Last one), the reason at the ghost and not at the centre,
  the support not recomputed while nothing changes and recomputed when a piece is added, an arrow only on the pieces a turn
  rotates, the centre line keeping the reason with no ghost, cleanup; `shots` + windowed (+ `--view first`, `--world fixture
  --time 12` for a lit scene) writes `test_output/build_*.png`, `build_ghost_*.png` for the ghost); `tools/buildnetcheck.sh`
  (tier net: B joins after A built, snapshot + drawn, B refused damaging/taking A's pieces with PvP off, A's own
  wall breaks and its shared floor stays, everything gone at the end on both).
