# Air traffic: an airport's aircraft (#2606)

Aircraft land, taxi to their stand, are pushed back and leave at their flight's times (`world/airport-flights`), on every airport
with a network (`AirportSite`, `world/airports`). They run on rails, nothing is simulated: `src/Airports/Traffic`, engine-free
except the `AirTraffic*` files. Nothing in it knows an airport by name.

## The controller (plain C#, unit tests and `AirportTraffic` alone)

- `AirfieldMap` (lanes, runways, holds, from the site) → `RailPlanner` (every way in and out as one `Rail`: place, height, heading,
  speed limits) → `AirportTraffic.Step(now, obstacles)`: who moves, who waits. `Drain()` gives its decisions (`TrafficEvent`):
  **what ATC, the ramp and the bridges read**. In the game: `AirTraffic.Said` (deciding peer only), told as they fall due (`DueEvents`).
  Never dequeue in the arguments of `Said?.Invoke(...)`: with nobody listening they are not evaluated, and the game froze.
- The nose wheel follows the painted line forwards, the main wheels do in a pushback. The whole line is known before it moves.
- **No deadlock by construction**: movers have an order; one may only wait for one before it. A way in is given when no one in the
  order stands across it. If you add a reason to wait, it must follow that order.
- A runway is held to land, to leave or to cross. The runway in use follows the wind, changes as the last ones in the old direction
  finish. A go-around at most three times, then the flight diverts.
- **Every size comes from the type** (`AirFrame.For(AircraftType)`, `world/airport-fleet`): footprint, wheelbase, landing and climb. The
  timetable and the stands know a letter only: `AirFrame.For(AircraftCode)` is the longest type of that letter, as wide as its widest.
- `SiteFacilities.Of(site, known, parked, bridges)` says which stands exist for the timetable. Where two are in each other's way, the one in the way
  of most is used for a letter smaller (`StandSpot.Size`), and dropped only when there is none left. With real sizes, against all
  drawn as A320s: Geneva 69 stands (65), London 8 (7), Zurich 115 (115). **The price**: Geneva's largest gates (31 to 44) go to smaller
  aircraft, so of a summer day's 17 widebodies 9 have a stand there, not 15.
- A corner too sharp to round is turned over the 8 m around it in a pushback, and slowly (`RailBuilder.Back`, `Curves`): short aircraft
  spun on the spot.
- `Reset(now)` replays 25 minutes, so a server that wakes an airport has it in full swing at once (0.1 to 1 s on a worker).

## In the world (`World/AirTraffic`, protocol 118)

- **The deciding peer** (server; offline the game) runs one controller per airport with a player within 30 km, on a worker, 1.6 s
  ahead of the flights' clock (times `/speed`), and sends samples twice a second (32 bytes each; one that stands, every 3 s).
- **Every peer** draws `AircraftTrack.At(AirportFlights' clock)`, the server too: same samples, same moment, same place. Never
  smooth or predict on top of it.
- **Stands and gates come from the server** (`AirportsAre`): it calls `AirportFlights.SetSite`, each client does with what it is
  sent, so boards agree even where a client has no network file.
