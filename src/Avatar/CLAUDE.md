# Avatars (`src/Avatar/`)

Procedural human, bike and aircraft meshes and their rigs.

Index only: one line per note in `docs/notes/avatar/<name>.md`. Read a note only when the task
touches its topic; search with `grep -ril <word> docs/notes/avatar`.

## Architecture

- `avatars` — Avatars: (`src/Avatar/`): procedural low-poly figures and a road bike, built from two primitives only — a tapered...
- `dance-moves` — Dance moves: breakdance floor sets (Posed/Spun/OffTheFloor), section-aware DancePick, new moves and refinements, `--dancesheet` (#728); the music on the body (level, analysed kick, section, tempo, melody rise/long note via `DanceParams` + `Feel`, `--dancefeel`); joint-level spec per style and move, crowd moves (#261), emotes at `EmoteMoves` + catalog index and the #404 moves (YMCA, chicken, cabbage patch, swim, wave, cheer, salute, shrug); `--emotecheck`
- `riding-position-derived-from-bike` — A riding position is derived from the bike, never eyeballed
- `model-viewer` — `--models`: every procedural model by category, found by reflection from `[Showcase]` builders (prefer a set over the area's registry); `--models,<dir>` screenshots all, names builders with no entry; `--style` (#760); `--modelsclear` cut-outs (#998)
- `judge-model-proportions-long-lens` — Judge model proportions with a long lens: The avatar preview's focus camera sits 9 m back at 13° FOV,...

- `traffic-cars` — #2746: the AI traffic's cars and cyclists are the player's models; their levels are generated from each model (`CarLevels`), lamps in one shader, looks and mix (`TrafficCars`)
- `car-cabin` — Car cabin (#69): hollow body, glass as panes in a second surface, dash/dials/wheel/pedals/mirrors, the driver's seat derived from the body and the figure posed from it; left-hand drive, automatics, the Prius's centre display and HUD, the `TallHatch`/`Liftback` shapes, rounded Cartoon bodies and cabins (`CarMeshBuilder.Rounded.cs`, hull always from PS1) (#760); `--cockpitcheck`
- (`VehicleDeck`/`DeckBuilder`, a vehicle's walkable deck built with its model: see the player note `walk-aboard`)
- `realistic-car-bodies` — Realistic− / + car bodies (#310): one builder fitted to `CarCatalog` (`CarMeshBuilder.Real.cs`, `CarSurface`), per-model `CarLook`, why no downloaded models
- `realistic-heavies` — Realistic− / + pickup, G-Class, buses and lorries (#2967): `RealUte`, `RealBus`, `RealTruck`, and `RealHull.cs`, the skin / patch / wheel toolkit every other realistic heavy vehicle builds on
- `realistic-bikes` — Realistic− / + bicycles and motorbikes (#2864): `CycleParts` primitives, materials by exact colour, `Lacquer`, crankset and pedals as nodes, the rider apart, restyle rebuild
- `heavy-cabin` — Truck cabs and bus driver's place and saloon (#157): hollow cabs with panes, derived seat and flat wheel (hands' reach at `MaxGrip`), air gauge and gear display, binnacle square to the dials, 2+2 bus seats, seat anchors for passengers
- `transit-vehicles` — #2071: the timetabled vehicles behind one factory (`Transit/TransitVehicleModels.Create(kind, livery)`, `TransitVehicleSpec` with door positions): TPG buses and trolleybus from `BusMeshBuilder` (TPG look, poles as nodes up to `RoadCatenary.TrolleyWire`), Tango and Flexity trams; doors, signs, next-stops display, near/far LOD at 150 m
- `aircraft-cockpit` (player) — `AircraftCockpit` + `CockpitLayout` per airliner, `InstrumentCanvas` atlas, `CockpitInstruments` pure math (tier 0), `HumanMeshBuilder.AppendPilot`; builders keep only the static boxes
- `shuttle-model` — The orbiter (#1492): `ShuttleLayout`, `ShuttleMeshBuilder` (superellipse section, hollow crew module with glass), elevons, split-rudder speedbrake, body flap, forward-folding gear and doors, plumes/drive glow/plasma by node scale and one shader parameter, `CockpitLayout.Shuttle`, `DriveSwitch`
- `fursuits` — Fursuits (#2178): `Fursuit` code (versioned bytes, 256-char cap), `FootPlayer.FursuitCode` replicated + `FursuitRegistry` for rides, `GameSettings.FursuitCode`/`--fursuit`, saved designs file, the Character menu's Fursuit tab (`Ui/FursuitPage`, no mesh rebuild per slider tick), bots 1 in 10, `tools/fursuitcheck.sh`
- `fursuit-paint-and-parts` — Fursuit regions, paint layers in a data texture on a per-suit material variant, ears/muzzles/tufts/tails, presets (#2178)
- `skinned-figures` — A moving figure is a `SkinnedFigure` (#1202): its look built once at rest (`HumanMeshBuilder.Skin`), a pose sets bones only (`PoseStride`/`PoseDriver`/…); RS skeleton (mitred joints are not TRS), `Share` for twins and ghosts, `BoundsOf`/`Baked` for what measures meshes, skirt bones per drape point + `skirt_flutter`/`skirt_floor`; `--skincheck`
- `finger-bones` — Hands that open and close: `FigureLook { Fingers = true }` + `SkinnedFigure.SetFingers(l, r)` (0 fist, 0.75 as everyone, 1 open); bare hands and gloves only, off by default, the concert lead has it
- `realistic-people` — #309: the realistic styles' sculpted body (MakeHuman CC0) on the same bones, clothes cut from it by the outfit's own spine/arm/leg lengths; hitboxes stay today's figure's
- `face-mirror` — #2495: first person, a picked face (`HeldFace`), an emote or a dance (zoomed out on the body) slides a small mirror window up at the bottom left (`Player/FaceMirror`, timing `FaceMirrorWindow`): a `SubViewport` on the player's world, a camera drawing `OwnBody.Layer` only, the head effects drawn on that layer for it; not in third person, a ride or VR; `--ownbodycheck`
- `own-body-from-eye` — First person keeps your third-person figure (on foot, a cockpit's head) on `OwnBody.Layer`: eye cameras cull it, mirrors keep it; a `ShadowsOnly` twin on layer 1 casts the shadow (Godot drops shadows of culled layers); `--ownbodycheck` (#833)
- `cockpit-kit` — Wheel, column, dials, needles, lamps, pedals and mirrors of cars and heavies come from `CockpitKit` + a per-vehicle `CockpitSpec`; never copy them into a cabin; no static field built from another partial's statics (#221)
- `item-arm-poses` — Held items pose the arms (ItemArmPose, replicated ItemAction) and the held mesh follows the hand basis
- `hand-object-rules` — **Read before anything is held, used or touched** (#2546): the eleven rules, the grip table, the microphone worked through, the finishing checklist
- `body-shape` — The figure's body (#394): builds (`Physique`), lofted trunk (`Torso`, spine 0-4) and head (`Head`), limb `Zones`/`LimbBand`, hands, boots, hair and `HairCover`; no allocation per rebuild; `--bodies` pages
- `procedural-faces` — Pixel faces (#657, was the #394 atlas): `FaceGenome` in the band's UV2 (decode with round), SDF shader, blink in the shader, `FaceState` as four instance uniforms via `FaceAnimator`; every figure mesh needs `FigureMaterial`; #2168: 41 anime-sheet expressions (+3 stage faces and makeup, #2556; `Calm`, #2552), `FaceMouth` kinds, `FaceFx` marks, `--bodies expressions3-6`; held faces (`FootPlayer.HeldFace`, protocol 103) beat emote faces
- `head-fx` — #2168: pixel effects over a face ("!", "?", zzz, hearts, steam, sparkles, notes, snow, stars, shock lines): `HeadFxNode`'s pooled quads, `head_fx.gdshader` animates off TIME, `HeldFaces.HeadFxOf`; viewer Faces › Head fx
- `appearance` — Who a figure is (#394): `Appearance` packed in `FootPlayer.AppearanceBits` from `GameSettings`, chosen in the Character menu, `Register`/`ForRider` registry for rides, seeds for NPCs and ghosts
- `aliens` — Aliens (#880): `BodyBuild.Alien`, alien skins 8-11 and faces 16-18 (`EyeShape.Alien`), antennae and the silver suit, `Aliens` presets (Zorp, Zib, Gleeb…) for films, sightings and the odd bot; `--appearance zorp`
- `saved-looks` — Saved looks (#2550): named appearances in `user://looks.json` (`SavedLooks`, `SavedLooksStore`), Apply/Delete/Save section in the Character menu; `tools/refsheet/palettes.json` generated by `RefsheetPaletteTests` (`REFSHEET_WRITE=1`)
- `clothing` — Clothes (#251): Garments catalog, WearSlot, Outfit bits (OutfitBits), AppendDressed from the rig, draped skirts (HangSkirt + MeshScratch.Drape, #671), finishes in vertex alpha + FigureMaterial/avatar.gdshader; `--outfitcheck`, `--avatars … --outfits`

## Gotchas

- (any new skin, hair, hat or cloth: the rules in `styles/generated-surfaces`)
- `perf-pose-mesh-cache` — Never a new ArrayMesh per frame (#221); since #1202 figures are skinned (`skinned-figures`): pose keys and the 15 Hz remote throttle remain, the in-place rebuilds are history
- `perf-shared-materials` — `HumanMeshBuilder.Material()` is one shared instance: never modify it, a variant is its own material (#221)
- `stopped-figure-slow-walk` — A stopped figure is not a slow walk: `HumanMeshBuilder.Cadence` has a floor — it must, or a figure inching forward...
- `gait-solved-from-no-slip` — A gait is solved from the no-slip constraint, and the arithmetic has two traps
- `avatar-meshes-authored-facing-z` — Avatar meshes are authored facing +Z; a Godot node faces −Z
- `crank-turning-wrong-way-instantly` — A crank turning the wrong way is instantly obvious to anyone who rides
- `meshscratch-boxes-render-inside-out` — MeshScratch winding, fixed: every face clockwise from outside (Godot front face); `--meshcheck` signed-volume check (#54), smooth primitives too (#311); overlays must stand ~1 cm proud or they z-fight at distance
- `snow-rig` — Live skier and boarder (#933): `SnowPose` joints from crouch/lean/plough/stride/absorb, two-bone limbs, angulation, the author-space half turn trap, posed (skinned, #1202) only on a new pose key, sent as the ride pose
- `wall-climb-pose` — Free-climbing figure (#1225): `PoseWallClimb`/`AdvanceWallClimb`, hands and feet on a plane 0.35 m ahead (+Z), diagonal limbs, climb-jump stretch
