# Procedural pixel faces (#657): a genome in the mesh, a state in instance uniforms

Replaced the #394 face atlas (16×16 pixel faces drawn from text). Plan: `docs/plans/procedural-faces.md`.

- **Genome** (`Avatar.Face.FaceGenome`, plain C#, unit tested in `FaceTests`): eye shape (8), size,
  spacing, height, iris, lashes, shine, brow (4) and its thickness and height, mouth (8) and its
  width and height, nose (4), blush, freckles, stubble, grid (16/24/32/40 pixels), an 8-bit blink
  seed. `Code` packs it into two whole numbers **below 2^24** that the face band carries as its
  **second UV** (`MeshScratch.FaceBand(..., code)`); the shader reads them through a `flat`
  varying. Decode with `int(round(x))`, **never `int(x + 0.5)`**: at 8 million a float32 steps by 1,
  so `x + 0.5` rounds up a whole number and every face draws from its neighbour's bits (that bug
  made every eye a slit).
- **Presets** = `Appearance.Face` (5 bits since #880, saved and replicated, **append only**): 0-7 the #394
  faces' names (anime, calm, sharp, cute, freckles, stern, grin, stubble), 8-15 new (sparkle,
  sleepy, button, gloomy, cheeky, startled, dreamy, bold), 16-18 the aliens' (visitor, gazer,
  giggler: `EyeShape.Alien`, whose 4th bit is the genome's high bit 16; see `aliens`), 19-21 the fursuits' (kemono, toon, snout), 22 diva (#2556, makeup). `FaceGenome.ForSeed` makes faces up for
  creatures and crowds (#658); `BodyLook.Genome` overrides the preset. The blink seed comes from the
  look's colours (`HumanMeshBuilder.FaceSeed`), so passengers baked into one mesh blink apart.
- **Shader** `shaders/body/face.gdshaderinc` (included by `avatar.gdshaderinc`, finish 11): face
  space is 16 units across and down (the old atlas's pixels; x the viewer's right, y down),
  sampled at the centres of the genome's grid, so edges stay pixel-hard in every style. Eyes are
  ellipses mirrored onto the left half with a lid line, iris (the vertex colour = `Appearance.Eyes`),
  pupil, shine, lashes; brows are tilted arcs; the mouth is a curve bent by smile and opened by
  jaw (teeth, tongue), an "oh" ring, a cat ω or a smirk; then nose, dithered blush, freckles,
  stubble. Clear pixels are discarded, the head's skin shows.
- **Idle life is in the shader**: a blink every 3-6 s (sometimes double) and glances, on the seed and
  `TIME`. No CPU, nothing on the network, works in merged meshes (vehicles' drivers, a cabin full of
  passengers), which cannot have per-figure uniforms. Material uniform `face_idle` = 0 freezes it
  for stills (`--bodies`, `--models,<dir>`).
- **State** (`FaceState`: open L/R, gaze, smile, jaw, wide/pucker, brow, blush, squint, special eyes
  Cross/Hearts/Spirals/Happy/Wink): an ARKit/VRM-shaped vector, so mic (#659), webcam (#660) and VR
  (#661) can map onto it. Three `instance uniform vec4` (`face_eyes`, `face_mouth`, `face_mood`) on
  the figure's **own node**; the figure material stays one shared instance. `FaceAnimator.Step`
  eases towards a `FaceExpression`, adds a hit's grimace and a gaze, and writes a uniform only when
  its value changed by 1/32; `Reset()` when the node is replaced. `FaceAnimator.Apply` sets a state
  at once (previews, the ragdoll).
- **The walker** (`FootPlayer.Face`): mood from replicated state only (`Down` 1 crosses, downed pain,
  the held face (#2168), `Emote` → `FaceExpressions.ForEmote`, a radio dance happy), the grimace on `Flinch`
  (every peer plays it), eyes on a camera within 8 m, frozen past 30 m. The crash ragdoll has spiral eyes.
- A face on something new: draw a `FaceBand` with a genome's `Code` and the figure material. A new
  shape: a row in the shader's `FACE_EYES` / `FACE_MOUTHS` and the enum, both at the end.
- Check: `--avatars 2 <png> --bodies faces|expressions|expressions2|seeded|lipsync --view 180 [--style ...]`
  (heads in a grid); model viewer category **Faces** (Preset, Expression, Seeded);
  `tools/emotenetcheck.sh` checks a remote copy's face shows its emote's expression.
- **Dancing faces (#728)**: dancing to music with no emote picked, the walker's face follows the CD's
  analysis (`Face.DanceFace.Target`, pure C#, `DanceFaceTests`; fed by `FootPlayer.DanceFaceNow` from
  `RadioGroove` and the drawn dance): calm dreams half-lidded, groove smiles, peak grins and opens
  on the hits, chorus sings "oh"/"ee" a beat each, a new section is a "wow", the bar's one lifts the
  brows; styles have a temper (rock snarls, hip-hop half-lidded smirk, chill eyes closed, folk
  beams, the rat dance hearts), dancers a personality from their seed (singer, winker, blusher);
  breaking concentrates, the freeze smirks, a near-silent song rests the face. `FaceAnimator.Step`
  takes a `FaceState` for it. Preview: `--avatars 2 <png> --bodies dancefaces --view 180`.
- **Wheel dances and frozen eyes (#802)**: a dance picked on the emote wheel (`FaceExpressions.FollowsMusic`:
  emote 10+, not the rat dance) follows the music the same way; without music it is plain `Happy`. Never
  hold special eyes (`Joy`'s arcs, `Wink`) for a whole dance: they replace the shader's blink and glances,
  so the face looks dead. A swimmer's face is stepped too (`ApplyFootPose`'s swim branch).
- **Bigger eyes (#728)**: the genome's eye size steps are 1.0 + 0.14 k (were 0.85 + 0.12 k).
- **Anime expressions (#2168, phase A)**: 26 more `FaceExpression`s after `Out` (Laughing .. Proud, **append
  only**: it will be replicated), after an anime expression sheet, plus the old ones nudged towards it (Sad's
  droop and tear, Angry's lid cut and vein, Surprised's big eyes, Pain's `> <`, Sleepy's yawn). `FaceState` gained
  `MouthKind` (`FaceMouth`: Auto = the parametric mouth, then Laugh, Shark, Wail, Wavy, WavyOpen, Pout, Tongue,
  Yawn, Grin, Flat, Cat, Scream, Smirk, O), `Fx` (`FaceFx` bits: FullBlush 1, Sweat 2, Tear 4, Streams 8, Vein 16,
  Gloom 32, Pale 64, Green 128, NoBrows 256) and `BrowSkew` (−1..1, one brow up); `FaceEyes` gained Sparkle,
  Tight, Smug, Blank, Dot, Flat, Teary, Star, Half, Angry, Sad, Big (6-17). A 4th `instance uniform vec4
  face_extra` = (mouth kind, fx bits, brow skew, spare): 7 of the avatar shader's 16 instance slots (the
  buffer takes 16 per node whatever is declared: `core/instance-uniform-buffer`). Enums and fx switch at
  once in `FaceAnimator.Step`, halfway in `Lerp`.
- **The look (#2168)**: the upper lid is a slanted cut (inner corner down when angry, outer down when sad) that
  the mood also tilts a little; Sparkle/Smug/Teary/Half/Angry/Sad/Big are lidded normal eyes, so they still
  blink and glance (hold them as long as you like); Tight/Blank/Dot/Flat/Star replace the eye. Brows move
  further, a frown with raised brows draws them worried (inner ends up), a strong mood thickens them a pixel,
  and a browless face (cute, button) shows thin arches when the mood is strong. Drawn mouths are dark-lined, at
  least 2.1 face units half-wide, their rim found from the neighbouring pixels so it never breaks. Tints are
  lines (gloom purple, cold blue, sick green) over the bare skin: the face band cannot see the skin colour.
  The 19 presets at rest are pixel-identical to before. Head fx (exclaim, zzz, hearts, steam...): the
  `// head fx:` comment on each case of `FaceExpressions.Of`, drawn since phase B (`head-fx`).
- **Eyes that still read on small genomes (#2168)**: on narrow almond eyes the lidded moods were slits. Now
  (all in `face.gdshaderinc`, no new uniform): (1) what an expression lowers (the cut, squint, a lower
  `face_eyes` open) stops with the lid's edge just over the iris's catchlight, the whole lid lifted so its
  slant stays, and a smug lower lid stops under the pupil; the blink, the shape's own rest lid (sleepy,
  droopy) and the shut eyes (blink, Happy arcs, Tight, Flat, Cross, a shut `open < 0.16`) are not held back.
  (2) Any expression grows the eyes by up to 20 % (capped at 1.3 with Big's own growth), by its strength:
  the largest of |smile|, |brow|, blush, squint, |brow skew|, read from the uniforms it already has, so it
  eases in and out with them and is exactly 0 at rest and idle (lip sync moves jaw and wide only, which do
  not count). (3) Drawn eyes (Cross, Hearts, Spirals, Sparkle, Blank, Teary, Star, Big) are at least
  1.75 x 2.0 face units. The 19 presets at rest stay pixel-identical (`--bodies faces` diff at 2400x1350).
  Check: `--bodies lidded` (the lidded moods on the dreamy preset with dark red hair, then on calm's plain
  almonds).
- **Held faces (#2168, phase B)**: a face picked on the emote wheel's Faces pages (`player/emote-wheel`) is
  `FootPlayer.HeldFace`, replicated (protocol 103), shown for its life (`HeldFaces.LifeOf`: 6 s, 3 for
  Surprised/Shocked, 10 for Sleepy/Knocked out) from its last pick, then let go by the authority (`player/emote-wheel`). **Priority** (`HeldFaces.Mood`, unit
  tested): a blow's grimace (`FaceAnimator.Hurt`, 0.7 s) over everything; then knocked out (`Down` 1: Out) and
  downed (Pain); then the held face; then the emote's, the dance's to the music (`DanceFace`, which stands aside
  for a held face), a radio dance's or a selfie's; then none. Blinks and glances keep running where the eyes
  allow. Drawn wherever the walker's face is (on foot, swimming, climbing, sitting); a rider's or driver's figure
  is part of its vehicle's mesh, with no face uniforms of its own, so nothing shows there. Over the head: `head-fx`.
- **First person (#2495)**: the owner cannot see their own face, so a held face brings up a mirror window at the bottom left, `avatar/face-mirror`; while it is up the face looks at its lens.
- Check: `--avatars 2 <png> --bodies expressions3|expressions4 --view 180` (all 41, big eyes; `5|6` small
  eyes; `expressions|expressions2` keep the 15 from before); `--resolution 2400x1350` before `--` for detail.
- **Fursuit eyes and expressions (#2178 x #2168)**: kemono round and toon pie eyes are huge, so an expression grows
  them a tenth at most (`face_eye_grow`, shared with the phone reflection `face_phone_px`, which also skips eyes
  drawn as something else), and the lid cap stops over their own catchlights. Model viewer: Fursuits / Expression.
  Toon pie eyes (#2382): at rest and on faint moods the pie-cut pupil with its shine (mirrored with the wedge, not with
  the eye's side). When the expression lowers the lid by a real amount (cut + |slant| + squint above 0.25: Angry, Sad,
  Smug, Sleepy, a hard squint such as the dance's; never the blink) the eye keeps the same lid cap, so it stays as open,
  and draws one solid pupil (about 0.5 ry) under the lid with a row of white, or hanging from it, black joined to the lid
  line, with a compact shine if it fits. Kemono and snout are unchanged.
- **Makeup and stage faces (#2556)**: the genome gained `Shadow` (`Eyeshadow`: None, Smoky, Wing), `ShadowTint`
  (`ShadowColour`: black, purple, blue, rose) and `Lips` (`Lipstick`: none, dark plum, red, berry) in the **high
  half's bits 17-18, 19-20 and 21-22** (bit 23 free, still below 2^24). Old codes had those bits at 0, so they decode as
  before, bare (`FaceTests.Codes_from_before_the_makeup_decode_unchanged`, a golden code of the anime preset). The
  record's new members are trailing and default to none: `F(..., shadow:, tint:, lips:)` in the presets. Shader: the
  band is an ellipse in the eye's own tilted frame (over the eye, its top just under the brow, its inner end short of
  the nose bridge), drawn where the eye leaves bare lid, so a blink or a lowered lid carries it; a smoky edge is dithered,
  the wing is a tapering stroke out to the brow's end. Lipstick recolours the mouth's lips (a pixel thicker on the
  parametric mouths, the rim of the drawn ones). No uniform, nothing per frame: merged meshes keep it.
  Preset 22 **diva**: round lashed eyes, thick arched brows, heavy black wing, dark lipstick. Only that preset wears
  makeup; other looks via `BodyLook.Genome` (the `stage` preview's smoky purple and red).
- **Stage expressions (#2556)**, from the measured concert clusters (`FaceExpression` 41-43, **append only**): `Scream`
  (jaw 1, brows 1, `Big` eyes, mouth `Roar`: a tall rounded rectangle from the nose to the chin, top teeth, tongue, dark throat), `Belt` (a held note: `Half`
  lids, brows raised with a frown so the inner ends lift, mouth `Belt`: a round oval, notes over the head), `Snarl`
  (brows down, `Angry` lids, squint, mouth `Snarl`: the lip curled up on the viewer's right, bared teeth). Three new
  `FaceMouth` kinds, `Roar` 15, `Belt` 16, `Snarl` 17 (append only). They are held faces like the rest: on the wheel's
  Faces pages (Scream on shocked, Belt on cheeky as "Belting", Snarl on sad & mad), `HeldFaces.Last` is `Snarl`; the
  replicated `HeldFace` is an int, so the wire is unchanged, and a bot picks one through `SetHeldFace` as for any held
  face. Check: `--avatars 2 <png> --bodies stage --view 180 [--style ps1|cartoon|real-]` (the diva at rest and in eight
  expressions, then smoky purple with red lips), model viewer Faces / Stage; `expressions3-6` list them too.
- **Spoken lips (#3123)**: `Face.LipLine` (pure, `LipLineTests`) turns a text and its length in seconds into `LipShape`s,
  laid over the mood with `LipLine.Over`; set per frame as `FootPlayer.FilmLips`, films only, not replicated.
- **Calm (#2552)**, `FaceExpression` 44, now `HeldFaces.Last`: lids half lowered and gaze down, a small closed smile, soft
  brows, a touch of blush. No special eyes (it is held through a calm song and must blink). On the wheel's "Faces: happy"
  page (10 of 10 slots), and `DanceFace.Mood`'s `SongFeel.Calm`. Check: `--bodies calm` (beside Neutral, Happy, Sleepy, Smug).
- **A mouth under the old band (#2556)**: the face band got a 6th row under the chin (`HumanMeshBuilder.Face`, not for
  fursuits) at v 1.19 (`FaceBand(..., extraRowV)`; the five rows above keep their v). The shader draws nothing there
  except a `Roar` or `Belt` mouth (and `face_px` no longer clamps v at 1), so every other face is pixel-identical.