- Height: a peer's own ground under the wheels, blended into the runways' level between 3 and 60 m up.
- Looks, by distance to the camera: `FleetMeshBuilder.Far` and lamps → the whole `AirlinerRig` within 600 m (six at most) → a body.
  Lamps (`AircraftLamps`, #2927) are points of a few pixels: landing lights only from in front, a small point by day; the rest from all round, gone beyond 5 km by day. Pictures: `--airtrafficshots <dir> --airtrafficviews lights_front,lights_side,lights_behind,lights_near`.
- **A body** (`veh_air_<ICAO>_<number>_<airline scheme>`, `VehicleBody.Rail.cs`) is placed by the server when a player is within 150 m of a
  slow aircraft of a walkable type (A320, E175, 737-800): one can walk in, by the stairs or the bridge's door, and stay aboard; it then flies on until it is empty.
  Each peer moves it along the track itself (`RailMove`), so `NetPlace.HeldUntil` keeps the replicated place off it. It cannot be
  taken, damaged or put to sleep.
- Without a body it is still solid (`Solids`) near a player. Players, bots and vehicles near its way stop it (`Obstacles`): below.
- **What it looks like** is on its card (`AircraftCard`: flown ICAO type, airline scheme code, callsign) and `AircraftDress` makes of it
  the type or its nearest relative and the airline's colours. Types with stairs in their door open it on any stand. Turboprops have their own engine sound.
- **Stairs where no bridge reaches** (#3154): `FrontDoor` opens with `DoorsOpen` on a remote stand, and on any other whose bridge there is none of or cannot reach this type,
  unless that bridge waits just where the stairs would stand (`SiteBridges.RoomForStairs`: small aircraft on Zurich's wide stands). At a body they are vehicles
  (`AirTrafficHost.Stairs`). At a closed type each peer draws them from the aircraft's own look (`AirTraffic.Stairs.cs`, `FleetMeshBuilder.Boarding`: two meshes, nothing
  sent), at its first and its last left door (`RampLayout.StairsDoors`), with the boxes of the driven airstairs' deck on the aircraft's solid body. They never
  come down on a player nor go from under one while the aircraft stands. Its doors are drawn open on a dark cabin; one cannot go in.
- **Stop bars** (`world/airfield-look`): `TrafficLook.Leave` says it may pass the runway's holding position ahead; each peer puts out
  the bar in front of it (`AirfieldMap.BarAhead`) and lights it again behind.
- The parked aircraft of `AirportStands` leave the stands to the flights, all but the heavy, military and space ones and one A320. Of those, one in the way of a stand
  with a jet bridge (standing there, or beside the way to it) is parked elsewhere (`ParkedAircraft`, #424): the stand where it fits, blocks no bridge
  and the fewest others, then the nearest; if there is none it stays away. Decided on the deciding peer before the timetable; `AirportStands.Move` puts it
  there, the file stays as it is. Geneva: the AN-124 of stand 19 cost 18 of 69 stands, all of Terminal 1's bridges among them; it is on E1 and costs 3.
- A stand with a bridge has its terminal's gate in the timetable also where the network has none (Geneva's stand 3): without a gate no flight came.
- **Held up for more than 1.6 s** (the server or a client on a full PC), aircraft wait at the last sample they have, then stand where
  they should be again: a jump, not smoothed on purpose. `airtrafficcheck.py` leaves those seconds out and counts them.
- **Cost**: 0.65 ms of the main thread a frame from Geneva's apron with 30 aircraft (`world/airport-traffic-cost`); waking up replays
  25 min on the worker, 1-8 s of a full PC; 0.1 KiB/s to each client (3 aircraft).
- `--airtraffic 0|1`; off with `--traffic 0` unless asked for.
- **A stand with a jet bridge** (`airport-jet-bridges`): the controller orders it, no stairs come to the front door, and the way out waits until it is away.

## Somebody stays on a taxiway (#2916, `AirportTraffic.Held.cs`, `RailPlanner.Ways.cs`)

The airport goes on, nobody is run over, and all of it is decided by the controller, so every peer sees the same.

- **Who steps out before a rolling one** (`Meets`): it brakes gently when there is room, else as hard as 6 m/s²: at taxi speed 8 m, after
  touchdown up to 400 m. The controller is 1.6 s ahead of the picture, up to 15 m more. Nearer than that they are touched, never hurt:
  a body on rails tumbles a walker out of its way without damage (`FootPlayer.KnockedByVehicle`). They come back: it stops again, every
  time; the place's clock runs on when they were gone for less than 10 s, so it goes past, or aside, sooner.
- **In the air nothing on the ground stops it** (it hovered over whoever stood under the approach). One cleared to land goes round when
  somebody gets onto the runway while it is still 900 m out.
- At once: the aircraft holds, `Blocked` said once. It is free again only when nothing is within 110 m of its way.
- After 60 s (`Closes`) the place is closed, `WayClosed` with its X and Y: those under way take open taxiways (`Rerouted`), an arrival
  with no way left takes the nearest stand it can reach, landings and pushbacks are given open ways only. `WayFree` when nobody has
  been there for 10 s. **A guard or a follow-me car starts from these two events** (the ramp's second step).
- After 150 s (`GoesOn`) the one held goes past, out and back on the pavement with a metre to spare (`GoesPast`). Where there is no
  room it `StandsAside`: out of the order, its outline closed to the others' ways, on its way again once it is free. With no player
  within 1500 m (`Watched`) the plan has its flight again instead (`TakenOver`): on its stand, or gone.
- **The order holds**: a new way is taken only at a place in the order where nobody before it has to roll over it (`Takes`).
- Ways other than the usual one may pass closer to the stands than `SiteFacilities` looked at: they are tested against what may be parked
  (`Standing`, `Open`), and against the scenery's aircraft where they were settled (`ParkedAircraft.Places`, stand ""). Going past also
  keeps clear of the jet bridges, waiting and at a door (`SiteBridges.Posts`).
- **A player or bot in a jet bridge is not on the ground** (`AirportTraffic.Walk`), on foot or on something. The bridge is taken as it was when
  they were seen, not at the controller's moment 1.6 s later. A precaution:
  at the test airport the floors' margins cover that second and a half too.
- A runway is closed by who is on it, not by who stands beside it. An aircraft already lined up when somebody walks onto the runway stays there.
- Measured at Geneva, 90 minutes from 10:43 on a summer morning, a person or a car on the taxi lines for up to 73 minutes at 54 random
  places: nobody touched, no two aircraft overlap; 0 of 33 flights lost at 51 of them (19 before, at the one place first seen), up to
  4 at the 3 places on the runway itself.
  Zurich, an hour, 12 places: the same, 2 of 25 lost at one, whose stands have no other way out. London, a day, 9 places: none of 6 lost.
- **Its cost**: closing a place plans many ways anew, one aircraft a second; the worst step is 0.16 s at Zurich (1.5 s when every stand was
  looked at for every lane), and must stay well below the 1.6 s the controller is ahead.

## Checks

- `HOUR=1 tools/airtrafficcheck.sh`: an hour at the test airport at eight times the speed, or at a real one with `WHERE`
  (stand clear of its taxi lines: aircraft stop for you; or on one, to see them go round). It fails on an open door without its stairs.
  By hand (`--airtrafficcheck hour`) give `--date` and `--time` too: without them flights follow the real clock, and the test airport has
  none from 22:00 to 05:00. It is quiet at other times as well (none between 11:46 and 12:28): "0 due, 0 came, 0 left" was the quick
  tier's own row, 20 minutes from 12:00, on any PC (#3148). The check also wants an aircraft of a walkable type within 150 m of the player:
  from 8:06 three flights are on time and it still fails, they are an E195 and A220s. It runs from 13:00 now (a 737-800 parks at 13:05, a take-off
  at 13:20), and `The_quick_check_has_flights_to_look_at` asks the row for all of it. The check says at once when the timetable has nothing
  for its time. **The game parks aircraft on four of that airport's eleven stands**, and its timetable is made for the
  seven left: `SiteFacilities.Of(site, null)` in a test gives another one.
- `--airtrafficshots [dir]`, windowed: pictures of each thing an aircraft does, with its pitch and its place on the runway in the log. The
  player goes to the touchdown zone for a landing: the ground is drawn finely only around the player.
- A clock more than 60 s ahead of the controller (a jump, a machine that stood still) has the traffic laid out anew, every
  aircraft replaced. With a player aboard one, up to 15 min are worked through instead (`AirTraffic.StartsAnew`), and only the
  last 10 s are sent and said. `OWN=1 SHOTS=<dir> tools/airradiocheck.sh` ends with such a jump.
- `tools/airtrafficcheck.sh`: a server and two clients, where each has every aircraft, A finds the next one
  to leave in the book, boards it and is carried off.
- `--airtrafficviews stand,gate` with it: only those. `eye` and `engine` (from where a player stands, by the nose gear and under the wing) come only when named.
- `--airtrafficthen "/look sun.shadow_bias 0.01;/look reset|/style cartoon"` with it: each view again after each group of look commands (`NAME_1.png`, `NAME_2.png`), and the sun's shadow settings in the log.
- `--airtrafficshots <dir> --airlinesatgates`: three airlines side by side at their gates, at an airport large enough.
- `--airtrafficshots <dir> --terminaltour`: each terminal with its life round it: the gate with the most aircraft from the apron, and the
  hall behind the street doors (#2938).
- `AirportTrafficTests` (also Geneva and Zurich for 80 busy minutes: nobody touches, nobody stuck), `AircraftTrackTests`.
