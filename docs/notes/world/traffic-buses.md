# Timetabled buses (#2064)

With server traffic on (`--servertraffic`, #2062 P6), the server runs this driver in each region's sim and sends the buses
to its players. The client draws them and runs none of its own (`world/server-traffic`). Everything below is the driver
itself, and what a client does without server traffic.

Cosmetic and local per client like the trams (`traffic-trams`, base `traffic-modes`): every client runs the same trips of
each line's repeated hour from the **server-owned simulation clock** (`Net.ClockSync.SimNow`, `Traffic.BusClock`), so
the copies of one trip are in about the same place on every screen with nothing replicated. No boarding (after #2062),
no player-driven line (#75). The data (GTFS hour, OSM route, stop signs) is the other half of #2064: `TransitLine`
(`tools/TerrainFormat`), `transit_lines.json`.

## Which clock, and why not `WorldClock`

The issue asked for the environment clock. At the default 24-minute day `WorldClock` runs 60x the simulation, so one
timetable hour would pass in one real minute while the buses drive at real speeds. The simulation clock is shared and
server-owned too and rides `/speed`, as the traffic lights do (#867, `core/three-clocks`). The pattern hour is the
simulation clock modulo 3600 s: it is not the sky's hour.

## Pieces

- `World/BusTimetable` (pure, tier 0, `BusTimetableTests`): `BusTimetable(stopAt[], trips)` with `BusTrip(Arrive[],
  Depart[])` in seconds into the pattern (past 3600 for a trip over the hour); `Running(now)` (the trips under way, a
  `BusRun(trip, repeat)` each, the same key on every peer), `Where(run, now)` (at a stop, or between two on a
  pull-away 1.0 / cruise / brake 1.2 m/s² run from standing to standing; a too-short time plays the quickest run
  stretched), `ArriveAt` / `DepartAt`. `BusPacing`: `MayLeave` (doors open `MinDwell` 8 s, never before its time: each
  stop is a timing point), `Pace` (the cruise that makes the next stop on time, at least 5 m/s, at most the limit; the
  limit when late), `Snaps` (`SnapLate` 60 s behind and unseen), `TerminusStand` 20 s. Nothing in it knows the traffic:
  the same answers on the server later (#2062).
- `World/Traffic.Buses.cs`: `BusLine` (route `GlobalPos[]`, metres along it, timetable) in `Traffic.BusLines`. A bus is
  a car-like `Vehicle` (`Bus` = its `BusRide`, `Extra` 3.5 m: the cars keep that much further off its 12 m body;
  `UnitHalf` 3 m) stepped by `StepCar`: its lane, the lights, the car ahead, the yields, cars behind queue at it. It
  pulls away at 1.2 m/s². `BusLimit` caps its speed: stands at its stop until `MayLeave`, paces to the next stop's time
  at most 50 km/h and its road's cruise, brakes at 1.2 to stand with its front at the stop.
- `BusMap`: each line mapped onto every road graph built, on the thread pool (`PrepareBuses`; thrown away and redone
  if the graph or the origin changed meanwhile; 1-2 s for TPG 8 on Geneva's 35 000 edges, 10-60 ms on the fixture): the
  start where the route meets a road its way (7 m), then at each end the way on (`BusOnward`, junction paths included)
  whose first 40 m (a path: all of it) stray least from the route, under 14 m on average. Where none does (a bus-only
  street, a lane against a one-way, a junction the cars cross otherwise) a **bus way** (`BusWay`): a one-way lane edge of
  the line's own along the route's points, to the first road further on (`Rejoin`, within 2 km) that takes the route up
  again. Cars do not know bus ways (they see the bus on one); they shift with the origin (`ShiftBusWays`). A table
  between lane metres and line metres (a bus's front) reads its stops and its schedule. A line the graph holds only in
  parts maps in **pieces**; a bus leaving its piece is dropped (`Left`), not finished, so its trip can show again on the
  next piece. A bus's `Planned` is the map's legs, and `NextRoad` gives a bus its planned leg before anything else.
  A map that drives 1 km of road without getting on along its route (`BusCircleMost`, #2251: London's lines past Western
  University circled a loop of streets beside their own to the 20,000-leg guard, 2 s each) ends its piece where it last did.
  Live buses are re-laid on a new map where they were along the line.
- Lines: `World/BusLinesFromTransit` reads `transit_lines.json` beside the tiles (`TransitLineFile`, #2067), one
  `BusLine` per bus pattern (trams are not buses: `TransitMode`), `ClientWorld` sets `Traffic.BusLines`.
- Spawn (once a second): every running trip not live, where `Where` puts it, 300-1500 m from the view and 300 m from
  every player, with `RoomFor` it. Standing at a stop it counts as there since its arrival time. Its habit (lane choice)
  comes from its trip, so the copies take the same lanes. Dropped: after the terminus stand (not respawned), past
  2000 m, 30 s stuck, past what the graph holds of the line.
- The model (#2071, PR #2149): `Avatar/Transit/TransitVehicleModels.Create(kind, 0)` (TPG's livery for every line). A
  trolleybus line (`BusLine.Trolleybus`, from `TransitLine.Trolleybus`) runs `Trolleybus18` (poles up, `SetPoles(true)`;
  no wire following yet), every other line `Bus12` (the data has no articulated flag for a diesel line: no `Bus18` yet).
  `Traffic.ModelUnits`: each `Sections[i]` moved into its own `AnimatableBody3D` unit, box = section length x
  `Spec.Width` x `Spec.Height` (shared per kind and section), far box drawn to `BusDrawn`, the `TransitVehicle` node
  (doors, signs, poles) on the head unit, `Vehicle.Model`. The route's head is the first section's middle:
  `BusRide.Front`/`Tail` (half the first section; the rest) replace the fixed 6 m everywhere (`FrontPast`, `LayBus`,
  spawn spacing); an 18 m bus's rear section is a second unit at its offset like a tram section (never hinged), and
  `Vehicle.Extra`/`ExtraBack` keep the cars off its real front and tail. Doors: `SetDoors(true)` where `TransitLimit`
  sets `StandSince`, `SetDoors(false)` at departure, `SnapDoors` in `LayBus`. Undrawn (#2062 P1): bare nodes, no model.
- `Avatar/TrafficBusMeshBuilder`: the blocky 12 m low-floor bus (#1147 style), four generic liveries, now only the
  fallback where the factory throws; model viewer Traffic → `Bus, <livery>`. (`Avatar/BusMeshBuilder` is the player's
  drivable heavy bus, which #2071's buses are built from.)

Bus lanes (#1107): a bus keeps to a road's bus lane, takes the junctions' bus paths on their bus groups, runs a contraflow lane;
trolleybuses lower their poles off the wire: `bus-lanes-runtime`.

## Service hours (the user's decision)

- The spacing between trips is the timetable's, on the simulation clock (`BusClock`). Whether a run runs follows the
  sky's hour at its start (`Traffic.BusSkyHourAt`: `WorldClock.EnvAt` + `HourShift`): `BusService` (pure, tested) puts every
  line in service 05:30-00:30 (`Hours(lineId)`, until the data carries its own) and keeps every other trip (by departure
  order) from 20:30 to 06:30 (`Runs`, `Interval`). #2071's stop displays ask the same calls.
- Nothing a player sees prints a clock time: waits are relative ("in 4'").

## Signs

- #2071's model: `TransitVehicle.SetDestination(number, colour, textColour, destination)` once at spawn (its own front,
  side and rear LED signs). The fallback bus keeps the old ones:
- `TrafficBusMeshBuilder.Signs`: the line number and the trip's destination (`BusLine.Destination`: GTFS headsign, else
  the last stop) on the front board and on the board over the right side's windows, the number at the rear; amber
  `Label3D`s (bold UI font, 0.2 m letters, a long destination condensed to its board) on dark panels in the lamp mesh;
  made once at spawn, drawn to 160 m. Model viewer: Traffic → `Bus, signs: ...`.

## Debug views (F9 → Traffic; `--debugview` / `/debug` words)

- `buslines`: each line's route in its colour 0.15 m over the road (the data's `TransitPattern.Spans` badly matched: red
  off our roads, orange bridged), the bus ways in magenta dashes, the stops as posts on the side they serve with their
  names, the line's number and destination at its start.
- `timetable`: over each bus its line, destination, trip, next stop, lateness (green < 30 s, amber < 90 s, red) and state
  (driving, dwelling, waiting for departure, catching up, snapped); a white ghost where the schedule puts each running trip,
  a thread to its bus, "not spawned" where it has none.
- `departures`: the readout under the panel gets the stats line (lines, trips running, buses, worst lateness, put back in
  the last 10 min) and the next departures at the stop nearest the camera, in minutes, expected (with the live bus's
  lateness) and the timetable's when they differ. `--buscheck` prints the readout once a minute when a view is on.
- Drawn like the other traffic tools (`Traffic.Buses.Debug.cs`: an unshaded no-depth mesh four times a second, pooled
  fixed-size billboard labels); `DebugMenu.Buses.cs` holds the switches. `--debugcheck` clicks each on and off.

## Checks

- `--buscheck[,shot.png] [--seconds 3600] [--late N]` (`World/BusProbe`): with no line loaded, on a fixture course it
  builds its own (`FixtureLine` on `fixture:junction`: 60 m → the crossroads at 1400 m, left, north; five stops, a trip
  every 6 min). Fails on an arrival more than `--late` s late, a departure before its time, a missed stop, a bus
  dropped stuck, or no arrival. Prints `[buses] due <trip> <stop> <m>`: where the copy was when it was due to leave.
  `--chunks fixture:junction --systems traffic,physics --traffic 30`, headless `--fixed-fps 60`. `--busline trolley`
  runs the same line with trolleybuses (#2071's two-section model). For a picture drop `--systems` (with it the
  fixture's ground is not drawn).
- `tools/busnetcheck.sh`: server + two clients on the same fixture, B 20 s after A; fails if the two copies of a trip
  are more than `BUS_APART` m apart at a due time.
- `--busmemcheck [N] [--busmemlines <dir>]` (`World/BusMemoryCheck`, #2272, no world, `QuickChecks`): builds N (40)
  drawn buses as `Traffic` spawns them (`ModelUnits`, signs, the next-stops screen shown), then N screens alone, frees
  each set, and logs per bus the working set, the managed heap after a full collection, Godot's static memory and its
  object and node counts. `--busmemlines` also reads a folder's `transit_lines.json` as `BusLinesFromTransit.Load` does
  and logs what the lines take. The first answer to "do the buses cost memory?".

## Measured (Nov 29 2026, Windows, headless `--fixed-fps 60`, a loaded machine)

- `--buscheck --chunks fixture:junction --systems traffic,physics --traffic 40 --seconds 3600`: an hour in 25 min wall;
  40 arrivals, mean -0.1 s, p95 18.5 s, worst 33.5 s late (the terminus, after the left turn at the crossroads through
  the cars), earliest -2.8 s; 30 departures, none early; none missed; 11 buses, none stuck, none put back. So the
  fixture's N was **60 s** (`--late`), about twice the worst seen on the fixture; raised to 90 s by the real line (below). 600 s: 168 s wall.
- `tools/busnetcheck.sh` (real time, 420 s each, B 20 s after A): 4 due samples both clients took, the copies **0.0 m**
  apart (each stood at its stop when due: on time, the stop is the same place on both). X = **30 m** (`BUS_APART`): a
  bus held by different cars on each client.
- The line mapped onto each graph in 12-60 ms (the first build slowest).
- Geneva, TPG 8 on D: (`--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks --at 2500300,1118400 --buscheck
  --seconds 3600 --traffic 60`): mapped 96-9495 m of 12 692 (to Veyrier) and 3210-12 037 of 12 199 (to Palexpo), the
  rest past the graph; 19 bus ways each (1042 m, 977 m). 87 arrivals, mean -8.8 s, p95 50.9 s, worst 61.2 s late,
  earliest -117 s; none early, none missed, none stuck; 12 buses, 3 put back on time. GTFS times are whole minutes with
  0 s hops between close stops, so a minute late is the timetable's grain: **N = 90 s** for a real line.

## Memory (#2272, Dec 14 2026, Windows, headless)

- `--busmemcheck 40`: a drawn bus costs **about 0.6 MB** (0.53 MB of Godot memory, 125 objects, 73 nodes); its
  next-stops screen alone 0.39 MB of that; freeing returns it. London's 59 lines (163 trips, 16 785 route points, 2 MB of
  JSON) take **10 MB** read (`--busmemlines`).
- London, 60 s `--trafficcheck --traffic 20` at 42.9849,-81.2453 on one build: with its lines peaked at **3 708 MB**
  (16 buses, +1 150 nodes), without them at **4 858 MB**. The managed heap alone ended at 1.3 GB and 3.0 GB: the spread
  between two runs of the same world is over 1 GB, all in .NET garbage, so a single pair of runs cannot show a cost
  under that. #2257's "870 MB for the buses" was that spread. Compare memory on several runs, or on Godot's static
  memory and node counts, never on one peak working set.
