# Server traffic (#2062)

The plan is `docs/plans/server-traffic.md`: the server runs the traffic near its players, so every player sees the same cars.
It is still opt-in (`--servertraffic` on the server). Without it, every client runs its own cosmetic traffic, as before
(`traffic-trains`).

## The server (P1, P2)

- `World/ServerTraffic` keeps one host per server region (`net/server-regions`).
  - Each host's graphs are built off-thread from the leaves round its foci (`ServerTrafficGraphs`).
  - Each host's `Sim` is an undrawn `Traffic`:
    - `Drawn = false` gives bare units, with no meshes or bodies.
    - `TickEvery = 2` steps it at 30 Hz.
    - `ClockSteps`: the sim steps by `ClockSync.SimNow`, not by the physics ticks' time, at most 0.25 s a step.
      - A stalled server runs fewer physics ticks than its clock, because Godot caps the catch-up. Its cars fell behind the
        time they were stamped with, and every client drew them up to a second ahead.
      - After a longer stall the sim catches up 0.25 s a step. `Traffic.SteppedAt` is the time it has reached, and the motions
        are stamped with it.
    - `Foci` are the region's players and bots, and `CarBudget` is the host's share of the server's cap (`TrafficRings`).
  - An undrawn traffic is never `Traffic.Current` and never recorded by the movie studio.
- `--servertrafficcheck [s]` (`tools/servertrafficcheck.sh`) logs per region the cars, the trains and the CPU time of a step.
- A car costs ~11-50 µs a step, depending on how it is measured on a loaded PC (`perf-traffic-tick`).

## The wire (P3)

`World/TrafficNet` sits at `World/TrafficNet` on the server and on every client. It uses channel 6, and is in protocol 104.

