# AutoPilot and RaceRoute

- **AutoPilot and RaceRoute** (`Player/AutoPilot.cs`, `Player/RaceRoute.cs`): the scripted racing driver
  and its road, shared by `--drivecheck` (all cars in one scene) and multiplayer races (`--raceauto`,
  see `src/World/CLAUDE.md`). `RaceRoute.BuildAsync` walks the main road from a point over the `.road`
  tiles (bridging RoadGen's trimmed junctions within 18 m), `FromPoints` rebuilds one a server sent.
  `AutoPilot.Drive(dt, go, others)` plugs into `FootPlayer.RideControls`; `others` are the other cars
  (position, speed, wreck?) for racecraft.
- **Under earth** (#1742): the server's race reads the leaves' own roads (`RaceManager.LeafRoads`, set by
  `ServerWorld` to `EarthLeaves.Get` after a domain `Reach`), placed `TilePlace.OnAnchor` in an ENU frame
  (`OriginFrame.AnchorAt`; the flat `AnchorNear` has no axes and silently took the LV95 path). 7 x 7 leaves
  first, then 15 x 15 (~9 km, flat's 9 x 9 tiles) when none has a road to race on: the generated fill round
  the Col du Mollendruz has its nearest road ~4 km off. Flat's route came from there too.
- **Every ground mount** (#39): `AutoPilot.For(route, player)` picks the pilot for what the player is
  on — a car (the drift/grip driver), anything **lean-steered** (road bike, skis, the motorbike: any
  `Rideable` whose `Step` banks through `SteerByLean`), or its own legs; null for a flyer. The lean
  pilot measures its mount instead of reading constants: a fresh `Rideable.Create(kind)` stepped on
  the flat for 2 s at full steer gives the max bank, 0.5 s of full brake against coasting gives the
  deceleration. Corners at `√(g·R·tan φmax)` (1.23 times that under the root ran two R1s wide off a R 50 m bend: braking
  into it takes grip off the lean), rides round a stopped rider or car and queues behind a moving one (players and,
  since #1729, the traffic boxed along its line, `Sensed`, as the car pilot reads it), pulls over right past the line, and
  is put back on the line after 3 s stopped off the road; brakes at 85% of the measured decel, steers by the
  bank a pure-pursuit arc needs (`tan φ = v²κ/g`, `steer = −φ/φmax`). On foot the runner walks through
  `FootPlayer.WalkControls` (a world-space wish, set by the pilot itself; `pilot.Go` holds it).
- **No speed cap**: the old `MaxSpeed = 42 m/s` (every car "top 151") is gone. The profile's straights
  are what the car's power, drag and rolling resistance allow, its braking is the car's published
  `BrakeDecel` (never more than the tyres), shared with the turn (friction circle), plus drag. Top
  speed then comes from the car model itself (gearing, rev limit, drag). Throttle gain rises from 0.35 at
  100 km/h to 1 at 170 km/h: a soft pedal only lags a profile that already is the car's power limit,
  and a firm one lower down power-overs an FD out of a bend. The steering
  look-ahead is 0.7 s up to 70 m (30 m at 250 km/h is a third of a second, and the hands saw), and
  aims wide of the line by half the chord's sagitta, `L²κ/16` (`AutoPilot.Aim`): pure pursuit cuts every
  bend by ~0.4 m at corner speed, which put wheels over the inside edge at apexes beside a drop.
- **Curvature is the true one since #3401** (`LineCurvature.At`, `LineCurvatureTests`): it read half of it, so every bend was
  driven √2 times faster than the shares said (0.6 and 0.64 of the tyre limit were 1.2 and 1.28), and the narrow and verge
  courses ended in the trees. Cars now take the whole limit less `SpeedProfile`'s margin, lean mounts their whole lean, and
  a car in 3.5-14° of slip gives a little opposite lock (0.6 of the excess): it used to run 5 m wide of its line uncaught.
  Radii in this pilot (`DriftRadius` 35 m, `StraightRadius` 75 m) are true metres.
- **Traffic**: see `racecraft` (#52) — velocities, oncoming anywhere on the road, hard blocked edges,
  passes, dives, no chop, slipstream, and the numbers. Besides the race's cars, `Sensed()` sweeps
  road-wide boxes along the route ahead and treats any non-static body as another vehicle — the local
  traffic (`AnimatableBody3D`), parked machines.
  Traffic yields only to the *local player*; `--drivecheck` sets `Traffic.Obstacles` to the race cars,
  or the traffic drove through the race and shunted cars back up the pass.
- Check top speed: `--drivecheck --at 2522700,1163026 --finish 1150 --cars N --traffic 0` (the longest
  straight in the Mollendruz data, ~1 km west of 2522.7/1163.0). The classification prints the car
  model's own flat-out speed over the same run: all six tested within 1 km/h of it.
- **Impacts in `--drivecheck`**: `FootPlayer` takes a knock off the speed at most 0.4 m/s a frame, so
  the old "one `Impacted` ≥ 2 m/s" rule never fired and crashes read "0 impacts" (the pre-#39 figures
  are not comparable). A knock is now the losses of one contact added up (events < 0.3 s apart), ≥ 2 m/s
  while touching something that is not the ground (trunk, car, traffic), or ≥ 5 m/s against anything —
  a hard launch alone reads as a 2 m/s knock because the body lags the model.
- Traffic makes races chaotic (35 cars around the camera on a 6 m pass): see `racecraft` for the
  before/after; the reference runs use `--traffic 0`.
- Targets run from the car's position projected on the line (`Along`), not the nearest point's arc:
  RoadGen's bridged junction gaps (up to 18 m between points) stalled runners aimed "4 m past the
  nearest point" for good.
  A car nose-to-tail with something stopped backs off and resets like one stuck off the road.
- `--drivecheck --mount K [--riders N]` races another mount (RideKind number, 0 on foot) with the pilot
  `For` picks; `--verge 0` skips the verge survey.
- `RaceRoute.ToAsync` (#1744): a route to a far destination over a corridor's lane graph (leaves or LV95 tiles), the
  quickest way on traffic's car graph, each street's rightmost lane, a curve across a trimmed junction; ends found in a
  grid on the same level (`EndIndex`, also every `BuildAsync`: the old scan was quadratic). Driven by `LaneFollower`, not
  this pilot (`core/earth-bar-probes`).
- Planned cores (#1903, `RaceRoute.Onward`): a junction path joins only at its own mouth (its lane's offset + 2 m from the
  road end: path and road keys differ by a rounding step, so by distance), and a mouth offers nothing farther: no jump
  across the core. Two connectors turning back > 90° are not chained (`TurnsBackAtMouth`): no U-turn at a mouth. A start
  snapped onto a path into a dead end now has no way out (it took that U-turn before): give `--at` on a street.
- **Gaps are crossed only ahead of both roads** (#1880, `RaceRoute.Towards`, `Joins`): the destination search joins another
  road's end at the same node, or (between two roads; junction paths keep #1903's mouth rule) across a trimmed gap (up to 18 m) only when the gap lies ahead of the way out and the
  next road leaves along it (dot >= 0.3 both, as `LaneGraph.JoinTrimmedEnds`). Any end within 18 m let a way hop 13 m back
  to a ramp's foot under the ramp it then climbed (Place des Nations). A start on a one-way road must head toward the
  destination (`StartEdge`, with or without `--along`): Bellevue's start on the A1's southbound carriageway was joined only
  by a hop across the median. `Walk` (no destination) keeps its least-turn joins.
