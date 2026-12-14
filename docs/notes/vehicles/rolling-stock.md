# Rolling stock (#71)

- **Catalogue** (`Player/RollingStock`, append-only, a consist's index goes over the wire): vehicles with their published figures
  (length over buffers, pivots from the front, width, roof, floor, wheels, doors, pantographs, mass, powered share, nose rake,
  livery) and consists (`ConsistSlot`: vehicle, `Flipped`, `Articulated`), each entry commenting its sources and what is assumed.
  Today: SBB RABe 523 FLIRT (4 cars, 3 Jakobs bogies), Re 460 + 4 EW IV + Bt, a metre-gauge MGB-style unit (rack), SBB Cargo
  Re 420 + Eanos, Sgns, Zacns. Colours only, no logos or names.
- **Layout** (`RollingStock.Layout`): each car's pivot midpoint behind the train's front and half its pivot span, as the train runs
  (a turned vehicle swaps its pivots), and which pivot draws a bogie (a shared Jakobs bogie is drawn by the car ahead). Tier 0
  `RollingStockTests`.
- **Models** (`Avatar/TrainMeshBuilder`, once per vehicle, cached): authored +Z forward, origin at the rail head under the pivot
  midpoint. A body lofted through a 14-point cross-section, one livery colour per band (skirt, body, belt band, window band,
  shoulder, roof); hollow cab ends (`Cab`: the nose loft below the windscreen, side walls as `Slab`s with a side pane, raked
  windscreen pane, roof, desk with dial bezels, seat, the lever's place and the eye); doorways as dark insets with leaves over them;
  bogies (side frames, wheelsets on the rails, motors on powered ones); single-arm pantographs (`PantoJoints`: two 1.05 m arms, the
  head over the hinge); the Swiss A of head lamps and two tail lamps per end; buffers and hook or a coupler; half bellows per car at
  an articulated joint (each car its half, so they never overlap); wagons with their loads; a three-box `Far` model.
- **Rig** (`Avatar/TrainCarRig`, a `Node3D` facing -Z the way the train runs, `Content` turned half round when flipped): bogies,
  door leaves, pantographs (`SetPantographs(wire, which)`), the lever and lamps are nodes set only on a changed value; nothing
  builds a mesh after `Create` (`no-mesh-rebuild-per-frame`). The detail is drawn to 350 m (`NearRange`), bogies to 160 m, the far
  box beyond (`ZoomRanges.TrackTree`).
- **AI trains** (`World/Traffic.SpawnTrainOn`): a consist by track (`RollingStock.ForTrack`: metre gauge and racks the metre-gauge
  unit; else FLIRT half, IC a quarter, goods a quarter), each car a `RailUnit` (an `AnimatableBody3D`, its box from the rig's own
  meshes), placed as a chord between its own pivots (`Vehicle.Halves`), its bogies turned to the track under them
  (`Vehicle.Rigs`, `PoseBogies`), head lamps at the front, tail lamps at the rear, a loco on its rear pantograph.
- **Model viewer**: "Trains" (every vehicle, every consist on a straight track, doors open, pantograph down). The globe's showcase
  needs `--globe off` in a worktree without the globe files.
- Plan and the driven train: `docs/plans/drivable-trains.md`.
