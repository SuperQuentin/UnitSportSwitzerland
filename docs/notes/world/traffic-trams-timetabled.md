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

Geneva (D:'s tiles, the sample lines copied to scratch):
`--frame flat --chunks D:/UnitSportSwitzerland/terrain_chunks --transit-dir <dir with all.json as transit_lines.json>
--at 2500300,1118400 --tramcheck --seconds 3600 --traffic 60`, headless `--fixed-fps 60`.

## Measured

(Nov 29 2026: see below, filled from the runs.)
