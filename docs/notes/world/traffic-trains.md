# Traffic and trains

- **Traffic and trains** (`World/Traffic`, `World/LaneGraph`): local and cosmetic per client (not
  replicated), but solid — every unit is an `AnimatableBody3D` box. A `LaneGraph` of drivable roads
  (5×5 km) and railway (7×7 km) is rebuilt off-thread whenever the view enters a new tile, endpoints
  snapped to 0.5 m so tile seams join. **Divided carriageways get a direction from where their
  partner lies** (right-hand traffic: the other carriageway is on your left); TLM records none, and
  ~70% find a partner. v3 tiles store it (`RoadAttributes.OneWay`, decided at build time, 97.5%);
  the runtime inference only runs for divided edges with no stored direction (v1/v2). On a
  one-way edge a car drives the rightmost lane (`LaneEdge.RightLane`, from the stored width and
  lanes, #117); `--trafficcheck` also fails if any car is on an edge against its direction, and
  the `[traffic]` line ends with a one-way fingerprint to compare two peers. A `Route` grows legs at junctions and trims behind: a car is one unit on it,
  a train a locomotive + carriages at fixed offsets, which keeps a train on one line through points
  (trains only take legs that carry straight on). Cars keep right on undivided roads, slow for
  bends (3 m/s² lateral, `Terrain.Format.TurnSpeed`, the same the lights are timed for, #979) and for the car or player ahead. Density: Settings → Time of day (`TrafficCars`,
  35, ~half at night; `Trains`); `--traffic N`. Check: `<godot> --path . -- --trafficcheck[,out.png]
  [--time h]` — 40 s over the nearest motorway, chases a car then a train, fails if nothing moved.
- **Trains on their own track (#2063)**: a tile with `RATR` draws each track as its own segment (no `DoubleTrack`, so no
  `TrackOffset`: a train runs on the rail), and `LaneEdge.Running` (left-hand running) sets which way a spawned train goes;
  without it either way, as before (the coin is drawn either way, so pinned film seeds keep their stream).
  Check: `--trafficcheck --at E,N --tracks [--seconds N]` (`TrafficProbe.Tracks`): a train on the rail at the point (another
  whenever none is within 600 m); every frame each unit's plan distance to the nearest track the renderer draws from the same
  edges, and each lead unit on a running line beside exactly one parallel track run the other way 2.5-6.5 m off counted on
  the left (that track on its right) or the right (#2191: a station track, a siding or a track run the same way, a turnout
  joining the line, tells nothing); fails past 5 cm or on any lead on the right. A lead on the right is logged once per train
  and edge with how it got there (`Traffic.TrainWhy`: spawn kind, legs with their running); `--dumprails <csv> [--within m]`
  writes the rail edges (LV95 points, running, flags) for a plot. `--points` (#2063 phase 4): also fails unless trains went through
  recorded switches (`SwitchMoves`) and every arrival matched a leg (`SwitchUnmatched` 0). Lausanne: 32 moves, 0 unmatched.
- **Switches (#2063 phase 4)**: at a node with an `RNOD` record a train takes only the switch's legal moves (`LaneGraph.SwitchSite`):
  trunk to straight or diverging and back, a diamond's straight pairs, a slip's far side; legs matched by their chord 20 m out.
  The rule is `LaneGraph.LegalMoves` (the trains' `NextTrack` and the blocks' walk share it).
- **Signals and blocks (#2063 phase 6, `Traffic.Signals`, `LaneGraph.RailSignals`)**: the rail graph places each `RSIG` signal on
  the nearest rail edge within 1 m (`RailSignalSite`: edge, arc, the way its trains run) and walks a block from each over every
  legal branch to the next signal of its direction (`RailBlock`, 6 km at most). A train looks 700 m ahead for a signal facing it;
  it passes only when its own route from the signal to the next one (3 km at most) is held by no other train (units and
  reservations, by stretches of edges whichever way a train runs, so a single track's two directions exclude each other), and
  then reserves it, from its own head on (the stretch up to the signal stays held: replaced by the new block alone, it let a
  train the other way clear onto a station track ahead of it, head-on). Otherwise it brakes (0.6 m/s2) to stand 20 m short; every 6 s standing it chooses its way beyond the signal
  again (another station track), and after 180 s it leaves the world (two trains facing each other on a single track). Signal
  or none, a train stands 30 m behind another train's units on its way (`TrainAhead`: a track signalled only the other way, an
  older tile). On signalled rails a train starts 60 m short of a signal facing its track's running (never in mid-block, never
  wrong line), else on unsignalled track; never on an edge another holds. Route choice (`NextTrainTrack`): at a facing switch
  a running line run its way, a station track (no direction) half the time, a line run the other way only when nothing else
  leads on; a station track only if some legal way on from it over station tracks reaches a line run the train's way, a buffer
  stop or the data's edge within 1.5 km or 512 edges (`LaneGraph.KeepsToLine`, three-way: keeps / not known / wrong; the
  ways shown to keep win over those not known, which win over the wrong ones). A spawned train's route is grown backwards
  over legal moves until the whole consist stands on track (`TrainBackFill`; its rear units were bunched at the spawn edge's
  start, bogies off a curve).
- **Running made consistent (#2191, `LaneGraph.JudgeRunning`, after the signals)**: the build's per-line running left a few
  pieces between switches where a train run its way had only a line run the other way ahead (a "forced conflict": every legal
  way on, over station tracks, `KeepsToLine` -1; 8 in Lausanne). Each is resolved by turning the side whose line-track
  partner (a track with a direction, 2.5-6.5 m to one side only) clearly lies on the wrong side, else by taking the direction
  off the shorter piece (a crossover or merge, then used only where it leads on to a line run its way); edges with an
  open-line block signal keep theirs. Then any edge its partner clearly contradicts is turned where that makes no conflict
  anywhere. `--runningfix off` lists without changing; the probe prints the changes and the conflicts left. Lausanne 600 s:
  none 18 (703 m), turned 2 (160 m), 0 conflicts left, 0 leads on the right (was 249 of 11,339). The build tool
  (`RailTracks`) now picks an axis's partner side by nearer-neighbour votes (an inner track of four pairs with the nearer). A train's sideways offset is its head edge's (`RoadFormat.TrackOffset`): from an older tile's doubled axis onto a
  rewritten tile's own track it runs on the rail. Aspects twice a second: stop while any train holds a block's tracks
  (`Traffic.SignalStop`, `Rail.RailNetwork.AspectOf`). `Rail.RailNetwork`: the `ITrackNetwork` seam (`LaneGraphTracks`) plus
  switches, stations, platforms, signals, blocks and aspects (`Traffic.RailNet`, `RailNetwork.Current`), what #71 and #76 route
  on. Check: `--trafficcheck --at E,N --tracks --signals [--trains N] [--within M]` (`TrafficProbe.Signals`): pairs of trains on
  one signalled edge with no signal between them (fails on any, printing where and how each runs), held at red, moved on,
  cleared, past at danger, gave up, spawns refused; `--within` (default 1,500 m) keeps the tracks' bars to a scratch region's
  rewritten part (its seam with older tiles' doubled axes is not this check's).
- **Junction ends joined** (`LaneGraph.JoinTrimmedEnds`, #85): the road generator trims roads back from
  their junction polygon, so ends at a junction do not share a key; unjoined, every such junction was a
  dead end and cars turned round on the spot mid-junction. Ends nothing else meets, ≤ 18 m apart and
  pointing at each other, get a straight connector edge (`LaneEdge.Connector`; Mollendruz tile: 400 dead ends → 36).
  `Degree`/`Leaving` also look in the 8 neighbouring snap cells (two ends 0.1 m apart can round apart).
- **The rail graph is railways alone** (#2251): `LaneGraph.Build` stops after the switches, platforms, rail signals and running
  for any kind but cars. The lights, junction paths, yields and approaches below are the cars'. Before, the rail graph, read over the
  wide 7 × 7 km square, took every car junction path there: 31,854 "rail" edges round London for 712 rail segments.
  `--trafficcheck --tracks` fails on a rail-graph edge that is not a railway.
- **Approaches** (#353, `LaneApproach`, records `LANE` in `road-format-v3`, built in `turn-lanes`):
  `LaneGraph.Build` ties every `LANE` record (and, in an older tile, every signalised `SGNL`
  approach, as one lane with all its movements) to the edge end nearest its stop point, within
  15 m, driven into the junction along the arm (`LaneEdge.ApproachAtEnd/AtStart`, with the stop
  line's distance before that end; the nearest record wins an end). `Traffic.Approach` looks up to
  110 m ahead along the route's legs. Once per approach a car takes its next turn (`WayPast` /
  `TurnOf`: 15 m into the road it takes, past a junction connector; at lights as the plan names
  it, else through within 45 deg), the lane whose arrows show it (`LaneFor`, fewest other moves)
  and the group for it (a pocket's arrow, else the main head). **Lanes**: it moves from its usual
  line onto the original lane's centre over the 15 m before the furthest lane starts, then rides
  the lane its own branches from (`Parent`: the next car lane beside it that starts further back)
  until its own opens, then moves over its taper (a pocket appearing at once beside a closing
  hatch: over 12 m, from 3.6 m before it opens); `Vehicle.Lane` follows at max(1.2, 0.35 x speed)
  m/s and goes back to its usual line past the junction. Pockets at junctions without lights
  (#123) are driven too. **Routing** (`NextRoad`) drops a turn the approach bans (OSM
  restrictions) unless nothing else is left.
- **Traffic lights** (#353, plans `traffic-signals`): the group is read on `ClockSync.ServerNow`,
  so every peer's traffic stops for the same red. Red or red+yellow: stop 0.5 m short of the
  lane's line (a pocket behind a bike box: 4 m further back); yellow: stop if it can at 3 m/s²,
  else clear it (`ClearingAmber`, kept while it turns red); a car that first sees a red it cannot
  stop for at 6 m/s² (just spawned or turned in) clears it too. The yield bits are ignored on a
  signalised approach (`GiveWay`). On green a left turn from a shared lane waits at the line while
  a car on the opposite approach is moving within 40 m of its line (`Oncoming`), and **a queue
  does not block the junction**: within 30 m of the line, a car that can still stop at 4 m/s²
  waits while a car stands (< 2 m/s, its way) within 7 m of the point 6 m into the road it takes
  (`RoomPast`, on the `_byX` window). Racers ignore lights (`traffic-and-races`).
- **`--trafficcheck --at E,N`**: the camera stays over the point (45 m up, 15 m south), the
  traffic lives around it; `--dense` adds a car within 300 m of it 4 times a second (up to the
  asked count), `--seconds N` runs longer. At the end: the tick cost (`perf-traffic-tick`) and,
  per approach (the 15 nearest, then any with a pocket left, a wait or a red run): stopped at red,
  entered on red (cleared yellow apart), on green (crossed without lights), lefts from the pocket,
  permissive lefts that waited, waits for room, and per lane the cars and their offset at the
  line; then totals. Fails on a red run. Final runs (logs `test_output/final/`), Geneva copy
  (D:, `traffic-signals`), `--traffic 300`, **no red run in any**:
  - `--at 2499901,1118599` (OSM lights), four 40 s runs: 13-17 stops at red, 2-3 yellows cleared,
    14 crossings each; `--dense`, three runs: 31-41 stops, 8-10 yellows cleared, 0-2 waits for room.
  - inferred lights at 2499883,1116759, two dense runs: 12 and 21 stops at red.
  - `--at 2499641,1118692` (lights, L|T|R pocket approach), dense 150 s: 108 stops, 5 lefts from a
    pocket, 1 permissive wait, 3 waits for room; through cars cross the line at +5.0 m (their lane +5.0).
  - #123 pockets without lights, dense 120 s: Geneva 2499916,1118335, 5 lefts from pockets,
    through cars in their lane (worst lag 0.00 m); Valais 2584437,1110600: 15 through cars in
    their lane, none turned left there. The probe gives crossings from the original lane's
    centre (`LaneCentre`), like the lanes; a car's `Lane` counts from its usual line
    (`KeepRight`), 0.8 m right of that centre where a bike lane narrows the lane.
  Screenshots from above (windowed `--trafficcheck,<png>`): cars queued at the red of the
  Geneva junction and in the through lane past the pocket.
- **Queue capture** (windowed `--trafficcheck,<png> --at E,N`, from 15 s): it picks the car
  group (main head or pocket arrow) of a signalised approach within 120 m whose light is red,
  turns green in 3-6 s (`SignalPlan.State` on `ClockSync.ServerNow`, as the cars read it) and has
  the most cars standing (at least 3), looks straight down on that arm (50 m up, 22 m back from
  the line) and saves `<png>_1_red` 2.5 s before the green, then `_2_green2s`, `_3_green4s`,
  `_4_green6s`, logging per shot the aspect, cars standing and crossings since. **`--feed`**
  (capture only, not the game's traffic): the car cap is `--traffic` past the settings' 150 for
  that run, and every 0.4 s a car is spawned 40-250 m before the line of one of the signalised
  approaches within 60 m, in turn, routed through it (`Traffic.SpawnInto`, back over the junctions
  upstream; `LaneGraph.Entering`). Without it, queues of 3 rarely form within 150 s (15-25 cars at
  red over 603 approaches). Run (`test_output/353/`, Geneva copy, `--traffic 300 --dense --feed
  --seconds 60`): at 2499901,1118599 a queue of 3 at the line, then the lead van over it at +2 s
  and the lane moving; also at 2499641,1118692.
- **Waiting at a red is not being stuck** (found by the capture): a car standing 20 s at a red was
  culled as stuck (it vanished from the line, 9 in a fed 60 s run); `Stuck` no longer counts while
  `AtRed`, and a car held by the lights does not turn round behind a standing queue (`Stale`).
  A wait on green (for room, for a gap) still counts: the way out of a gridlock.
- **Two clients, same lights** (`tools/signalnetcheck.sh`, tier 2): traffic is local, the shared
  part is the plan and the server clock (the lamps' `State`, #350). `--signalnetcheck [E,N]`
  (`World/SignalNetProbe`) on the server and two clients logs every group's aspect each 0.5 s of
  `ClockSync.ServerNow`, the wall clock beside it; the script compares per instant and measures
  each client's clock error. Flat fixture, a crossroads plan built in code (`tools/test.sh net`,
  31 s): 40 instants over 5 aspect changes, all identical on the three peers, skew 1.1 ms.
  `CHUNKS=<Geneva copy> JUNCTION=2499901,1118599` (the real record, 16 groups): 40 instants over
  4 changes, identical, skew 3.1 ms.
- Around a race the cars behave like drivers who see it coming: `traffic-and-races`.
- **Junction paths** (#818 phase 5, `junction-planner`): where a tile has `JPTH`, cars drive each junction core on its paths
  (`LaneEdge.Path`) instead of `JoinTrimmedEnds`' straight connector: lane chosen from the path, a 40 m lead-in onto its lane where
  no `LANE` record steers, the line handed over at both ends (`Traffic.HandOver`). `--trafficcheck` prints paths taken and the
  sideways steps onto them.
- **Transition lanes** (#818 phase 5d): an edge built from a transition's piece keeps its `TRNS` record (`LaneEdge.Transition`).
  On it a car follows one strip (`Vehicle.Strip`, the strip id stable along the arm): the one at the mouth nearest the path
  ahead's first lane, carried back over the transition's pieces (`StripAt`), or after a path the one its exit lane lies in. Its
  line is the strip's centre at its station (`LaneAt`); a lane opening or closing under 2.5 m takes it between it and the lane
  it branches from or merges into, so a pocket opening never jumps. Overrides the `LANE` taper rule and the 40 m lead-in there.
  Between two pieces of a street the car's line is rebased (the pieces' usual lines differ), and a spawned car starts on its
  lane (`Vehicle.Placed`). Test region, `--dense --feed` 60 s at J1, J2, J7, the town T, the staggered pairs: no step over 1 m
  onto a path (the largest 0.49 m; 15 over 1 m at the town T before), no red run.
- **Following, no cars on one spot** (#854, the user saw "double cars" and cars through queues): a car looks 70 m ahead
  (`FollowLook`; 40 was under the 37 m it takes to stop from 75 km/h) and never asks for more than 4 m/s² of braking (the gap
  rule alone did); a car closer than 1 m ahead still counts (skipped, the pair drove as one or through the queue), on one spot
  the lower `Habit` waits; it sees the queue on the lane it heads for (`Vehicle.LaneAim`, the lane at the line before it eases
  over), not only its current line, and holds a lane change while a car is alongside on that side; no spawn within 30 m of a
  car (`SpawnClear`); the line is where its front stops (`CarFront` 2.5 m). `--trafficcheck` prints **cars on one spot**
  (pairs within 1 m, most in a tick): J1 `--dense --feed` 90 s from 106 to 0. The probe's fed cars start 120 m+ out (out of
  the camera's view), its extra cars too (`ProbeSpawnMin`).
- **Cars steer, never slide** (#854, the user): a car's rear follows the trail of its front (`Vehicle.Trail`, a ring of the
  front's points every 0.25 m; the rear goes by the route only until the trail is a car long, after a spawn, a turn round or
  a jump over 3 m), so a lane change, a pull over or a road widening turns the body. Sideways moves only while it rolls (lane
  0.35 m per metre travelled, pull scaled to 3 m/s: a standing car slid over before). From one road piece to the next it keeps
  its place (`HandOver`, was only where a transition steers): it jumped over where a road widens.
- **Fed cars where there is room** (`SpawnInto`): six spots tried; refused only within 8 m of a car or with one coming up behind
  within 30 m, and it starts no faster than it can brake from for one ahead (the 30 m round any car let few in): J10 fed 36 ->
  130 cars in 90 s, 30 -> 42 within 80 m. `--feed-rate N` cars a second (2.5); the probe prints the average within 80 m.
- **Lights past a short piece** (#971, J2): where a short road piece (under 12 m, `PathGap`: J2's 4 m over the crosswalk)
  lies between an approach's end and its path, a car looks past it for the path ahead (its move, lane and group: 12 of 40 cars
  at J2 waited for one group and drove another, left turns on the through green), `RoomPast` measures across it, and
  `GiveWay` leaves the yield on it to the lights (a car past its line on green gave way to the cross road's cars at their red,
  for good: the south and north heads stood on the zebra). **Amber**: a car clears it only if it reaches its line before the
  red with 0.5 s to spare at the speed it will have (the bend's ahead if lower), else it stops if it can; one clearing goes on
  only while it still cannot stop hard (it was kept until its next green: 15 of 28 crossed on red at J2, now 0). The probe
  prints the crossings on red while clearing.
- **`--feed-turns L,T,R`** (#854, demos): weights for the fed cars' moves (`1,2,3`: a sixth left, a third straight, half
  right); each draws one and takes a path with it at its junction (`Vehicle.Wants`); the probe prints the moves taken.
- **Queues start car by car** (#1046, the user watching the timing trails: a queue moved off as one train of cars): a
  standing car (under 0.5 m/s, `StartSpeed`) that is let go (its green, the car ahead moving off) starts its driver's
  `Reaction` + 0.25 s later (0.75-1.25 s, `Vehicle.Starting`), so the start-up wave runs back along the queue. The lights'
  conflict times assume the first car entering at its arm's limit from its line (`ConflictTimes`): a later start is on the
  safe side. `--trafficcheck` prints the **queue discharge headways** (between two cars that stood at red crossing their
  lane's line on green, by place in the queue: 2nd, 3rd, 4th, 5th and later; over 6 s apart is a new queue).
- **Permissive turns wait at the conflict point** (#1046): at load each car junction path at a lit junction gets its
  `JunctionPathInfo.Yields` (`World/ConflictPoints`, unit-tested in `ConflictPointsTests`): where the path first meets a
  movement it gives way to by `SignalPlan.Conflicts`' rules (a shared lane's left to oncoming cars not turning left, a shared
  lane's turn across a bike way or into a crossing), from the other cars' `JPTH` paths, the riders' `JPTH` paths and the
  walkers' `CPAR` lines (a zebra 3 m deep); `At`/`Out` along the path (the car's body, 1 m, in the other's band), `Enter`
  along the other car's path. On green the turning car drives in to 1 m short of the first point a mover is coming to and
  waits there (`GapWait`): a car on its way onto that path reaching where its body enters this lane within 4.5 s
  (`AcceptGap`), or in it; a player or racer at the conflict or closing on it (#1033's walkers and riders join in `Coming`).
  It never stands in an earlier band it has not passed (it waits short of that one), goes once the gap comes, and past its
  line it clears on amber or red. As many as fit: one still before its line goes in only if it would stand fully past it
  behind those waiting (`GapHeld` otherwise, at the line). A wait inside is not stuck (it vanished there). Where the path has
  no points (an older tile without `JPTH`), the old rule holds: a left from a shared lane waits at the line (`Oncoming`).
  A car on the movement it gives way to counts only if its light lets it in (green, or an amber it clears) or it can no longer
  stop short of the path: lefts first waited a whole green for oncoming cars 90 m out, on their way to their red.
  Debug menu, Green paths: a white bar across each lit path where a waiting car's front stops. `--trafficcheck` prints the
  cars that stood in a junction for a gap, the longest wait, those that left on amber or red, and the paths with points;
  windowed with a picture, `<png>_5_gap` frames one standing (its light not red yet) from above with the paths drawn.
  `--lights` keeps the Green paths view on through the run, for a clip: `tools/record-clip.sh permissive-left-j7 30 60
  --trafficcheck --lights --cam-height 25 --chunks <region> --at 2917500,1322500 --generated off --traffic 300 --dense --feed
  --feed-turns 2,1,1 --seconds 95`.
  Measured (signal test region, J7 `--at 2917500,1322500 --traffic 300 --dense --feed --feed-turns 2,1,1 --seconds 120`,
  same feed before and after): headways 2nd/3rd/4th/5th+ 1.4/1.2/1.2/0.8 s -> 2.4/2.1/1.7/1.2 s; 6 cars stood in the
  junction for an oncoming car (longest 9 s), no red run. The front car moves at 0.75-1.25 s and then accelerates at the
  usual 2.2 m/s² (3-4 m by 2.5 s after the green).
- **Walkers, riders, trams** (#1058): the modes plug into this traffic through a shared base (#1060): their own graphs, box
  movers, and the crossers list that `Coming` and the cars' following read: `traffic-modes`.
- **Cars stacked in one lane, lanes in a standing queue, the merge probe** (#1172):
  - **Following what lies on its way further on**: a car counted one ahead only within 2 m of its line *now* (or of its lane at
    the line). One easing onto the through lane (a pocket not open yet rides it, a transition's strip leads onto it) or on a bend or
    junction path saw the standing queue 12 m short at 40-60 km/h and stopped on its last car (the `--trafficcheck` overlap:
    J1 40 s, J3b 120 s, J5a 222 s, J5b 57 s, J8 204 s). Now also a car on its route's line at that distance, anywhere across it from
    where it drives now to the lane it will be in there, 2 m either side (`OnLineAhead`, `LineAhead`: a path's line, the strip at
    that station on this piece or one ahead, else the approach lane; its lane lags the one it wants, so it may be anywhere between). Side by side (only one yields, #1134) only with middles within 2 m along (`SideBySide`): a car 2-4 m ahead
    merging in, or on a joining junction path, was ignored and driven onto. After: 0 s at all five.
  - **Lane changes planned to the queue's tail** (`tailAhead`): `LaneChoice.Aim` gets the distance to the nearest car standing or
    crawling ahead (less 7.5 m) when nearer than the line, so the spaced changes hurry to end before the tail: a car moves over only
    while it rolls, and one that reached the tail first kept its lane.
  - **Its lane where the road already has it** (`HasLane`): J13's `LANE` record has its four lanes only over the last 24 m, the
    artery four lanes all along; beyond the record every car rode its usual line (the west queue at its longest: L 0, T 5, T 9, TR
    20). A car whose lane at the line is a lane of the road where it drives now goes straight to it.
  - **A generator's room where the car will be**: `RoomFor` measured from the road's centre; on the 4+4 artery the lanes are 7-10 m
    off it, so cars started 4 m behind a queue standing at the generator (#1137's cars "dropped 24 m past the artery generators").
    Now from the car's usual line (its habit drawn first). #1195: and from where its lane puts it at once (`StartLine`: `Approach`'s
    lane part and `FollowTransition` read through a car with no body; a car is `Placed` on its approach lane or a transition's strip
    on its first step, up to 4 m off its usual line). The generator between J21 and J22 starts cars 9 m into a transition: the J21
    queue in strip 4 stood 6.5 m beside the usual line, past `RoomFor`'s 6 m, so a car started at 60 km/h 22 m behind its last car and
    stood on it (the J21 rider run `--mover rider --ride-turns 5,1,1 --seconds 330 --dense` failed in most runs, from 57 s). The probe
    fails on any generated car that starts too fast to stop behind one on its way (`HotStarts`, `[traffic] a car started too fast`).
  - **The box rule by lane** (`RoomPast`): on an exit whose next approach has lanes side by side, a car on it counts against the
    entering car's room only where its lane (`Lateral` at its distance from that line) lies within 2 m of the lane the entering car
    will take there (its path's, else `LaneFor` its turn). A car in the other lane (the J5a/J5b strip's L beside its TR) took 7.5 m
    of the one lane, so the strip read full at half its cars. An exit leg with no such line ahead holds a queue per lane its way:
    its room is its length times its lanes (#2381: the parclo's 2+2 street read full at half its cars and held the left lane on
    green).
  - **`--trafficcheck --at E,N --merge`** (`TrafficProbe.Merge`, `Traffic.SpawnMergePair`): no other traffic (a world's endpoints
    off); at the nearest lit approach with two car lanes side by side where one shows a move the other does not, two cars start side
    by side (up to 60 m before the line, 8 m/s), both taking that move, so one merges into the other's lane. Passes when both are past
    the line within a cycle + 30 s and their bodies never overlapped (middles under 4.4 m along and 1.8 m across). J13 (`--at
    2917470,1321500`, its north approach L | T): both past in 48 s (a red on the way), closest 1.38 of a body.
  - The probe logs a car's first contact with one ahead going its way (`[traffic] contact at`, both cars' lanes, strips, turns; at
    most 40), and per lit approach with lanes the queue's split by lane at its longest (`longest N standing (by lane L 3 | T 5 ...)`).
- **Two cars meeting on a narrow road pass, moved over** (#1180, the user: "have the two oncoming cars slow down a lot and shift a
  bit out of the road to pass each other (doesn't need much)"): on a two-way carriageway under 4.4 m (`TwoCarsWide`, #1134) a car
  with one coming the other way within 45 m (`NarrowPass.Look`; a rider or walker in the road counts too, `MeetCrossers`) brakes
  gently to a crawl, 15 km/h with room to spare down to 8 km/h with none (`NarrowPass.Crawl`), and moves over to its right edge,
  its side up to 0.8 m past the tarmac (verge or kerb, `Overhang`), until the bodies are 0.5 m apart (`NarrowPass.Centre`: a car
  standing at a red keeps its line, the one passing it goes further over alone, 1.4 m right of the middle on a 4 m road); back to
  its line once the other's tail is 6 m past. #1134's one-at-a-time hold (`NarrowAhead`) stays only under 3 m (`MinWidth`). A
  rider or walker standing or coming the other way on the far side of a car's body is passed, not followed (`FollowCrossers`: on
  J8's north road a rider between two oncoming cars held all three for good). Not handled: a wall or building at the edge (no
  data there). Tier 0 `NarrowPassTests`; `--trafficcheck` counts the passes and logs the first 20 (`narrow pass (#1180)`).
  Measured, signal test region 400 s: J8 gridlocked from ~250 s before (cars arrived 95 of 194, east queue at its shortest per
  cycle 0 0 0 6 31, FAILED), after 223 of 257, every queue at 0 at its shortest each cycle, ok; J3b 91 arrived with the east
  queue 0 6 28 28 in the run with only the cars squeezing, after 246 of 308, every queue clearing, ok.
