# Fursuit builder: plan and data model (#2178)

Overlap search (Dec 6 2026): `gh issue/pr list` for fursuit, furry, kemono, anthro, mascot, species: nothing.

**Owner's decisions (Dec 7 2026)**: a costume worn over the figure (on/off, clothes on top); **free RGB colours**;
digitigrade by padding on the shared skeleton; free in the Character menu, no items.

## What exists and is reused (read: docs/notes/avatar/{appearance,body-shape,skinned-figures,procedural-faces,aliens,clothing})
- `Appearance` (int, `AppearanceCode`, 6 bits left) -> too small for a suit: the suit gets its own fields.
- `HumanPalette` carries `Outfit` as an init property; `FigureLook(Palette, ...)` is the skin-cache key.
  A `Fursuit` init property on `HumanPalette` makes every suit its own cached skin, built once.
- `Physique` (landmark radii), `Torso`, `LimbLoft`, `Head` (profile tables Soft/Square/Alien + `Dome`),
  hands, boots: one skeleton for every build. Aliens (#880) are the precedent: a new head profile and build.
- Face: `FaceGenome` in UV2 of the face band, eye shapes in `face.gdshaderinc` (append rows), blink and
  expressions free.
- Shader finishes: vertex ALPHA = 1 - id/255, ids 1-15 used, patterns laid out in rest space (CUSTOM0).
- Skin bones: skirts add bones only to looks that carry one (`FigureSkin.BoneCount`) -> same for tails.
- Replication: `[Export]` + `OnChangeProperties` like `OutfitBits` (long) and `AppearanceBits`; rides use
  `Appearance.Register(rider, bits)` -> a matching `Fursuit.Register`.
- Bots: `BotDirector.Add` already sets `AppearanceBits` for alien bots.
- UI: `CharacterPage` (OptionRow per part + `FigurePreview`).

## Data model
`FursuitCode` (plain C#, no Godot, unit tested like `AppearanceCode`): a **versioned byte code**, one field
for the whole suit. Byte 0 = format version (0 / empty = no suit); later versions only append, a reader
skips what it does not know. Replicated and saved as one string (URL-safe base64, ~120 characters),
`FootPlayer.FursuitCode` (OnChange, like `OutfitBits`); the same string is the share code.

Parts (1 byte each): head type (Kemono, Toonie, SemiReal), ears, muzzle, tail, hair tufts, paws, legs
(plantigrade / digitigrade), build (standard, padded, chubby, slim), eye shape (FaceGenome preset, fursuit
eye shapes appended), eye colour.

Base colours (free RGB, 3 bytes each): main (the whole suit), secondary, accent, nose/pads.

Tune (1 byte each, 128 = neutral): head size, muzzle length, muzzle width, ear size, ear tilt, tail length,
tail fluff, eye size, cheek fluff, paw size, digi pad depth, belly.

**Paint layers** (owner, Dec 7 2026: "apply patterns and paint parts on the full body and the head"):
up to 8 layers, drawn in order over the main colour, 6 bytes each:
| byte | field |
|---|---|
| 0 | Region: Whole body, Head, Muzzle, Cheeks, Eye patch, Inner ears, Ear tips, Hair tufts, Neck/chest, Belly, Back, Arms, Hands/paws, Pads, Legs, Feet, Tail, Tail tip |
| 1 | Pattern: Solid, Stripes, Spots, Rosettes, Gradient, Tips/socks (fade up from the end), Patch, Mask, Tabby, Speckles, Hearts, Stars |
| 2-4 | Colour (RGB) |
| 5 | Size (4 bits), offset/fade (3 bits), mirror (1 bit: both sides, or left only) |

A region is a tag every vertex carries from the part that drew it (rest-space position does the rest), so a
layer works the same on the head, its muzzle, the body, limbs and tail.

Save: `GameSettings.FursuitCode` (the worn suit, `SaveOnly`) + `user://fursuits.json` (named designs).

## Geometry (Cartoon first; nothing moving rebuilds a mesh)
- The suit is a costume: built at rest into the figure's skin when the suit changes; bones pose it.
  Clothes still go on top (bandanas, tees); human hair and face are replaced; hats sit on the bigger head.
- Head: a fursuit-head profile table per type, scaled 1.3-1.7x a human head, on the head bone.
  Muzzle (loft forward, kind + length/width), nose (mesh on the muzzle tip), ears, tufts: rigid on the head bone.
  Eyes: the face band, new eye shapes (big glossy kemono, toonie pie-cut, semi-real almond) -> blinks and
  expressions keep working.
- Body: same skeleton. Padded/chubby = `Physique` inflation. **Digitigrade = padding**, as real suits do it:
  thigh-front and calf-back pads give the reversed-knee line, feetpaws with a raised heel; seats, bikes,
  IK, dances and `--skincheck` all keep working. (A real reverse-joint skeleton is out of scope.)
- Paws: mitten hands keeping the hand bones and grip frames (items still held); feetpaws replace shoes unless shoes worn.
- Tail: a 5-bone chain added only to looks with a tail (as skirts add theirs); sway/wag set by bones from
  speed and turning, at the existing remote pose rate. Ears static in v1.
- Markings and paint: new finish id 16 "Fur". Each vertex carries its region id (a vertex channel set by the
  part that draws it). The suit's layer table (8 layers x 2 texels) is a tiny data texture on a material
  variant cached per suit code (`perf-shared-materials` allows a variant as its own material; figures with
  the same suit share it). The shader walks the layers per pixel: region match, pattern from rest-space
  position (CUSTOM0), colour. Nothing is rebuilt when a layer changes on screen: the builder only rewrites
  the texture, and the mesh is rebuilt only when a part changes.

## UI
Character menu gets a Fursuit tab: Wear on/off, Preset row, part rows, base colour rows (HSV sliders + swatches), a Paint list
(add, remove, reorder layers; each: region, pattern, colour, size, offset, mirror),
sliders, Randomise, Save as / Load / Share code. Same `FigurePreview` turning live. OptionRow/slider rows are
already keyboard + pad navigable; VR through the menu panel (check the slider in VR). ux-guidelines checklist.

## Presets
Kemono: fox, cat, bunny, bear. Toonie: dog, dragon, raccoon. Semi-real: wolf, horse, tiger.
`Fursuits.ForSeed(n)` for bots and crowds.

## Bots, checks, tests
- Bots: `BotDirector.Add` puts a seeded suit on about one in N bots (server sets, replicated). Nothing new they do.
- Model viewer category "Fursuits": presets, heads x types, body types, markings (`[Showcase]`), `--models,test_output/models`.
- `FursuitCodeTests` (round trip, empty = no suit, unknown trailing bytes skipped, bad input rejected), `--skincheck` with suit looks, `--meshcheck`,
  `MeshRebuildDisciplineTests`, `tools/test.sh quick`; `tools/test.sh net` + a two-client check that the
  remote peer builds the same suit (code and skin) and sees the tail move.

## Slices (one draft PR, commits pushed as they land; Sonnet subagents per slice)
1. FursuitCode + tests, HumanPalette/FigureLook plumbing, head types + body/legs, model viewer.
2. Species parts (ears, muzzles, tails with bones, tufts, paws) + region tags + paint-layer shader + presets.
3. Builder UI + save/load/share code + replication + rides + bots + net check. **Done Dec 7 2026** (note `avatar/fursuits`).
4. PS1/Realistic pass, notes (`avatar/fursuits`), `tests/TO-TEST-BY-HUMAN.md` (pad, VR), PR record.
