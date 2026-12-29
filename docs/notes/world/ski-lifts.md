# Ski lifts: riding the real ropeway lines (#912)

- **Lines** (`World/Ropeways`):
  - `RopewayService.Load` takes the road tiles' aerial segments (`RoadFormat.IsAerial`) in blocks
    of 4×4 tiles, with a 2-tile margin. `RopewayJoin.Join` chains the per-tile pieces whose ends
    meet within 0.5 m into whole lines, bottom station first (by altitude). Lines under 30 m (seam
    scraps) are dropped.
  - Kind: Cableway → Gondola (TLM does not tell a gondola from an aerial tramway), Chairlift →
    Chair, SkiLift → TBar, RopeTow → RopeTow.
  - `Key` is the bottom station's LV95 rounded to a metre, the same on every peer.
  - The service runs on clients and on the server (`Systems.Lifts`, "lifts").
  - A block loads when it is first asked for, so the first answer is empty. A client's camera asks all the time; on the server
    `KeepReady` does, each second round who is on foot or on skis. Without it the first `/lift` or seat of a lift was refused.
  - Some gondolas are drawn by TLM as two parallel cables, so they show as two lines (follow-up).
- **Carriers** (`RopewayMotion`, pure; `RopewayTests`, `LiftMotionTests`): all make the same round trip, an equal time
  apart. Every peer draws the same carrier in the same place; nothing is sent.

  | Kind | On the line (m/s) | In the station (m/s) | Spacing on the line (m) | Hang below the cable (m) |
  |---|---|---|---|---|
  | Gondola | 5 | 0.3, doors open | 45 | 3.2 |
  | Chair, detachable | 4.5 | 1 | 22 | 2.3 |
  | Chair, fixed grip | 2.3 | 2.3 | 22 | 2.3 |
  | Cable car | 8 | stands 25 s, doors open | two cabins | 4.5 |
  | T-bar | 3 | 3 | 14 | the rod is stretched to the snow |
  | Rope tow | 2 | 2 | 8 | - |
