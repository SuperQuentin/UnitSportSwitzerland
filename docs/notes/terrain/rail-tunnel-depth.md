# Railway tunnels run deep enough for their tube (#3090)

A survey's track in a tunnel lies as little as 3 m under the ground and the tube drawn round it is 4.8 m high, so it stood out as a long
mound (2 km in Geneva's region; `OverBore` lifts the ground over road tunnels only, and lifting it here would bury a car park).

`RailTunnelDepth` lowers the track instead, as a leaf's roads are read (`LeafStore.DressRoads`, set in `EarthLeaves`): the drawn rails, the
traffic's graph, stations, signals and masts all read those roads, on the server and on every client. No map is rebuilt.

- **What a place needs**: the tube's height and 0.5 m of ground over it. More than 7 m is no shallow tunnel but a cutting or a hole in the data.
- **How it eases in**: a point goes down by the most that any place within 350 m needs, less 2 % of the distance to it *in the open* (not along the
  track), and by no more than 2 % of the distance to the nearest mouth. Because only distances count, each leaf works it out alone from its 3 x 3
  neighbours and comes to the same height at its edge (at most 7 mm apart over 3,825 joints), and tracks beside each other go down together. No whole
  tunnel has to be loaded.
- **A mouth** is a tunnel's end that meets a track outside. An end that meets nothing (a gap in the data) is none.
- **A platform** goes down as a whole, as deep as the deepest place along it, with the track beside it; two that share a track agree. One at a mouth keeps its height.
- What is within 5 m of a tunnel's track and at its height (1 m under to 1.5 m over) goes down with it, and a contact wire up to 9 m over it; a street and its signs over it stay.
  Counted at Geneva and Zurich: 60 signals, 13 stations, 46 switches and 235 platform points by a tunnel's track, none more than 6 cm apart from it after.

Tube over the ground, before and after (each track counts, every 2 m, the ground without the roads' blend):

| region | tube | out before | out after |
|---|---|---|---|
| Geneva to Lausanne | 53,560 m | 2,902 m | 656 m |
| round Zurich airport | 16,272 m | 146 m | 31 m |
| London, Ontario | 295 m | 88 m | 88 m (one short tunnel, mouths only) |

What is left stands at the mouths. Around Geneva four stretches have 402 of the 656 m (each track counts): there the survey itself has the track on the
ground, not under it (156 m at Cully's side of the lake, 108, 82 and 56 m), so it is a gallery and no depth hides it. The rest is some 250 m over about 110
mouths, 2 to 25 m each: the portals. The steepest piece went from 7.9 % to 9.9 %, on lines that were that steep before.
Cost, files warm: 51 ms for a leaf with a tunnel or a platform near one (median of 132 in Geneva's region), 223 ms at most, 25 and 98 ms at Zurich, on the thread that reads
it. Most of it is reading the neighbours' roads, up to 24 of them for the first leaf of a place and few after.

Tests: `RailTunnelDepthTests`.
