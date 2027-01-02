# Bridges

- **Road bridges are `BridgeBuilder`'s since #2194** (`bridge-structures`); what follows is the plain slab footbridges
  and railways keep.
- **Bridges**: `kunstbaute = Bruecke` segments keep their surveyed deck Z and get a deck
  slab (soffit + side fascia), edge parapets, and piers spaced ~25 m
  (`RoadMeshBuilder.AppendBridgeStructure`). Piers sample the terrain via the tile's
  `ChunkGrid` and are skipped above `MaxPierHeight` — TLM3D has no bridge-type attribute,
  so tall gorge crossings are left as unsupported spans rather than sprouting 130 m columns.
- **A deck's junction caps collide** (#1768): RoadGen trims the arms back to a cap's edge, so the cap (`Layer` 1, drawn at
  the deck's lift; `Layer` -1 in a bore) is part of the deck. `BuildBridgeCollisionFaces` adds them; without them Pont
  des Bergues' branch to Île Rousseau and Place des Nations' Major (#1757) were holes a walker or car fell through.
- **A bridge from the side, without the game** (#3514): `tools/BridgeProfile` follows the road or track through a bridge of a
  built cube store, 150 m either side, every metre: the line, the leaf's ground, the deck's underside, the lines below with
  their clearance, the steps where pieces join. `dotnet run --project tools/BridgeProfile -c Release -- STORE CLASS LAT LON
  OUT.json` prints the numbers (`--from-end`: along a line that starts at the point, a ramp at a bridge's end), then
  `python tools/BridgeProfile/draw.py OUT.png "Title" "before=a.json" "after=b.json"` draws them on one scale. The ground
  is the leaf's, before the game cuts or fills it to the road.
