# Figure body (#394): builds, lofted trunk and head, hands, boots, hair

- **One body for every figure**: `HumanMeshBuilder.AppendRig` (`HumanMeshBuilder.Clothing.cs`)
  draws walker, rider, driver, passenger, swimmer and ragdoll through `AppendBody`
  (`HumanMeshBuilder.Body.cs`). The skeleton (`Rig`, bone lengths, gait, IK, dances, seats) is
  unchanged and shared by every build; only the flesh round the bones differs.
- **Builds** (`BodyBuild`, replicated, append only): Slim, Curvy, Broad, Lean, Stocky. `Physique.Of`
  holds each build's half widths and radii at the landmarks (crotch, hip, waist, under-bust,
  chest, shoulder line, neck; thigh, knee, calf, ankle; deltoid, upper arm, elbow, forearm,
  wrist), hand and head scale, `Jaw` 0 soft / 1 square (the masculine builds).
- **Trunk** (`Torso`): 14-sided rings along the spine, parameter `s` 0 crotch, 1 hip, 2 waist,
  3 chest, 4 neck; each ring has its own front and back depth. A monotone cubic runs through the
  keys and is sampled once per `Physique` into the drawn rings (`Levels`, cached), and `Profile` is
  straight between them, so `Surface(s, angle, proud)` / `Front(s, proud)` are a point on the drawn
  facets: that is where clothes lay prints, buckles, chains (`clothing`). `Torso.Band(s0, s1,
  colour, inflate)` lofts a stretch of it. The pelvis is as wide and at least as deep as the thighs'
  domes, so no shelf or dome shows through.
- **Limbs**: stations `(t, radius, forward shift)` (`ArmKeys`, `LegKeys`, `DigiKeys`; arm: shoulder 0,
  elbow 1, wrist 2; leg: hip 0, knee 1, ankle 2), with a middle station added where the Hermite
  curve through them leaves the chord (`Smoothed`, not in PS1). `ArmRadius`/`LegRadius`/`LimbBand`
  read the same curve. Coloured by `Zones`; `LimbBand` lays a band over a stretch (cuffs, sock tops).
  The deltoid's dome leans in toward the neck (`DeltoidLean`) to meet the trapezius line; it is still
  a separate loft from the trunk, so a faint crease shows on broad builds. 10 sides (7 in PS1). The forearm runs `WristStub` past the wrist into the palm (skinned to the forearm), so no slit opens there.
- **Hand**: palm box, four finger boxes curled toward the palm, a thumb tube; fingerless gloves
  colour the palm only. **Boot**: a 5-station loft along ankle→toe whose bottom bands are the
  sole's colour; `Platform` grows the sole up into the boot (the ground stays put).
- **Head** (`Head`): 12-sided rings up the head's axis, a wide cranium over a narrower jaw with a
  flat underside that overhangs a straight neck tube (no head-and-neck cone). About 6.5 heads
  tall. `Head.Top(hair)`, `HalfWidth(hair)`, `Point(y, angle, lift)`, `Ear(side)` place what goes
  on it (hats, glasses, masks, piercings).
