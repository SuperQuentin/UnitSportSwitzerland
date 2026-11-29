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

`World/TrafficNet` sits at `World/TrafficNet` on the server and on every client. It uses channel 6, and is in protocol 101.

- **Server**: every 0.05 s, for each player, it takes the cars of the player's region host. A car is in when it is within
  `TrafficInterest.Range` of the player's body (hysteresis 1.15, 32 spawns a round). What it sends:
  - **Spawn**, reliable: the car's id (`Traffic.Vehicle.Id`), Car or Van, and its paint (`Traffic.CarLookVan` + paint index).
  - **Path**, reliable: the route line from 10 m behind the head to as far ahead as its legs are chosen, at most 250 m
    (`Traffic.CarPath`).
    - The path is in the region's anchor frame and simplified to 5 cm (`TrafficPath.Simplify`).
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

## The check

`tools/trafficnetcheck.sh` (`--trafficnetcheck server|a|b`) runs a server and two clients on the junction fixture.

- The server logs the truth (ECEF position, forward and speed) of every car at the step after each 0.5 s instant.
- Each client logs where it draws each car within 250 m.
- `tools/trafficnetcheck.py` pairs the samples and checks two bars:
  - drawn against truth, moved on to the sample's time: 95 % within 0.5 m, worst 2 m;
  - A's copy against B's copy at the same instant: 95 % within 0.5 m.
- It also prints the bytes a second each client received (payload only).
- Some instants are counted, but kept out of the bars:
  - those while the server's sim lags its clock by more than 0.1 s (the clients extrapolate over the lag);
  - samples of a car held past the end of its path, whose next path is late.

  Both come from a starved PC: a loopback RTT of 5 s was seen with ten sessions on one machine.

## Not yet

- P4: trains, trams, walkers and riders.
- P5: interactions.
  - Online, `CarsNear`, `Yielding` and `MovingBodiesNear` still read the local sim, which is quiet then.
  - Race pilots and the trainer see no cars online with server traffic on.
  - Knocks, and the server's cars stopping for a client's car.
- P6: the timetabled buses on the server.
- Server traffic on the generated ground.
