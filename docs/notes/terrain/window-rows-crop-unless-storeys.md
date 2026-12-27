# Window rows crop unless storeys divide the wall exactly

- **Window rows crop unless storeys divide the wall exactly.** Pick the storey height so
  `usable / count` is whole, and pass the count via UV2 so the shader stops below the wall
  plate — otherwise the eave slices the top row.
- **No storey is under `BuildingMeshBuilder.MinStorey` (2.7 m), outside or in** (#3128). `Storeys` raises a squat one:
  same count where it fits above the ground floor (97 % of a flat roof's wall, `RoofFree` of a pitched one), else fewer
  floors, at most 3.6 m each. Never raise it on one side only: 13 floors inside ended 6 m above the facade's rows.
  Only a solid too low for one storey stays squat outside, and `InteriorGenerator.Storeys` raises its inside.
