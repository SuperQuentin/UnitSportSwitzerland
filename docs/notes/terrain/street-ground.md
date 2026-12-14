# Street ground: setts, paving, covers and grates (#2276, street life S9)

All in the tile's road mesh and the road shader, built when the tile loads, never per frame.

- **Where old town is** (`StreetGround.OldTownCells`, the stand-in S1's settlement class replaces): the tile cut into 100 m
  cells; a cell is old town when the kerbed (`RoadAttrFlags.Urban`) Minor, Lane and Square ways no wider than 5.5 m
  within 300 m (its 3x3 cells, scaled to nine at a tile's edge) add up to 1500 m or more. Measured on the real tiles: Geneva's
  Vieille-Ville and Carouge 15-19 (hundreds of metres), central Lausanne 15-23, newer districts mostly under 15. Hermance comes
  out just under: the village straddles the tile edge, so the cells there see only half of it. A village keeps asphalt.
- **What a way gets** (`StreetGround.Of`): a Square way (at grade) paving stones; a narrow kerbed street in an old-town cell
  (at its middle point) setts; else asphalt as before. Junction caps the same from their class and centroid. Sidewalk tops
  get paving stones in an old town and on flush paving (`RoadStreetBuilder`: `Side.Paved`, area props by their first vertex).
- **Drawn by** `shaders/body/road.gdshaderinc`, uv2.x styles 10 (paving 0.6 x 0.4 m), 11 (setts 0.2 m), on world axes
  (`pattern_xz`, so also on the earth frame), running bond, a shade per stone, joints faded by `fwidth` before they alias.
- **Covers and grates** (`StreetFittings`): small quads 12 mm over the road, styles 12/13, pulled toward the eye like paint
  (`paint_depth_bias`), discarded once under 6 px. Kerbed streets at grade at least 3 m wide: a cover every 35-55 m in a
  lane (sides by turns, the middle under 5 m), a grate in the gutter of each side with a sidewalk every 18-28 m; nothing within
  4 m of a segment's end. Spacing from a hash of tile and segment index: the same on every build and peer. Counts per km²:
  Geneva 2500_1117 309 covers / 677 grates, Lausanne 2538_1152 272 / 697, Hermance 2507_1128 34 / 86.
- **Not used:** OSM `surface=sett|cobblestone|paving_stones` and `highway=pedestrian` areas. No `surface` tag reaches the
  Swiss tiles (`OsmOverlay.TagKeys`, `RoadSurface` is Paved/Natural/Unknown); they need RoadGen and a tile rebuild (a
  follow-up, `RoadAttrFlags2` has free bits).
- **Check:** model viewer `--modelsonly "street ground"` (old-town lanes, a town street, a square; `--modelslook 0,0,0,12`
  for a close look). Aimed shots: pick a cover or a sett lane's position from the tile with `StreetFittings.Append` /
  `StreetGround.Of` in a scratch console (both run without the engine) and stand a few metres short of it.
