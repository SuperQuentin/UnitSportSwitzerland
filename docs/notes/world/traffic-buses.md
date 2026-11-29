# Timetabled buses (#2064)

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
- `BusMap`: each line mapped onto every road graph built (`PrepareBuses`, ~10-25 ms on the fixture): the start where
  the route meets a road its way (7 m), then at each end of the `Onward` legs (junction paths included) the one whose
  first 40 m follow the route closest; a table between lane metres and line metres (a bus's front) for its stops and its
  schedule. The bus's `Planned` is the map's legs (`NextRoad` follows it). Live buses are re-laid on a new graph where
  they were along the line.
- Spawn (once a second): every running trip not live, where `Where` puts it, 300-1500 m from the view and 300 m from
  every player, with `RoomFor` it. Standing at a stop it counts as there since its arrival time. Its habit (lane choice)
  comes from its trip, so the copies take the same lanes. Dropped: after the terminus stand (not respawned), past
  2000 m, 30 s stuck, past what the graph holds of the line.
- `Avatar/TrafficBusMeshBuilder`: the blocky 12 m low-floor bus (#1147 style), four generic liveries; model viewer
  Traffic → `Bus, <livery>`. (`Avatar/BusMeshBuilder` is the player's drivable heavy bus, a different thing.)

## Checks

- `--buscheck[,shot.png] [--seconds 3600] [--late N]` (`World/BusProbe`): with no line loaded, on a fixture course it
  builds its own (`FixtureLine` on `fixture:junction`: 60 m → the crossroads at 1400 m, left, north; five stops, a trip
  every 6 min). Fails on an arrival more than `--late` s late, a departure before its time, a missed stop, a bus
  dropped stuck, or no arrival. Prints `[buses] due <trip> <stop> <m>`: where the copy was when it was due to leave.
  `--chunks fixture:junction --systems traffic,physics --traffic 30`, headless `--fixed-fps 60`.
- `tools/busnetcheck.sh`: server + two clients on the same fixture, B 20 s after A; fails if the two copies of a trip
  are more than `BUS_APART` m apart at a due time.

## Measured (Nov 29 2026, Windows, headless `--fixed-fps 60`, a loaded machine)

- `--buscheck --chunks fixture:junction --systems traffic,physics --traffic 40 --seconds 3600`: an hour in 25 min wall;
  40 arrivals, mean -0.1 s, p95 18.5 s, worst 33.5 s late (the terminus, after the left turn at the crossroads through
  the cars), earliest -2.8 s; 30 departures, none early; none missed; 11 buses, none stuck, none put back. So the
  probe's N is **60 s** (`--late`), about twice the worst seen. 600 s: 168 s wall.
- `tools/busnetcheck.sh` (real time, 420 s each, B 20 s after A): 4 due samples both clients took, the copies **0.0 m**
  apart (each stood at its stop when due: on time, the stop is the same place on both). X = **30 m** (`BUS_APART`): a
  bus held by different cars on each client.
- The line mapped onto each graph in 12-60 ms (the first build slowest).
