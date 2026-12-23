# Concert camera work: motion, techniques, Steadicams (#2597)

- **No camera jumps** (`CameraMotion`, pure): every rig computes a goal (its own path, or the shot's placing) and its real state travels there within limits (speed and acceleration, fixed 1/120 s substeps): dolly 3.5 m/s at 1.5, jib tip 3 at 1.5, wire cam 7 at 2, drone 10 at 3, Steadicam 2.8 at 2; pan 1.2 rad/s (whip 5), zoom 1 ln/s (crash 4). Dolly, jib and wire brake axis by axis, so they never pass the end of their travel; round a round stage's column the wire cam is followed in angle, radius and height. It snaps only on the first frame, a clock jump over 0.5 s, or a check's forced shot (`ForcedSnaps`).
- A player's camera elsewhere follows its relayed state (quicker limits, `RigMotion.Relayed`); let go, it moves off from where it is. The two cuts after the one on air are prepared, so their cameras set off early; one still travelling at its cut is a moving shot (`CameraRig.Settled` false).
- **Techniques** (`ShotGrammar`, pure): a table of which rig kind (and `RigTraits`: push, side, high, low, wide lens) can do each, on what framing, in which mood, over how many beats; picked by (cut, seed, section, feel), never twice running (cut parity), wild ones in a peak or wild chorus, one cut in 8 at most. `ShotGrammar.Exempt` marks those meant not to show the face from the front. Rack and shallow focus are left out (depth of field is a post-process the Compatibility renderer does not have).
- **Steadicams** (rigs 6 and 12; `SteadicamPlan`, `SteadicamWalker`, pure; `ConcertCameras.Steadicam.cs`; figure `SteadicamOperator`): they read the cuts ahead, leave their downstage corner in time, walk round artists and instruments (0.9 m) inside the deck (0.5 m), and take the marks of their techniques round the lead. In a cut where `StageState.ToCamera` is over 0.5 a free one takes it, filming it `FourthWall` (from in front: any other technique may go behind, where nobody can be played to); a free one within 6 m in front of the lead is `ConcertPerformers.LensAt`. Operated by a player, the figure walks with their camera.
- **No camera body is hidden**: a lens sits inside its own camera's boxes and the feeds' near plane (0.7 m) is past all of
  them (the drone's rotors end 0.68 m out), so a spectator sees the camera on air, a Steadicam's included. The crew's
  operator wears black long trousers (`Jeans` with `BottomTint`) and a natural hair colour.
- **A blocked shot gives way** (`CameraSight`, pure, tier 0; `ConcertCameras.Blocked`): a moving head on the deck, 1 m in
  front of the jib's 2.4 degree lens (lead 31 m off, `--concert 5` around beat 64), filled the program black. The heads,
  cells, other artists and other cameras have no collider, so they are balls; colliders (stage, PA, players) are a ray.
  A shot is blocked when two of the lead's head, chest and the aim are hidden (no subject: a ball fills the middle). On
  each new cut and ten times a second the director swaps a blocked shot (a quarter second's grace on air), for the rest
  of the cut, to the FOH long lens, a wide or the drone. The crowd is not tested. A held or operated camera is never swapped.
  Check: `--concertcamshots <cds> --sets sight` (the whole song, a sample a beat: none nearly black outside Blackout, no
  camera sees its own body). The wire cam's own cables can be in its picture.
- **Checks**: `--concertcamcheck` ends with 240 held cuts, repeats and take/release included, asserting speed, acceleration, pan and zoom on every frame (`--concertcamold` drives the old way and fails it); tier 0 `CameraMotionTests`, `ShotGrammarTests`, `SteadicamPlanTests`.
- **Pictures**: `--concertcamshots <copy of a CD library> [--stagecd 39] --sets lens,walk,phrase,sheet,drop,clip` (windowed, real
  tiles, `--concert 5 --time 22`; `--concert 7` for side screens) into `test_output/2597/joined/`: HUD hidden and a fill light on the
  lead (`--fill 0` none), so not the show's own light. `--camperf <s> [--fx off|full]` times the show's frames instead.
- A lens window the operator cannot reach in front of a walking lead still happens: then nobody is played to.
