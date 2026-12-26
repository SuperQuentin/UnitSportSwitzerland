# Airport flights (`src/Airports/Flights/`, `tools/FlightService`, #2581)

Phase 3 of `docs/plans/airports.md`: which flights an airport has now, from real ones, the same on every peer.

- **Ask** `AirportFlights.Book("LSGG")` (ICAO or IATA) with `AirportFlights.Now`: `Board(way, now, n)`, `Between(from, to)`,
  `EventsBetween(from, to)`, `Find(id)`, `OnStands(now)`. A `Flight` has the airline, number, other end, `Aircraft` (`StandSize` A-F),
  `Scheduled`, `Blocks` (real on/off blocks), `Runway`, `Stand`, `Gate`, `Desks`, `Belt`, `Turn` (the same aircraft's other
  flight), `StatusAt(now)`, `EstimatedAt(now)` (a delay is not known from the start) and `At(FlightEventKind)`. **Never keep a delay or a
  status: ask again with the new `Now`.** Never compare `Now` with the machine's clock: under the game's clock it is another time.
  An online client's `Book` is **null until the server's clock has come**: before that it would be a book of another time.
- **Pure.** The book is a function of its packs, site, clock and the time asked for; nothing is replicated per flight. The server owns
  the clock (`FlightClock`) and the live packs, sends both to each peer (`AirportFlights.SendTo`, RPCs `Clock` and `Live`), and each
  peer works out the rest. The live pack goes with its pins, the stands of the aircraft parked when it arrived.
