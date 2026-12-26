# Realistic people (#309): a sculpted body under the same bones and outfits

- **What**: in Realistic− and Realistic+ a figure's look is built from a sculpted body (MakeHuman's CC0 base mesh, `assets/ASSETS.md`)
  fitted offline to the standing rest rig, instead of the tubes and boxes. Same `SkinnedFigure`, same bones, same poses; Cartoon
  and PS1 keep today's mesh.
- **Why this and not a rigged glTF human**: an outfit is lengths along the body (`BodyLook`: spine 0-4, arm 0-2, leg 0-2) plus parts laid on
  `Torso.Surface`, `LimbBand` and `Head.Point`. Every vertex of the sculpted body carries those same parameters, so a sleeve, a hem or a boot's
  top is cut out of the body at the same place and pushed out as cloth: every garment, colour and finish works, and a new one needs nothing here.
  A finished human with its own clothes would show one outfit.
- **Where**: `src/Avatar/Real/RealBody*.cs` makes the mesh (no engine calls: it also compiles in a bench), `RealPeople.cs` loads the pack and
  its pictures, `HumanMeshBuilder.Real.cs` turns a look into a `RealSpec` and lays the drawn parts (collars, belts, skirts, hats, bags) on it through
  `RealForm`, `shaders/common/real_person.gdshaderinc` colours it (hooked in `body/avatar.gdshaderinc`, `STYLE_REAL` only).
- **What a vertex is** rides in `CUSTOM1.w` (−10 … −18, `RealKind`): cloth, face, skin, eye, mouth, brow, hair, shoe, shell (a helmet). Cartoon's and PS1's shaders do not
  know those marks, so a realistic mesh must never be shown in them: `StyleKit.Restyle` calls `SkinnedFigure.Restyled`, and whatever keeps a figure or a baked
  copy keys it on `HumanMeshBuilder.FigureDetail`.
- **Three sizes**: `RealFull` (Realistic+, 14-15k triangles, then ~5k and ~2.5k by distance), `RealLight` (Realistic−, traffic: 5k and 2.5k),
  `RealFar` (2.5k: baked copies of far crowds). A look asks for no finer than its `FigureLook.Finest`.
  Past about 40 m all of them, and the copies baked from them, draw `RealThin`'s triangles: the coarsest level with every hand's width of vertices drawn
  together. Triangles under a pixel cost the graphics card most: with it `--crowdbench 28,120` went from
  3.0 to 0.9 ms of GPU in Realistic− (the classic figures 1.0 and 1.6 in the same two runs: other jobs share the card, so compare within a run).
- **The face moves in the shader** by the same `FaceState` uniforms the drawn face uses: `real_moves` holds each vertex's offset for nine moves (lids, jaw,
  smile, frown, wide, pucker, brows), turned with the posed surface by the tangent frame. No mesh is touched. Drawn-only marks (sweat, tears, veins) and the
  phone's reflection in the eye are not carried over.
- **Pictures**: the pack counts rows from the bottom, `RealBody.Upright` turns them once. Upside down looks almost right (a face is nearly symmetric): a red
  blotch beside the lips and holes in the hair are the sign.
