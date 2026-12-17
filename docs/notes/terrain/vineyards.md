# Vineyards: vine rows and terrace walls (#2530, Street life S26)

Lavaux and the Valais wine slopes used to be painted ground at street level: TLM's Reben cover (`CoverClass.Vineyard`) was a
ground colour and a row pattern in the terrain shader (`surface-patterns`). S26 puts the vines, the dry-stone terrace walls and
the steps on them, near the player.

## Where it runs

- `src/Terrain/Vineyard/`:
  - `VineyardPlan`: the pure plan.
  - `VineyardPieces`: the wall, steps and vine module geometry.
  - `VineyardBuilder`: the chunk build's call, a memo on the grid, the cells and the instance buffers.
  - `VineyardShowcase`: the model viewer, category "Vineyard".
- `ChunkManager.StartBuild` calls `VineyardBuilder.Build` after the village dressing. It runs in the building stage
  (`wantBuildings || wantCollision`) on the 1 m lattice only (stride 1). `ChunkNode.SetVineyard` commits it with the buildings
  and clears it with them.
- It is a pure function of the tile's lattice, cover, roads and buildings' plan boxes, so every peer lays the same walls. There is
  no new format and no region rebuild.
- `--novineyards` turns it off, for before/after shots and frame times from one build.
- It is not on earth leaves (like the village dressing): a follow-up.

## Terrace walls

- **Source.** TLM's walls (`tlm_bauten_mauer`, `DryStoneWall`) map none of Lavaux's terraces: zero on the Corniche tiles. The
  swissALTI3D lattice draws them instead, as risers a metre or two wide between treads.
- **Riser test.** A lattice point is a riser when all of these hold:
  - it lies within 3 m of a vineyard;
  - it is steeper than `RiserSlope` (0.55);
  - the ground 3 m up and down the fall line averages less than `TreadShare` (55 %) of its slope, so a steep even slope is not a
    terrace;
  - it steps at least `MinStep` (0.7 m) over 4 m across;
  - it is 2 m or more off every way's edge (a road's cuts and banks are RoadGen's) and off buildings.
- **Tracing.** The riser points are thinned to lines (Zhang-Suen), traced into chains, simplified (Douglas-Peucker 0.6 m) and
  cut into steps of 2.5 m or less.
- **The face and the top.** Each chain point is pushed down the fall line to where the riser ends (the face's foot) and up to where
  it ends (the top's back), the reaches averaged over three points. The face is kept where it stands between `MinWall` (0.45 m)
  and `MaxWall` (6 m) tall; runs under 3 m are dropped.
- **Drawn.** Each wall is drawn as:
  - its face on the foot line, 0.3 m into the ground;
  - joints, with stones laid over them in courses (Lavaux limestone, Valais schist by canton);
  - a 0.45 m coping, then earth back to the upper terrace, covering the riser the lattice draws behind it;
  - closed ends.
- **Cells.** One prop mesh per 250 m cell, drawn to 350 m past the cell's half diagonal.
- **Collision.** The face and the top go into the tile's site faces. A walker and a car stop at the face and stand on the top.
  The server builds them round bots too: it reads the cover for this (`LoadCoverAsync`, only when collision is wanted and the
  tile has vineyard).

## Vine rows

- **Parcels.** The vineyard is cut into 24 m parcels. Each parcel's rows:
  - run along its mean contour (a parcel flatter than 6 % takes a hashed direction);
  - are 1.5-1.9 m apart, with a hashed phase;
  - are clipped to the vineyard cover, a metre off every riser, 0.7 m off every way's edge and off buildings;
  - are cut into modules of about 6 m (runs under 4.5 m are dropped).
- **The module.** One shared module mesh (`VineyardPieces.ModuleData`, about 250 triangles): six plants on trunks and stakes,
  under one lumpy hedge of leaves 0.55-1.4 m up. The instance scales it from A to B, so it follows the row's grade. It is a hashed
  mirror, with each parcel's tint in the instance colour.
- **Drawing.** One MultiMesh per 50 m cell, drawn to 75 m past the cell's half diagonal (so every row within 75 m is drawn).
  Past that, the shader's painted rows carry on. Shown with the trees' layer.
- **Not collided.** A walker passes between the rows; a car would only be snagged by them.
- **Cost.** The plan takes about 220 ms a Lavaux tile on the build worker (memoised on the decoded grid, so a collision or LOD
  rebuild does not plan again). A Corniche tile has about 57,000 modules: 3.7 MB of instance buffers.

## Steps

On every stretch of footpath (or `Stairs` segment) within 3 m of a vineyard that climbs `StepsGrade` (0.22) or more, concrete
steps are drawn. They are not collided: the path's ramp under them is.

## Numbers (Corniche tile 2546_1149)

| | |
|---|---|
| vineyard | 72.6 ha |
| walls | 650, 14.8 km, mean 2.1 m tall |
| vine modules | 57,383 |
| step flights | 62 |
| plan | 218 ms |

## Checks

- Model viewer: `--models,<dir> --modelsonly Vineyard --style cartoon`.
- Unit tests: `VineyardPlanTests`, on synthetic terraces.
- Before/after: `--novineyards`, at the Corniche (`--at 2546522,1149226`), Epesses (`2546992,1149095`) and above Saillon
  (`2580811,1114742`).
