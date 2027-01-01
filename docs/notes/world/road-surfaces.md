# The road as drawn (`RoadSurfaces`, #3280)

What of a tile's or leaf's roads nothing may stand on. Ask it before anything is placed at run time near a street.

- `new RoadSurfaces(roads, islands: true, bridges: false)`: once per tile or leaf, on its worker. Reading is thread-safe.
  Tens of milliseconds on a dense Geneva leaf, so keep it and share it; never per frame.
- **`RoadSurfaces.Of(roads)` is the one to use** (#3357): the tile's shared instance with the default islands and bridges, built on first use, kept
  while the `RoadTile` lives. Two callers share it only with the same `RoadTile` object; a leaf's stand-in and its chunk source
  (`StandInChunkSource`) hand out the same one.
- `Touches(roads, x, z, radius)`: for what is parked or set down: `OnRoad` at the middle and eight points round it, and by their width the
  footpaths, tracks, rails and bridges the index leaves out (a deck's height over the ground is not known here, so nothing is parked under one).
- **Small margins only:** the index answers from the point's own 20 m cell, and a junction core counts to 1.5 m past its edge at most.
- `OnRoad(x, z, margin)`: on a car carriageway or junction core, or within `margin` metres of one. Transitions by their strips,
  kerbs where they were shifted to: it reads RoadGen's own `TileRewriter.CarriagewayIndex`. The plain `Width` of a segment
  knows none of these (`KerbSlots.OnCarriageway`).
- `OnCrosswalk(x, z, margin)`: on a crosswalk's box, yellow or white bars; margins up to 2 m (`CrosswalkReach`).
- `islands: false` counts raised islands and corners as road (a cow's view, not a prop's). `bridges: true` counts a deck for what
  is under it. Tunnels never count.
- Frame: the tile's own, x east, z south; on an earth leaf its stand-in's.
- A leaf holds its own roads only: a road just past its edge is the next leaf's. Keep 2 m off the edge, or ask both.

Tests: `RoadSurfacesTests` (tier 0).
