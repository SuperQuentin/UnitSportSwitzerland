# Building (#274, part 4 of the #270 epic)

- **Hammer** (`ItemId.Hammer` 150, `ItemUse.Build`; workbench: 2 scrap metal + 1 planks; in the Battle Royale
  starting kit with 15 planks). Held: a ghost (`BuildTool.Step`, drawn by `BuildGhost`, see "The ghost explains itself")
  where the view points, with a line naming the piece and its cost. **Use** builds, **Aim + Use** takes back your own piece (full refund; the outline and tag of "Take back mode" below show which),
  **Aim + wheel** picks the piece, the **mouse wheel** or **R** turns it, **Aim + R** changes material. The hammer
  **stays out** until the player puts it away: no idle holster, no sprint-start holster (#3092; the playtest's "put away
  by itself" was both: 8 s idle, and a jump or a step while sprinting reading as a new sprint). Plain wheel (#3092):
  wheel up turns one quarter clockwise seen from above, down the other way, one step per 0.12 s (free-spinning
  wheels), consumed even on a floor or pillar; the camera zoom stays on = and - (`ItemController.WheelClaimed`); in
  take-back mode the wheel zooms as usual. R is the travel picker on
  foot: with the hammer in a usable hand `ItemController` takes it first (deeper node, handled), and `ClientWorld` ignores a key R
  then (#2448: also with the build wheel open, which holds the focus), so put the hammer away to travel; the corner key list shows no
  "Travel" row meanwhile (`ItemController.HammerOut`). The quick menu, VR wrist and touch More Travel entries send an action event
  (not R), so they still open the picker. On a pad: a tap of D-pad up turns (`build_turn`, on release, Aim held or not; a hold opens the wheel),
  Aim + D-pad left changes the material (#2448, `ItemController.HammerAimPad`; `InventoryUi` yields its quick wheel), Aim + D-pad
  right picks the piece; VR: `xr/vr-action-map`. The **build wheel** (#2414) is the way to pick both: see below.
- **Going up** (#3092, `StructureVisuals.Pop`, display only): a piece that goes up while you watch (`live` from the server
  or offline) is whole at once (colliders, support, aim); only its mesh drops the last 14 cm (a floor rises 7 cm) from
  93 x 88 x 93 % with a Back ease over 0.3 s, with a short puff of dust; at most 6 at once; none with "Reduce motion",
  on a load, a join, coming into range or a match prefab (`live` false). It replaced the grow-in over the material's
  build time (the strength still takes that long on the server: nothing on screen says so now). Online the placer has
  no prediction: the piece appears with the server's `AddPiece`, one round trip after Use (the materials leave at once).
  A node tween, no mesh is rebuilt.
- **Ring order** (#3092, `BuildWheelLogic.Order`): clockwise from the top Roof, Window wall, Wall, Door wall, Floor (bottom),
  Half wall, Stairs, Pillar; sectors and Aim + wheel both walk it. `PieceKind` / `BuildGrid.Kinds` keep the saved and sent order.
- **E opens the wheel** (#3092): with the hammer out and nothing to use (`TryInteract` false, no downed team-mate to revive),
  `interact_mount` on a keyboard holds it; only the action that opened the wheel closes it, and while E holds it E does not
  step the material (Q and the mouse wheel do). Pad Y stays the travel picker's.
- **The storey stood on** (#3092, `BuildPick.OnStorey`): standing on a floor, a piece that is not a floor, aimed at no
  piece, goes on that floor's storey: where the view crosses it if the cell holds it, else the furthest cell along the
  view that does. A look more than about 20 degrees up, or steeper than 55 degrees down past the floor's edge, is left
  alone (that is how the storey below or above is meant), as is looking straight at any piece.
- **A collapse is one event** (#3110, `StructureVisuals.Crash`): data, meshes and colliders of every fallen piece go at
  once; what is seen and heard is gathered over the frame and started at its end: at most `MaxBursts` 12 bursts of debris
  spread over the heap and `MaxCrashes` 4 crashes 0.09 s apart (one piece: one of each, as before); one chip mesh a
  material, shared. Before, 200 pieces falling cost a frame of 60 to 70 ms (about 0.18 ms a burst). Measured after:
  no frame over 20 ms at 54 or 200 on a quiet machine (windowed, real audio). The support search is not the cost: `Falling` at 400 pieces
  0.1 to 0.3 ms, only when the aim or structure changes, so nothing is precomputed.
- **Saved off the main thread** (#3110, `JsonStore.SaveAsync`): the playtest's 4.4 s freeze on a 54-piece collapse was
  the main thread waiting (47 ms of CPU), not computing; a synchronous save was measured at 1.6 s on a busy disk.
  `Load` flushes the writer first; `Main` flushes on quit.
- **Build wheel** (#2414, `BuildWheel`, drawn on the shared `Ui/Radial` like `player/emote-wheel`, which refuses to open with
  the hammer): hold `emote_wheel` (B; pad D-pad up; VR right stick up, which `XrPad` sends as D-pad up) with the hammer in a
  usable hand, or the **middle button** (#3092, `build_wheel`, rebindable): `BuildWheel._Input` takes its press first,
  so it is not the shoulder swap (H still is) or the match's ping; let go within 0.25 s with nothing aimed or changed
  it is passed on as a ping (`BrManager.PingCrosshair`, nothing outside a match). Ring: the 10 `PieceKind`s in `BuildWheelLogic.Order` (clockwise from the top: Roof, Window wall, Wall, Door wall, Half wall, Floor at the bottom, Stairs, Corner left, Corner right, Pillar), each with a `PieceIcons` silhouette, its name and
  `×N` (what the pack pays for in the shown material); one the material does not make (sandbags: walls only) or the pack
  cannot pay for is dimmed with the reason in words under its name, never removed (an unaffordable one can still be picked,
  the ghost then says what is missing; one the material does not make cannot). Middle: the aimed piece (else the current,
  marked "current piece", and a band on its sector) with have / need per item. Under the ring: the 4 materials, the
  chosen one framed, bold and pointed at; the hint comes from `InputHints`. Fifth, set apart by a wider gap and an icon (a
  turning-back arrow), red like its outline: **Take back** (#2434, see "Take back mode"). Aim: mouse (virtual stick), right stick, VR right
  hand. Material: mouse wheel, Q / E, `ui_left` / `ui_right` (D-pad, left stick, VR left stick), round the five choices; the counts follow. Letting go picks
  the aimed piece in the shown material (`BuildTool.Pick`; the turn is kept for the same piece, reset for another); nothing aimed keeps the piece and a material it
  allows; Esc / pad B cancels both; putting the hammer away, mounting or losing control closes it as a cancel. Open it
  holds `UiFocus` (no Use, no camera, no walking keys: as the emote wheel). Pad: `ItemController.StepPadTurn` tells a tap
  (turns on release) from a hold (`PadHolsterHold`, opens, no turn) with `TapHold`; keyboard R turns and B opens at once.
  The decisions (counts, reasons, what closing applies, tap or hold) are `BuildWheelLogic`, unit-tested in
  `BuildWheelLogicTests` (`StepChoice`, `Decide`); `--buildcheck` drives the real input events. Redrawn only on change; closed it does not process.
  The centre HUD line (`BuildTool.HintText`) is rebuilt only when its inputs change, and names the wheel.
- **Holding still** (#3092, `BuildTool.Aim`, the pure part `BuildAimLogic`, `BuildAimLogicTests`): before, a new
  structure's frame came from the exact view yaw and hit point, so it slid with every movement; a slot flickered at
  borders; and the ghost was aimed before the body moved its camera (one frame late). Now: a new structure's spot is
  on a half-cell lattice at the ground's height there, its yaw faces the player in 15 degree steps (4 degrees of
  hysteresis); the held slot is left only when eight rays 0.022 rad round the view all give something else (or it
  became no good); the ghost is aimed in `BuildTool._Process` (priority 50, after the camera); Use builds the aim
  last drawn (`Last`) unless the piece or a structure changed since. Held state drops with the piece, material,
  turn, `Structures.Revision`, origin shift and putting the hammer away.
- **Facing** (#3092): stairs and roofs climb away from the player (the line to the cell's middle; within 1.5 m the
  view; kept 8 degrees past a diagonal). An edge piece aimed within 0.6 m of an edge takes it; in the middle of a
  cell, standing in it the edge in front, from outside the edge nearest the player (the far one when the near one
  cannot take it and the piece is not turned). The turn (`Turned`) is added on top and resets with a new piece kind.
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
  (Aim, or the mode) shows no ghost at all, so no grid, arrow or stability tag: the take-back outline and tag replace them. The tag is world space (`Label3D` + a billboard shader quad, no depth test), scaled
  to a constant size on screen, so a headset reads it without the VR panel and a phone gets the same proportions.
  Built once (meshes, shaders), a frame only moves nodes; shader parameters, texts and visibility are set on change.
  **Support is cached** (`BuildTool.Judge`, 4 answers, `SupportRuns` for probes) by structure, its `Structure.Rev` (a new
  number whenever a piece is added or taken, in `PutPiece` / `DropPiece`) and the piece, because the aim asks every frame
  and twice when the first slot is no good; the slot alone is not the key. `Structure.Grid` is rebuilt only when `Rev` moves.
- **Take back mode** (#2434; display `TakeBackMarks` + `BuildGhost.ShowTakeBack`, decisions `TakeBackLogic` and `BuildWheelLogic.Decide`,
  unit-tested in `TakeBackLogicTests` / `BuildWheelLogicTests`). Chosen as the wheel's fifth material-row choice (letting go enters it
  whatever is aimed, piece and material kept; the wheel opens on it while it is on; a material and letting go returns to
  building; Esc changes nothing; Q / E, the wheel, D-pad and the left stick wrap round the five). While it is shown the sectors
  are dimmed and the middle says what it does. **In the mode** (`BuildTool.TakeBack`): no ghost, grid or arrow; the piece looked at
  (`Aim(pickUp: true)`, same ray as before) is outlined: a thick red frame round its box (unshaded, over everything, so it reads in
  Cartoon, PS1 and Realistic, day and night) and a red tint on its own mesh, with BuildGhost's world-space tag over it saying
  "Take back" and what comes back ("+5 Wood planks": the full refund). A piece that cannot be taken gets a thin grey frame, a hatched
  grey tint and the cross with the reason, from the server's own rules (`Structures.ServeRemove`: "That is not yours." from the
  owner name on the piece against `Structures.MyName`, the name the server gave you (the chat's tag names; "local" offline), "Too far
  away." past `Structures.Reach`; a name not known yet leaves it to the server).
  **What falls**: `BuildGrid.Fallen` of the structure without the piece (`TakeBackLogic.Falling`), worked out only when the structure's
  `Rev`, the aimed slot or the answer changes (`BuildTool.FallRuns`), marked with thin orange frames and tint (the first 24; the tag
  still counts them all) and said as "3 pieces will fall, lost". **Truth about their materials** (`Structures.Break`, unchanged): a
  pick-up refunds only the piece taken; what falls is refunded to nobody, and only in a match does 40 % of its materials
  (`Structures.RubbleShare`) stay as rubble to loot, which the tag says ("..., 40% left as rubble"). **Use** takes the aimed piece back
  (`BuildTool.Use`, the same `RequestRemove` as Aim + Use); the centre line says "TAKE BACK MODE" and how to build again. R does
  nothing in the mode; Aim + wheel / Aim + R still pick the piece and material kept for building. The mode ends when the hammer is
  put away (another item, holstered, no body: `ItemController`); the hammer is never auto-holstered (a manual put-away
  ends it). **Aim + Use** keeps working with no mode: while Aim is held the same outline, tag and (changed) centre line show. Nothing
  is built per frame: the frame and tint meshes are cached per piece and material, the marks are a pool of 25, a frame only moves
  nodes when the structure moved. The server, its messages, the refund, reach and permissions did not change.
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
- **Corner stairs** (#3109; `PieceKind.CornerLeft` / `CornerRight`, mirrors, turning as a walker going up sees it): one
  piece over an L of three cells, one storey high. Cell A (the piece's `Slot`, where the hammer aims) has a flight up half
  a storey, climbing `Dir`; cell B, straight ahead, is a flat platform at half height; cell C beside B has the second
  flight, climbing `BuildGrid.ExitDir` to the next storey's floor. The fourth cell stays free. One click, one cost (twice
  plain stairs: 10 planks / 16 stone / 8 scrap + 4 screws; no sandbags), taken back or destroyed whole; HP 1.5x stairs (a
  break takes the whole way up with it, so a bit less than twice). **Occupancy**: `BuildGrid.Slots(piece)` = the three
  volumes and the inner edges A-B and B-C (a wall there would block the way); every "is it taken" goes through
  `BuildGrid.Overlaps`, never `Slot ==`. `Piece.Slot` stays the piece's one key (`Structure.Pieces`, the collider's meta,
  the wire, the save). **Support**: the entry edge and the platform cell's middle at the foot, the exit edge at the top.
  **Ground**: legs under all three cells' corners; the server checks all three. Reach for taking back and hits is to the
  nearest cell. Model: solid four-step flights and platform, smooth ramps meeting the platform flush; ghost arrow bent
  along the way up; take-back frames the L, not the free cell. A floor built over it lowers the headroom as over plain
  stairs. Protocol 129. An older build loading a save skips the kind it does not know.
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
- **Controls**: the mouse wheel (either way) or `build_turn` (R; a tap of D-pad up) turns (nothing in take-back mode), Aim + `build_turn` changes the material, Aim + `next_item`
  (wheel, D-pad right) the piece; `emote_wheel` or `build_wheel` (middle button) held is the build wheel (above), whose fifth choice is take-back mode; Aim + Use takes back.
- **Not yet**: road / property restrictions in free roam (only "not indoors"), doors that open, building off a
  structure across another structure's grid.
- **Checks**: `tools/test.sh unit` (`BuildGridTests`); `--buildcheck --systems ui,physics,build` (offline:
  real aim/Use path, a hut of every piece and material, refusals, the span row, six floors chained out over a raised
  platform's edge by Use (level look, down past the edge, down at the last floor) and the seventh refused, a capped hit ignored, the grown
  metal wall breaking on the 5th 120 hit and its 8 floors falling, a real shot trace, a refunded pick-up,
  the ghost's stability on each floor of the span (Solid, Weak, Last one), the reason at the ghost and not at the centre,
  the support not recomputed while nothing changes and recomputed when a piece is added, an arrow only on the pieces a turn
  rotates, the centre line keeping the reason with no ghost, take-back mode (wheel on keyboard and pad, the wall outlined with its
  two floors falling and the tag text, no recomputation while still, another player's wall refused and marked differently, Use takes
  the wall back with 5 planks and nothing for the floors, Use builds nothing in the mode, R does nothing, Aim + wheel / R still work,
  the wheel opens on it, leaving it by a material, Esc keeping it, another item or holstering ending it, Aim + Use with the same
  outline), a collapse (`BuildProbe.Collapse`; `--buildcheck collapse` runs it alone, `shots` writes `collapse_*.png`: one and 54 pieces on one pillar gone at once
  with their colliders, bursts and crashes bounded), cleanup; `shots` + windowed (+ `--view first`, `--world fixture
  --time 12` for a lit scene) writes `test_output/build_*.png`, `build_ghost_*.png` for the ghost, `takeback_*.png` for take back; for the terrain add `--chunks <main>/terrain_chunks --systems ui,physics,build,terrain,sky`; `tag=<name>` ends the file names); `tools/buildnetcheck.sh`
  (tier net: B joins after A built, snapshot + drawn, B refused damaging/taking A's pieces with PvP off, A's own
  wall breaks and its shared floor stays, everything gone at the end on both).
