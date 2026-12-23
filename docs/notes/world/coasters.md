# Coasters (#2585, epic #2583)

- **What**: Blue Fire (Europa-Park, Mack launch coaster) in the fun world, west of the avenue and north of the boulevard:
  two five-car trains of 20 seats, 0-100 km/h in about 2.5 s, a 38 m top, the loop, two corkscrews and the heartline roll.
- **The layout is the rider's chest line, not the rails** (heartlining): `CoasterTrack` reads the heartline and its bank from a
  table, the rails hang `Heart` (1.15 m) under it. So a roll turns the rider about the chest.
- **Where the shape is from**: the plan is the real one, from OpenStreetMap (`tools/coasters/blue_fire_plan.csv`, © OpenStreetMap
  contributors, ODbL). The heights are not mapped: `tools/coasters/solve_blue_fire.py` solves them from the published top, loop,
  length and largest force, with the force changing as slowly as it can at the train's real speed. **Every height but the top and
  the loop is a reconstruction**. The NoLimits recreations found were encrypted or had no licence and were not used.
- **Bank**: along the force felt, so the lateral is small: under 0.25 g nearly everywhere, up to 0.4 g for a moment in the end rows
  at the first crest, the second corkscrew and the roll (a rigid train cannot suit every row where the track turns that fast).
  Another model may declare more: a wild mouse wants flat corners.
- **Physics** (`CoasterRun`): one lap simulated once at load: gravity summed over every car, rolling friction on the wheels' real
  load, air drag, the launch, brakes and tyres of `CoasterZone`. How many ride does not change it.
- **On the clock, nothing sent** (`CoasterTimetable`): both trains follow that lap on `ClockSync.SimNow`; every peer and the server
  have them at the same place. `CoasterRide` is the node: client with the drawing, server without.
- **Riding** (`FootPlayer.Coaster`): on the platform, E / pad interact / a VR grip takes the nearest free seat while the bars are open
  (shut 4 s before the departure), and gets out at the next stop; staying in goes round again. Between, interact does nothing.
  Only `CoasterSeat` (train and seat, protocol 112) is replicated. The rider's figure is a child of its car, holding the lap bar
  (`GripId.LapBar`, `HumanMeshBuilder.PoseLapBar`), so it never lags the train. Two who take one seat at once: the lower name
  keeps it, the other moves over.
- **Views**: first person rolls with the car, the look free round it; third person follows on the track's own frame. In VR the seat
  carries the head, with the vehicles' stronger vignette.
- **Supports** (`CoasterSupports`) are placed by rule and kept out of the riders' reach all round the track (unit test).
- **Checks**: `CoasterTests` (length, heights, forces, clearances, supports, station), `--coastercheck` (alone, on foot; with a
  window it saves the views), `tools/coasternetcheck.sh` (two riders). `CoasterRide.Shift` moves the clock on, checks only.
- **Known gap**: a moving train has no collider: someone who climbs onto the track is not hit.
- **Another coaster**: a layout table, a train spec and its zones, as `BlueFire`. `CoasterSounds` still reads Blue Fire's zones.
