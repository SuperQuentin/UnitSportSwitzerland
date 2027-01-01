# Ground grading on cube leaves (#3565)

The realistic engine's two passes (`docs/plans/terrain-engines.md`), from the LV95 passes of #1419. Code:
`tools/TerrainPreprocessor/CubeGradeStage.cs` (I/O), `CubeGradeMaths.cs` (pure); tests `CubeGradeTests`.

```
TerrainPreprocessor --cube-grade pads|town --cube-out REGION [--cube-box minE,minN,maxE,maxN]
    [--strength 0..1] [--max-change M] [--cube-temp DIR] [--jobs N]
```

Exit 0 done, 2 bad arguments or a missing input, 3 refused (already graded; `pads` with roads in the region).

## pads (after `--cube-buildings`, before `--cube-roads`)

- Footprint: the bottom edges of the solid's wall triangles (#1420). Level = base + 0.8 m, in ellipsoidal metres.
- Re-seat first: classic seats a solid on the median of a 3x3 box grid; here the level is the outline sample (every
  1.5 m) of least cut and fill. Only the `Buildings` record moves (solid and MinY/MaxY), on the ground as it was,
  before any pad.
- Pad: inside and 3 m past the outline the ground goes to the level (cap 1.5 m), faded out over 3 m more; overlaps
  are a weighted average. Under-construction solids have no pad; water cells (a region with cover) do not move.

## town (after `--cube-network` and `--cube-cover`, before `--cube-water`)

- Fixed: road cells (`LeafRoadBlend`, the game's own blend: where its band is one height; their stored height is not
  changed), footprints + 2 m. Kept: water by the leaves' cover, retaining walls 5 m, bridges and tunnels 3 m,
  mapped streams 2 m, one-sided blend cells.
- Free vertices within 15 m of a road or footprint get the harmonic fill (red-black SOR, 60 sweeps), times the urban
  weight (`UrbanField`'s measure on the window) and a fade over the reach's last 5 m, capped at 2 m.
- **Lakes and wide rivers are only kept where the leaves have cover**: run before `--cube-cover`, the pass keeps
  mapped stream lines alone (it says so).

## Both

- A leaf's window is its lattice and 152 vertices of its neighbours (folded across face edges,
  `CubeWaterLattice.Past`). Everything is computed from the region as it was (all entries' bytes held), then written
  frame by frame through `LeafWriter`'s height seam: the same bytes for any `--jobs`.
- `--cube-box` picks leaves by centre; a vertex shared with an ungraded leaf that has heights does not move.
- The manifest's sources get `ground graded <pass> (#3565)` before the first leaf is written: a second run is refused,
  and a run stopped half way leaves a region to build again.
- RAM: the region's entries, one frame's decoded heights and cover, and per job a window and the blend's grids.

## Sion numbers (box 2596000,1119000,2598000,1121000: 11 leaves, on copies of a classic build)

- `pads`, 1.4 s at 6 jobs: 882 footprints, 726 re-seated (max 5.4 m), 385,225 vertices changed (max and p99 1.50 m).
  Outline samples with the ground over 5 cm under the base: 4,159 to 307 of 42,355. Vertices 0.5-1.5 m outside a
  wall over 0.3 m off the floor: 17,067 to 2,997 of 41,491.
- `town`, 2 to 2.5 s, peak 1.1 GB: 699,604 vertices changed (max and p99 2.00 m); walked steps over 0.5 m between a
  road and a facade (neighbouring vertices, ~1.2 m) 33,888 to 20,576, over 1 m 8,404 to 4,356. No road vertex's
  ground moved over 5 cm.
- Shared edges bit-identical, same bytes at 1 and 6 jobs. The two passes were measured apart, not chained through
  the roads; nothing was looked at in the game.
