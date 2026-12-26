# London, Ontario: trailer script (#2294, the last step of #2183)

A 86 s trailer for the game's first city outside Europe: London, Ontario, built from Canadian open data and
OpenStreetMap on the game's Earth (#2183). It names no feature: it shows a summer day in the city, from the
title cards to the evening light. Shots in `src/Trailer/LondonScript.cs`, filmed with `FILM=london tools/trailer.sh`.

- **Song**: *Voxel Revolution* (Kevin MacLeod, CC BY 4.0), the trailers' own. 123 BPM, bar *k* starts at
  `0.186 + (k − 1) × 1.951` s. The film runs bars 1–44 (0:00–1:26): the intro, groove A, section B, the breakdown
  and the drop's first four bars, the song fading out over the last 2.5 s (`tools/trailer.sh`'s cut).
- **Look**: Cartoon; 15 July 2027; no occasion, clear weather (no snow); the real sun on Toronto's hours (EDT),
  09:00 to 20:00, as the London playtest runs it.
- **Ground**: London's region folder (`tools/build-london.sh`, #2236) under `--frame earth`. Every leaf within
  1.5 km of an eye or an actor is real; the generated fill past the 10 × 12 km box may show on the horizon.
- **Places**: P0's survey (#2183) and OSM. London's streets run on a turned grid: "north-south" streets at
  160° / 340° from true north, "east-west" ones at 69° / 249°. The script writes its places in latitude and
  longitude, offsets in metres on the ground and bearings from true north (`Spot.Geo`, `Spot.Ahead`,
  `Shot.TrueNorth`).

