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
- **What a vertex is** rides in `CUSTOM1.w` (−10 … −17, `RealKind`): cloth, face, skin, eye, mouth, brow, hair, shoe. Cartoon's and PS1's shaders do not
  know those marks, so a realistic mesh must never be shown in them: `StyleKit.Restyle` calls `SkinnedFigure.Restyled`, and whatever keeps a figure or a baked
  copy keys it on `HumanMeshBuilder.FigureDetail`.
- **Three sizes**: `RealFull` (Realistic+, 13-14k triangles, then ~4.5k and ~2.5k by distance), `RealLight` (Realistic−, and every crowd: 4.5k and 2.5k),
  `RealFar` (2.5k: baked copies of far crowds). A look asks for no finer than its `FigureLook.Finest`.
- **The face moves in the shader** by the same `FaceState` uniforms the drawn face uses: `real_moves` holds each vertex's offset for nine moves (lids, jaw,
  smile, frown, wide, pucker, brows), turned with the posed surface by the tangent frame. No mesh is touched. Drawn-only marks (sweat, tears, veins) and the
  phone's reflection in the eye are not carried over.
- **Pictures**: the pack counts rows from the bottom, `RealBody.Upright` turns them once. Upside down looks almost right (a face is nearly symmetric): a red
  blotch beside the lips and holes in the hair are the sign.
- **Hitboxes, seats, hand anchors** keep coming from the rig and today's mesh (`hitboxes-measured-never-typed`), never from this body.
- **Adults only**: a street child keeps today's figure, as do aliens and fursuits. A body is never drawn without clothes: the default jersey, shorts and
  shoes are the floor.
- **Without the pack** (no Git LFS, a dedicated server) every style draws today's figure; the log says `[people] no pack` or the reason.
- **Rebuild the pack**: `python tools/realistic/people/build_people.py <downloads> assets/realistic/people/people.bin [part ...]`. Check a licence in the asset's own
  file as well as on its page: two hair and shoe files said AGPL3 against CC0 on the page, and were replaced.
