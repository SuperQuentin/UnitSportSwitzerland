# Timetabled trams (#2070)

The trams of a tram line's repeated hour, run like the timetabled buses (`traffic-buses`, read it first) on the tram
graph (`traffic-trams`). Cosmetic and local per client, from the shared simulation clock (`Traffic.BusClock`); no
boarding (after #2062). The data is #2081's: `TransitMode.Tram` lines in `transit_lines.json`, routes on the track each
tram runs on, stops at RoadGen's `TramStop` signs.

## Pieces (no copy of the bus runtime)

- Lines: `BusLinesFromTransit` keeps `Bus` and `Tram` lines, `BusLine.Mode`; `ClientWorld` puts them in
  `Traffic.BusLines` / `Traffic.TramLines`. `--transit-dir <dir>` reads `transit_lines.json` from another folder (a probe
  with new data over D:'s tiles, which it must not write). A tram line loaded asks for the tram graph (`ModesWanted`)
  even at `Trams` 0.
- `Traffic.Buses.cs`: one `LineSet` per mode (maps, the mapping task, vehicles, live and done trips, counts). The same
  `PrepareLines` / `StepLines` / `LayBus` / `TransitLimit` (the buses' `BusLimit` with the limit passed in) / snap /
  drop run both. `BusRide.Tram`: its front is its route's head (a tram's nose; a bus's route is at its middle).
- Mapping onto the tram graph (`MapBusLines(..., tram: true)`): only the ways on that carry straight on (the trains'
  rule), 60 m of track filled behind the start (a 45 m tram), and **tram ways** where the graph does not follow the
  line's track (a switch or path it does not hold): a one-way edge along the route, 3 m wide (a street track's 40 km/h).
- A timetabled tram is a tram `Vehicle` in `_trams` (so lights, following, the cars' crossers and origin shifts see it)
  with `Bus` = its ride and `Planned` = its map's legs; `NextTramLeg` gives it its planned leg first. `StepTram` skips the
  sign stops' random 20 ± 6 s dwell for it and takes `TransitLimit(tram, ride, TramLimit(edge))`: it stands at its
  stop until `BusPacing.MayLeave`, paces to its next stop's time at most its track's line speed, brakes at 1.2 to stand
  with its nose at the stop. The trams' cull and the generators skip it: its line drops it (terminus stand, past 2000 m,
  30 s stuck, off its piece).
- `Traffic.Trams.Timetable.cs`: `TramLines`, `SpawnTimedTram` (where `Where` puts the trip, 300-1500 m from the view and
  300 m from every player, not within 120 m of a tram going its way; one consist and livery a line from its id), and the
  random trams' spawn weight: **random trams spawn only on tracks no line runs on**.
- The model (#2071, PR #2149): a timetabled tram is `TramTango` where the line's id hash once chose the long consist,
  `TramFlexity` otherwise (Geneva runs both on every line; the data names neither), TPG livery; `AddTram(..., model)`
  puts each section in a unit (`Traffic.ModelUnits`, as the buses), lengths and gangway the spec's, each section turned
  between its own ends (`Vehicle.Halves`); doors and `SetDestination` as the buses (`traffic-buses`). Random trams and a
  factory failure keep the box sections and the signs below.
- Signs: `TrafficBusMeshBuilder.TramSigns` (number and destination on the head cab's board and over its right side's
  windows, the number on the rear cab), each on a dark panel over the cab's lit band; model viewer Traffic → `Tram,
  signs: ...`.
- Debug views (`buslines`, `timetable`, `departures`, `Traffic.Buses.Debug.cs`) iterate both modes; the readout has a
  `trams` line.

## Check

`--tramcheck[,shot.png] [--seconds N] [--late N]` (`BusProbe` in tram mode): the tram events only; fails on an arrival
more than N s late, an early departure, a missed stop, a timetabled tram dropped stuck, or no arrival. Both probes now
print a `lateness (s)` line (p10/p50/p90/p95/p99 and buckets). Windowed with a picture it films a standing tram from
ahead on its right after 20 still frames.

Geneva (tiles on D: or the 45-tile E: copy, the sample lines copied to scratch):
`--frame flat --chunks <tiles> --transit-dir <dir with all.json as transit_lines.json> --at 2500300,1118400 --globe off
--tramcheck --seconds 3600 --traffic 30`, headless `--fixed-fps 60`. Default N: **90 s** (`--late`).
On a loaded machine `--globe` on hung the load after the horizon twice (no `[globe]` line, the CPU idle): `--globe off`.

## Measured (Nov 29 2026, Windows, headless `--fixed-fps 60`, a heavily loaded machine)

- Mapping onto Geneva's tram graph (743-871 track edges in the 7x7 km): 90-480 ms a line; every line maps in one piece to
  the graph's edge, 0-5 tram ways (0-644 m) each, 13-20 of 21-31 stops a direction (the rest past the 7x7 km).
- One hour, trams 12, 15, 17, 18 (both directions; the E: copy, `--traffic 30`, about 1x real time): **514 arrivals**,
  mean -7.7 s, p10 -43.5, p50 -4.0, p90 31.7, p95 40.5, p99 54.3, **worst 59.3 s late** (18 to Meyrin), earliest -115 s
  (spawned standing early, it waits); 512 departures, **none early**, **none missed**, 87 trams spawned, 49 dropped
  (far or off their piece), **0 stuck**, 82 put back on time (snapped unseen, 60 s late). Buckets: <-30: 99, -30..0:
  277, 0..30: 82, 30..60: 56, >=60: 0. So **N = 90 s**: the worst plus the timetable's whole-minute grain, as the
  buses' (`traffic-buses`).
- The same on D:'s tiles (`--traffic 60`, 0.4x real time), stopped at 1080 s: 171 arrivals, worst 54.3 s, 0 early,
  0 missed, 0 stuck, 28 put back.
- A tram standing at its stop kept its dwell when its line was re-mapped onto a new graph (the probe's camera chasing
  trams builds one a kilometre): before, re-laid by line metres it counted its stop as passed (no departure).

Two clients: `CHUNKS=<Geneva tiles> tools/tramnetcheck.sh` (busnetcheck on the tram lines; server `--systems network`,
clients `network,physics,terrain,traffic`: three full worlds overran the RAM floor). First run (Nov 29, PR #2149, a
loaded machine): stopped by the RAM floor after about 2 min both times; the 18 due samples both clients had were
0-22 m apart for 15, but 45.6, 63.2 and 80 m for three (fails over 30 m): not yet a pass, its bar unmeasured on main.

Not done: trams reverse at a stub terminus (they stand
their 20 s and are dropped); the tram's own GTFS consist (#2071's models).