- **One round trip** (`LiftProfile`, #3383) is a list of stretches of constant speed or acceleration, so the place at a time
  and the time at a place (`TimeAt`) are both exact. A loop is measured in metres round: up the line, round the top bull
  wheel (half a circle past the end), down the return side, round the bottom one.
  - Carriers bunch up where they are slow. The station speed is raised where two would touch (`CarrierRoom` over the interval).
  - Makers and regulators: cabins boarded at under 0.3 m/s (Poma), chairs at 0.8 to 1.2 (STRMTG), lines up to 6 (Leitner).
  - A chair is a fixed grip when OSM says so, or when its ride time gives 3 m/s or less.
  - `Side`, between the two ways, is wide enough for carriers to pass: a chair is 0.6 m a seat wide, so 2.5 m made chairs of
    five seats and more go through each other.
  - Heights: `RopewayLine.Rail(s)`, not the cable's `At(s).Alt`. A gondola or chair passes the platform level and bends to the
    cable over the next 20 m; on the cable's slope a cabin climbed 3 m along its platform on a steep line.
  - `RopewayMotion.NextAt(line, q, time)` says which carrier reaches a place next and when (gates); `Doors`, how far a cabin's are open.
- **A lift's own time** (`LiftRun`, `RopewayService.TimeOf(line)`, #3383): the shared clock, unless the server slowed, stopped or
  closed it (`RopewayService.Do`). **Ask the motion with `TimeOf`, never with `ClockSync.SimNow`.**
  - A change is one record sent once, dated 1 s ahead, with a 4 s ramp; who joins gets those in force.
  - Closing: boarding ends, the riders arrive (`EmptyBy`; a cable car stops at its stations), then it stops. A stopped lift starts
    again after 30 s.
  - `/lift` tells how the one you stand at runs; admins `open`, `close`, `stop`, `slow`.
- **Drawn** (`RopewayLayer`): lines within 3 km, one MultiMesh per part per line, posed every
  frame within 1.2 km and every tenth beyond. Models: `RopewayMeshBuilder`, model viewer
  "World / Ropeways".
  - **Gotcha 1, the floating origin**: it moves every node under the world by each shift, and the
    carriers are written in world space from LV95, so the layer is pinned at the origin each frame.
  - **Gotcha 2, culling**: a MultiMesh's culling box is stale once its instances move, so each line
    gets a `CustomAabb` round itself, redone on a shift. Without both the carriers were drawn
    kilometres away, or culled.
- **Riding** (`FootPlayer.Lift.cs`), on foot, skis or a snowboard. A cabin is boarded with interact within 8 m of its bottom
  station (`RopewayMotion.Next`), the body waiting on the station spot. Chairs and drag lifts pick one up (next section).
  From then on `Carrier` follows the carrier on the clock: on the chair, on the cabin's floor (hidden inside), or pulled
  along the snow.
  - A drag lift is let go of with interact again; there is no getting off a chair half way.
  - **Camera**: `Carried()` returned before anything else ran, so the chase camera stood still.
    On a lift it is updated, and on a chair or in a cabin it sits higher and further back
    (`LiftCamera`): at a skier's chase height the cable was right in front of it.
- **Getting on and off a chair or a drag lift** (#3383, R5; carries up only):
  - **Where**: `LiftLoading.Of(line)`, which reads the stations' plans (`LiftStationPlan`): one boards from the right, through
    gates in a row along the line, the farthest seat's foremost, so nobody walks across anybody or the next chair's way.
  - **Rules**: `LiftBoarding`, pure, by the lift's own time, so the same on every peer (`LiftBoardingTests`): gates, marks, the
    safety bar, the pull up to speed.
  - **No key** (`FootPlayer.LiftBoarding.cs`): whoever stands on the loading line under 4 m/s is taken by the next carrier, on
    the free place nearest to them. The place is asked for 3 s ahead (`RopewayService.AskSeat`) and given by the server
    (`LiftSeats`): two riders never share one, and a full chair leaves the rest for the next.
  - **Interact** (E, pad Y, a VR grip) goes there by itself: to the nearest gate nobody waits at, through it once a place is given, to the line.
    Interact again gives that up. Past the gate already, it goes straight on.
  - **Gates** open when the previous chair has its riders (0.1 m past the loading line) and shut when somebody setting off for
    the farthest seat at 2.2 m/s would come too late. Shut ones are solid, but never shut on somebody standing in them.
  - **Carpet**: where the plan has one, at half the chair's speed; it moves whoever stands on it.
  - **Taken**: the body settles from where it stood (`Settled`) while the chair pulls it up to speed (`Behind`): no jerk.
  - **Bar** (`LiftBoardingLayer`, only on a chair with a rider): down 5 s after loading, up 7 s before the unloading line. The rider's
    fists are on two upright handles, the coaster's lap bar grip (`HumanMeshBuilder.PoseChairlift`, `--gripcheck`).
  - **Off**: stood up at the unloading line and taken past the bull wheel; the stick takes over at once.
  - A closed lift keeps its gates shut and picks nobody up; whoever waits is let go.
- **Network**: which lift, carrier and place (`LiftLine`, `LiftCarrier`, `LiftSeat`); every peer works out the rest.
- **Bots**: `TryLift` on the server body (its own simulator) is the same call. No brain uses lifts
  yet (`bot-capability-map`).
- **Part 2 (#915)**:
  - **Line properties**: each line carries its own `Speed`, `Spacing`, `Hang`, `Side` (return-side
    offset), `Seats` and `Name`: the kind's defaults, then OSM.
  - **OSM** (`ropeways.json`, written by `--pistes` with the slopes, ODbL; `AssetKind.Ropeways`,
    synced once like the landings; the service rebuilds its blocks when it arrives). Each TLM line is
    matched to the OSM way whose two ends lie within 60 m of its own:
    - `cable_car` becomes `CableCar`;
    - speed = length / `aerialway:duration` (clamped 0.8-12 m/s), a cable car's with its speeding up and braking;
    - a chair with `aerialway:detachable=no` runs at 2.3 m/s;
    - `aerialway:occupancy` gives the seats (a chair as wide as them);
    - the name goes in the prompts (`RopewayService.Called`).
    - Western Valais: 552 aerialways, 216 with a duration.
    - A map without the file (it comes with the slopes, `--layers pistes`): the main story's four lifts at Betten and
      Bettmeralp are built in (`KnownLifts`, #2659), and are added when the map's own file lacks them.
  - **Cable cars**: `RopewayMotion.Carrier` gives two cabins on their own tracks (the second one
    `Side` m to the left), mirrored: one goes up while the other comes down, with a `Dwell` of 25 s at
    each station. `Next` and `UntilDeparture` count to a cabin leaving the bottom.
  - **Twins**: TLM draws some gondolas as their two cables. `MergeTwins` keeps one line when both
    ends of two same-kind lines lie within 40 m, the gap becoming its `Side`, unless they match two
    different OSM lifts (Médran 2 and Médran 4 run side by side above Verbier).
  - **Riders on every peer**: `FootPlayer.LiftLine` (the line's `Id`, its key folded to an int, never
    0) and `LiftCarrier` are replicated (and in `Movie/ActorIo`). Every peer places the rider with
    `LiftPose`: on its way up, on the carrier; otherwise on the station spot it waits at or just
    reached. A remote copy is moved there after interpolation (`PlaceRemoteOnLift`).
  - **Seated**: on a chair `UpdateLiftSeat` draws a seated `SkinnedFigure`, skis on its feet when on skis, at
    its own seat on the bench (`LiftSeat`), and hides the walking figure. In a cabin the figure is hidden.
  - **Stations**: `RopewayMeshBuilder.Station`, an open shed at each end (posts outside both tracks,
    a roof, the bull-wheel housing), placed again on an origin shift. No collision. Where
    swissBUILDINGS3D has the real station (Médran) the shed sits inside it.
- **Checks**: `--ride skis,150 --at 2583512,1105282 --lift` (a 314 m T-bar near Verbier): boarded at
  once, up 51 m in 104 s, set down on skis, RESULT ok. On the chairlift
  (`--at 2584724,1105182`, 1390 m, about 5 min) the ride and camera are shown by `--midshot`.
  - `tools/liftnetcheck.sh` (net tier, no terrain data, #1609): server plus A and B on the fun fixture
    course's chairlift (`FunCourse.ChairX`, up the snow hill's west edge; placed by course metres, so flat and earth
    alike). B interacts before the gates, A steps onto the line and presses nothing; each checks the other's copy: the
    same chair, another seat, in place by the clock (0.5 m), sitting, set down past the top; on the way B stops the lift, then closes it. `--liftnet SOLO`
    (offline, windowed, `--skis`, `--drag`) takes a picture at each stage, then tries a closed lift.
    `CHUNKS=<real tiles>` runs it at the
    Verbier chairlift instead (`LIFT_AT`, default 2584726,1105180; the D: region lacks those tiles).
