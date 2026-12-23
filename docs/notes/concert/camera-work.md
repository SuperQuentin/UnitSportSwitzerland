# Concert camera work: motion, techniques, Steadicams (#2597)

- **No camera jumps** (`CameraMotion`, pure): every rig computes a goal (its own path, or the shot's placing) and its real state travels there within limits (speed and acceleration, fixed 1/120 s substeps): dolly 3.5 m/s at 1.5, jib tip 3 at 1.5, wire cam 7 at 2, drone 10 at 3, Steadicam 2.8 at 2; pan 1.2 rad/s (whip 5), zoom 1 ln/s (crash 4). Dolly, jib and wire brake axis by axis, so they never pass the end of their travel; round a round stage's column the wire cam is followed in angle, radius and height. It snaps only on the first frame, a clock jump over 0.5 s, or a check's forced shot (`ForcedSnaps`).
- A player's camera elsewhere follows its relayed state (quicker limits, `RigMotion.Relayed`); let go, it moves off from where it is. A state with a NaN or infinite value is dropped (server and receiver), and a
  relayed one is held to the rig's travel and lens, the drone within 1 km (a NaN would stick in the follower for good). The two cuts after the one on air are prepared, so their cameras set off early; one still travelling at its cut is a moving shot (`CameraRig.Settled` false).
- **Techniques** (`ShotGrammar`, pure): a table of which rig kind (and `RigTraits`: push, side, high, low, wide lens) can do each, on what framing, in which mood, over how many beats; picked by (cut, seed, section, feel), never twice running (cut parity), wild ones in a peak or wild chorus, one cut in 8 at most. `ShotGrammar.Exempt` marks those meant not to show the face from the front. Rack and shallow focus are left out (depth of field is a post-process the Compatibility renderer does not have).
- **Steadicams** (rigs 6 and 12; `SteadicamPlan`, `SteadicamWalker`, pure; `ConcertCameras.Steadicam.cs`; figure `SteadicamOperator`): they read the cuts ahead, leave their downstage corner in time, walk round artists and instruments (0.9 m) inside the deck (0.5 m), and take the marks of their techniques round the lead. In a cut where `StageState.ToCamera` is over 0.5 a free one takes it, filming it `FourthWall` (from in front: any other technique may go behind, where nobody can be played to); a free one within 6 m in front of the lead is `ConcertPerformers.LensAt`. Operated by a player, the figure walks with their camera.
- **Close shots by the plan** (`ConcertCameras.Plan.cs`): the lead walks and turns (66 degrees into a crossing), so each singer-led cut is picked by where
  the song's `ShowBlocking` has them over its beats, the same on every peer (a catch-up walk, this peer's own, is followed while it lasts). For each rig on the
  artist `Judge` works out where it would stand at four moments of the cut and how far off the face that is (`ShotRigs.Off`): a face or a bust within 40
  degrees, a full figure within 60, a Steadicam only where the deck has room in front; with nobody able to, the best within 70, else a wide. Profile,
  over-shoulder and silhouette are for full figures only. Rigs travel to where the lead will be (0.6 s ahead on air, the cut's start before it) and aim 0.4 s ahead.
- **Longest lens a rig** (`CameraRig.ShotTight`): box lens on a platform 2.4 degrees, track, jib and wire 5, drone 12, Steadicam 14. A framing that needs
  more than 1.35 times tighter passes to another rig.
- **Operators stand by near the singer** (`SteadicamPlan.StandBy`, 7 m to their side, low at the front): the corners of a 48 m deck were too far for a lens
  window. A lens window takes the operator on the lead's side. On air, a close shot whose camera is past 75 degrees off the body's facing, or a
  Steadicam more than 6 m from the lead, gives way as a blocked one does.
- A face or bust whose head is out of the frame (a camera or an operator that has not caught up) gives way too, after 0.15 s and never at the cut itself.
- A face or bust whose head alone is hidden (an operator's camera across it) gives way as a blocked shot does.
- **The jib never films its own arm** (`CameraRig.ArmInView`): a lead near its base is behind its pivot seen from a far swing, so it goes to the nearest
  swing that keeps the arm out, on air or not, and where none does (the lead past its pivot) it looks out along the arm; a shot that would need that passes to another rig.
- **No camera body is hidden**: a lens sits inside its own camera's boxes and the feeds' near plane (0.7 m) is past all of
  them (the drone's rotors end 0.68 m out), so a spectator sees the camera on air, a Steadicam's included. The crew's
  operator wears black long trousers (`Jeans` with `BottomTint`) and a natural hair colour.
- **Off air, a Steadicam keeps out of a close shot** (`SteadicamPlan.OutOfView`, pure): while a face or a bust is on from another camera, the operator goes out to
  the side of that view they are on (never across it) until their own cut, and the singer does not play to them (nor to a lens nearer than 1.2 m).
  For the sight test a Steadicam is its camera, hood and sled and the operator behind it (`CameraSight.Steadicam`).
- **A close shot keeps the head**: a `Reveal` of a face or a bust comes in from the side (from below only on a full figure or the stage), `Gesture` is a little
  looser and lower and counts as a frontal technique (`ShotGrammarTests`). `--concertcamshots ... --sets sight` also fails on a face or a bust without its head
  for over 0.5 s (eyes or crown out of frame, hidden, or seen from behind; every frame of the song) and on an artist whose carrying ankle leaves the deck
  (-0.65..0.75 m).
- A figure that seems to float at head height in a long-lens shot from the wire cam is someone standing on the deck metres behind the singer: the lens looks down.
- **A blocked shot gives way** (`CameraSight`, pure, tier 0; `ConcertCameras.Blocked`): a moving head on the deck, 1 m in
  front of the jib's 2.4 degree lens (lead 31 m off, `--concert 5` around beat 64), filled the program black. The heads,
  cells, other artists and other cameras have no collider, so they are balls; colliders (stage, PA, players) are a ray.
  A shot is blocked when two of the lead's head, chest and the aim are hidden (no subject: a ball fills the middle). On
  each new cut and ten times a second the director swaps a blocked shot (a quarter second's grace on air), for the rest
  of the cut, to the FOH long lens, a wide or the drone. The crowd is not tested. A held or operated camera is never swapped.
  With nobody near (900 m) and no program wanted (`ConcertCameras.Watched`), no sight rays are cast and the Steadicam
  operators are not posed; the walk itself goes on.
  Check: `--concertcamshots <cds> --sets sight` (the whole song, a sample a beat: none nearly black outside Blackout, no
  camera sees its own body). The wire cam's own cables can be in its picture.
- **Checks**: `--concertcamcheck` ends with 240 held cuts, repeats and take/release included, asserting speed, acceleration, pan and zoom on every frame (`--concertcamold` drives the old way and fails it); tier 0 `CameraMotionTests`, `ShotGrammarTests`, `SteadicamPlanTests`.
- **Pictures**: `--concertcamshots <copy of a CD library> [--stagecd 39] --sets lens,walk,phrase,sheet,drop,clip` (windowed, real
  tiles, `--concert 5 --time 22`; `--concert 7` for side screens) into `test_output/2597/joined/`: HUD hidden and a fill light on the
  lead (`--fill 0` none), so not the show's own light. `--camperf <s> [--fx off|full]` times the show's frames instead.
- A lens window the operator cannot reach in front of a walking lead still happens (at the front edge there is no deck in front): then nobody is played to.
- **Operators keep out of the safe zones** (`concert/stage-blocking`): the front strip is a nearer deck edge for them (`SteadicamPlan.Behind`), what stands further in is walked round (`Around`). With the singer at the front there is often no Steadicam room in front: the shot passes to another rig.
- **Operators keep off people** (#2597, `ConcertCameras.SeePeople`, `SteadicamWalker`): artists, every player drawn on the deck or catwalk (local, remote, bots, whoever carries the other Steadicam) and the other operator, camera and body. The camera keeps `Clear` (1.2 m) from a person, so the body 0.57 m behind it stays off them however they turn; keep-outs are kept nearest first (`Near`, 24), so only a far one is ever dropped. One coming their way is stepped round early, to the side they are already on (`GiveWay`); corners of a way round are taken slowly; walled in they go as near as there is a way and wait (the director then passes the shot on). The lead keeps its plan: the operator gives way. Each peer goes by the players it sees, so operators may differ a little between peers; nothing on the wire. A player carrying the camera is not stopped. Operators have no physics collider. Dancers do not avoid operators or players.
- **Feet on the deck**: the walk is `Rigged` in from every edge for the camera, and the rig's follower brakes for that box (`CameraRig.CarryBox`): it used to overshoot a walker stopped at an edge, the operator 0.6 m off the deck. `--concertcamshots ... --sets sight` checks feet on the deck, clear of the zones, and 0.45 m between the operators' bodies and everybody, with a stand-in player walked across.
- **An operator's body steps round the camera** (`OperatorStance`, pure, #2597): the walk keeps the camera clear of people, not the body trailing and swinging behind it (0.36 m from a musician on concert 5). So the operator stands round the lens where they are 0.6 m from everybody, the other operator and their camera too: at a constant arm's length, figure, vest and hands turned together (`Figure.Step` takes the camera's yaw plus `Slide`), at most 2 rad round and 3 rad/s, on one side for as long as somebody passes, and back. The lens does not move; every way round keeps the feet on the deck and out of the zones (`Rigged`). In the rig's frame: the stage frame is mirrored.
