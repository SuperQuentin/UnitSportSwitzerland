# What a busy airport's aircraft cost (#2645)

The limits: 1 ms of the main thread a frame seen from the apron, 3 ms from inside a terminal, no frame over 8 ms from air traffic.
Measured at Geneva at 08:43 UTC on 15 July 2027, 28 to 32 aircraft, with `--airtrafficbusy`, on 25 Dec 2026: the airport without the city and its
street trees, the PC 96 % busy with other work.

| | main thread, ms a frame | whole frame with and without |
|---|---|---|
| from the apron | 0.65 (quarters 0.28 to 1.23) | 13.43 and 12.77 |
| from a gate in the terminal | 0.82 (0.01 to 1.51) | 16.40 and 15.81 |
| at a run along 14 stands | 0.29, 99 % 0.62, worst 6.7: air traffic's own code, without the drawing | |

**With the ramp's vehicles** (#2818, 26 Dec 2026, 28 to 31 aircraft, 968 vehicles, 97 buses; the PC busy with other work): from the terminal 1.43 and 2.43 ms,
from the apron 1.45 and 1.09 ms, so **the apron's 1 ms is not shown to hold**. The ramp alone: 0.06 to 0.47 ms from the apron, 0.58 and 0.64 from the terminal,
63 draw calls. Single readings spread by half a millisecond on a busy PC: compare draw calls, which do not, and measure again on a quiet one. A reading taken
before the crews are there (27 draw calls) was 0.36 ms and flattered.

The worker takes 1 ms for each half second (worst 1.6 s, on the full PC). 21 models made ahead: 10.4 MB.

**Not within the limit: waking up.** 1 to 3 frames of 8 to 32 ms, once, in the first three seconds of an airport's aircraft: the first news, the first drawing, the
first body, the first stairs. In the measured runs the loading screen was up or had just gone; flying in from elsewhere was not measured.
After it, no frame was over 8 ms (26,000 looked at). Compiling ahead showed no clear gain at Geneva (3 and 1 frames with it, 2 without).

## With the city, and arriving (#2937, 26 Dec 2026)

Geneva with the whole region round it, 28 aircraft, 10:31 local time, `--gcquiet play`. Main thread, ms a frame, with and without in turns (one quiet run):

| | aircraft | the 8 jet bridges | whole frame, median |
|---|---|---|---|
| from the apron (limit 1) | 0.43 (quarters 0.06 to 0.84) | 0.00 (-0.23 to 0.38), 45 draw calls | 15.7 |
| from a gate in the terminal (limit 3) | 0.89 (0.33 to 1.33) | 0.25 (-0.07 to 0.58), 44 draw calls | 16.5 |

A bridge at rest does nothing a frame and is one mesh; before that the eight were 0.48 and 0.82 ms. A second run with other work on the PC
(frames of nothing up to 112 ms long) said 1.17 ms for the aircraft from the apron: **only a quiet PC measures this.**

Flown in from 42 km (`--arrive air`): air traffic's own work 0.02 to 0.34 ms a frame, no frame over the 8 ms, the longest 6.0.
Woken up right at the airport, the first aircraft to walk into was a frame of 17 to 25 ms: it is made ahead now, before any real one may be
(`AirTraffic.WarmBody`, 4 to 256 ms, once), and the first real one costs 1.4 to 1.9 ms once the player is in the world. Placed while the world loads it took
12 to 25 ms of work in most runs, every step of it slower: `_landing` keeps them back until then.
Most stops of 1 to 3 s in these runs (14 of the 21 in flight and on the road; one of 3.2 s in flight is not explained) are the test run's own, not the game's: it collects its garbage whenever loading goes quiet (`Core/HeapKeeper`), which
free play never does, and gives the memory back, so what runs next waits for its pages. By road two frames after such a collection were 9 and
29 ms of air traffic's own. **Measure with `--gcquiet play`** (it takes more RAM).

## Rules that keep it there

- **One at rest is left alone.** `AircraftTrack.Rests` and `Changes` say that nothing will change until a sample says something new: until
  then it is looked at every eighth frame only, for whether the camera came near. Lamps go on blinking. So is one that is not drawn yet.
- **Only changes are written** to nodes (place, visibility, lamps, `RailMove`): most of an airport's aircraft stand, most of the time.
- **One new thing at a time**: one plain aircraft a frame, one whole model a quarter second, one body or stairs a look (0.25 s). A body's
  stairs may so come a moment after its door is open.
- **Models come ready from a worker** (`FleetModels`): asked for from 2.5 km on (`Soon`), per type and airline, measured and posed once there, so what
  Godot and the JIT do the first time falls on the worker too. `CreateFleet` takes the spare and the next one is made. They are let go
  with the last aircraft of that dress.
- **The engines' sound is worked out on workers** (`EngineSynth.Aside`), and so are the airport's stands (`TerminalBuilding.Aside`) and the week's
  flights (`AirportFlights.Maker`).
- **Waking up is one thing a frame**: the week's flights, what is in the way, the step on the worker, its news, the first drawing, the first
  moving (`Launch`, `Field.Woke`). The aircraft themselves are made on the worker with their first samples (`Work.Made`).
- **The timetable is the step's** (`Host.Book`): `AirportFlights.Book` asked on the main thread makes it there. The radio did, for an airline's name: a frame of
  13 ms at the first word said. `Host.Airlines` has the names now, looked up in the step (#2937).
- **What waking up runs for the first time is compiled ahead** on a worker (`JitWarmup.Compile`, in `AirTraffic._Ready`); `--nojitwarmup`
  leaves it out, to compare.
- **Stairs come in two looks**: where they stand, then the stairs themselves.
- What the first aircraft to walk into and its stairs need once is made while the world loads (`AirTraffic.Warm`, `WarmBody`); until that one is done no real one is.
- What is in the aircraft's way (`Obstacles`) has a budget of 1 ms and goes on where it stopped.

## Measuring it

- **Where the player stands counts**: aircraft wait for whoever is on their taxiway, for as long as it takes, and the others queue behind them. A check
  that measures flights puts its player clear of the lines (`--at`).
- `--airtrafficbusy <dir>`: at a gate in the terminal, on the apron, then at a run along 14 stands; a picture of each, and RESULT against the limits.
- The ramp's vehicles (#2818) are in it: it waits until they are planned, and measures them once more alone; `--rampparts` takes them apart (people, plain ones, ...).
- `--arrive air|road|ways` with it, started 42 km out (`--at 46.502,6.495 --arrivefrom 45` for Geneva): each stretch's frames, pictures of the approach; by
  road also every signed way in (`ways`: only those).
- The jet bridges are measured in turns of their own at the gate and on the apron.
- `--wakingup` with it: only the airport's first two minutes, every frame that was the longest so far with what it was busy with. Frames before the player first lands are said, not counted.
- **By the main thread's own cycles** (`Core.CpuClock`), never by the wall: on a PC with other work the wall counted 39 idle frames over 8 ms, the
  cycles 13. With the aircraft and without, 24 frames each in turns, the physics tick, the scripts and the drawing apart: a slow frame has
  several ticks, and one frame's cost then grew with how slow the rest was.
- **A garbage collection of the whole game is done by whoever is at work**, so it lands in whichever feature's slice it fell into (67 ms of "work", all
  of it collecting). Slices with one are counted apart and printed, never dropped, with what air traffic allocates itself.