| Place | Lat, lon | What is there |
|---|---|---|
| The Forks | 42.98137, −81.25749 | the North Thames joins the Thames (OSM's shared node) |
| Downtown | 42.983707, −81.249687 | Dundas St at Richmond St (OSM node 259075693) |
| Dundas / Adelaide | 42.988828, −81.231579 | signals, LTC lines (node 258961690) |
| Highbury / Oxford | 43.008264, −81.209214 | (node 259849545) Highbury Ave N's rapid-transit lanes, arrow heads |
| Adelaide / Kipps | 43.017600, −81.245978 | a signalised T: right on red (node 277638395) |
| Waterloo / Grosvenor | 43.001010, −81.250328 | (node 305088385) Old North, an all-way stop (OSM `stop=all`) |
| Lorne / English | 42.993432, −81.228047 | Old East Village's cottages (node 289796368) |
| Elgin / Flora | 42.981707, −81.198882 | postwar houses (node 304768232) |
| Westmount / Viscount | 42.95160, −81.27250 | a 1970s suburb |

## The shots

Bars, the time in the film, the hour in Toronto, then the camera and what reads on screen.

### Intro: the title cards (bars 1–7, 0:00–0:13.9)

1. **CANADA** · bars 1–2 · 0:00.0–0:04.1 · 09:00. High over the south of the city (500 m), looking north over the
   whole of it to the horizon, drifting north. Fade in; title card *CANADA*.
2. **ONTARIO** · bars 3–4 · 0:04.1–0:08.0 · 09:12. Up the Thames from the west at 150 m, the river's woods below,
   downtown's towers ahead. Title card *ONTARIO*.
3. **LONDON** · bars 5–7 · 0:08.0–0:13.9 · 09:24. Down from 260 m to 120 m over the Forks toward downtown. Title card
   *LONDON*.

### Groove A: the city at work (bars 8–24, 0:13.9–0:47.0)

4. **The Forks** · bars 8–9 · 10:00. Low (30 m) over the water where the branches meet. *THE FORKS OF THE THAMES · 10:00*.
5. **Downtown** · bars 10–11 · 10:20. Dundas St eastward from Richmond at a walker's eye, the far-side signal heads
   on their mast arms, a scripted car each way and four walkers on the sidewalks. *DOWNTOWN · DUNDAS ST · 10:20*.
6. **LTC** · bars 12–13 · 10:36. Dundas at Adelaide from the corner: a scripted LTC 2 (*2B Natural Science via
   Dundas*, the line's GTFS colour) comes toward the camera down Dundas westbound, slowing for Adelaide, its front sign
   in a front three-quarter view; cars eastbound, walkers at the corners. *LONDON TRANSIT · DUNDAS ST AT ADELAIDE*.

The street shots script who is in them (`Shot.Cast`, `Shot.Coaches`): the traffic spawns its cars 180 m and its buses
300 m from the camera, so ambient traffic alone leaves a 4 s street shot nearly empty. (The ambient walkers do come:
`tools/trailer.sh` passes `--walkers 120`, since a pinned run is a test run and the test profile has none.)
The cars drive on a held throttle (`Drive.Controls`: the race routes need the flat world's roads); the bus is the bus
lines' own model in the game's plain livery (no operator's logo, as #2229 decided for London's buses), moved by the
director along a straight line (`Coach`).
7. **Rapid transit** · bars 14–16 · 11:00. Highbury Ave N from the south, a crane rising from 5 m to 13 m to the
   arrow heads over the rapid-transit lanes; a scripted LTC 4 (*4B Fanshawe College via Downtown*) comes up under
   the camera and slows for the line at Oxford, cars beside it. *HIGHBURY AVE N · RAPID TRANSIT*.
8. **Right on red** · bars 17–18 · 11:30. Adelaide at Kipps from across Adelaide on a long lens (100 mm), aimed at
   the mouth of Kipps Lane: a car waits at Kipps' line, then turns right onto Adelaide's kerb lane while Adelaide's
   traffic passes. *RIGHT TURN ON RED, AFTER A STOP*: the signals run on the game's clock from its start
   (`SignalLamps.Clock`), whose phase at a shot depends on load times, so no framing can promise a red head in frame;
   the title says what the car does instead.
9. **All-way stop** · bars 19–20 · 12:30. Waterloo at Grosvenor from the south leg's west sidewalk on a 68 mm lens,
   the northbound STOP + ALL-WAY sign a third in from the right, readable at 1080p: a car rolls up the south leg,
   stops fully at the line before the crosswalk, then goes; the one at the west line waits its turn.
   *ALL-WAY STOP · OLD NORTH · 12:30*.

The scripted cars hold on the handbrake alone: the brake held at a standstill selects reverse, and the car backs away.
Every shot waits for the earth ground to be idle before its actors come (`--trailer-stage-timeout`, 600 s for London):
a first shot that has to build the region's traffic and trees took 154 s, and the old 150 s limit filmed it with far
stand-in trees and an unsettled sky.
10. **Old North** · bars 21–22 · 13:00. A dolly up Waterloo St, looking west at the brick houses and their porches.
    *OLD NORTH*.
11. **Old East** · bars 23–24 · 13:30. A dolly along Lorne Ave, Old East Village's cottages on its north side.
    *OLD EAST VILLAGE*.

### Section B: the neighbourhoods from above (bars 25–30, 0:47.0–0:58.7)

12. **Postwar** · bars 25–26 · 15:00. A slow orbit at 70 m over Elgin St's storey-and-a-half houses.
13. **The suburbs** · bars 27–28 · 15:30. Westmount's crescents from 130 m.
14. **The North Thames** · bars 29–30 · 16:00. Up the North Thames from the Forks at 70 m, its banks wooded.

### Breakdown: the day goes down (bars 31–40, 0:58.7–1:18.2)

15. **Downtown rising** · bars 31–34 · 18:00. From the water at the Forks (50 m up, clear of the bank trees) up to 180 m over downtown's towers. *DOWNTOWN FROM THE FORKS · 18:00*.
16. **Dundas at evening** · bars 35–37 · 19:36. High on Richmond, down Dundas to the east, buses and cars below.
17. **Golden hour** · bars 38–40 · 20:27. From the east at 350 m into the low sun, the whole city below. London sets about 21:05
    EDT on July 15: at 20:27 the sun is 4–5° up (at 19:48 it was 11° and the light flat).

### The drop: the end card (bars 41–44, 1:18.2–1:26.0)

18. **LONDON, ONTARIO** · bars 41–44 · 20:36. A pull-back from downtown, 120 m to 420 m. End card *LONDON, ONTARIO*,
    under it *Canadian open data and OpenStreetMap, on the game's Earth*. Fade out with the song.

## Credits and licences

The song: "Voxel Revolution" Kevin MacLeod (incompetech.com), CC BY 4.0. The ground and the city: HRDEM (NRCan,
Open Government Licence – Canada), the Open Database of Buildings (Statistics Canada, OGL – Canada), City of London
open data, LTC's GTFS, OpenStreetMap contributors (ODbL), as `docs/plans/ontario-london.md` lists them.
