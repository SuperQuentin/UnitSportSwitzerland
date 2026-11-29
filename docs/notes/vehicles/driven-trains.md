# Driven trains (#71 phase 2)

- **The seam** (`World/Rail/TrackNetwork.cs`, agreed with #2063): `ITrackNetwork` (`Nearest`, `Next` straight route first,
  `Resolve(id)`, `Rebuilt`), `ITrackPiece` (`Id` even, `TrackId`, `Sample`, `LimitKmh`, `Kind`, `Running` a preference),
  `TrackMove` (`Role`, `SwitchId`, `DivergingKmh`). `GraphTracks` joins pieces at node keys by the 60 deg straight-on rule;
  `LaneGraphTracks` wraps the traffic's rail `LaneGraph` (`Refresh` on a rebuild, piece ids from the end keys and the length);
  `FixtureTracks` is the checks' oval (passing loop with two switches, a 60 km/h zone, a 2% hump). #2063's `RailNetwork`
  implements the same interface later (`RNOD` moves, `RATR` limits).
- **`TrackPath`**: the train's own route, grown ahead through the switch the driver set (`RouteChoice`, spent on the first
  switch planned) and behind when backing, trimmed; `Limit(look, length, decel)` = the braking curve to every limit ahead and the
  diverging speed while the switch is under the train; `WriteIds`/`FromIds` (the lowest bit is the leg's direction) and
  `Project` for a remote copy.
- **`TrainDynamics`** (pure, tier 0 `TrainDrivingTests`): lever +1..-1 (P1-8, B1-7) plus emergency, `min(F0, P/v)` under
  adhesion 0.33 of the powered mass (a rack's pinions: no cap, `RackKmh`), electric brake at once, air brake lagging (P 1.5 s,
  G 6 s), resistance, the gradient per car, Sifa deadman 30/34/37 s (any control answers; released standing with the lever in
  braking), ZUB-like protection (+5 km/h warns, +10 brakes to the limit).
- **The ride** (`Player/Train`, `RideKind.Train` 206; the consist in `TrailerCode` = consist + 1): `FootPlayer.TrainPhysics`
  (FootPlayer.Train.cs) puts the train on the nearest track within 30 m facing the body's way (`PutTrainDown`, refused "No track
  here"), reads `RideInput` (throttle/brake move the lever, Space emergency, A/D the next switch, Shift answers), the reverser on
  shift up/down and the doors on the destination action standing (keyboard only so far), places the body on the first car and
  poses every car (`TrainVisual`: `Section{k}` top-level `AnimatableBody3D`s, chords between their own pivots, lamps by
  direction). The HUD line under the view: notch, speed / limit (ahead), reverser, next switch, doors, alarms.
- **Replication**: `TrackLegs` (long[], on change, protocol 99); a remote copy resolves them in its own network and finds the
  head from the body (`Project`), else the cars in a line behind the first. The lever, doors and direction in `Anim`.
- **Cab**: `HasCockpit`, the eye from `TrainVisual.EyeFrame` in the body's frame (`TrainEye`); the resting look `TrainCockpitPitch` (-0.32 rad, lower than a truck's -0.24) keeps the dials above
  the HUD's two lines at 720p with the track ahead in view.
- **Cab dials** (#2135): `TrainMeshBuilder.Instruments` puts a board at the desk's front, square to the eye, under the
  windscreen's foot (above where the HUD's two lines sit at 720p) and builds it with `CockpitKit.Panel(face, eye, trim)` (the
  kit's wheel-less plane): the speedometer in the middle (`RollingStock.SpeedoKmh`: the next 20 km/h past 110 % of the
  consists' top speed, red from the top speed; FLIRT 180, Re 460 220, Re 420 120, metre gauge 80) with a yellow limit mark
  (`Panel.Marker`), the main pipe on the driver's left and the brake cylinders on the right (0-6 bar; the pipe red under 3.5),
  four lamps beside the speedometer (left: emergency over doors; right: deadman over protection). `CabReading` (pure, in
  `TrainDynamics.cs`, tier 0) is what they show: the cylinders 3.8 bar at a full service, the pipe derived from them (5
  released, 3.5 at a full service, 0 in emergency). `TrainCarRig.SetCab` sets the first car's leading cab only, each needle
  turned or lamp shown on change (a quarter km/h, 0.02 bar); the needles and lamps are made on the first reading (the traffic's
  trains carry only the faces), drawn to 40 m. A remote copy (`Train.AnimateRemote`): the speed it is drawn at, the cylinders
  at the lever's notch, the lamps from the alarms and doors in `Anim`, no limit mark (not sent). Viewer: "Trains" has two
  "cab dials" entries with set readings (`TrainCarRig.DialsAlone`).
- **Not done**: parking (getting out removes the train), horn and sounds, walking aboard, passengers, a lit cab (the dials are
  backlit, the cab is not).
- **Checks**: `--traincheck [consist][,shots] --world flat` (the loop at its switch speed, 100 km/h then the full brake within
  the computed distance, the deadman, every pivot within 5 cm; with `shots` also the cab at a braked stand, running with the
  deadman's lamp and standing in emergency: `train-03-cab`, `-04-cab-deadman`, `-05-cab-emergency`); `tools/trainnetcheck.sh` (B sees A's cars on the track,
  `TRAINNET_EXTRA="--globe off"` in a worktree without the globe files).
- **Controls on three devices** (#71 phase 3; rows in `xr/vr-action-map`, `Core/ControlsHelp` "Train", the HUD's second line
  through `InputHints`): the lever on throttle / brake (W S, RT LT; VR: the triggers or the desk's lever gripped, `XrCabControls`
  "train" `Kind.Hold`), emergency on jump (Space, A; VR: a poke), the next switch on the steer (A D, the stick), the reverser on
  shift up / down standing (Shift Ctrl, RB LB; VR: a spring lever), the doors on the door action standing (G, X; VR: a poke), the
  deadman answered by any control or tuck_boost (Shift, X). Horn and sounds: not yet.
- **Bots** (#837, row in `bots/bot-capability-map`): `TrainDriver.Controls(me)` as `RideControls` (holds the cab's target),
  `TrainDriver.Choose` for the next switch, `FootPlayer.TrainReverser` / `TrainDoors`; on a dedicated server there is no rail
  network yet (the traffic's rail graph is client-side until #2062).
- **Switch records** (#2138 by rail-network: `SwitchAt`, `Allowed`; #2135: `Refine` roles and speeds) take the record's `SwitchSite.Id`, its
  legal moves (`LegOf` the arriving leg, `Allows` each leaving one), roles (a facing turnout's straight leg first, the diverging
  leg at the record's `DivergingKmh`; trailing and diamond moves plain, still named) where a tile has `RNOD`; the 60 deg rule and
  `TrackIds.Switch(key)` elsewhere, so #2087's blades and the driven train name a switch alike.
