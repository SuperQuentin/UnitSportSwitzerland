# Head fx: pixel effects over a face (#2168, phase B)

- **What**: a "!", a "?", zzz, hearts, steam, sparkles, notes, snowflakes, dizzy stars and shock lines over a
  walker's head, from the face it shows (`HeldFaces.HeadFxOf(expression)`, bits `HeadFx`, append only;
  the `// head fx:` notes in `FaceExpressions.Of`). Shocked shows two (lines and "!").
- **Which face**: the expression actually drawn (`FootPlayer.FaceMood`): a held face's, and also an emote's
  (a shrug's "?", headbanging notes) and a knocked-out body's stars. None while the face follows the music
  (`DanceFace`), swimming or wall climbing (their figures are posed apart: no head mount), in the owner's own
  eye view (`BodyFromEye`: first person, VR) unless the face mirror is up (#2495: then the quads are on `OwnBody.Layer`, so only the mirror draws them), and past `FootPlayer.FaceDrawDistance` (30 m, the quads'
  visibility range). Every peer draws its copy from replicated state; the dedicated server draws nothing.
- **How** (`Avatar/Face/HeadFxNode`, `shaders/body/head_fx.gdshader`): a node under the walker figure at the
  head's mount (`GaitMounts.Head`), a pool of 8 quads sharing one `QuadMesh` and one `ShaderMaterial`. `Show(fx)`
  sets each quad's `instance uniform vec4 fx_slot` (glyph, motion, phase, the motion's own number) only when
  the effect changes; the shader billboards and moves them off `TIME` (pop and bob, rise and fade, puffs off
  both sides, twinkle, a world-space orbit, falling flakes, quivering lines). CPU per frame: the node's
  position. No mesh is built, nothing is allocated.
- **Tall heads (#2495, not fixed)**: the quads move off the head's mount by fixed offsets (up to 0.5 m), so over a big fursuit head they sit inside it and are hidden by it (seen in the face mirror, the same on every peer). Lifting the node by how far the figure's mesh rises over the mount would fix it for all peers.
- **Fade out**: when a face is let go (its life up, "No face", another face without effects) `Show(None)`
  starts a 0.5 s fade (`HeadFxNode.FadeSeconds`, about the face's own ease back): `Step(dt)` sets one float
  per quad (`instance uniform float fx_life`, 1 down to 0) that scales the dither alpha, then hides the quads.
  It runs from the drawn state on every peer, so no timer travels; `HeadFxShown` reads None from the start of it.
- **Glyphs**: one atlas made once from text art in `HeadFxNode.Art` (16 px cells, a dark outline on every
  glyph so it reads on sky and snow), sampled `filter_nearest`. Fades are a 4x4 ordered dither, not blending:
  nothing to sort. Unshaded: the same in every style (checked Cartoon and PS1).
- **Atlas rows** are `HeadGlyph` (append only). The last four (joy, sad, angry, calm) are the concert crowd's emoji
  (#2552, `audio/lyric-mood` phase D), in no `HeadFx` recipe.
- **A new effect**: a glyph row at the end of `Art` and `Glyph`, a bit at the end of `HeadFx`, a recipe in
  `HeadFxNode.Recipes`, a motion branch in the shader if none fits, and the faces that use it in `HeadFxOf`.
- **Check**: model viewer **Faces › Head fx** (every face with effects, and three held over a wheel dance):
  `--models,<dir> --modelsonly "Head fx" --modelsyaw 180 --modelslook 0,1.7,0,1.2`. `--emotewheelcheck` and
  `tools/emotenetcheck.sh` read `FootPlayer.HeadFxShown`.
