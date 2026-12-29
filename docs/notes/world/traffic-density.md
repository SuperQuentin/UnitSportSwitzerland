# Traffic density by place, and towns (#2717)

How many cars a client's traffic keeps, and how a town keeps them round the player with none appearing or
vanishing in view. Code: `src/World/Traffic.Density.cs`, `Traffic.Sight.cs`, `StreetSight.cs`, `Traffic.CarCount.cs`.

## The share

- `PlaceShare = clamp(sqrt(roadKm / (1.2 * discs)), 0.5, PlaceMax 2.5)` times the setting's car count: the road
  within the drawn range (each piece counted once over the union of the players' discs, so players close together
  do not add up) against 1.2 km a disc. Measured factors: Carouge, Servette, Lausanne 2.5; Ovronnaz 1.46; Hermance 0.99.
- A place with a factor of `TownFactor` 2 or more is a **town**. Everything below applies only there; a village keeps
  the old rules (spawn past `CarSpawnMin`, the far ones dropped when over the want).

## A town

- **Where cars start.** 40 m pieces weighted by `CarWeight` x length, 1 within `TownNear` 150 m of a focus and
  (150 / d)^2 past it (at least 0.08), nothing past `TownReach` 380 m (spawning out to 640 m and thinning past 380 m
  was a churn of several cars a second). A spot must be **hidden** from every focus: `StreetSight` marks 6 m cells of
  street space from the road and walk graphs; a line of sight is blocked once it leaves street space (houses).
  `PieceSpot` retries up to 6 spots. Refill comes in bursts of `(want - count) / 6`, 1-8 every 0.25 s.
- **Thinning** (`CullTown`): only once the count is `TownOver` 1.15 over the want; the farthest hidden cars first,
  down to the want; never one younger than `TownMinAge` 30 s, nor one within `TownKeepToward` 200 m heading to a focus.
- **Stuck** town cars (over 20 s) go only once hidden: one taken in view after 90 s was a car vanishing before the
  player's eyes.
- **Homing** (`NextRoad`): past `TownNear`, each way out of a junction weighs up to 1 + `HomingPull` 3 times more the
  more it leads toward the nearest focus (its far end past a junction path, `FarEnd`).
- **Street pull**: at a junction on a focus's own street (`StreetLine`, within 20 m of the line, 400 m ahead or behind),
  the ways along that street weigh 1 + `StreetPull` 6.
- Tried and taken out: spawn spots near the player's street weighted x4 (it brought cars circling the block);
  a 300 m spawn band (no less churn, fewer cars near).

## Measuring: `--carcount`

Every 10 s: cars within 100/150/300 m, **on the street** (the longest road within 20 m of the view, its line +-150 m,
12 m off, driving along it, both ways; median over the last 2 min), the town's thinned/appeared/vanished counts and
the longest spawn step. Every minute: removals by reason (range, stuck, too many), looks with more than 5 cars
standing within 150 m **with no red ahead** (a queue at a red is right in a town), cars past the player a third time
within 120 s (circling). Once at 170 s a `[traffic-dump]` plan: roads within 200 m, the street line, every car within
150 m with its speed and wait flags (plotted from above by a small PIL script).

Runs: `E:/UnitSportSwitzerland/scratch/2674/s42still2.sh` / `s42hold.sh` style, a still view 200 s, `--date 2027-07-15
--time 11 --occasion none`, several launches in one guard hold.

## The cost

88 cars in a town cost no more a frame than main's 35 once two things were cut (`--carcount` prints the split every 10 s
as `[traffic-cost]`: a tick's steering, bodies put down, drawn car, culls, sight rays, Godot's monitors, the worst tick):

- **Far cars stepped every few ticks** (`StepCars`): past `ThinStepFrom` 190 m from every focus (the speck level of
  `CarLevels`) a car is stepped at most every `ThinStepMost` 0.05 s with the ticks' time together (every 3rd tick on a
  client, every 2nd sim step on the server). Most of a town's cars are out there (76 of 88 at Servette); at 60 Hz their
  steering was 1.6-1.9 ms a tick against main's 0.4-0.6, and a slower frame runs more physics ticks (3.5 against 2.4),
  so it fed itself. After: 0.45-0.85 ms. `ThinFarSteps` turns it off.
- **The street line** (`StreetLine` walks every point of every edge) is looked for again only once a focus moved 5 m
  or the graph changed (`RefreshStreets`, the measure's `MeasuredStreet`).

Not the cost: draw calls (+30-55 a frame), physics bodies (none active), sight rays (0 a tick once spawned). The
frame time on this PC swings 10-20 ms between launches with other work running: compare the per-tick split, not one
launch's frame.

## Where it stands

See PR #2719 for the numbers. What is missing is in its follow-up issue: Lausanne's on-street median while the town
fills (1-3 over the first two minutes, 5-6 after), more contacts in dense queues (20-30 logged against main's 0-6),
a gridlock with no flag at Servette's north-west junction, two cars circling a block at Servette and Lausanne, and the
trams' 190-370 m jump at a whole minute (main too).
