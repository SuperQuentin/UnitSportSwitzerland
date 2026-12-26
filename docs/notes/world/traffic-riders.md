# Traffic riders (#1056, tracking #1058)

Bikes as cosmetic, local traffic on the shared base (`traffic-modes`): the player's bikes with skinned riders (#2746, `avatar/traffic-cars`) in 0.6 x 1.7 x 1.8 m boxes at 5 m/s +-25 %,
30 by day (`GameSettings.TrafficRiders`, 8 on a phone, x0.3 at night; `--bikes N`; Settings -> World "Bikes").
In the test world riders come only from its bike generators (#1134, `traffic-generators`): no density spawn there.

## Files

- `World/LaneGraph.Riders.cs`: the ride graph (`LaneGraph.BuildRides`), `RideSide`, `RideWay`, `RideLateral`, `RideReach`.
- `World/Traffic.Riders.cs`: the mode's seams (spawn weight, step, lights, line, next leg) and the probe's counters.
- `World/TrafficProbe.Riders.cs`: the riders' lines and failures in `--trafficcheck`.

## The ride graph

- **Street pieces** riders may use (Major, Road, Minor, Lane; no motorway, expressway, ramp, tunnel, stairs, ford): each
  direction rides the side on its right (`Right` going in drawing order, `Left` against it): its painted lane (`Lane`), its
  separated path (`Track`), else the car lane 0.9 m in from the edge (`Road`: the rider is `InLane`, cars follow it).
- **One-way streets**: riders with the cars; against them only where the side on their right has a lane or a path
  (`opposite_lane` / `opposite_track` as OSM maps them, #769). The data has no `oneway:bicycle=no` yet (#769 open): a one-way
  street with nothing for riders is not ridden against.
- **Ways** with no cars (`Way`): tracks, and paths or squares in the Veloland / Mountainbikeland networks.
- **Riders' junction paths**: every `JPTH` of kind `Bike` (from a painted lane) or `Path` (from a separated path, round the
  core), with its signal site and group (its tile's `Signals` index offset into the car graph's `Signals`, same tile order).
- **The cars' junction paths and links** (copied): riders in the car lane take them, and so does anyone at a junction
  without riders' paths. `JoinTrimmedEnds` joins the ways' trimmed ends.
- Street pieces take the car graph's same pieces' approaches (by their end keys): riders read the same stop lines.
- Every edge is a copy with its own points (the car graph's edges move with the origin once). The per-edge facts live in a
  static `ConditionalWeakTable` (`LaneGraph.RideOf`): a rider still on an edge of the graph before a rebuild reads them.

## Riding

- **Line** (`RideLateral`): on a transition's piece (#818) its strips: the bike lane of its direction (the left-turn bike
  lane when its path ahead turns left), else the path, else the kerbside car lane's right part; on a plain piece its
  side's lane centre or path centre, moved out by a widening's shift. The last 30 m before a junction path it eases onto the
  path's first lane (`FromOffset`). On a new leg it carries on from where it is and eases (faster when far: a U-turn).
- **Next leg** (`NextRide`): arriving where junction paths start, one of them: the riders' own of its kind (a lane's `Bike`,
  a path's `Path`), else any riders' own, else the cars' (from the lane nearest its line); a rider in the car lane takes the
  cars'. One exit at random, straight on twice as likely; the kind of path is chosen for that exit (#1192, the user: "bikes
  turning left take the car lane"): an exit its own paths miss (a left with no left-turn bike lane or box) by the cars' path,
  moving over to its lane over the last 55 m (`RideLeadInCar`, 30 m into its own) and following that lane's lights.
  Probe (#1192): `--trafficcheck ... --mover rider --ride-turns L,T,R` (riders' turn weights, destinations ignored) `--ride-trace
  DEG` (bearing) traces the first rider within 100 m of `--at` turning left on the cars' path who stands at its red: its lateral
  55/30/10 m before the path, the group it crossed on, and a picture `<png>_rider_left.png`. J21 S (2912500,1320380, `--ride-trace
  0`, 330 s): from 6.6 m to 3.3 m at 30 m and 0.8 m at 10 m (its riders start 41 m out: no bikes off the ramps), stood at red,
  crossed on the LeftArrow. Long dense runs there (330 s, `--traffic 300`) fail "two cars body on body" on main too (185 s). Off a path, its road. Elsewhere ways with a lane or path 3x as
  likely; never straight back but at a dead end.
- **Lights** (`RideLights`): its group is its path's (a bike group, a left-turn bike lane's own phase #979, a right-turn bike lane's own group #1165, the lead
  green are in the plan; a lone lane's box group with every move #1184) or the arm's bike group of its move, else the cars'. Its line is its bike lane's (`StopBehind`: an
  advanced stop line lies ahead of the cars', #351; a bike box lies in front of the cars' line). Red: stops (2.5 m/s²),
  `Holding`. Amber: stops if it can. **Right on red** where the arm has `BikeRightOnRed` (5.18, #711): goes at 3 m/s.
  Without a junction path the turn is read 20 m past the approach's end along its legs.
- Follows the rider ahead on its line, and in the car lane the car ahead. Bends at ~2.5 m/s² sideways.
- Cars give way to riders at their conflict points (#1046) through `CrosserComing`, unchanged.

## Checks

`--trafficcheck --mover rider [--bikes N] [--at E,N --dense]` (`--dense` also spawns riders into the lit approaches within
120 m of `--at`). Lines: the graph's make-up and where riders rode (lane, path, car lane, way, junction paths); stops at
red, red runs, amber clears, green crossings (on the bike lead green, lefts on a bike group), rights on red (and the 5.18
approaches loaded, the first one's LV95), cars that waited for a rider at a permissive turn, how far past the street's
outer edge (sides included) a settled rider got, and how far off its wanted line. Fails on a red run or a rider more than
0.5 m past its street's edge.

Measured (#1056 PR, headless `--fixed-fps 60`): signal test region J1/J2/J3b/J5a, 60-80 riders, 90-120 s: no red run,
28-44 stops at red, lefts on a bike group at every junction, bike lead greens seen, cars waiting for riders at J3b (3);
Geneva centre (test copy of 2026-10-21) 100-150 riders: 0 red runs, 62-126 stops, 49 cars waiting for riders with
`--dense`.

## Not done

- Cars do not overtake a rider in the car lane: they follow it (`FollowCrossers`). Passing it needs the car to swing out
  (car code, `StepCar`).
- Right on red (5.18) is wired but no run saw a rider turn right on red: the test region has no 5.18 approach and in the
  Geneva copy (5 approaches) the riders that came reached it going straight on or left.
- Contraflow on one-way streets only where a lane or path is mapped (#769 data).
- Riders do not give way to cars anywhere (no yield signs, no unlit junction rules), nor to walkers.
- **Cars pass riders** (#2381, the user: cars stood behind riders on green and stopped mid-turn at the parclo; every stuck car the
  stall log traced ended at a rider in the car lane): on an ordinary stretch (no lane record, transition or junction path
  steering its lane) a car with a rider or walker ahead in its line, slower than 0.8 of its cruise within 30 m, moves into a
  same-way lane beside it clear of cars (15 m behind to 20 m ahead) and of riders, the left first (`PassCrossers`), and back
  once nothing slow is in its own line from 10 m behind to 30 m ahead. Not done: passing within a wide lane (a single-lane
  road still holds cars behind a rider), nor on a junction path. `--trafficcheck` counts `riders passed`.
- **Stall log** (#2381): `TRAFFICWHY=E,N` logs each car standing 3 s within 120 m of the point once per stop, with the rule
  that set its speed (`LimitBy`: follow, crosser, lights-red, giveway, gapwait...) and the chain of cars it follows, the
  crossers in front of one held by them, and each standing rider with its lights' and follow limits (`[why]`, `[why-rider]`).
