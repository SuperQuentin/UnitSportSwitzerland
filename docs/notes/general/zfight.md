# Z-fighting and flicker: two tests (#788)

Flickering faces have two causes, and each test catches what the other cannot.

## 1. Geometry: `ZFight` (headless, quick tier)

- `src/Core/ZFight.cs` (pure, `ZFightTests`): two triangles **facing the same way** (or either
  drawn both sides), **within 8 mm** of each other's plane (`MaxGap`), **overlapping by over
  1 cm²**, with **different looks** (material + vertex colour: two faces that draw the same pixels
  cannot flicker) and the **same depth class** (the road shader pulls roads, and their paint
  further, toward the eye: never a fight with the ground). The region is the overlap clipped to
  where the planes are within the gap, so shallow crossings count as a strip.
- `visibleOnly`: rays from the region out along its normal (Godot's front face is clockwise, so
  out is minus `(B-A)x(C-A)`), straight and tilted 50° four ways; hidden if all meet an opaque face.
  Glass (blended / alpha materials) hides nothing. Faces inside a closed body never flicker.
  A shader that names `blend_mix` is still opaque unless it, or a file it includes, writes `ALPHA` (`ZFightScan.Blended`, #2954): read as
  glass, the plain vehicle shader of #2733 turned 57 parked motorbikes and 16 trains red, with nothing changed in them.
- `src/Core/ZFightScan.cs` reads the triangles of every visible `MeshInstance3D` /
  `MultiMeshInstance3D` under a node (headless works: the dummy renderer keeps the arrays).
  **A MultiMesh's instances only when they were sent whole** (#3131): headless, `GetInstanceTransform` answers
  identity for each, but a `Buffer` set in one piece (`MultiMeshPack`) reads back, and the scan places from it: the
  apron bus with its people read 455,949 cm² headless with them set one by one, 15,439 sent whole, 15,469 in a
  window. So a new showcase fills its instances by buffer. Set one by one (`SetInstanceTransform`) they are not placed,
  the line ends in `(N instances set one by one: read at the origin)`, and a
  model's instanced parts stack at its origin and fight each other there (a traffic light's
  `SignalLamps/@MultiMeshInstance3D... / ...` pairs, 0 mm apart near (0, 0, 0): ~5100 of its
  ~6400 cm²). The baseline is headless, so those lines are in it; windowed, the same lights score
  ~53 000 cm², mostly the lenses' bloom quads over the housings. The `NEW` / `WORSE` verdict is
  printed after a model's last place line, so it reads as if it belonged to that pair.
