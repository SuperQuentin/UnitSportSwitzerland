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
- **The map's line is the lift's middle** (#3383): `RopewayLine.Lay` puts the way-up cable (`E`, `N`, `At`, `Point`) half of `Side` to the
  right of the map's points, along the corner's bisector at a bend, so the way down lies as far to the left. Measured: 0.0 m median between
  the map's line and the middle of the station buildings at 1,470 ends, and on aerial pictures the line runs through the middle of the
  pylons of cable cars, gondolas and chairlifts alike. Not moved: a lift drawn as its two cables (`TwinGap`) and a goods rope.
  **`Drawn(i)`** is the map's own point: `Key`, `Id` and the match with `ropeways.json.gz` come from it. What asks where a station is
  asks the station plan or `Point`, never the map's end.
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
- **Walk-in cabins** (`LiftCabins`, #2341): a gondola or cable car is never boarded with a key. Within 70 m of the camera (on the
  server, of a player) its carriers are `CabinHost`s, decks as a bus is (`IDeckHost`, key `t:lift_<line id>_<carrier>`): one walks
  in through the open doors, stands or moves about, and walks out at either end, up or down.
  - Every peer has the cabin where the clock puts it, and a rider replicates in its frame (`DeckOn`): nothing else is sent.
  - `CabinShape` is the one description of the room, the door and the bench: the drawn cabin (`CabinModel`), its solid walls
    and the platform's gap all come from it. A gondola's door is on its right; a cable car's on the outside of its own track,
    or both between the two where `RopewayLine.Island` says there is no room outside (Betten Dorf, beside the railway).
    Where the middle is blocked too, `RopewayLine.Only` is the one cabin people can reach: the other's `Doors` stay shut.
  - Farther off, the carriers are the MultiMesh's as before; `RopewayLayer` leaves out those that are cabins.
  - A closed lift does not stop while somebody is in a cabin, and one that stands runs again when somebody is shut in
    (`LiftDesk.Tick`, `RopewayService.InCabins`): nobody asks before walking in, so `EmptyBy` alone would strand them.
  - Panes in the Realistic styles are the cars' `real_car_glass` (`from_seat` 0.8): the plain glass's mirror pass turned them milky.
  - **Asking whether somebody rides a lift**: `FootPlayer.LiftLine` is for chairs and drag lifts. In a cabin it is 0 and `DeckOn`
    says it: `CabinHost.Parse(deck)` gives the line and the carrier (`StoryRides` does, for the cable car's announcements at Betten).
  - A cabin's floor passes at the station's floor (`Rail`): without a platform there it hangs metres above the ground, so
    the cabins need the stations. The fun course's gondola (`FunCourse.GondolaFoot`) has level ground at both ends instead.
  - Not yet: sitting on the benches; walking in with skis on the feet.
- **Riding** (`FootPlayer.Lift.cs`), on foot, skis or a snowboard. Chairs and drag lifts pick one up (next section).
  From then on `Carrier` follows the carrier on the clock: on the chair, or pulled along the snow.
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
  - **Two at one mark**: whoever walks there by itself asks for a place whose mark nobody stands on (`FreeMark`); a rider standing on the
    line with a place given is held on that place's mark (`StandOnMark`), the stick takes over. Without it the second one pushed the
    first 0.6 m off the line, solid against solid, and no bar ever took them (`tools/liftnetcheck.sh drag` found it).
  - **A closed building at an end** (`RopewayLine.Closed(top)`, until its hall is in, #3459): the walk to the line goes through its wall
    (the body is carried, its collision off), and giving up inside puts one back where one asked. At the top the rider is taken to the
    nearest spot outside (`LiftBoarding.WayOut`, `UnderRoof`: a ray from above, buildings are solid from outside only), the stick waits until then.
    Nobody gets within the usual 8 m of a wheel in a large building, so interact also works right beside its wall (`LiftBehindWall`: 3 m from the wall,
    25 m from the wheel), never at a door or a vehicle. 103 of the 361 chairlifts have such a bottom end, 47 such a top one.
    `tools/liftboardshots.sh closed` asks, gives up inside, rides, and gets out at the top.
  - A closed lift keeps its gates shut and picks nobody up; whoever waits is let go.
- **Magic carpets** (#3383, R9; `LiftCarpet` pure, `MagicCarpets` the belts, `FootPlayer.Carpet.cs`): 22 in the data, 37 to 290 m long.
  - Whoever stands on the belt is carried up, on foot, skis or a board, with no key and no place asked for; off to a side at any time, and at
    the top pushed on over 3 m of snow, slower and slower, so that nobody is left in the way. The body is moved along its floor each step;
    nothing is sent but where it is. Skis standing on the belt (under 3 m/s) feel no slope, or they slid back down.
  - `RopewayKind.Carpet` is **not in `RopewayService.Near`** but in `CarpetsNear`: everybody who asks `Near` expects stations, carriers and
    places. It lies on the map's line (no `Side`), runs day and night, and has no `/lift`, sound or people yet.
  - The belt: heights every metre in five lanes, never under the ground, across small hollows (`Lay`), only the corners it needs
    (`Corners`), a slope to the snow on both sides so that its edge trips nobody. Built once, laid again when the ground under it changes;
    its ribs are instances. The server has it solid within 80 m of its bots.
  - Sizes: makers give 0.6 to 1.2 m wide belts and 0.6 to 0.7 m/s, up to 1.2
    ([Sunkid](https://www.sunkidworld.com/fileadmin/userdaten/docs/kataloge-en/Sunkid_ZT_V22_en-fr_web.pdf),
    [MND](https://mnd.com/en/solution/mnd-ropeways-carpet)); ours is 1 m and 0.7 m/s, or by the map's minutes where they can be true (one says 220).
- **Bubbles** (R9; 105 of 361 chairlifts): `LiftBoarding.Bubble`, by the lift's own time: open in both stations, shut on the way up and down,
  with nobody aboard too (the seats stay dry, as [US4784065](https://patents.google.com/patent/US4784065) has it), never while the safety bar
  moves. The mesh turns about the riders' hips, 1.13 m round: under the cross-beam, over the heads, back behind the backrests.
  Drawn with the bars (`LiftBoardingLayer`, within 500 m of the line). Heated seats (11): dark red pads.
- **Combined lifts** (7) are still gondolas. What is known for building them: Sunnegga-Blauherd has 27 chairs and 27 cabins, 57.25 m apart, the
  cabins boarded in the turn and the chairs in the line's axis through gates
  ([report](https://www.remontees-mecaniques.net/bdd/reportage-1050.html)); Gumen alternates, cabins alone in bad weather
  ([skiresort.info](https://skiresort.info/ski-resort/braunwald/ski-lifts/l93954)); others usually have more chairs than cabins.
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
    - The whole of Switzerland's is **built in** (`KnownLifts`, `src/World/Ropeways/ropeways.json.gz`, #3383): the map's own file
      (`--layers pistes`) only adds lifts it lacks (abroad, a fixture's). How it is made: `tools/aerial-ropeways`.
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
  - **The own rider moves every drawn frame** (`PlaceOwnOnLift`), as the carriers do: by the physics step alone it trailed its seat by up to a tick.
  - **Heights go through the origin** (`LiftPose`): a rider's is the drawn cable's `ToWorld(...).Y` less the hang, never the map's altitude. In the
    earth frame the two part by d²/2R (8 cm at 1 km): riders sat over their seats. `liftnetcheck` measures riders against the drawn chair.
  - **Feet on the lift**: the footrest is built to the boots (`ChairliftRest`); skis or the board are the rider's own (`SnowRig.Gear`), lying on it, the
    helmet on. The poles are not drawn: both hands are on the bar or the stem.
  - **Hands**: a seated or pulled rider (`LiftSeated`) draws and uses no held item; it is back as soon as the rider is off, whatever took them off.
- **A drag lift's rider** (`DrawDragRider`, `HumanMeshBuilder.DragLift.cs`): a figure of its own too, the bar behind the thighs (0.72 m), the near
  hand closed round the stem, which leans 30 degrees forward under the pull. On skis or a board the knees are bent and the feet stay on the snow, turned to
  its slope; on foot it walks, its steps told by the way made. The arm is solved to the stem (`StemArm`); the two riders of a T-bar hold it at
  two heights (`HandGrip.StemLow`, `StemHigh`), or their fists would meet. `--gripcheck "drag lift"` measures both.
  - `DragLiftMeshes`: a stiff piece (T, a bar to one side for one, a tow's handle), a rope, and a T-bar's bow and spring box at the cable, posed by
    `RopewayLayer.PoseDrag`: let down where one is taken, wound in high everywhere else.
  - **Photos it follows** (Wikimedia Commons, looked at only): "Winterberg - Kappe-2943" (from close: stem and rope one line, leaning 35 to 40 degrees, the
    bar behind), "Esqui" (riders under their boxes, wound-in bars between them), "T-bar lift to the glacier" (two riders, the bow and the box).
- **Operation (#3383, R7)**: who decides whether a lift runs.
  - **`LiftDesk`** (pure, `LiftOperationTests`), one per lift on the deciding peer: a player's order, the hours and the
    wind go in, a `LiftRun` comes out. What wins:

    | | |
    |---|---|
    | closed by hand | closed until a hand opens it, whatever the hour (forgotten when the server restarts) |
    | opened by hand while the hours or a storm close it | open until they would close it anew |
    | out of hours, or a storm | closed; both off by default |
    | strong wind, or slowed by hand | half speed |
    | stopped by hand | 30 s, then whatever it should do by then |

  - Closing empties the lift first. One first seen by any player when it is closed already stands still, cable cars at their stations.
  - **Rules** (`LiftRules`): `--lift-hours`, `--lift-weather`, `--lift-control admins`; Settings > World for solo and hosted
    games; `/lift hours|weather|control` live. Judged every 2 s, only for the lifts round players.
  - **Hours**: ski lifts 08:30-16:30, gondolas to 17:00, cable cars 06:30-22:30 (`LiftTimes`, from general knowledge).
  - **Wind**: `DayWeather.GustAt(hour, altitude)`, part of the daily weather, at the lift's top station. Chairs close at
    61 km/h, gondolas 68, drag lifts 79, cable cars 83; slow from 75 % of it; open again under 88 %, so a gust round the limit
    does not open and close it. The gliders' wind (`AirLift.WindOf`) is another, gentler one: not joined yet.
  - **Control cabin** (`LiftControls`, `LiftPanel`): standing in `LiftStationPlan.Booth`, interact opens the panel. The server
    checks who asks and that they are within 60 m of a station.
  - **Long names** (`LiftNames`): a board takes one line or two of at most 44 letters. A line joined from sections has all their names (up to 121 letters): then its first and last place, also in prompts and on the panel.
  - **Gates and boards** (`LiftBoards`, `LiftBoardMeshes`): at the plan's places and heights (`plan.Height`, again when the terrain under them changes), in the station's material (`LiftSurface`), drawn by each peer for itself; at a closed hall one more hangs over the first door (`DoorBoard`), and inside only those that have room; a gate has no
    collision, since it opens for everybody.
  - **Sounds** (`LiftSounds`, `LiftCues`): the drive in the two nearest stations, sheaves at pylons, doors, the bell. A cue is a
    moment of a carrier's round trip, so it follows the lift's own time. A pylon is a survey point of the cable, at least 15 m
    from its ends.
  - `tools/liftruncheck.sh` (net tier): C closes the lift from the cabin while W rides it, W still arrives, L joins late. `tools/liftrunshots.sh ["Gondola;Cable car"]`: pictures of gates, boards and panel at the fun course's chairlift or at lifts of the Ski area, in one run.
- **People (#3383, R8)**: who waits, rides and works there. Nothing is sent: every peer works it out from the lift's own clock.
  - `LiftPeopleCrowd` (engine-free, `LiftPeopleCrowdTests`) decides who sits on which chair, and from that who waits at a moment: the
    queue is the people of the chairs still to come. How many follows the busiest hour of the chair's ride, not the hour it left: a slow
    lift's 8 minutes are 8 game hours, and it is to be full all along at 10:00 as at 15:00. So slow lifts queue before dawn and arrive after dark.
  - A lift that was stopped must not change who left before the stop: `LiftCourse.History` keeps its runs of the last 30 minutes,
    24 at most, and a joiner gets them all. Before the oldest kept run full speed is assumed; past the bound the hour of somebody
    already aboard is a little off (tested), the same on every peer.
  - `LiftPeople` draws them within 110 m: the nearest few skinned (`FigureM`), the others still meshes in batches, capped by quality.
    Only those who may be drawn are placed (`_reach`), and a figure is posed only when its pose changes: each frame to 10 m, every
    second to 20 m, every third beyond. `tools/liftrunshots.sh` measures it (HEADLESS=1 too), takes the pictures and films the queue.
    Riders to 260 m, on their chairs as players are placed. Skiers where the game has a snowed slope at the lift, walkers elsewhere, nobody at a drag lift without snow. Nobody appears or
    goes in view within 55 m. They step aside for a player and are not solid. No street walkers in the settings: no lift people.
  - Not yet: cabin lifts have only their attendant (no queue, nobody of the crowd in a cabin), and a chairlift with a closed end (`LiftHall`, 89 of 361
    real ones) has no crowd at all: its way in goes 45 m straight back, through the walls. Its seats are all the players'.
  - `LiftPeopleCrowd.Attendant` picks where the attendant stands: out of the carriers' way, 1.5 m from where people get on or off, inside a hall; tested at every real station.
  - Everybody keeps their lane of the queue (`Lane`, the lanes in turn) and only goes straight on (`A_queue_moves_straight_on`).
  - **One way, four parts**, no gap between them (`From_the_queue_to_the_way_off_nobody_is_snatched_or_vanishes`): `Queue` (incl. through the
    gates to the marks), `Aboard`, `Leaving` (down the way off and 50 m on, by real seconds: they go on when the lift stops).
  - **Players first**: the server never gives a player a place the crowd has on that trip (`RopewayService.CrowdOn` into
    `LiftSeats.Claim`); two places of a chair for four or more are always free; smaller chairs, bars and platters they fill, and every other one is wholly free, so two friends can share a T-bar. So nobody
    has to get up. Should two peers disagree about the hour, the player is drawn and the figure is not.
  - Their weight on a bar or a stem: `LiftPeople.Mark` tells `LiftBoardingLayer` (bars) and `RopewayLayer` (drag lifts) which carriers are ridden.
  - `LiftPeopleLooks` are the looks, `HumanMeshBuilder.Skier` the pose with skis and poles, `SkiGearMeshes` the gear;
    in the viewer: `--modelsonly "Lift - "`. Their ski helmet, goggles and cap are `HumanPalette.SkiHelmet`, `Goggles` and `Cap`, not
    garments. Walkers' tops keep clear of every skin colour. An attendant stands by each booth door, not outside the hours.
  - Checks: `tools/liftrunshots.sh "T-bar lift;Gondola"` (pictures of the queue, the riders and the way off in the Ski area), `--liftpeople` has them without
    traffic, `--no-liftpeople` leaves them out.
- **Stations, pylons, cables** (`LiftWorks`, #3383 R3): near an eye (1,200 m; a server: 200 m round its bots, solids only) each line gets
  its two stations, a pylon at each bend of the map's cable and its hanging cables, one piece a frame, once the terrain is loaded.
  - **Built off the main thread**: one worker thread (`BuildScheduler`) works out the parts, the meshes and the cables, up to four pieces
    under way. It may not ask the terrain: `LiftGround` notes each height it lacks, the main thread answers, the station is worked out again
    until it asks nothing, so it is the one built on the true terrain (tested). The main thread makes nodes and shapes (shape owners, not a
    node each) in small steps, at most 1.5 ms a frame, and puts one piece a frame in place; what it replaces stands until then. An origin shift
    or a line let go drops what is under way. Before, a station took one frame of up to 57 to 85 ms.
  - `--no-liftworks` leaves them out; `--no-liftworks blink` shows them every other half second (a frame's cost with and without, in one
    `--perflog`) and prints `[liftworks]`: this script's own time a frame, and the frames it built in.
  - **One plan** (`LiftStationPlan.Of(line, top)`): platform, berths, gates, queue, exit slope, booth, boards. `LiftStationPlace.Frame`
    puts it in the world. Whatever stands or happens at a station takes its place from there.
  - **On a slope** (`LiftWalk`, `plan.Walks(ground)`): only the boarding and unloading part is level. The queue and the ways out lie on the
    ground where it is within 0.3 m, else go down a deck of at most 12 % (an exit on skis 20 %), then steps. A deck is walled down into the
    ground metre by metre, with a railing over a drop of more than 0.5 m; over 8 m there is no way at all, only the railing. A drag lift stands on the
    snow as it lies (`plan.Graded`). **What stands in a queue or on a way takes its height from `plan.Height(walks, spot, frame.Terrain(ground))`**,
    never from the platform's.
  - **Where the queue goes** (`RopewayLine.Turn`, `Long`, `Served`) is the data's: beside a neighbour's walls or a steep place it leaves to the
    side (`tools/aerial-ropeways`).
  - **Parts, then mesh**: `LiftStationParts` and `LiftPylon` give lists of `LiftPart` (pure, `LiftPartsTests`: nothing stands where a
    carrier passes); `LiftMesh` makes the mesh and the bodies. Every vertex carries its `LiftSurface` in CUSTOM0.x and UVs in metres,
    for the Realistic styles; material roles `Ropeway` and `RopewayCable`.
    U runs along the grain on timber, cladding, belts, grating and worn steel, and every face starts at its own corner. The drive's cover is a
    `LiftShape.Hood` above and below its band: edges rounded by 24 cm in 3 steps, panels of about 2.4 m with a joint, panes 4 cm in.
    Glass is a mesh of its own: see-through (`StyleKit.Glass`) to 260 m, opaque further off.
  - **Photos the open station follows** (Wikimedia Commons, looked at only): "00 0497 Bergbahnen Engelberg-Trübsee-Titlis -
    Gletscher-Sessellift Ice Flyer" (the cover from the side, winter), "Pontresina-Chairlift Languard-Talstation-03" (under it: wheel,
    pipes, columns), "Chairlift Savognin, valley station" and "mountain station" (a closed hall with a ribbed gable, for R6),
    "Desembragablede6" (the glazed end over the wheel, one pillar, winter), "Gondelbahn Kulm Arosa Talstation" (inside: the tyres
    round the turn, the rail and its brackets), "Laritg, valley station" (a drag lift: lattice frame, wood hut), "Luftseilbahn
    Seebodenalp (1)" (a cable car's platform: concrete edge, railings, open side).
  - **Cables** (`ropeway_cable.gdshader`): strips turned to the eye, never thinner than 1.3 px, paler instead.
  - **Far**: the tiles' baked cable and pylons (`RoadMeshBuilder.AppendCableway`, road style 14) are discarded nearer than the global
    `world_lifts_near`, which `LiftWorks` sets; 0 (no lifts in this world) always draws them. The Mobile renderer's shaders
    discard nothing: there both are drawn.
  - **The data's own building** at an open station goes as its leaf is read (`LiftLeaves`), if no longer than 34 m: a restaurant the
    lift is built onto stays.
  - A ropeway for goods (`RopewayLine.Goods`: a rope tow OSM does not know) has cables and pylons, no carriers and no stations.
- **Closed stations are halls (#3383, R6)**: `RopewayInfo.Hall0/1` (the building's outer faces from the end, up the line) and `Doors0/1`.
  - `LiftHall` is the hall as data: faces, floor, ceiling, openings (window, door, the carriers' mouth), lamps, frames. `LiftPart.Room`
    says floor, wall or ceiling. A shader that lights rooms from a table reads these; there are no lamp nodes.
  - `LiftHallParts` builds it, one design a kind of lift, round the open station's own drive or portal. `LiftHall.Needs` is the least a
    building must hold; an end without room for one goes open. No end may be a closed building without a hall: nobody could get in or out.
  - `LiftLeaves.Dress(leaf, hall)`: the ground inside and 3 m round it is cut to just under the floor, then rises 0.7 m a metre to its own
    height; the map's building goes if 55 % of its faces are in halls (all lifts' together: Betten Dorf and Bettmeralp are shared by two), else it is cut along the hall's walls and over its roof (`Outside`),
    and the rest gets no door. A door inside a large building has a **passage** through it (`LiftDoor.Passage`, m; the third number of each door).
  - **Way in**: before each door the ground may rise only 0.3 m a metre, over the door's width and 1.2 m each side (`LiftLeaves.Most`, `Rise`), up to 45 m
    out: a hall sunk into a slope gets a cut way to its door. The data stage first moves the door to where the ground is level.
  - **What stays of the building before a hall**: its own wall up to 1 m before a hall's wall goes (`LiftLeaves.Skin`); where the building goes on before the
    carriers' way out they get a lined way through it (`RopewayInfo.Ahead0/1`, `LiftHall.Ahead`: bays as high as the cable there).
  - **A covered path through a station** (a TLM tunnel up to 4 m wide, Bettmeralp) ends at its two mouths (`LiftLeaves.Roads`): its tube would cross the hall
    and lie bare where the ground is cut. `RoadTile.With` keeps every segment's index.
  - **Trees**: at both ends of every lift, open stations too, none within the carriers' room over 30 m of line, nor on the way to the doors
    and to where travellers land (`LiftLeaves.Clear`; the crown is counted). Nothing clears trees farther along a lift.
  - The room is a mesh of its own ("Inside"), its material chosen in `LiftWorks.Inside` alone; `LiftFinish` says what each face is made of.
  - `LiftHall.Leads` is the walk search the data stage picks doors with: round the cabin, the queue's rails and the portal's columns
    (`LiftStationPlan.Portal`), so what else stands on the floor must be told to it.
  - **Small cable cars** (`RopewayLine.Small`, 15 people or fewer, or `RopewayInfo.Small` where the size is not known): tracks 4.5 m apart
    (6 m with the platform between them), a cabin 2.0 by 2.6 m.
  - `LiftHallTests` walks from every door to every carrier, the control cabin and out again, in the smallest hall too.
    With the data written, the same walk goes through every real hall.
- **Small cable cars** (`RopewayLine.Small`: 15 people or fewer, more than half of the known ones): a cabin 2.0 by 2.6 m, tracks from 4.5 m
  apart. `CabinShape.Of` has the size for the model and the deck, `RopewayLayer.SmallCableCarScale` for the far ones.
- **To look at any type without the real map (#3435)**: the test world "Ski area" (`--world fixture --chunks fixture:lifts`,
  `Terrain/Fixture/FixtureLifts`): every type of lift side by side on one snow slope, five of them with a closed hall round
  the bottom station, a chairlift with a walled building over both ends that stays closed. A new type gets a row there: `FixtureLiftsTests` fails until every type Switzerland has is in it.
- **Checks**: `tools/cabinnetcheck.sh` (net tier, no terrain data, #2341): on the fun course's gondola two players walk into the same
  moving cabin with no key, ride up, walk out and ride another down; each must stay aboard and see the other at its place in it. With a name
  from the "Ski area" (`tools/cabinnetcheck.sh "Small cable car, one cabin"`) they ride that lift: a cable car is waited for at its platform.
  - `--ride skis,150 --at 2583512,1105282 --lift` (a 314 m T-bar near Verbier): boarded at
  once, up 51 m in 104 s, set down on skis, RESULT ok. On the chairlift
  (`--at 2584724,1105182`, 1390 m, about 5 min) the ride and camera are shown by `--midshot`.
  - `tools/liftnetcheck.sh` (net tier, no terrain data, #1609): server plus A and B on the fun fixture
    course's chairlift (`FunCourse.ChairX`, up the snow hill's west edge; placed by course metres, so flat and earth
    alike). B interacts before the gates, A steps onto the line and presses nothing; each checks the other's copy: the
    same chair, another seat, in place by the clock (0.5 m), sitting, set down past the top; on the way B stops the lift, then closes it.
    `tools/liftnetcheck.sh drag`: the same on the T-bar, one on each side of a bar. `belt`: the ski area's magic carpet, one on foot,
    one on skis; `tools/liftboardshots.sh belt` its pictures, walking on and off it too. `--liftnet SOLO`
    (offline, windowed, `--skis`, `--drag`) takes a picture at each stage, then tries a closed lift.
    `CHUNKS=<real tiles>` runs it at the
    Verbier chairlift instead (`LIFT_AT`, default 2584726,1105180; the D: region lacks those tiles).
