# Tunnels

- **Tunnels**: `kunstbaute` (Tunnel/Unterfuehrung/Galerie) segments keep their surveyed Z
  and get an extruded arch bore (`RoadMeshBuilder.AppendTunnelBore`). `TunnelCarver`
  writes a `.holes` file per affected tile listing terrain quads to omit, so portals are
  open; `TerrainMeshBuilder` skips those quads and writes NaN into the collision map —
  Jolt treats NaN heightfield cells as holes, so tunnels are enterable (verified with
  `--probe`). The bore is extruded 5 m PAST each end of the centreline and capped with a
  headwall (wall with the arch cut out) plus wing walls — carving alone leaves the ground
  mesh with raw edges and the bore floating in the gap, so the wall is what actually joins
  tunnel to terrain. `TunnelCarver` extends its carve by the same 5 m.
  The **sides of the cut are lined by `TerrainMeshBuilder.AppendCutWalls`**, generated from
  the hole mask and the same height grid the surface uses — geometry built from the road
  centreline can never meet a hole quantised to the 2 m lattice, which is why the earlier
  wing walls floated. Both the bore height and the headwall are **clamped to the cover that actually exists**
  (`MinCover` / `TerrainAbove`): `Unterfuehrung` under a rail embankment may have only 3 m
  over it, and a fixed-height bore would stand above the track it passes under.
- **Superseded by #119** (`sidewalks-tunnels-runtime`): the carve is a punch at real mouths only
  (no more carving wherever the ground falls inside the bore's span, which opened whole city
  tunnels as trenches), the bore runs 1 m past the end, no cut walls line the hole, the height comes
  from `RoadTunnels.ClearHeight` (not the raw cover), the ground over a bore is kept above its crown,
  and bores have floor and wall collision.
- **Motorway tubes (#2193)**: motorway, expressway and ramp bores are drawn after ASTRA by `TunnelBoreBuilder`
  (`motorway-tunnels`): walkways, coated walls, lights, niches, exits, signs, portal collar and wing walls.
- **Mouth look (#2515, found on the test region's tunnels)**: (1) the portal blocks (`AppendPortalWall`, `AppendNationalPortal`) carry
  their faces' normals: with Up on the vertical face Godot's shadow normal bias (along the interpolated vertex normal) had nothing to
  push and every portal drew diagonal shadow acne. (2) `OverBore` lifts nothing past the planes square to a tunnel line at its two
  ends: a short first piece (2-5 m, as a portal cut leaves it) let the next piece round its start out through the mouth, and the
  approach's shoulders stood at the crown, a wall across the exit seen from inside. (3) An at-grade end running on into a tunnel is
  carried on (`CarriedOn`, within 25 degrees): no round disc, whose cut slopes scooped a bowl out of the hill round the portal.
  `TunnelMouthBlendTests` holds (2) and (3).
- **A mouth's hole is a straight band (#2563)**: a mouth on a whole metre puts the band's two ends (half a quad out, 1.5 m in) exactly
  on quad centres, and the test region's tubes lean 3 mm per metre off north there (the S-curve's last chord): half of the first row
  was dropped on one side of the axis and half of the last on the other, and at the south mouth a wall of ground stood across half the
  tube. `RoadTunnels.InMouth` reaches `MouthTie` (3 cm) further at both ends, and `TunnelCarver` now calls it, so the design build and
  the real build punch by one rule. Real mouths lie anywhere on the lattice, so few sit on the tie; their `.holes` change at the next
  rebuild. A line further off the lattice still has a stepped band: that is the lattice. `TunnelMouthHoleTests`.
- **Double-track rail bores (#2515)**: a railway line flagged `DoubleTrack` (one line for both tracks: a TLM axis with no partner,
  `railways`) gets a bore as wide as its two tracks need, `RoadFormat.TunnelWidth(class, flags)` = the class's 6.5 m + 2 x the track
  offset (10.9 m standard gauge); before, a 6.5 m bore put the trains' outer sides in its walls. Used by the runtime bore
  (`RoadTunnels.HalfWidth`), the carve and the tunnel-roof cover; tiles built before keep their narrower holes until rebuilt.
