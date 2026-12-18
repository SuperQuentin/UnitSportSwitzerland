# Face mirror: your own face, emotes and dances in first person (#2495)

- **What**: in first person you cannot see the face you pick on the emote wheel's Faces pages
  (`FootPlayer.HeldFace`, `player/emote-wheel`). A small mirror window slides up from the bottom edge, at the bottom
  left, showing your own figure's face live with the effects over its head (`head-fx`). Emotes and dances
  (`DanceId`: the wheel's and the radio's) open it too, for as long as they play. Never another peer's. Local display only: nothing new on the network, nothing to
  add for bots (`bots/bot-capability-map`: a bot has no screen).
- **When** (`Player/FaceMirror`, a `CanvasLayer` child of the `FootPlayer`, built the first time a face is picked
  in first person; timing in `Avatar/Face/FaceMirrorWindow`, plain C#, `FaceMirrorWindowTests`): up while the face is
  held, lingers 2 s after `HeldFace` is back to 0, slides down in 0.3 s (up in 0.35 s, a smoothstep). It moves by
  one linear slide value that only climbs or falls, so a new pick during the linger or the slide out brings it back
  from where it is, with no jump. **Allowed** (`FootPlayer.FaceMirrorAllowed`): the local owner's figure is drawn
  from its own eye (`BodyFromEye`), visible, not in VR. Anything else (third person, a ride or a cockpit where the
  walker's figure is hidden, VR, the dedicated server) sends it away **at once**: an empty backdrop sliding down
  would only show a window with nothing in it.
- **Setting**: `GameSettings.FaceMirror`, Settings › Gameplay › *Emote window*, on by default; off sends it away at once and
  nothing renders.
- **Picture**: a `SubViewport` with `OwnWorld3D = false` (the player's world: no second world, no second render of it
  but the figure), a `Camera3D` with `CullMask = OwnBody.Layer` only, `Far` 4 m and its own `Environment` (a plain
  soft blue-grey backdrop, its own ambient so the face reads at night). `RenderTargetUpdateMode` is Always only while
  the window is up and its layer is visible (a hidden HUD for a shot or a photo stops it), Disabled otherwise. The texture
  is a `TextureRect`, **not flipped** (the owner's call after playing it: you as others see you, not a mirror's left for right), and a small rounded-glass shader (rim, faint sheen). 2x supersampled.
- **Camera**: in front of the head, looking back at it, held to the **drawn head bone** (`SkinnedFigure.HeadPose`, place
  and turn, in every pose), so the face stays still in the window while the body walks and only the shoulders move. Not
  to `_poseMounts.Head`: that has no turn, so the head rocked in the picture. Framed from how far the figure's mesh rises
  over the head's middle **at rest** (`Mesh.GetAabb`: big fursuit head, ears, a hat): taken from the posed mount it
  changed with the stride's bob and the picture zoomed at every step,
  and it eases out (5/s) to take in the effects while there are some, back in when there are none. Nothing is allocated per
  frame: one `Transform3D` for the camera and one for the window's position, set only when it changes.
- **Emotes and dances: further out** (`FaceMirror.Subject`, `FootPlayer.FaceMirrorSubject`): a gesture (the wheel's first
  page) from the waist up, a dance head to feet, both with room for raised arms. Held to the body's place, **not the head**,
  which would cancel the move out. A face picked meanwhile is close up for its life, then the body again; the view eases
  between them (5/s), but is framed at once when the window opens. Lingering, it goes on showing what it showed.
- **Gaze and effects**: while it is up the face's gaze target is the mirror's lens (`FaceMirror.LookTarget`), and the
  head effects, hidden in the owner's eye view before, are shown and put on `OwnBody.Layer` (`HeadFxNode.DrawLayers`):
  the eye's camera culls them (they never show in the first-person view), they cast no shadow (quads with shadows
  off), the wall mirrors and cab mirrors, which draw that layer, show them with the figure. `FootPlayer.HeadFxShown`
  is the effect drawn: in first person it is `None` unless the mirror is up (`EmoteWheelProbe` reads it that way).
- **Where**: bottom left, 16 px from the edge, its bottom 56 px up (over the health and air bars of `PlayerFeel`,
  which end 44 px up), 160 x 182 px. On `CanvasLayer` 3: **under** the health bars (4), the wheel (6), the inventory
  (12), chat (15) and the touch controls (13), so it never covers one of them; a chat line scrolling by draws over
  its corner for the few seconds it lives (the chat's feed is the one thing that shares this corner). Hidden HUD
  (`HideHud` of the shots and the trailer hides every `CanvasLayer`) hides it and stops its picture.
  **Touch**: above the floating stick's resting place (`TouchLayout.StickHome`: 20 mm up, 12 mm radius), 14 mm wide,
  inside the safe area (`TouchControls.MeasureScreen`); the action keys of a left-handed layout sit at this corner
  too and were not checked (`tests/TO-TEST-BY-HUMAN.md`). It ignores the mouse and every other input.
- **VR**: not shown. A flat HUD is not appropriate in the headset (`ui/ux-guidelines` 2b: no head-locked UI), and
  there is no HUD plane in `src/XR` to put it on that is trivially right (the wrist watch and menus are for
  other things). `XrSession.Active` is not allowed, so the effects stay hidden from the headset as before.
- **Not fixed**: head effects sit inside a big fursuit head (see `head-fx`, "Tall heads").
- **Check**: `--ownbodycheck[,dir] --world flat [--nosuit]` (the player is in the last fursuit preset, `--nosuit` for
  a plain figure; `--style ps1`, `--time 23`): the window's slide, linger, re-pick, hidden HUD, third person and a
  ride, the cull masks and layers, the face still in the picture while walking, gestures and dances framed; in a window the pictures `1_rest`, `2_slide_in`, `3_up_<face>`, `4_slide_out`,
  `5_gone`, `6_walk_<n>`, `7_<emote>` (each with `_view`, the picture alone) in `dir`.

## Singing along (#2501)

It also comes up for the Sing emote (`concert/sing-along`) while the player's own face is not seen: first person always, third person while the camera is over 100 deg round the back of the head (back under 80 deg: `FaceMirrorWindow.FaceHidden`, tier 0). A singer is `Subject.Face` first (`FootPlayer.FaceMirrorSubject`), though Sing is a dance emote: the body framing is for the other dances, the microphone already hides the singer's body. The figure, its microphone and head effects are put on the extra `OwnBody.MirrorLayer` (bit 13) while it is up, and the mirror's camera draws that layer and `OwnBody.Layer` only, so the world is not rendered a second time. The face picture is wider and reaches lower (`MicWidth`, `MicDrop`, eased by `_micMix`) for the microphone's grille and the hand under the chin; the body picture needs no change. The mirror is built for it from third person too (`FaceMirrorSingAllowed`). Not in VR. A picked face's, a gesture's and a dance's rules are unchanged.
