# Town dress: facade relief on town blocks by era (#2459, street life S21)

Builds on the shader relief every building has (`facade-relief`, #683: recessed windows, sills, string courses, plinth).

A town block's era decides its dress (`TownBlocks.DressOf(year, kind, place)` → `FacadeDress`): in a town class
(`TownBlocks.Town`: old town, city centre, city residential) a building of flats, shops, offices, a public building,
a house or a block of unknown use (`Other`, #2385) is

- **Historic** before 1920 (`TownBlocks.HistoricBefore`), or of no known year in an old town: moulded window surrounds
  with a keystone, a broad string course over the ground floor, a rusticated ground floor, quoins at each run's ends
  (over 4 m), and a two-step cornice (crown 0.30 m reaching 0.42 m, bed moulding 0.22 m / 0.16 m under it);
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
  (toward `col * 1.15 + 0.06`, never a fixed hue), so S22's facade colours (#2460, `FacadeColours`, C# side only)
  carry through: S22 owns the wall colour, S21 the relief. No new uniform.
- **Cornices, in the mesh** (`BuildingMeshBuilder.AppendCornices`, High detail only, into the building's own
  overhang sink: no draw call of its own): along each open edge of a flat roof (≥ 1 m, level within 0.3 m), skipped
  where another roof stands just past it (a party wall, a taller part: `RoofCover.HeightAt`), mitred at corners,
  capped at open ends. Its tone is the wall's own, lighter. Pitched roofs keep their eaves (`RoofOverhangs`, #1067).
- Built once with the tile; nothing moves.

## Checks

- Model viewer: `Terrain / Town block` (1890s, 1930s, 1960s flat-roof blocks, a 1900s pitched block, an old-town row
  of three attached blocks), `TownBlockShowcase`.
- Cost: `--balconycheck --relief --chunks <dir>` builds each tile's High mesh with and without the dress
  (`BuildingMeshBuilder.ReliefOff`) and prints the triangles; `--no-relief` builds without it for before/after shots.
- Unit tests: `TownBlocksTests` (eras, classes, the CUSTOM0.w round trip).
