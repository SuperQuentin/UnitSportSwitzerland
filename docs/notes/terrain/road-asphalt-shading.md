# Road asphalt: one grey where roads meet, lit by the ground (#2674, street life S38)

A city junction used to show a patchwork of greys. Two causes, both in the mesh and material, not in RoadGen's data:

- **Stacked surfaces.** At a junction like Rue de la Servette several surfaces lie on top of each other: the
  carriageways of each class (Major, Minor, Restricted lane, Link), the junction caps (a Minor cap inside a
  Major cap), tram beds and a sidewalk area. Each had its class grey (`ColorFor`: 0.30, 0.34, 0.37, 0.40).
- **Facet lighting.** The Cartoon road shader lit each triangle by its own face normal (`dFdx/dFdy`), so the
  slightly tilted triangles of a draped ribbon or cap each got their own shade: lobes along the road.

## What it does now

- `RoadMeshBuilder.Asphalt` (0.33): every paved junction cap (`CapColour`; motorways keep their own grey,
  tracks and paths their surface). Paved road ends that meet a junction or another class (`RoadJoin.StartMeets`/
  `EndMeets`, from `FindTypeJoins` when an end has other than one neighbour) fade to `Asphalt` over
  `JunctionFade` (10 m, half the segment when shorter). Along the road the classes keep a slight tint
  (Major 0.31, Road/Minor 0.33, others 0.35, motorway 0.26), so a main road still reads apart from a lane
  where they do not meet. A tile-border end also counts as meeting: a 0.02 step fades there, unseen.
- **Ground normals.** `MeshData.Normals` (`RoadMeshBuilder.GroundNormals`): a vertex lying on the ground gets the
  terrain's normal (central differences over `SlopeSpan` 2 m); a vertex of an upright triangle (|n.y| < 0.85),
  or more than 1.5 m above the ground (bridges, walls, signs), gets the `FacetLit` sentinel (down). The shader
  (`road.gdshaderinc`, varying `ground_n`) uses the ground normal when NORMAL.y > 0.2, else the facet normal.
  So hairpins and steep village streets keep their slope shading, while the flat triangles of one surface
  share one light.
- `ChunkNode.SplitByCell` and `RoadArrays` carry the normals; flat world and earth (`EarthWorld.Furnish`) both
  go through them. `PavementBuilder` reads `ColorFor`/`CapColour`, so sidewalks follow without edits.

Not done: the ragged edge of squares against the street ground is S37's (`StreetGround`, `PavementBuilder`).
