# What a busy airport's aircraft cost (#2645)

The limits: 1 ms of the main thread a frame seen from the apron, 3 ms from inside a terminal, no frame over 8 ms from air traffic.
Measured at Geneva at 10:42 UTC on 15 July 2027, 30 to 34 aircraft on the ground, with `--airtrafficbusy`.

Numbers: see PR #2667 until they are final.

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
- **What waking up runs for the first time is compiled ahead** on a worker (`JitWarmup.Compile`, in `AirTraffic._Ready`); `--nojitwarmup`
  leaves it out, to compare.
- **Stairs come in two looks**: where they stand, then the stairs themselves.
- What the first aircraft to walk into and its stairs need once is measured while the world loads (`AirTraffic.Warm`).
- What is in the aircraft's way (`Obstacles`) has a budget of 1 ms and goes on where it stopped.

## Measuring it

- `--airtrafficbusy <dir>`: at a gate in the terminal, on the apron, then at a run along 14 stands; a picture of each, and RESULT against the limits.
- `--wakingup` with it: only the airport's first two minutes, every frame that was the longest so far with what it was busy with.
- **By the main thread's own cycles** (`Core.CpuClock`), never by the wall: on a PC with other work the wall counted 39 idle frames over 8 ms, the
  cycles 13. With the aircraft and without, 24 frames each in turns, the physics tick, the scripts and the drawing apart: a slow frame has
  several ticks, and one frame's cost then grew with how slow the rest was.
- **A garbage collection of the whole game is done by whoever is at work**, so it lands in whichever feature's slice it fell into (67 ms of "work", all
  of it collecting). Slices with one are counted apart and printed, never dropped, with what air traffic allocates itself.