- **A face at rest is neutral**: the lips pressed together, the brows never below their rest, the lids over the top of the iris. The lips and lids keep their
  triangles at every level (`build_people.py`'s `fine`): thinned apart, two lips that touch leave a dark slit, and lids leave staring eyes.
- **Brows are painted**, eight shapes laid flat on the face's picture (`brows` part) and blended by the shader: cards were broken up and hard at every distance.
- **What a face is made from**: twelve pictures (a woman's and a man's; pale, dark, asian; young and middle-aged), 35 shapes (`RealBody.Who`, small amounts of many: one
  large amount is a caricature), an age (`RealSpec.Age`: a stranger's from their seed, else grey hair is past sixty). Nothing new is replicated.
- **A realistic face's UV2** is its own (`RealBody.FaceCode`): the hair's colour, and the genome's free bits given to the brow's shape and the age.
  Its mark's `y` is the rest normal in one number, `z` the share of hair there, which the shader ends in strands.
- **Shoes**: the sole's edge, seams, toe cap and laces are drawn by the place on the foot (UV: metres across, share along), not by vertex colour: the triangles are too big.
  Trousers are cut above the ankle and hang from there: the body has no feet, and at its open edge there is nothing to hang a hem on.
- **Hitboxes, seats, hand anchors** keep coming from the rig and today's mesh (`hitboxes-measured-never-typed`), never from this body.
- **Adults only**: a street child keeps today's figure, as do aliens and fursuits. A body is never drawn without clothes: the default jersey, shorts and
  shoes are the floor.
- **Without the pack** (no Git LFS, a dedicated server) every style draws today's figure; the log says `[people] no pack` or the reason.
- **Rebuild the pack**: `python tools/realistic/people/build_people.py <downloads> assets/realistic/people/people.bin [part ...]`. Check a licence in the asset's own
  file as well as on its page: two hair and shoe files said AGPL3 against CC0 on the page, and were replaced.
- **Compare with the classic figure**: `--classicpeople` keeps today's figure in the realistic styles, for a before picture or a measure in one build.
- **Traps met**: the thighs touch and pass the middle, so a leg's side comes from what hangs together below the crotch (`RealBody.Sides`), never from the sign
  of x (shorts tore open when the legs spread). A closed body's triangles are turned all alike (`OrientedWhole`): one sliver turned by its own normals is a hole.
  A skirt clears a leg by its widest radius and over the rings beside it (`LegClear`, `Clearance`), or the knee comes through in a run. A coarse level
  draws no sock under trousers. A hat sits 1.6 cm lower on the profile table than on the drawn head (`HatLower`), as a real forehead is higher.
- **A figure alone in its mesh** (`Build`: a portrait, a still) gets the style's own size with its levels; one drawn into another mesh (a bus's passengers) the light one.
- **Traffic's people** (`TrafficRider`, `TrafficDrivers`) are light figures. Past 40 m a cyclist's baked frame is the thinned bike with the person's own `RealThin` triangles
  as a second surface in the figures' material (`MeshThinner.Surfaces`): `MeshThinner` welds by plain vertex colour, which would lose the hair cards, skin and cloth.
- **What a crowd costs**: `--avatars 14 out.png --crowdbench 28,120` (28 skinned walkers, 120 baked ones further off; `--evening`), once as it is and once with
  `--classicpeople`: `[crowd]` gives the frame, the drawing and the GPU in ms. The flat test regions have no pedestrians, so a street picture there measures nothing.
- **Checks**: `--gripcheck` finds the classic hand's parts by the order they are drawn in; the realistic hand is one skin, so `RealBody.LabelHands` has it name the part each
  vertex is on (`RealMesh.HandPart`). A run that finds no hand at all fails. Inside or outside a realistic
  body is asked of the solid angle its triangles take up (`TriangleGrid.Encloses`): the nearest triangle may be a turned hem or a sheet of hair, and said 285 mm inside the head. `--skincheck` lifts only a skirt's vertices to the floor: a realistic vertex has a mark too.
- **Street people** (`StreetPeople.Adult`) in the realistic styles only: natural hair, skin and eyes with everyday cuts (one head in forty dyed), and a `Bearing` each (lean, stoop,
  nod, arm swing), given to `PoseStride` and baked into the far frames. Cartoon and PS1 keep their looks and the plain gait.
- **Long skirts hide the thighs** (`RealSpec.HideTo`): under a robe the legs are not drawn to just above the knee, so none can come through in a run.
- **Hair**: the pictures have broad bands of gloss painted in; the shader divides by the blurred picture, or the hair reads as a painted cap.
- **Helmets** (`RealBody.Helmet.cs`): full face and cycling, smooth shells sized from the head, in all three levels. The drawn full-face helmet is a plain box: right in Cartoon, a
  pink cube on a motorcyclist here.
- **Collars and hoods** (`RealBody.Collar.cs`) are laid on the surface found round the neck. A `Torso.Band` above spine 3.7 is no collar on a real body: the shoulders are almost as
  high as the chin, so the band comes out across the upper back. A belt is drawn only when the top ends above the waistband.
- **Tangents**: `shaders/real_avatar.gdshader` reads them, so in the realistic styles `MeshScratch` gives every surface tangents, and the engine's default normal where it had none (panes, flat parts).
- **Far eyes**: a few pixels of eye take the mean of white and iris and lose their highlight, or they are white blobs at 5 m.
- **Colours are picked for the drawn styles, too bright for a real sun**: the shader takes pale skin to about half its light (`rp_flesh`), cloth to 0.8 of its own and a little greyer, and
  `NaturalHair` gives the menu's blonde, platinum, ginger and grey a real head's tone. Dyed hair stays.
- **Folds** are a height in the shader (`rp_folds`): a bump up to 9 m by the height's own steps to the next pixel (`dFdx` of it comes in blocks of four), and a shade in their depth, which shows in flat light too.
- **Strangers wear muted tops**, one in eight a strong one (`StreetPeople.RealTop`, `HumanPalette.ForStranger`: guests, staff, errand givers). Players keep their colours.
- **`--gripcheck <name>` filters by the word right after it**. It once took any plain word on the line: `--style real+` measured nothing and passed.
- **`--skincheck` rebuilds a whole realistic figure for each pose**: over 9 minutes for all looks. Name one: `--skincheck robe key`.
