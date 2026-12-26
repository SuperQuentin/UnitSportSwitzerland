# Realistic vines, hedges and masonry (#2885)

The two realistic styles draw the vineyards (`terrain/vineyards`) and part of the village dressing (`terrain/village-dressing`) their
own way. The plan, places, collision and network are the same; Cartoon and PS1 go through none of it.

- **`RealPlants`** (`src/Styles`) holds the modules (`ModelCatalog` ids `plant:*`) and the two materials. `RealPlants.Prepare()` loads them on
  the main thread, at the world's start and at each restyle; tile workers then only read them. `RealPlants.On` is the one test.
- **The atlas** `assets/realistic/plants/plants*.webp` (2048², colour + alpha; normal x, y + openness): four vine shoots, 3.2 m of a row's side,
  2.4 m of a clipped hedge's, six hedge sprigs, bark, post. Composed by `tools/trees/plants.py <raw> [--fetch] [atlas] [vines]` from
  ambientCG leaves with `cards.py`'s canvas (6 min); `vines` alone writes the meshes (`plants_mesh.py`, a second). Its layout is
  written in both files and, for the patch's greens, in `VillagePieces.Real.cs`.
- **Vine rows:** `NearVines` has a pool for each detail of the module (`RealPlants.Vines`): near, mid, far. Where one hands over to the next both
  are drawn and `real_plant.gdshader` splits the pixels between them by the camera's distance. The far one (10 triangles) goes on past 62 m
  and sinks as it dissolves into the ground's painted rows, so the rows have no edge.
  - The instance stretches x to about 6 m: normals and tangents go by the matrix' **normalised** columns, not `MODEL_NORMAL_MATRIX`.
  - **Shadows:** the near rows cast their own; the far module casts for the mid rows too (`shadow_in`: its pool starts where the mid one does).
    The mid module's 88 triangles in every cascade were most of the cost.
  - The next row's shade is worked out from the sun's height (`sun_left`): it stands in for the shadow map where there is none (Realistic−,
    the far rows).
- **Hedges** are baked in the cell's mesh from a 1.2 m piece, every other one turned round, fitted to the item's length.
- **Fruit trees and the linden** are drawn as the tile's own trees (`VillagePieces.RealTree`, added to the tree list by `ChunkManager` and
  `EarthWorld.Furnish`), so they have the 3D trees' and impostors' distances. Their collision stays the piece's trunk.
- **Masonry** (`real_masonry.gdshader`): UVs in metres made with the mesh (`RealGeo`), UV2 = height over the foot and the kind (laid stone,
  slab, earth). The sets of `assets/realistic/materials` give the grain about their own mean; the vertex colour gives the hue, linear and at most
  0.33: a coping of 0.3 beside green reads as white from afar, 0.2 as stone. The vineyards' separate stone mesh (200k triangles a Lavaux tile)
  is not built: the material shows the stones.
- **Where:** the realistic styles' flat ground is 2 m (`FinestStride`) and the dressing needs 1 m, so on the flat world they have none of it;
  the earth world's leaves always do.
- **To look at it without a region:** `--world fixture --chunks fixture:vineyard` (terraces of vines, walls, five gardens on a lane).
- **Restyle:** `ClientWorld.ApplyStyle` rebuilds the tiles' visuals when `RealPlants.On` changes, on both worlds; `NearVines` swaps its pools by itself.
