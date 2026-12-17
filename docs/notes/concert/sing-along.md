# Sing along, the rhythm cue and special moves (#2501)

- **Sing emote** (`FootPlayer.Sing.cs`, `HumanMeshBuilder.Sing.cs`, `Avatar/MicModel`): emote 39 "Sing" (the table is
  append only), on the wheel's **first page**, last slot (next to the top one; Arm wave, which it displaces, is on the
  "Show" page: `HumanMeshBuilder.EmoteLayout`, the wheel's layout is its own, the catalog is not). Held (`DanceId` =
  `FootPlayer.SingDanceId`, `FootPlayer.SingingAlong` on any peer's copy) the player takes out a handheld microphone:
  `DanceParams.Mic` (0..1, eased at 3/s on every peer) lays the figure's item hand (the rig's left, the figure's right) over whatever the move does:
  `HumanMeshBuilder.MicArms` (in `Compose`, after the arm solve) solves backwards (#2546): the grille's place at the mouth (
  `MicAtMouth`, 3 to 8 cm from the lips, a little to the side) gives the handle, the handle the wrist (`MicWrist`, a short fixed-point
  solve, because the hand points along the forearm), the wrist the elbow, clear of the body, so it works over any arm aim kind.
  The hand is a fist closed round the handle (`FigureLook.Grip` = `GripId.Microphone`, built when the look is, like the sword's;
  `HandGrip.Microphone`, `docs/notes/avatar/hand-object-rules.md`). The microphone is its own node under the figure (`MicModel`,
  a procedural mesh built once per style family, `[Showcase("Items", "Microphone")]`), placed from the hand's grip frame only
  (`PlaceMic` -> `HumanMeshBuilder.MicNodeAt`, never aimed at the mouth); taken out of and put away in the back pocket at full size (never scaled; `HumanMeshBuilder.MicInHand`, #2546); nothing is
  rebuilt. A jump on the beat keeps the arm (`ApplyMic` over the air pose). `FootPlayer.MouthPoint` (world) and `FootPlayer.MicNode` are what the next part's lights aim at.
- **Body**: with music near, a singer dances **as `DanceId == 1` does** (`StepDance`'s music path: the music's own moves,
  section, crowd, break picks), with `SingMove`: a move the microphone arm can take (`HumanMeshBuilder.SingFits`, a stand-up
  list: sways, steps, bounces, head moves) or else one of four standing ones by bar (not the shoulder lean: its head over the shoulder is out of the grille's reach) (`SingFallback`): clapping, arm shapes
  (YMCA, Macarena), air instruments, floor and break moves, the crowd jump stay off. With no music near, the Sing move
  itself: a gentle sway (`DanceMove.Sing`) at the free 120 bpm clock. It counts as a dancer in `DancersAround`.
- **Phrases**: between sung phrases (the CD's vocal silent for 0.6 s, `RadioGroove.Voice`, no analysis = never) the microphone
  lowers to the chest over 0.35 s (`DanceParams.MicLow`) and the free hand opens out and waves with the beat; a phrase brings
  it back up. All derived from the shared clock and the burnt analysis: no wire state.
- **Face**: `FootPlayer.DanceFaceNow` as for any dancer to music near, but the seed's personality is forced to "singer"
  (`DanceSeed() & ~3u`), so the lips sing the line in full (`DanceFace.Sing` amount 1), not the crowd's half mumble. Nothing
  added to `DanceHearing`. With no music the face is the emote's Happy.
- **Mirror** (`avatar/face-mirror`): up for as long as the player sings when their own face is not visible to them: first person
  always; third person while the camera is behind the head (`FootPlayer.FaceCameraDegrees` over 100 deg hides it, back under 80
  deg shows it: `FaceMirrorWindow.FaceHidden`, tier 0). Third person puts the figure (and the microphone, the head effects) on
  the extra `OwnBody.MirrorLayer` (bit 13) while the mirror is up; the mirror's camera draws that layer and `OwnBody.Layer`
  only, so the world is not rendered a second time. The picture reaches under the chin to take in the microphone. Not in VR.
- **Replication**: the `DanceId` and nothing else. A bot sets it on its server body (`bots/bot-capability-map`).
- **Controls**: the emote wheel (B / D-pad up held, aim, let go; in VR hold R stick up and aim with the right hand): the same
  on keyboard, pad and VR (`xr/vr-action-map`). Jump on the beat scores while singing and does not leave the song.

## Rhythm cue (no ring any more)

`PogoQte.Cue` draws **nothing** until the player taps in rhythm: `PogoBeat.Cueing` (tier 0, `PogoBeatTests`) is set by two hits
(Perfect or Good) a beat to `CueWithinBeats` (4) apart, held until `CueHoldBeats` (2) beats after the last. Then a canvas shader
(`ColorRect`, a radial falloff from the **top right corner**, no edge, alpha 0.16 + 0.24 x the beat's pulse) fades in over 0.35 s,
pulsing on each beat as heard, gold for Perfect, green for Good, a muted red for 0.7 s after a miss, stronger with the combo
(x16 at most), fading out over 2 s once the tapping stops. A small combo number (`x4` and up) sits in the corner. No grade words,
no hint text. **Reduce motion** (`GameSettings.ReduceMotion`) holds the pulse still. The shader's parameters are set once a
frame with static `StringName`s; the tint and the number only when they change. The F1 row stays (`ControlsHelp`). The windows
are as before (70 / 140 ms, 0.4 beat at most) and a first jump on the beat still starts the pogo.

## Special moves on a new best

- The best combo is `GameSettings.PogoBest` (saved by `GameSettings.SavePogoBest`, one key written alone, at the end of a run,
  never in a test run, and `PogoQte.KeepBest = false` in `--pogocheck`). `PogoBeat.Stored` is the judge's copy; `PogoBeat.TakeSpecial`
  is true when the running combo passes the best the run **began** with, at least x8 (`SpecialMin`), once a run, and again every
  16 more (`SpecialStep`). The first ever run fires at x8, never before.
- `PogoQte` picks the move (`PogoBeat.PickSpecial`: never the one before; the break set only when the next bar is a fourth) and waits
  for the next bar of the song's own clock, then sets `DanceId` to the special emote: **Spin jump** (2 bars, the figure's own full turn,
  `HumanMeshBuilder.SpinYaw` on its transform, opposite ways on the two bars, landing on the bar), **Star jump** (2 bars), **Knee slide**
  (1 bar), **Windmill** or **Headspin** (4 bars: the down, then the power move). They are emotes 40-42 (and 37, 38) of the catalog, on the
  wheel's "Show" page, so every peer draws them from `DanceId` alone. `FaceExpression.Starstruck` is held for them (its sparkles over the
  head: `avatar/head-fx`, replicated `HeldFace`) and let go at the end. At the end (on a bar) `DanceId` returns to what it was: the dance,
  the pogo or the song. The combo is not touched, the press is not taken, taps go on scoring through it. The mic is put away for the
  move (the Sing emote is not `DanceId` then) and comes back after it. Another pick on the wheel, E or a fall ends it at once.

## Checks

`--pogocheck --world fixture` (the cue, the special at x8, the song), `--emotecheck` (catalog, wheel layout, clearance of the new moves),
`--emotewheelcheck`, `--ownbodycheck` (the mirror while singing, in first and third person, the layer), tiers 0 `PogoBeatTests`,
`FaceMirrorWindowTests`. By eye: `test_output/concert/sing/` (`tools/probe.sh`, `--singshots`).
On the stage and over the network: `tools/singnetcheck.sh` (two real peers and a late joiner), `--concertstagecheck --stagereal` (the microphone on the concert's own music), `--figurelampcheck` (PS1 figures and lamps): `concert/sing-along-stage`.