- **Face**: `procedural-faces`. **Hair** (`HairStyle`, replicated, append only): a slanted cap (just
  above the face band on the brow, low at the nape, so short hair is not a beanie) closed in a low dome
  up to `HairCrown`, a fringe (locks, spiky, blunt cut, swept), falls (`Fall`: short beside the face;
  a long one is a curtain with a level hem behind the neck and back (`Drape`), its front edge over
  the ear and behind the neck, so nothing crosses the shoulders), side locks along the cheek (`SideLock`), strands
  (`Strand`: locks, spikes, the quiff's wave, tails; roots start inside the cap, so no flat end shows),
  the Mohawk's `Crest`, tails gathered out of the cap, a bun. `PunkBeehive` (13, #2555; the Appearance
  code has 4 bits, 15 max): a fat cap, a blunt fringe, a short fall open over the ears, and a teased
  mass of three tubes tilted back from the crown into a topknot (dropped under a hat). `HairCover.Hat`
  (helmet, beanie, witch or santa hat) drops what would poke through; `HairCover.Head` (pumpkin,
  full-face helmet) draws no hair and no face; `HairCover.Worn` (cat ears, a party hat) keeps the whole style. Under `Worn` the cap lies a little further out, or the two z-fight. Under `Hat` **no hair goes above `HatLine`** (0.186, inside every hat's band or brim):
  the cap ends there, 9 mm off the scalp (`HatCapInflate`), the fringe starts there and is pressed flat (`HatFlat`), and what
  hangs out below (ponytail, the beehive's mass) is lower and slimmer. A new hat must cover the head from 0.186 up. A hoodie's hood lies flat under a curtain of long hair (`Curtain`: Long,
  BluntBangs), or the two cross. A realistic head wears a cap only under the beehive, and bare it keeps its own (`RealCap`).
- **No allocation per rebuild** (`perf-no-per-frame-allocations`): `BodyLook` is a record
  struct, `Torso`/`Head`/`Fit` structs, loft rings come from a per-thread `RingPool` (a loft
  reads its rings only while drawn), averaged lofts sum normals in a kept array. About 3.0-3.6 k
  triangles for a plain figure in the lit styles, 4.9 k in a lolita dress or a fur suit.
- **Lit styles**: lofted bands get round normals (out of each ring's middle) so the cel light
  rolls round the trunk; trunk, limbs, cap, falls and strands average their facets' normals instead
  (`Loft(averaged: true)`). The head stays radial (averaged, the neck shades jagged). No ink outline round figures in Cartoon (dropped in #671).
- **Limbs are one skin each** (#671): `LimbLoft` lofts an arm from the deltoid's dome to the wrist,
  a leg from inside the pelvis to the ankle, through its stations plus a cut at each
  colour change; the elbow's or knee's ring sits on the bisector, stretched across the bend like
  a mitre, and the rings are carried along without twist. One loft per run of one colour,
  neighbours sharing their ring, so no seam opens at a joint.
- **Head** (#671): round, not an egg: full jaw, short blunt chin, a domed crown (ring at 0.238);
  the hair cap has a ring there too, or the scalp shows through.
- Preview: `<godot> --path . -- --avatars <s> <png> --bodies builds|crowd|looks|guys|faces|eyes|hair|hair2|heads|walk [--style ps1|cartoon|real-] [--view deg]`.
  With `--bodies`: `--bodyfocus N [--bodypart hips|shoulders|hand|head|bust|knees]` for one figure
  close up, `--bodyhair <HairStyle>` on the builds and walk pages; that page is lit softer and antialiased.
  Check: `--outfitcheck` builds every build × hair plain, dressed, under a hat and a helmet.
- Hats sit on `Head.Seat(hair)`, just above the brow (0.184, 0.192 over hair), not on the crown:
  the head is round, so a band rests where it is as wide as the band. `Head.HatScale` scales the
  hats' radii (authored for a ~0.11 m band). The cycling helmet is a shell from the same seat.
  Check with `--avatars 2 <png> --hats --close` (every hat, then the helmet, heads only).
- **Clearances** (`--zfightcheck`, 8 mm): a layer that ends inside another starts deeper (bandana and
  bell collar reach into the trunk), one that lies on a facet sits more than 8 mm proud of it (the
  fingerless glove band). The
  neck tube is 3 mm under `Neck`, 8 mm clear of the trunk's neck ring. A collar band ends at spine
  3.98, under the trunk's top cap (at 4 the two caps share a plane), and stands 9.5 mm proud. The long curtain must clear what is
  behind the neck and down the back: under a hat its row at the back of the skull tucks inside the
  band, its hem is no wider than `0.106` half (or it lies along the trunk's sides when a rider leans),
  and the hoodie's hood is 0.18 wide (0.20 lay in the plane of the curtain's edges). The thinned
  traffic riders' values (`Cyclist - N mid/far`) swing several-fold with a 2 % change of the weld
  cell, on `main` too: judge a geometry change on the unthinned entries.