- **Stands and gates** are a list: `SetSite(airport, zone, AirportFacilities)`, called on every peer with the same (the adapter from
  `AirportSite`, #2580). Until then `FacilityRule.For(pack)` makes up a site big enough for the pack. `StandPlanner`: one aircraft a stand with
  10 min between, size, border side (`FlightRules.Border`, Schengen), an arrival and the next departure of its aircraft on one stand.
  It counts in local minutes: on the night the clocks change two stays may be closer than the buffer.
- **A gate's name** (#2977): inside, two gates of one number are apart (`GateSpot.Ref`, "A02#2"); `Flight.Gate` is what the door says
  (`Shown`, "A02"), for boards, passes and speakers. A departure no stand is large enough for has no gate: `StatusAt` never says
  boarding or a call for it. Zurich's network has four usable stands for wide bodies, so 178 of its 2,018 departures a week wait.
- **Packs** (`FlightPack`): rows `A|SWR1013|EDDL|BCS3|435|3,,12:A320,x,?` = way, callsign, other end, type, timetable minute (local), then a
  day each: delay, `:TYPE` if another flew, `x` cancelled, `?` expected. Turns `arrival:departure:days later:days hex`.
- **Sources, best first:** live (`--flights-url`, else the official site's `/flights/`, every 5 min, cached in `user://flights`), the recorded week
  (repeats by weekday), `RuleSchedule.Make` for an airport nobody recorded (its size, stands, runway and airline routes).
  A probe, `--world` or `--date` run fetches nothing unless given `--flights-url`.
- **Clock** (Settings > World > Airport flights, `--flightclock real|game`; the server's counts): real is UTC with the airport's own zone (`FlightZones`:
  Zurich and Toronto rules; a new zone is a row there). `game`: the flights of the sky's hour, at real speed. Each two minutes
  take the two minutes of the week the sky shows then, so with a 24-minute day most flights are skipped and none runs fast;
  `/time set` changes the next ones, never those already picked. The boards then show the minutes left. A game hosted from the menu
  passes the host's setting on.
- **`/flights [airport] [arrivals | departures]`**: the nearest airport by default. Answered by the player's own machine.

## The recorded week

Dec 14-20 2026, `Data/<ICAO>.json.gz` (56 KB for the three), from adsb.lol's archive (23 GB read as a stream, 25 MB kept).

| | movements each way a day | seen on the ground | with taxi | timetables seen on 3+ days |
|---|---|---|---|---|
| ZRH | 259-309 | 3,995 of 4,035 | 3,913 | 619 of 1,101 rows |
| GVA | 140-231 | 2,507 of 2,630 | 2,239 | 377 of 1,045 |
| YXU | 1-8 | none | none | 8 of 37 |

- **YXU has no receiver near the field**: aircraft are followed down to 1,600-2,400 ft above it, 12-18 km out. Touchdown and taxi there are estimates.
- **The timetable is inferred**: a callsign's times over the days, near their early end, rounded to 5 min; the rest is delay. A flight seen once or
  twice is given its airport's usual delay. Median delay, arrivals/departures: YXU 4/5, GVA 4/9, ZRH 3/7 min.
- **Not in the data**: cancellations (a position cannot show one), the passenger number behind callsigns like `SWR12K` (one is made up,
  `NumberInferred`), a charter's other end (the likeliest place on its course). Freight is kept (`Cargo`) and left off boards; business jets
  and light aircraft are left out. Regional partners are shown under the airline that sells them.
- **Remake**: `curl -L <release asset .tar.aa and .tar.ab> | FlightService --extract day.gz` per day, then `FlightService --record <standing.tar.gz> <first Monday>
  src/Airports/Flights/Data day.gz...`. Archive: `github.com/adsblol/globe_history_2026`, names: `StandingData.Url`.

## The live worker

- `tools/FlightService` (settings: the top of `Program.cs`; airports: `airports.csv`). **No key needed.** adsb.lol allows 500 requests a day per
  address without a key, 1,000 with a free one; it uses four fifths, evenly spaced (216 s or 108 s), waits out `Retry-After`, doubles after an error
  up to 2 h, and keeps the next request's time on disk, so a restart loop asks no more often. Near airports share one circle (GVA and ZRH).
- `LiveBoard`: positions of the last 2.5 days, movements read from the last or first sight of an aircraft (often minutes from the runway), laid over the
  week: flown with its delay, late while unseen, cancelled after 4 h if the feed was up, unexpected ones added. Each morning
  yesterday replaces that weekday, so the timetable stays current; an airport without a recorded week starts empty and learns.
- **How good**: `FlightService --replay <standing> <seconds> <day.gz>...` shows it archive days one look at a time. Dec 16-18: a look every 216 s found
  727 of 743 GVA movements, every 432 s 504 (ZRH 851 of 1,171), runway times within about a minute. The kept archive ends 25 km out and the live view 80 km, so
  the real figure at 432 s should be better; a missed flight shows as late, then cancelled. **A free key is worth having**: each airport is then looked at every 216 s.
- **Never** OpenSky or Zurich airport's site: their terms forbid this use. Nothing about a person in a request.
- **Licence**: packs hold adsb.lol data, ODbL 1.0, attributed in `Licenses.cs`, the README and `THIRD_PARTY_LICENSES.md`; the packs are under the ODbL too and say so
  (`tools/osm-odbl-licence`). Names and routes: `vradarserver/standing-data`, CC0.

### Deploy (owner; not done)

1. `dotnet publish tools/FlightService -c Release -r linux-x64 --self-contained -o build/flights`
2. Copy it: `rsync -a build/flights/ <host>:<deploy dir>/flight-service/app/`
3. Settings, on the host, `<deploy dir>/flight-service/flights.env` (`chmod 600`): `FLIGHTS_OUT=<web dir>/flights`, `FLIGHTS_DATA=<deploy dir>/flight-service/data`, and
   `FLIGHTS_KEY=...` if you ask adsb.lol for a free key.
4. `sed "s|@DEPLOY_DIR@|<deploy dir>|" tools/deploy/start-flights.sh` into `<deploy dir>/start-flights.sh`, `chmod 755`, run it (tmux `unitsport-flights`, log
   `flight-service/flights.log`). `start-server.sh` starts it after a reboot from the next full deploy on.
5. Caddy: the template lets `/flights/*.json` through; on a host set up earlier add `/flights/*.json` to the `@hidden` line and the `Cache-Control` header line as for `/news/`,
   `caddy validate`, `systemctl reload caddy`.
6. Check `https://<site>/flights/index.json`. Games ask it every 5 min by themselves; without it they use the recorded week.

## Checks

Unit tests `Flights/FlightPlanTests`, `Flights/FlightServiceTests`. `tools/flightsnetcheck.sh [real] [game]`: server, two clients (one joins later) and an offline game write a
hash of every board at the same instants, each from when its live packs (`game`: the server's clock) are there (`--flightsawait live|game`, 60 s at most):
a client that joins has the recorded week for a moment.