- **Server**: every 0.05 s, for each player, it takes the cars of the player's region host. A car is in when it is within
  `TrafficInterest.Range` of the player's body (hysteresis 1.15, 32 spawns a round). What it sends:
  - **Spawn**, reliable: the car's id (`Traffic.Vehicle.Id`), its look (`TrafficCars.Look`: model and paint, chosen by the server's sim, so every client draws the same car, #2746).
  - **Path**, reliable: the route line from 10 m behind the head to as far ahead as its legs are chosen, at most 250 m
    (`Traffic.CarPath`).
    - The path is in the region's anchor frame and simplified to 5 cm (`TrafficPath.Simplify`).
    - Its line is the line under the body (`Traffic.BodyLine`): midway between the lane line half a body ahead and half
      behind, as `Place` puts the body. The lane line steps sideways at a junction's joins; the body does not.
    - Its start is cut so the line behind the head is exactly 10 m long by its geometry (`TrafficPath.TrimBehind`), so
      `S0 = Odo - 10` puts the car on its head. Counted in route metres, a line with a step behind the head was longer:
      cars past a junction were drawn 3.5 m short and every new path repeated it (#2062 P6).
      A line too short behind (a car just spawned a few metres into its route, whose points behind all sit on the route's
      start) is carried straight back along its first step that has a length: such a car was drawn up to 10 m ahead for its
      first half second, 5.4 m in London (#2353).
    - The motion's offset is measured from that same line (`Traffic.NetOf`).
    - `TRAFFICNET_DIAG=1` on the server logs every peer prediction over 1 m off the car, split along, sideways and up.
    - It is sent again (with a new epoch) once less than max(40 m, 5 s at the car's speed) of it is left.
    - It is also sent again at once when the server's copy of the path the peer holds puts the car more than 25 cm from
      where it is (`TrafficNet.OffPath`). A lane change or a turnaround moves the route under the car: before this, the
      clients drew such a car 0.85 m ahead, or a lane width aside, for the rest of the path.
    - The client never holds a lane graph.
  - **Motion**, unreliable: distance along the route (`Odo`, the odometer), speed, acceleration and offset from the line.
    - It is stamped with the time of the sim's last step (`Traffic.SteppedAt`), not the send round.
    - It goes only when the peer's own prediction would drift past its tolerance (`TrafficMotion.Due`): 5 cm within 40 m of
      the body, keep-alives at 1 s and 5 s.
  - **Despawn**, reliable: a car out of range or gone.
- **Client**: `World/TrafficView` draws each car the server sends with the client's own meshes, as an `AnimatableBody3D`
  box.
  - Each car is dead reckoned along its path at `ClockSync.SimNow`.
  - A correction is eased over 0.3 s, and a jump of more than 10 m snaps.
  - With the first packet, the client's cosmetic cars stop (`CarBudget` 0, cleared).
  - The paths shift with the floating origin (`IOriginShiftAware`).

## Timetabled buses (P6)

- The server runs #2064's driver unchanged in each region's sim.
  - Its lines: `transit_lines.json` beside the tiles (`ServerTraffic.LoadBusLines`), the same file and order as every client's,
    or the fixture's line with `--busline fixture|trolley` (`BusProbe.UseFixtureLineIfAsked`, on every peer).
  - A bus spawns 300-1500 m from the nearest of the region's players and bots, is dropped past 2000 m from all of them, and
    is put back on time only where none of them is within sight (`Traffic.FromFoci`).
- `TrafficNet` sends a bus as a car with:
  - kind `Bus` or `Trolleybus`;
  - the line's index in `Traffic.BusLines` as its look, and its trip as its seed (the destination);
  - its whole length; its path reaches its whole body behind its head (the first section's middle);
  - `Flags.Doors` in its motions while it stands at a stop. A flag change always sends a motion.
  - Buses are within interest to 1000 m.
- `TrafficView` draws #2071's model (`Traffic.ModelUnits`: each section a solid unit at `Traffic.SectionOffsets` behind the
  head, along the path), its signs (`SetDestination` from the line and trip), a trolleybus's poles, and its doors
  (`SetDoors` on a change, `SnapDoors` with the first motion). Where the model cannot be made, it draws the old blocky bus.
- With the first packet the client's own buses stop (`Traffic.BusesFromServer`).

## Trams (P4, #2185)

- The server's sims run the trams: timetabled ones on `Traffic.TramLines` (the tram lines of the same
  `transit_lines.json`, `ServerTraffic.LoadBusLines`) and random ones off the lines. A random tram spawns only where none of
  the region's players and bots is within `TramLook.SpawnMin` (`_foci`), so none appears in sight of anyone.
- `TrafficNet` sends a tram as kind `Tram` with:
  - its build (`TramConsist`: box short, box long, Tango, Flexity) in the spawn's section byte;
  - its line's index in `Traffic.TramLines` as its look and its trip as its seed, or `TrafficNet.NoLine` and its livery for a
    random tram;
  - its whole length, its path reaching its whole body behind its head;
  - its head is the first section's middle (`Vehicle.HeadShift`): the sent odometer is `Odo - shift`, the path and the
    offset are on the tram's own line (`Traffic.TramLine`, the track's lateral) rather than a car's keep-right;
  - `Flags.Doors` while a timetabled tram stands at a stop.
- `TrafficView.SpawnTram` builds it with `Traffic.NetTramUnits` (the #2071 model when the build has one, else the box
  sections and their signs) and places each section behind the head along the path, as for a bus.
- With the first packet the client's own trams stop (`Traffic.TramsFromServer`): two clients no longer draw their own trams
  apart (#2155).
- `TRAM=1 CHUNKS=<tiles> [TRANSIT=<dir>] tools/trafficnetcheck.sh` runs it on central Geneva; the clients run only
  `network,traffic` (three full Geneva worlds overrun a 16 GB PC). It needs Earth leaves (B4's on D:), stands on the
  trams' lines (`TRAM_AT`, default 2500100,1117500, where the server's trams were densest), samples buses and trams to 1200 m (`TransitNear`: a timetabled one keeps to its
  line) and grades the trams; cars are only shown. The server's `--seconds` outlasts the clients' (they count from their
  first cars). Measured (Dec 12): trams 0.32 m from the server (95 %), the clients 0.009 m apart, doors within 0.05 s.
- A check probe never prints per vehicle: `GD.Print` blocks for ms on Windows, and ~50 lines every half second starved the
  server's frames to 1 s (the sims then lag their clock). One print per instant (`TrafficNetCheck.Line`/`Flush`).

## The check

`tools/trafficnetcheck.sh` (`--trafficnetcheck server|a|b`) runs a server and two clients on the junction fixture.

- The server logs the truth (ECEF position, forward and speed) of every car at the step after each 0.5 s instant.
- Each client logs where it draws each car within 250 m.
- `tools/trafficnetcheck.py` pairs the samples and checks two bars:
  - drawn against truth, moved on to the sample's time: 95 % within 0.5 m, worst 2 m;
  - A's copy against B's copy at the same instant: 95 % within 0.5 m.
- `REAL=1` (any real region) has its own bar against the truth (#2351, `--real`): 95 % within 0.8 m, worst 4 m; the
  peers' bar is the same. Calibrated on main on Dec 14 2026, cars against the truth:

  | run | cars 95 % | cars worst | buses 95 % / worst | A vs B 95 % |
  |---|---|---|---|---|
  | London (Ontario P7b leaves) | 0.66 m | 5.58 m | 0.36 / 3.39 m | 0.011 m |
  | Lausanne (B4 leaves, `TRAM_AT=2538100,1152600`) | 0.66 m | 2.91 m | none near | 0.038 m |

  London's 5.58 m was one car at its first half second, drawn ahead by a path too short behind it (#2353, fixed): the
  worst bar is set from the next worst, the 3.39 m bus.

  A client there asks for door events only once a bus or tram was drawn near; otherwise it logs that the doors were
  skipped (no bus passed near the Lausanne spot).
- It also prints the bytes a second each client received (payload only).
- `BUS=1` adds the fixture's bus line and runs the clients 420 s. Every door opening and shutting a client draws must be
  within 1 s of the server's, and A's within 0.5 s of B's. The server prints each opening with its line, its trip and the
  minute of the timetable's hour.
- Some instants are counted, but kept out of the bars:
  - those while the server's sim lags its clock by more than 0.1 s (the clients extrapolate over the lag);
  - samples of a car held past the end of its path, whose next path is late.

  Both come from a starved PC: a loopback RTT of 5 s was seen with ten sessions on one machine.

## What reads the traffic (P5a, #2208)

- `Traffic.CarsNear`, `MovingBodiesNear`, `Yielding` and `Describe` add the answers of `TrafficView` (`TrafficNet.Instance.View`)
  to the local sim's. Online the local sim has no cars, so the race pilots (`AutoPilot.Crossing`, the passing rule), the
  trainer's ghosts and the crash logs see the server's cars with no change of their own.
- The view's `CarsNear`: each car's drawn place, its velocity along its path, the path ahead from its held path and motion
  (`Traffic.PathSteps` half seconds, built once a frame per car and reused), `Holding` from the motion's flags.
- The check's clients ask the four readers at each instant with cars drawn near and fail when they miss (2 % allowed).

## Knocks and parked cars (P5b, #2211)

- A traffic car, bus or tram knocks a player on foot over as any vehicle does (before, no traffic car ever did, the client's own
  included: `KnockedByVehicle` counted only `VehicleBody` and drivers). The owner judges it: `Traffic.VehicleNear` opens the
  shape query, `Traffic.VelocityOf(body)` gives the hitter's motion, from the client's own sim or the server's as drawn.
- The server's region sims mind the parked and driverless `VehicleBody`s within 400 m of their players
  (`ServerTraffic.ParkedNear`, once a second, `Host.Parked`). A driven vehicle is its driver's body, already an obstacle.
  - Each is fed as its middle and four corners (`ParkedHalf` 2.2 m along, `ParkedSide` 0.9 m across): the sims' obstacles are
    points made for people, which a car stands short of or pulls round (`blocked`, `wantPull`); for its middle alone a car pulled
    past through its body.
- Every traffic car (the client's own too) looks ahead for a body in its lane by a second of closing speed or by its stopping
  distance at `BodyBrake` 6 m/s², whichever is longer: from 20 m/s it braked 25 m short of a standing car and drove into it.
  Below 12 m/s nothing changed.
- `TrafficView.Place`: past the end of every path held (the next is late), a car carries on straight along its last direction
  instead of being held at the end (a car drawn 12 m behind the server's, then jumping on).
- Motions still carry no lateral rate: a car pulling round something is followed only by the next motion. Sending the rate of
  `Lateral` made things worse (it jumps at joins and lane changes, held for 2 s: worst 9 m); it needs a smoothed lateral first.
- The fixture check (`--noknock` skips both steps, as BUS and TRAM runs do):
  - a steps half a second ahead of a server car faster than 8 m/s and must be knocked over; the samples after its step are left
    out (the cars brake for its body);
  - the server parks a car 80 m ahead of one of its cars near a player, on its lane, nose the traffic's way (a car far from every
    player went to sleep in its container, #689). From when it is an obstacle, no car's nose may come inside its footprint
    (2.25 m along, 1.8 m across round its middle) and one must come within 15 m in 25 s (`park: ok`); cars already within 50 m
    then are not judged. The samples within 25 m of it are left out (`parked at` line): the pulls round it.

## Bots' junction rules, rules-only hosts (#2248)

- Every earth server makes `ServerTraffic`; without `--servertraffic` it is **rules-only** (`RulesOnly`): hosts
  only round bots at the wheel (`ServerTraffic.BotDriving`), their `Sim` with `Traffic.RulesOnly` (no cars, trains,
  walkers, riders or trams, no bus lines), and no `TrafficNet` (nothing on the wire). It is there for the lane
  graph, the signal heads and the junctions' turn orders the bots' guests need.
- A **guest** (`Traffic.Guests.cs`) is a mover the traffic does not drive: `GuestOf(id)` (dropped unseen for 2 s),
  its position, velocity and route ahead written by its owner, a `Vehicle` (`Guest = true`) on the legs that
  route maps onto (`MapGuest`: `BusOnward` + `Follows`, remapped each second or when it strays 5 m), stepped by
  `StepGuests` through `JunctionRules` (the cars' give way, turns, lights, gap and zebra step, one method since
  #2248) with the tick's obstacles less its own body. Its `Limit` is what the junction allows it; with
  `--servertraffic` the cars and the bots' guests take turns at the same all-way stops.
- `bots/vehicles` for the bot's side.

## Not yet

- P4: trains, walkers and riders (trams are in).
- P5: a stopped player's car hit by traffic (it only depenetrates, no damage), the lateral rate in motions, `ClearAround` as a server request, the traffic tool and the
  debug views on the server's state, the movie recorder from the view, a race through server traffic.
- Server traffic on the generated ground.
