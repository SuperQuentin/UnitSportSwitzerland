# Traffic cars and cyclists: the player's models with their own levels (#2746)

The AI traffic drives the cars a player drives and rides the bikes a player rides. Its distant versions are **levels of the same
model, generated from its triangles**; never add a generic stand-in or a level drawn by hand.

## Files

- `Avatar/TrafficCars.cs`: the models (`Models`, **append-only**, the index is on the wire), their share per country and on small
  roads, the paints, `Pick`, the look (model in the low byte, paint in the high one). `TrafficModel.cs`: sizes from the specs.
- `Avatar/CarLevels.cs`: the levels of a look, built on a worker, one look at a time, cached per (look, lit style).
- `Avatar/CarOutline.cs`: plain arithmetic (unit-tested): which triangles show from outside, the outline a hull is drawn through.
- `Avatar/TrafficCar.cs`: the node, for `World/Traffic` and `World/TrafficView` alike: `Create(look, drawn, roll)`, then
  `Drive(at, dt, speed, accel, turn)` after each placement. Lamps: `shaders/traffic_lamps.gdshader`.
- `Avatar/TrafficRider.cs`: a cyclist, `MeshThinner` its far frames.

## The levels (distances at the walking view; `LodScale` carries them to any zoom)

| level | to | what |
|---|---|---|
| near | 25 m | the model's own parts merged: shell, doors, cabin, glass, soft top up, pods raised; wheels that turn, a driver |
| mid | 90 m | the same triangles, less those no eye outside sees and the loose bits under 5 cm; the glass opaque |
| far | 190 m | a hull through the measured outline (3 cm), each face in the colour of the larger part the model shows there (paint or not); wheels, lamps |
| speck | 600 m | the same, coarser (9 cm) |

At a switch the car's pixels change by 0.3 % on average at 25 m, 5.5 % at 90 m (worst model 9 %), 1.2 % at 190 m (all 20 models at
1080 lines, from three sides). At 75 m the hull was 6 % off (worst 12 %), so mid goes to 90 m.

- **The realistic styles' mid level is not cut from the near mesh** (#2952): a rounded body thinned by what shows still had 16-18k
  triangles. `CarMeshBuilder.Distant` builds the same description again with wide steps, shut and without a cabin: 4.5-5.4k in
  Realistic+, 3.5-4.2k in Realistic−. Same outline, lamps, plate (its writing a grey bar), mirrors, raised pop-ups. Far and speck still
  come from the near model. The far wheels stand 12 mm clear of the hull's widest part behind them, or they flicker (#2954).
- A headless run makes no levels (`RenderGate.Active`): nothing is drawn, and its mesh store is not for two threads.
- `Avatar/TrafficWorker`: every mesh is made there, one job at a time. All a job does with the engine is inside `Hold()`: once the tree goes none starts (a mesh made after is a crash at exit; a plain wait hangs: a job that reads a mesh back waits for the main thread, so `Stop` answers the renderer meanwhile).
- Two mesh instances a car wherever it is: the level swaps their mesh. Wheels and driver exist only near (hidden, they would still be moved), a speck's lamps are drawn only when the sun is under 5 degrees (by day they are under a pixel, and were a third of the traffic's draws).
- `TrafficCar` is a plain object round its `AnimatableBody3D` (`Node`): with a script on the body, C# is called at every move of every car.
- Drivers: 8 people for all the models, made a step a drawn frame once a car is at mid (`TrafficDrivers.Seated` is null until then).
  Seated on the spot as a car came near, one was two new skins and a mesh read back in that frame.
- What is dear is small and near: 7 cars' separate wheels and drivers were half of the traffic's extra frame time, the skinned cyclists nothing.
  So near ends at 25 m, and the wheels of one mesh are one `MultiMesh`.
- Wheels turn and near cyclists pedal only in the view cone; a cyclist past 110 m keeps the frame it came with.
- Built per style (`CarLevels.Current`): `CarMeshBuilder.Build` picks the body itself, so a restyle brings the realistic ones (#310).
- A model is built once in a marker paint; each vertex keeps its share of paint, so a second paint only recolours.
- Lit as the model is: a model without normals gives levels without normals (else the switch shows as a change of light).
- A new body from `CarMeshBuilder.Build` gives its levels by itself. It must keep: `CarParts`' frame, glass in the "glass" surface,
  `CarBody.Paint` as the vertex colour of what is painted, lamps only in `Head` / `Tail`, buildable off the main thread.
- A new model: a row at the end of `Models`, then look at its four levels (`--modelsonly "Traffic car"`).

## Lamps

One mesh a level, one shader; which lamp is `UV.x` (head, tail, left, right). One instance uniform a car, set only on a change:
headlamps on, tail dim, bright while braking or standing, indicators at 90 flashes a minute (their phase by the car's roll).
The local traffic knows its turn (`Traffic.Indicates`: from 45 m before the line, through the junction, a lane change); the
server sends it as the motion flags `Left` / `Right`; braking is read from the motion's own acceleration.

## Cyclists

Twelve people (`StreetPeople`) on the three catalogue bikes. To 40 m the bike, its cranks and a skinned rider (`PoseCyclist`, 12
times a second past 15 m); to 110 m and to 400 m six baked pedalling frames, welded to a grid (3.5 cm, 8 cm; the bike finer in
its own plane). One frame is baked a drawn frame at most, the thinning on a worker. A realistic bike's wheels are left out of the welding
(it tore the thin tyre into teeth and light specks) and added whole: 24 sides to 110 m, 14 to 400 m, no spokes (#2952).

## What stays a simple shape, and why

- Walkers past 40 m are baked frames of the same person (#2253), not stand-ins.
- Buses and timetabled trams are #2071's models; the blocky bus and the box tram sections are drawn only if a model cannot be made.
- The random trams of a place with no tram line in the data keep the box sections (`TramSection`): no real vehicle is known there.
- There is no van in the game to drive, so none in the traffic: when one is added to a catalogue, give it a row.
