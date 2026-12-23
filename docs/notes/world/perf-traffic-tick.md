# Traffic per tick: sampling, gap check, draw range, shared meshes (#221)

## Rule
- In `Traffic.StepCar`, sample the car's road (`_roadPos` / `_roadDir`, 51 `Route.At` calls) only
  inside the obstacle loop, after the distance skip (the `sampled` flag). Never sample it for every
  car up front: the local player is always an obstacle. Since #2342 an obstacle further than any rule looks for one that slow (`reach`: 40 m for someone standing, 75 m + 9 s of its
  speed otherwise, or the stopping distance) is skipped before the sampling: 30 bots on foot near the roads made traffic a fifth of the main thread. A new rule that looks further must widen `reach`.
- The gap to the car ahead walks `_byX` (cars sorted by `Head.X` once per tick) within
  ±`GapWindow` (45 m), not all of `_cars`. A new car-to-car rule with a radius of at most 40 m can use
  the same window. A larger radius needs a larger `GapWindow`.
- Cars are drawn to `CarDrawn` (600 m; they live to 950 m) through `Unit(body, lamps, CarDrawn)`.
  Trains have no limit: seeing one cross the valley is the point of them.
- Get traffic meshes only from `TrafficMeshBuilder.Car` / `Carriage`. They are cached per look and
  shared, so never change one (set `MaterialOverride` on the instance instead).

## Why
PR #258, `--perflog`, static camera over traffic at Mollendruz, 2 runs each (physics ms p50):

| traffic | before | after |
|---|---|---|
| 35 | 0.76, 0.77 | 0.70, 0.61 |
| 150 | 2.16, 1.93 | 1.57, 1.55 |

## #353: lanes and lights
`--trafficcheck` times the car and train steps itself (`Traffic.TickCost`, from 10 s; no allocation
per tick). Geneva copy, `--traffic 300 --at 2499901,1118599`, 40 s, mean / p50 / p99 µs (cars):
before (e132720, pocket heuristic) 619/569/1257 (56), 655/632/1339 (61), 649/619/1258 (61);
after (lane records, room check) 631/587/1435 (56), 688/654/1542 (60), 634/631/1507 (59),
653/648/1368 (60), and the final build 661/612/1409 (54), 681/626/1736 (58), 673/651/1468 (58)
(one run with a 3.2 ms p99 hitch left out): ~11 µs per car both, the mean within noise, p99 ~+10 %. The approach lookup
walks the route's legs (110 m), the lane, turn and group are chosen once per approach, `RoomPast`
walks `_byX` only on green within 30 m of a line; routing's restriction filter runs at junction
choices, not per tick.

## Same logic, preserved
- Sampling: the samples were only ever read for obstacles inside the skip radius. They are now taken at
  the first such obstacle, so the result is identical. If the radius changes (the #159 branch raises
  300 m to 450 m), the lazy sample follows it with no further edit.
- Gap check: the minimum over the same cars, in any order. The window covers 40 m ahead and 1.6 m
  aside, plus a tick's travel (under 1 m at 33 m/s). During a tick, positions can drift from the sort
  order by that travel, and the 5 m margin covers it.
- Trap: a car moved more than ~2 m within a tick (re-placed mid-step) breaks the window. Re-sort
  `_byX` after such a move.

## Migrating old code / open branches
- `grep -n "foreach (var other in _cars)" src/World/Traffic.cs`: the gap check now walks `_byX`.
  `GiveWay` (#121, from #230) still loops every car (it watches up to 200 m, past the window), and
  only for a car within 40 m of a yield line. Keep its distance filter before `other.Route.At(0)`.
  ponytail: if it shows at traffic 150, walk `_byX` with a 200 m window there too.
- `grep -n "Route.At(4f \* (Behind - k))"`: the sampling must stay inside `if (!sampled)`, right
  after the skip. Branches that edit the skip line (#159 `feat/159-races-in-traffic-2`:
  `300f * 300f` to `450f * 450f`) resolve the conflict by keeping both: their radius, then the block.
- `grep -n "Unit(body, lamps"`: new car kinds pass `CarDrawn`. Callers of `TrafficMeshBuilder.Car`
  must not modify the returned mesh.

## How to check
`--trafficcheck --traffic 150` (cars and average speeds every 5 s), and a `--perflog` run
(`physics_ms` p50/p99 and `gc0` in `frames.csv`), before and after.

## #2062: the cost in CPU time, per mode (Nov 2026)
On a loaded PC the wall clock above is mostly the wait for a core (p99 30-110 ms a tick on the shared D: PC). The probe
also prints `mode cost a tick in CPU time` (`Core.CpuClock`: the thread's cycles, `QueryThreadCycleTime`; the wall clock
off Windows): the car and train steps, the whole tick (spawns and culls in), walkers, riders, trams. `--tickfrom S` times
from S s (a map on leaves builds its graphs in 40-80 s), `--trafficmem` prints the managed heap the graphs and movers hold
(after the RESULT line, by `Forget`). Measured on B4's data (`docs/plans/server-traffic.md` section 2): a car ~30-38 us a
tick (3x the 11 us above: the rules added since), walker 5.5 us, rider 16 us, tram 96 us; graphs 17-22 MB. The
replication prototype beside it: `tools/trafficnetproto.sh` (`Net/TrafficNetProto`, packed 20-21 B a vehicle against
80-87 B through a synchronizer per node).

## #2436: the Vehicle paths debug drawing
Debug menu Vehicle paths (`Traffic.ShowPaths`) rebuilds its lines five times a second (`Traffic.Debug.cs`). Rules:
- Gather into `LineBuffer` (plain arrays, reused) and hand over to the `ArrayMesh` in one call; never an `ImmediateMesh`
  for many lines (two engine calls a vertex).
- A car's way is sampled on a grid fixed along each edge (`WayStep` from the edge's start) and kept on the car
  (`Vehicle.Way`) while it drives the same leg of the same way: only the points it passed are dropped. Each 4 m stretch
  has a key (ends to 5 cm, colour): a stretch another car already drew is left out, so a queue draws its lane once.
- Only the legs within `PathDrawn` (+ `WayLegsPast` for the strips' look ahead) are taken: a planned way is hundreds of legs.
Measure: `--trafficcheck --at 2499901,1118599 --feed --traffic 300 --frame flat --drawpaths` prints the drawing's CPU time a
rebuild. Geneva, ~120 cars, Debug build: 20 ms mean / 40 ms worst before, 8.5 ms after (cars' ways ~3.5 ms, walkers',
riders' and trams' ways ~3 ms, mesh hand-over ~1.4 ms), 96k vertices to 65k (36 % of stretches shared).