- **`--zfightcheck`** (quick tier, ~6 min for 2,222 models in Nov 2026; ~75 s for 1,318 at first): every model viewer entry against
  `tests/zfight-baseline.txt` (cm² per model). A model over its line, or a new model that fights,
  fails. `--zfightcheck update` rewrites the baseline: do it after fixing faces, and commit it.
  `--zfightcheck <text>` narrows the run; `--zfighthidden` keeps the hidden faces.
  `--zfightshard K/N` scans the Kth of N parts (#1702): `checkmap.txt` runs four parts that
  `tools/test.sh` starts side by side. One whole run took 629 s and ended a quick tier on its own.
  The parts are dealt by `tests/zfight-seconds.txt` (#1717: models of 1 s or more, slowest first, each
  to the least loaded part; the rest count 0.1 s and go round in catalog order), so no part draws two
  slow models by chance. `update` rewrites the whole baseline and the seconds file, so it refuses a shard.
  **Stacked copies are cheap** (#1717): the pins of each bowling lane rig (20 copies, headless at its
  origin) made the two-level bowling centre 90 s and the arcade 118 s. `ZFight` now skips same-look
  pairs per cell before testing, casts the visibility rays against each opaque triangle once, and
  reuses a pair's answer for every pair of the same two faces: 12 s and 14 s, the same findings.
  The building sites' foundations vary by a few places from run to run on one build (not a regression).
  A model over 200,000 triangles or 5 km across is skipped and named (`skipped:`): the scan's grid
  is sized by the mean triangle, and the whole-Earth globe (#1430 H4) hung the check from 3 November
  until #1501's fix. A model over 2 s is named (`slow:`), a category over 5 s too; `--zfighttrace`
  names each model before it is built, to find the one a run hangs on.
  Not `--modelsonly`: any `--models*` flag starts the viewer instead.
- **Model viewer `--zfight`**: the fighting regions in magenta over the model, the count in the
  header, the worst places in the log (works in `--models,<dir>` PNG runs: before/after shots).
- **Debug menu (F9) "Z-fighting"** / `--debugview zfight`: the same within 40 m of the camera,
  rescanned every 15 m or 5 s, places logged with their `--at`. The horizon is skipped (it is
  discarded where real tiles draw).
- At first run (Oct 2026): 1086 of 1318 models fight; e.g. coloured floors at 0 mm in the Setra
  and Citaro, the Duro's rear bumper and bed rails; tile borders overlap a metre at 0 mm in
  different colours; buildings' bases lie flush on the ground.

## 2. Pixels: `Flicker` (windowed)

- **The PS1 vertex snap is gone** (#788): `retro_snap` (`shaders/common/retro.gdshaderinc`)
  moved each vertex up to half a snap pixel on screen, so faces centimetres apart traded places
  at grazing angles; it is a pass-through now (dither and colour steps stay). **Textures finer
  than the screen** still shimmer (the real style's roof tiles): geometry cannot see that.
- `FlickerShot` renders 16 frames while the camera creeps through `HOffset`/`VOffset`
  (2 mm a frame at 10 m) and paints magenta every pixel whose brightness turned back at least
  twice (`Flicker.Reversals`, pure, `FlickerTests`): an edge passing changes once, a fight or a
  shimmer goes A, B, A, B. Anything else that moves (animated HUD, wind) shows too.
- Model viewer: `--models,<dir> --flicker [--style ps1]`, one heat PNG per model and a
  `[flicker] <model>: N px` line. Debug menu: **Flicker shot** button, or `--debugview flicker`
  (after 30 s, with a `--shot-queue` line holding the camera), PNG in `user://flicker/`.
- Found: the Duro's bumper, Citaro stripes and skirt, the Setra's rear corners (#755); Riddes'
  roofs (not a z-fight: clay view 0.04 %). Fixed in `roof_tiles` (#793): the ridge length that
  seeds which tiles and where the moss is was an interpolated varying, and its last-bit wobble
  through `hash()` (`sin * 43758`) flipped whole tiles; it is `flat` and rounded now. The lips'
  2 cm bands are smoothed over a pixel and fade out by a 6 cm pixel (moiré on far faces).
  **A hash seeded from an interpolated varying flickers: make it `flat` or round it.**
- Left: shadow-map shimmer of the sun's cascades on ground and walls (a flicker shot at Riddes:
  0.71 % of the screen with shadows, 0.32 % without).

## Fixing

- Airport furniture (#2578, `InteriorMeshBuilder.TerminalFurniture`): boxes stacked at the same height. What lies flush on
  another has no underside (`Scratch.Laid`, `On`; `Lintel` where a way passes under it), a post goes 2 cm into what it
  carries, a front's end is 1 cm short of its body's, overlays 1 cm proud. A box on the floor draws no underside, so what
  is inside it counts as seen from below. 428 000 -> 0 cm² with the collision unchanged.
- Buses (#755, `BusMeshBuilder`): the wall's arch band rose over the belt band (two colours in
  both faces), the lining lay on the wall's inner face, the side walls' ends lay in the end walls'
  faces (now the end walls are full width and the side walls stop at them), things on the floor
  shared its underside, the driver's platform ran into the face wall; mirror glass 2 mm proud of
  its housing (`CockpitKit.Mirror`, every vehicle) is 1 cm. 49 000 -> 600 cm² on the Citaro,
  250 000 -> 1 500 on the Setra; flicker shots 3554 -> 121 px.

- All vehicles (#755): 1.80 M -> 0.09 M cm² (cars 923 k -> 42 k, rides 368 k -> 13 k, trucks and
  buses 196 k -> 15 k, aircraft 181 k -> 1 k, motorbikes 106 k -> 13 k, boats 22 k -> 3 k). The
  same few causes everywhere: a panel's end in another panel's face (stop it where the other
  starts), a slab's underside shared by what stands on it (sink the slab 3 cm), a box running
  through a bulkhead (end it at the bulkhead), lamps/plates/stripes 2-6 mm proud (1-1.2 cm), a
  tyre's face a few mm under the body side (cars' tyres at most 21.5 cm wide), the cars' splitter
  5 mm under the bumper, alternating canopy cells of one size (paraglider). The airliner rig's
  `Hinge()` used to set `Rotation`, dropping each surface's swept hinge basis: spoilers and flaps
  sat yawed off the wing in game (`AirlinerRig.RestOf`).
- Figures (#947): the pixel face band was 4 mm off the head, but its rows and columns are chords
  across the head's facets, so parts came within 2 mm of the skin: ~270 cm² on every figure (the
  aliens' 1.38x head ~500). It is 1 cm proud now (`Head.FaceLift`); the hair cap's hairline stands
  1.2 cm over the band above the brow, its two crown rings rise by half the inflate (the scalp is
  nearly flat up there, flattest on the alien dome: a ring pushed out sideways sat 4-6 mm over it),
  a fall starts outside the dome's wider cap. Space suit collar/belt/cuff 1.2-1.8 cm, the cuff short
  of the wrist (its end lay in the sleeve's). 364 rows dropped (a bald figure 268 -> 0, `Build - Slim`
  299 -> 8). Left: the 7-9 mm caps (`Short`, `Quiff`, `Mohawk`) still fight round the nape, and a
  held icon card's run under a wider run of another colour scores 3 cm² (hidden inside the card).
- The visibility rays start just past the nearer face of the pair (#755): a cover 1 cm over a
  fight hides it; started further out, a ray could begin inside a part a few mm off and call a
  visible fight hidden (the Setra's door leaves).
- **A new viewer model brings its baseline line in the same PR** (#942: the aliens #880, the UFO
  #861 and the Simmental cow #863 merged without theirs, and main went red with "31 new models"; again by #2310: ~190 models from
  Dec 2026's features, the S7 shop fronts among them). Every `[Showcase]` model of a PR means a `--zfightcheck <name>` run and its line.
  `--zfightcheck <name> --zfightplaces 40` lists its places. A figure's own face and hair, a
  garment's trims and the 3 cm² of a garment item are accepted kinds (every Figures / Clothes /
  Items row holds them); a part's own coplanar faces get fixed (the UFO ramp's rails ended flush
  with its plate; the Simmental's red eye patches lay 3-7 mm under its eyes). Add only your own
  lines: a whole `update` also rewrites other people's rows (some drift within the 10 % slack between runs and machines).
  Which models are new: names in the run that the baseline lacks, `NEW` after their last place.

Lift an overlay ~1 cm proud (`meshscratch-boxes-render-inside-out`), merge coplanar parts, or
give one face the other's colour; rerun `--zfightcheck`, then `--zfightcheck update`.
