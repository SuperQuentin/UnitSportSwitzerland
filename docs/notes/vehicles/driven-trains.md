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
- **Cab**: `HasCockpit`, the eye from `TrainVisual.EyeFrame` in the body's frame (`TrainEye`), the heavy cockpit pitch.
- **Parking** (#2135, PR #2142): E out of the cab is refused above `DismountSpeed` 1 m/s ("Stop the train to get out"); at a
  stand `FootPlayer.ParkTrain` trims the route to the train (+30 m either side) and parks a `VehicleBody` (`VehicleState`:
  `Flags` = `TrainParking.Pack`: consist, leading end, reverser, doors; `Track` = the legs' ids, `TrackArc` = the head's
  `TrackPath.Along`; protocol 100), the driver down beside the cab's door. `VehicleBody.Train.cs`: rail-locked (no physics,
  never shoved or beamed, asleep for good), its `TrainVisual` built headless too (the cars are its collision; the body's
  boxes, a line of cars from `Train.ExtraBoxes`, are off), posed on every peer from `FromIds` + `PlaceAt` in that peer's
  `FootPlayer.RailNetwork`, in a line behind the first car where it does not resolve (tried again every 2 s); posed again only
  on a rebuild (`GraphTracks.Generation`, which every user of the shared network compares, as only the first `Refresh` caller
  learns of one) or when the body moves (an origin shift). Got into at either cab: `VehicleReach` takes `TrainCabs` (each
  cab's door `TrainParking.CabDoor` 3 m in from its end, reach 3 m); `FootPlayer.ResumeTrain` puts it back on the same legs,
  and at the far cab (`RollingStock.CabAtRear`: units and push-pull sets, never a goods train) drives it from that end:
  `RollingStock.Reversed` (slots turned round) and `TrackPath.Reversed` (the head at the old rear). The far end leads in
  `TrailerCode`'s 256 bit (`TrainParking.Code`). A dedicated server keeps it like any vehicle (`MayPark`: an admin's, as
  every conjured vehicle); where its track is not loaded on getting in, it is put down on the nearest track, its consist kept.
- **Not done**: dial needles, horn and sounds, walking aboard, passengers; a parked train the object containers kept across a
  restart poses only if the tiles' piece ids are the same.
- **Checks**: `--traincheck [consist][,shots] --world flat` (the loop at its switch speed, 100 km/h then the full brake within
  the computed distance, the deadman, every pivot within 5 cm; #2135: out refused at speed, parked where it stood, solid,
  still, back in at the cab and off along the track, in at the far cab driven from that end, a goods train at its engine only;
  `park` runs that round alone, about a minute; `shots` adds `train-NN-parked`);
  `tools/trainnetcheck.sh` (B sees A's cars on the track, then A's parked train on the track and A back in; the server with
  `--admin-password test`, A logged in; `TRAINNET_EXTRA="--globe off"` in a worktree without the globe files).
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
