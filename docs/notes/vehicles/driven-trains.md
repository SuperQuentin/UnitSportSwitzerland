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
  head from the body (`Project`), else the cars in a line behind the first. `Anim` (`Train.WritePose`): X the lever, Y the doors,
  Z the signed speed (its sign the way it runs, as `AnimateRemote` reads it), W the alarms (bits 0-4) + 32 the horn + 64 emergency
  (`Train.AlarmOf` / `HornOf` / `EmergencyOf`).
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
  trains carry only the faces), drawn to 40 m. A remote copy (`Train.AnimateRemote`): the speed from `Anim`'s Z, the cylinders
  at the lever's notch, the lamps from the alarms and doors in `Anim`, no limit mark (not sent). Viewer: "Trains" has two
  "cab dials" entries with set readings (`TrainCarRig.DialsAlone`).
- **Sounds** (#2135): `Audio/TrainSounds` (static loops: the horn's two tones, traction, air hiss, brake squeal, door beeps and
  slide, the door thump, the deadman buzzer), `Player/TrainSoundMix` (pure, tier 0 `TrainSoundTests`: gains and pitches from a
  `TrainSoundCue`), `Avatar/TrainCabSounds` (spatial players on the leading car, `TrainVisual.Sounds`, set only on change; its
  `[SoundShowcase("Train")]` mixes scenes offline). The owner steps it from its dynamics (`Train.SoundCue`), a remote copy from
  `Anim` (`TrainSoundCue.From`), so both hear the same train. The horn: a Makrofon-type pair at UIC 644 / EN 15153-2's 660 Hz
  and 370 Hz, held it sounds high then low (a tap: high alone); its press answers the deadman. Motors: under power as the notch,
  a murmur coasting, the electric brake's whine at speed, pitch `0.32 + v/24`. Air: the mix's own cylinder lag (the dynamics'
  times) hisses while it fills or empties. Squeal under the brake below 25 km/h. Not modelled: rolling noise, rail joints,
  the protection's warning tone, the reverser (a remote copy does not know it: power at reverser 0 still whines).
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
- **Walking aboard** (#2135, #2105's B8 for a player's train; PR #2152): unit cars and coaches are hollow
  (`Avatar/TrainSaloon`, from one pure layout `Player/TrainInterior`: walls lofted in the livery's bands with the doors'
  holes, the window band as pillars and panes you see through, roof over a ceiling, floor, end walls with the gangway's
  passage, hollow half bellows, seats in bays of facing rows 2 + 2, poles at the vestibules, a coach's racks; the furniture a
  `Saloon` mesh drawn to 150 m, `TrainCarRig.SaloonRange`; locos and wagons stay solid). A deck per car (section = the car as
  the train runs, in its rig's frame, a turned car's deck `HalfTurned`): floor, ceiling, the skirt under the floor, walls,
  `DoorShut` leaves and `DoorStep` ramps down to 0.45 m under the rail head (at most 37 deg, every door of every car on the
  driver's doors: `Train.Doors`, a copy's `Anim.Y`, a parked train's flags), the cab solid (the driver's: a bulkhead with a
  door shut to riders), end walls shut or with the passage. **Gangways** (`TrainInterior.OpenEnds`): only between two saloons
  with no cab there (the FLIRT's and the metre-gauge unit's Jakobs joints, coach to coach), never into the loco or between
  wagons; a shut end shows its gangway door (`TrainCarRig.SetGangways`, set once per consist). Each car's deck runs into the
  gangway to 0.3 m past the joint, so two decks overlap there and a walker changes `DeckSection` without a jump (3 cm at
  80 km/h). Seats: `Train.Seats` = the driver's seat in the leading cab, then every seat car by car
  (`TrainInterior.SeatIndices`), each `SeatAnchor` with its car's `Section`; `StandSpot` in the aisle at its knee room; the
  same seat from the other end `TrainInterior.Turned`. `DrivenFromInside` false: the cab is got into from its door outside.
  `FootPlayer.SectionFrame` is a train's `Rigs[k]` (driven or parked), `PlayerDecks.ReachOf` counts each car's place behind the first,
  the walker is excepted from the cars with a deck (a loco's box stays solid). A copy's ride is its code's train
  (`Train.OfCode`, the server's too). The boarding contract (`world/transit-boarding`): a player's train is the service's on
  no line (Hosted by the driver's name, Parked `v:` + name), seats asked of it; parking and getting back in move riders and
  seats to the new key in the same tick (`TransitService.Moved`, `FootPlayer.TrainAboard.cs`; a seated rider keeps its seat by
  index, `TrainInterior.Turned` from the other end, snapped onto it as the new form draws it). Bugs fixed on the way: a seated
  rider faced the seat's back (`TrySitAboard` read the seat's +Z).
- **Net traps met** (#2135): a copy's consist arrives after its first frames (its `TrainVisual` built again): a deck set kept
  from before had the old consist's decks and excepted cars that were gone, and the new car boxes walled the door
  (`PlayerDecks.Scan` rebuilds a train's set when its `Decks` or `Cars` change). A copy's doors are its pose's (`Anim.Y`), never its
  idle ride object's. `DeckSection` replicates on change (reliable) and `DeckPos` every send: across a joint they landed apart
  and other peers drew the walker a car's length off for a frame; the section switch now writes `DeckPos` in the same step and
  `PlayerDecks.PlaceShown` holds the last spot (0.3 s at most) until section and place agree. A check reading a copy's place must read it
  after every `_Process` (`TrainNetProbe.UntilLate`): read before, the copy stood where the last frame put it on cars this
  frame's physics had moved on (3 m at 80 km/h at a loaded machine's frame rate). The net check's course was laid a metre under
  A's feet (cars sunk, door lintels at head height): it is laid on the ground now.
- **Not done**: a lit cab (the dials are backlit, the cab is not); a parked train the object
  containers kept across a restart poses only if the tiles' piece ids are the same.
- **Checks** (#2135, walking aboard): `--traincheck [consist],aboard[,shots] --world flat` (a second body walks up a door's
  step at a stand, the train runs at 80 km/h on the fixture with no 60 zone (`FixtureTracks(.., zoneKmh)`), it walks through
  the gangway into the next car without a jump and sits (the service's seat, the record), stays seated through park and
  resume; `shots`: `saloon`, `aboard-standing`, `aboard-seated`); `tools/trainnetcheck.sh`'s last round: B walks aboard A's
  FLIRT, through the gangway at 80 km/h and sits in car 2; A sees B in its car all along and seated within 0.3 m of where B's
  peer puts it; B stays seated as A parks and gets back in (`TRAINNET_ONLY=aboard` runs that round alone, ~4 min).
- **Checks**: `--traincheck [consist][,shots|,park] --world flat` (the loop at its switch speed, 100 km/h then the full brake
  within the computed distance, the deadman, every pivot within 5 cm; the horn's bit in `Anim` and its players high then low,
  the doors' slide, beeps and thump, the motors, air, squeal and buzzer players; parking: out refused at speed, parked where it
  stood, solid, still, back in at the cab and off along the track, in at the far cab driven from that end, a goods train at its
  engine only, `park` that round alone; `shots`: the cab at a braked stand, running with the deadman's lamp, standing in
  emergency, `train-NN-parked`); `tools/trainnetcheck.sh` (B sees A's cars on the track, hears its motors, horn and air brake,
  sees A's parked train on the track and A back in; the server with `--admin-password test`, A logged in;
  `TRAINNET_EXTRA="--globe off"` in a worktree without the globe files).
- **Controls on three devices** (#71 phase 3; rows in `xr/vr-action-map`, `Core/ControlsHelp` "Train", the HUD's second line
  through `InputHints`): the lever on throttle / brake (W S, RT LT; VR: the triggers or the desk's lever gripped, `XrCabControls`
  "train" `Kind.Hold`), emergency on jump (Space, A; VR: a poke), the next switch on the steer (A D, the stick), the reverser on
  shift up / down standing (Shift Ctrl, RB LB; VR: a spring lever), the doors on the door action standing (G, X; VR: a poke), the
  deadman answered by any control or tuck_boost (Shift, X), the horn held (H, D-pad ←; VR: R stick ←, or the desk's horn lever
  `Kind.Hold` pushed down; a bot's `Train.HornHeld`).
- **Bots** (#837, row in `bots/bot-capability-map`): `TrainDriver.Controls(me)` as `RideControls` (holds the cab's target),
  `TrainDriver.Choose` for the next switch, `FootPlayer.TrainReverser` / `TrainDoors`; on a dedicated server there is no rail
  network yet (the traffic's rail graph is client-side until #2062).
- **Switch records** (#2138 by rail-network: `SwitchAt`, `Allowed`; #2135: `Refine` roles and speeds) take the record's `SwitchSite.Id`, its
  legal moves (`LegOf` the arriving leg, `Allows` each leaving one), roles (a facing turnout's straight leg first, the diverging
  leg at the record's `DivergingKmh`; trailing and diamond moves plain, still named) where a tile has `RNOD`; the 60 deg rule and
  `TrackIds.Switch(key)` elsewhere, so #2087's blades and the driven train name a switch alike.
