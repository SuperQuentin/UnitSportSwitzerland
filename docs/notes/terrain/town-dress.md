# Town dress: facade relief on town blocks by era (#2459, street life S21)

Builds on the shader relief every building has (`facade-relief`, #683: recessed windows, sills, string courses, plinth).

A town block's era decides its dress (`TownBlocks.DressOf(year, kind, place)` → `FacadeDress`): in a town class
(`TownBlocks.Town`: old town, city centre, city residential) a building of flats, shops, offices, a public building,
a house or a block of unknown use (`Other`, #2385) is

- **Historic** before 1920 (`TownBlocks.HistoricBefore`), or of no known year in an old town: moulded window surrounds
  with a keystone, a broad string course over the ground floor, a rusticated ground floor, quoins at each run's ends
  (over 4 m), and a two-step cornice (crown 0.30 m reaching 0.42 m over a 0.22 m cove bed moulding reaching 0.16 m);
- **Interwar** before 1960 (`InterwarBefore`), or of no known year elsewhere in town: flat surrounds, a plain string
  course, a single cornice (0.24 m / 0.28 m);
- **Modern** after: no wall dress, a thin slab edge at the roof (0.16 m / 0.10 m);
- **None** everywhere else: villages, suburbs, chalets, works, churches, castles, Ontario and the special types keep
  their own look, as do one-storey and garage solids.

## Where it is drawn

- **Walls, in the shader** (`building.gdshaderinc`, `town_dress`): the dress rides on each wall triangle's CUSTOM0.w,
  which was 0 on walls: `TownBlocks.DressFrame` writes minus (dress × 1000 + the run's length in facade u, ≤ 999), the
  vertex stage decodes it into `relief_dress` / `relief_len`. Every roof-kind test reads w > 0.5, so a dressed wall
  still reads as a wall. Only plain walls (wall region 0) are dressed. The relief only lightens or darkens `col`
  (toward `col * 1.15 + 0.06`, or darker on pale walls; never a fixed hue), so S22's facade colours (#2460, `FacadeColours`, C# side only)
  carry through: S22 owns the wall colour, S21 the relief. No new uniform.
- **Cornices, in the mesh** (`BuildingMeshBuilder.AppendCornices`, High detail only, into the building's own
  overhang sink: no draw call of its own): along each open edge of a flat roof (the TIN's in-line edges merged into
  one run first, within 2.6° and 5 cm; a run ≥ 1 m, level within 0.3 m), skipped
  where another roof stands just past it (a party wall, a taller part: `RoofCover.HeightAt`), mitred at corners,
  capped at open ends, each face one winding facing out (as `RoofOverhangs`). Its tone is the wall's own, lighter. Pitched roofs keep their eaves (`RoofOverhangs`, #1067).
- Built once with the tile; nothing moves.
- **Pale walls:** a moulding is `col * 1.15 + 0.06`, which clips to white on the pale Cartoon renders, so above a
  luminance of ~0.7 it blends to `col * 0.80` (a shade darker, arris 0.72) instead: 0.88 was barely legible at street distance.

## Cost (Dec 16, `--balconycheck --relief`, nine default tiles)

No draw call added. Triangles +9.9 % over the nine tiles: Geneva +8-17 %, Lausanne's densest tile (2538_1152) +18 %,
other Lausanne tiles +2-3 %, Valais villages 0. The first version, both windings and a cornice per TIN edge, cost
+24.6 % (+47 % at 2538_1152); balconies (#2255) cost +32 %.

## Checks

- Model viewer: `Terrain / Town block` (1890s, 1930s, 1960s flat-roof blocks, a 1900s pitched block, an old-town row
  of three attached blocks), `TownBlockShowcase`.
- Cost: `--balconycheck --relief --chunks <dir>` builds each tile's High mesh with and without the dress
  (`BuildingMeshBuilder.ReliefOff`) and prints the triangles; `--no-relief` builds without it for before/after shots.
- Unit tests: `TownBlocksTests` (eras, classes, the CUSTOM0.w round trip).
