# Engadin houses and lanes (#2533, street life S29)

Guarda (GR, 1650 m) was drawn as five-storey log chalets and plastered blocks: `RegionalLooks.MountainVillage` gives every
Graubünden village the timber chalet. The Engadin builds in masonry.

## Where (`EngadinHouses.At`)

- A Graubünden tile whose nearest municipality point (the country data's `Towns`, by tile rings, within 15) is one of
  `EngadinHouses.Municipalities`: the Upper Engadin (Sils to S-chanf), Zernez, Scuol, Valsot and Val Müstair.
- The places are municipalities, not villages: Scuol's point stands for Guarda, Ardez, Ftan, Sent and Tarasp, Zernez's for
  Susch and Lavin. Guarda's tiles are nearer Zernez's point than Scuol's: both are on the list.
- Left out: Samnaun (Tyrolean timber), Bregaglia, Poschiavo, Brusio (Italian-speaking stone villages), the Albula.
- No hand-written LV95: `TileId.RingDistance` only (the FlatLv95 ratchet).
- Cached per tile. `--no-engadin` turns it off (looks and lanes), for before/after pairs.

## The houses (`EngadinHouses.Of`, through `RegionalLooks.Pick(..., engadin)`)

- `RegionalLook.Engadin` (15) and `EngadinFarm` (16, house and barn under one roof). They ride in S25's wall dress channel
  (`VillageHouses.Frame`, dress 100 + look). `EngadinFarm` is a `VillageHouses.Farmhouse`: S25's split puts the dwelling at
  its door's end, the barn behind.
- Old (before 1950 or no year): every house, flat block, shop-house or civic building up to five GWR storeys (the attic
  counts). Long (15-32 m, 140 m²+, 1.15 x its width): house and barn. Longer: a terrace the survey merged into one solid,
  the house look without a barn split.
- GWR files most old Guarda and Ardez houses as farm buildings (house and barn are one): an old one 10 m tall or more is an
  Engadin house and barn; a lower shed keeps S11's barn.
- S21's town-block dress does not apply to them (Guarda's core reads as a town to S1).
- Newer: up to three storeys, half of them by seed (the villages' building rules keep the style).
- A city centre (St. Moritz's), blocks and hotels: plain render. A farm building on its own: S11's barn. No house in the
  Engadin gets the log chalet any more.
- Colours: white to warm ochre lime render; roofs grey (slate and sheet), close eaves (0.5 / 0.35 m).

## The shader (`engadin_wall`, `building.gdshaderinc`)

- Render over rubble, uneven, grey footing.
- Sgraffito (the grey under-render scratched through): a frieze of diamonds over the ground storey, long-and-short quoins
  with a diagonal up a house's corners, a frame round each window with scrolls over it.
- Windows: the opening is the splay's outer edge; the glass sits 0.2 m inside it, 2.4 x the usual recess deep. The splay's
  faces take their own normal (lit by the sun). Shutters on 30 %.
- The barn: masonry piers round tall board-filled openings above 3.6 m; the round-arched gate (3 m wide, springing at
  2.2 m) right by the house, its voussoirs in sgraffito.
- Not drawn: the oriel (Erker) and the bench by the door (geometry, a follow-up); flower boxes (none on S25's farmhouses).

## The lanes (`StreetGround.Flush`)

- A narrow (5.5 m or less) minor street or lane in an Engadin tile: setts on the carriageway, and no sidewalks, kerbs or
  kerbed corners. `RoadStreetBuilder` leaves them out of the mesh and the collision alike (`Sides`, `FlushCorners`), so the
  server and every client agree. A corner stays where a kerbed street ends within 12 m.
- Junction caps of minor streets and lanes there: setts.
- The main road through the valley keeps its kerbs.

## Checks

- `EngadinHousesTests`: the region by tile, the looks, no log chalet, barns and city centres.
- Model viewer: `Terrain / Village house`, the two Engadin entries.
- Pairs: Guarda and Ardez built on E: (`MapSetup --tiles-file`, 2806-2810 x 1183-1184), `--no-engadin` before.

## The oriel (#2544)

About half the old Engadin houses (`EngadinHouses.HasOriel`: before 1950 or undated, by seed) carry an oriel (Erker)
on the first floor over their main door: `BuildingMeshBuilder.Oriel.cs`, a 1.9 m bay 0.7 m deep on a corbel, under a
little sloped roof, windows on three faces, appended to the building's own mesh at High detail. A newer house hangs its
balconies there instead, so it has none. Not collided (it hangs a storey up). `--no-oriel` for before/after shots.
