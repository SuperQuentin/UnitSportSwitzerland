# Timetabled trains (#76 T2)

The trips of each train line's repeated hour (`transit_lines.json`'s `Train` lines, built by T1: `tools/transit-lines`) run
by AI trains on the rail graph, on `SimNow` like the buses (`traffic-buses`, read it first) and the timetabled trams
(`traffic-trams-timetabled`). Plan: `docs/plans/timetabled-trains.md`. Cosmetic and local per client for now: the server
runs no trains yet (`server-traffic`; the interface below).

## Pieces

- Lines: `BusLinesFromTransit` keeps `Train` lines, with each stop's station number (`StopStations`, ATLAS = `RSTN`),
  track (`StopTracks`) and GTFS platform point (`StopPoints`); `ClientWorld` puts them in `Traffic.TrainLines`.
  `--transit-dir <dir>` reads another folder's file (scratch data over D:'s tiles).
- A third `LineSet` (`_trainSet`, `Train`), the same `PrepareLines` / `StepLines` / `LayBus` / `TransitLimit` / snap / drop
  as the buses and trams. `BusRide.Train`: its front is its route's head (the train's nose).
- Mapping (`Traffic.Trains.Timetable.cs`, `MapTrainLines`, on the thread pool after each rail graph build):
  - each stop's platform track: its station's `RPLT` edge with its track number nearest the GTFS point, failing a number
    the station's edge within 40 m (OSM numbers a halt's line tracks 106/206 where the timetable says 1/2); the rail edge
    under that edge's middle within 4.5 m (its own `RATR` track number first); the way the line runs along it;
  - the stop board (`TrainTimetable.BoardAt`, SBB's H-board for the line's consist length): centred when the train fits
    with 10 m to spare at each end, else 10 m short of the platform's far end;
  - between stops the cheapest way over `LaneGraph.LegalMoves` (Dijkstra): length, a track run the other way x10 + 1 km
    (a short crossover piece too: #2191's Lausanne east throat has an 8 m one), off a 25 m corridor round the route x3;
  - a stop without a platform track, or with no way to it, ends a piece; each piece is then extended along the route both
    ways (the cheapest legal move in the corridor, up to 30 m short of the stop it did not reach, at most 6 km), so a line
    whose only loaded stop is Lausanne still runs through; a piece needs one stop and 800 m;
  - the table between lane and line metres: each stop's board against its timetable distance, 1:1 on the extensions.
- The train: `SpawnTrainOn(..., consist)` (`TrainTimetable.ConsistOf`: S/R/RL/L the FLIRT, RE/IR/IC/EC the InterCity),
  `Came = "timetable"`, `Bus` = its ride; `LayBus` lays it on the map's legs, back-filling the tracks behind its first leg
  for the consist (`TrainBackFill`). Spawned 1.5-3 km from every focus and player, not within 400 m of a train, only on a
  block nobody holds, never faster than it can stop short of the next signal; dropped past 3.5 km, at its terminus, off its
  piece or stuck 30 s.
- `NextRail`: a timetabled train's next leg is its map's (`_railFor`, set by `StepTrain` and the signals' `Approach`, which
  plans ahead too), else `NextTrainTrack`.
- `StepTrain`: the random trains' curve rule and signal limit, plus for a timetabled one `TrainLineSpeed` (the `RATR`
  `MaxKmh` of its track and those ahead within 2 km, braked to at 0.5 m/s²) and `TransitLimit` (brake 0.7 m/s² to the board,
  dwell at least 30 s: `TrainTimetable.MinDwell`; GTFS gives trains whole minutes).
- Random trains: a random spawn on a line's track is a goods train (`Freight`): the passenger trains there are the timetable's.
- Displays: `TrainCarRig.SetDestination("IR90  Brig")`: Label3D signs on a black plate over each cab and high on both sides,
  built the first time, text set once a trip.
- Debug: F9 `trainlines` (`ShowTrainLines`): mapped legs in the line's colour, stop boards with stop and track, the route no
  piece covers red, each train's line, trip, lateness, speed and signal; `timetable` and `departures` include trains; the
  readout has a `trains` row.

## Server interface (agreed shape, for `server-traffic`)

Agreed with `server-traffic` (Dec 12, P4 = PR #2187), the trams' record: `Spawn(Id, Kind.Train (2), Look = index into
`TrainLines` or `TrafficNet.NoLine`, Seed = trip key, Section = `RollingStock` consist, Length = the whole consist)`; the head
is the first unit's middle (`HeadShift = Offsets[0]`), path behind = `PathBehind + Length`, lateral = `RoadFormat.TrackOffset`,
doors in the motion's flags, the display from (line, trip) on the client. A client then runs only (path, odo, speed, accel,
doors): no timetable decision once a `TrainsFromServer` gate is set (as `TramsFromServer`), and stops its own trains on the
first packet. Server traffic runs only on Earth leaves: the net check goes on the B4 leaves. A signal aspect record would be a
wire change: the next protocol number after P4's. Until then each client runs the trains (the same trips everywhere, `SimNow`).

## Check

`--trafficcheck --at E,N --tracks --signals --trainlines [--trains N] [--seconds N] [--late 60]` (`TrafficProbe.TrainLines`):
no probe train, the timetable's; the mapping logged per piece; each arrival's lateness and head-to-board distance, each
departure's lateness, stops missed. Passes with the tracks' and signals' bars when trains departed, p95 departure lateness
< 60 s, every head within 2 m of its board, none missed or stuck.

A lead unit crossing the other line in a station throat (a running piece under 150 m within two legs of a station track:
Lausanne's east throat leaves the platforms over a 110 m piece judged the other way) is counted apart, not as on the right.
Windowed with a shot (`--trafficcheck,<png>`): `<png>_trainlines.png`, the F9 view over the board nearest `--at` at 60 s, and
`<png>_train.png`, the first train standing at a stop seen from ahead on its right. The worst bogie names its train (`Came`).

Lausanne: `--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks --transit-dir <scratch with T1's file>
--at 2538517,1151654 --trains 4 --seconds 1200 --fixed-fps 60 --traffic 0 --globe off --systems terrain,traffic,physics`.

## Known

- The rail graph is 7x7 tiles round the view: Renens (4.4 km west of Lausanne) is outside it from Lausanne.
- A piece ends at its last mapped stop's extension: a train there leaves (dropped) where the extension ends.
- A train line whose trips all end at its pattern's last stop terminates there; otherwise (T1 cut the pattern at the region's
  edge) its trains run on past the last stop to the end of the piece.
- Dec 12 runs (1200 s, `SimNow`): Lausanne 18 pieces, 8 trains, arrivals p95 1 s, departures p95 28 s, heads 0.36 m, 0 SPAD,
  0 shared blocks, 0 on the right: RESULT ok. Cornavin (2500280,1118560) 37 pieces, 22 trains, arrivals p95 2 s, departures
  p95 31 s, heads 0.99 m, 0 SPAD, 0 shared blocks, 0 on the right; RESULT fails only on a random metre-gauge train's bogie
  2.2 m off its track 1.5 km south (random trains' rails unchanged by T2). Lausanne's boards are ~760 m from the `--at` above.
- Geneva's gaps, named by the mapping's log: the airport and Eaux-Vives platforms in tunnels unreachable by legal moves,
  Lancy-Pont-Rouge and Chambésy the same, no platform track for Lancy-Bachet, Chêne-Bourg, Coppet, Nyon, Renens (outside).
