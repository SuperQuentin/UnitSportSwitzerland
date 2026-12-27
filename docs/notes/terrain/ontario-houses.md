# Ontario's houses (#2226, P6b of #2183)

Where a tile's rules profile names the Ontario catalogue (`RulesProfile.Of(tile.Profile).Houses`, P4's column, `world/rules-profile`),
`BuildingMeshBuilder` dresses each building from `OntarioHouses` instead of the Swiss colours. In Switzerland nothing
changes: no style is picked, every wall keeps alpha 1, and the shader's Ontario branch is never taken.

## The pick (`OntarioHouses.Pick`)

The building's own record decides, at runtime, as the Swiss colours do. The facts are its `Kind`, `Floors` and `YearBuilt`
(the build's era, `tools/geo-eras`), its roof's plan area and whether the roof is pitched. The style can change without
a rebuild.

| Use | Rule | Style |
|---|---|---|
| House, before 1946 | 2+ storeys, ≥ 105 m² | `BrickVictorian` (Old North: red brick, sash, porch, dormer) |
| | 2+ storeys, smaller | `BrickGableFront` |
| | 1½ storeys | `BuffCottage` (55 %) or `SidingCottage` (Old East Village) |
| House, 1946-65 | | `PostwarBungalow` (siding, picture window) |
| House, 1966-89 | | `RanchBungalow` (brick, attached double garage) |
| House, 1990 on | | `ModernHouse` (siding or brick, casements, garage) |
| House, no year | by size alone | a cottage under 95 m², a Victorian at 2+ storeys and 110 m², else postwar |
| Commercial | ≤ 2 storeys: ≥ 4000 m², ≥ 600 m², < 220 m² | `BigBox`, `StripMall`, `CornerStore` |
| | 8+ storeys | `GlassTower` (since 1990, or 40 % with no year), else `OfficeSlab` |
| | 5-7 storeys | `OfficeSlab` |
| | otherwise | `CommercialRow` (Victorian brick, shopfronts, cornice) |
| Apartment | ≤ 6 storeys | `BrickBlock` |
| | 7+ storeys, since 2000 | `GlassCondo` (#2328) |
| | 7+ storeys, before 2000 | `ApartmentTower` |
| | 7+ storeys, no year | `GlassCondo` at 25+ storeys, or 35 % at 12-24 storeys; else `ApartmentTower` |
| Civic, Sacral, Other | 8+ storeys, else | `OfficeSlab`, `BrickBlock` |
| Industrial, Garage, Annex, Agricultural, sites | | none (no window grid to restyle) |

Colours: a palette per style (red brick, buff "London yellow", siding, ranch brick, precast, glass). The towers (#2328)
have more than one:
- slab and apartment towers: precast from pale grey to buff and brown, or brown and buff brick (a quarter of the slabs,
  over half the apartment towers);
- glass towers: blue, dark grey, green or bronze;
- condos: a paler blue-green glass.

The colours are picked by the building's seed (`OntarioHouses.Seed`: its index and first vertex). Pitched roofs are asphalt shingles, and flat ones
a grey membrane. The far stand-in (`BuildProxies`) takes the same colours.

## The facade (`shaders/body/building.gdshaderinc`, `ontario_facade`)

- **The channel**: the wall colour's alpha carries the style as `style / 32`; it was 16ths until the 16th style,
  #2328. Castles and the regional looks (#2255, alpha 248-254 / 255) are the only other readers of alpha, and they
  never get a style. The shader reads `floor(a * 32 + 0.5)`, and 31 and up (alpha 1, or a regional look) mean none.
  This survives an 8-bit vertex colour (`The_style_rides_in_the_alpha_below_one_and_none_is_one`).
- **Walls**: Canadian modular brick (0.20 x 0.067 m) in running bond, each brick its own firing, or clapboard with
  0.18 m laps.
- **Windows**: one window to each 3.2 m cell of the window grid (`windows`), white trim, no shutters:
  - sash, with a meeting rail and 2-over-2 muntins on Victorian fronts;
  - casement pairs, picture windows and sliders, each by style.
- **Over and under a brick window**: a segmental arch of rubbed brick on Victorian fronts, a soldier course on later
  ones, and a stone sill. Siding houses get a skirt board.
- **Downtown**: a shopfront on a row's or corner store's ground storey (piers, stall riser, glass, transom, a fascia
  with gold letters). Over the window storeys, the parapet carries a frieze, dentils and the cornice. The wall's top
  is `count * storey / 0.78`, as `BuildingMeshBuilder.Storeys` divides it.
- **The other styles**:
  - office slab: ribbon windows on a 1.6 m mullion grid, a taller glazed lobby;
  - glass tower: a curtain wall, with spandrel glass at the slabs;
  - strip mall: storefronts in 8 m tenant bays under a lit sign band;
  - big box: ribbed panels, a sign band, a glazed entrance every 60 m;
  - apartment tower: balconies with rails on every other bay;
  - glass condo: floor-to-ceiling glass on a 1.5 m mullion, a white slab edge at each floor, and stacks of balconies
    with glass rails;
  - a slab or apartment tower in brick when its colour is warm, and a modern house (`ont_warm_brick`: linear red over 2.45 times its blue).
- **Lighting**: windows are lit at night by the Swiss rule (`world_night`, `world_lamps`, occupancy).
- **Fading**: the facade fades with the window grid at the far stand-in's distance, except on towers.
- **Towers from afar** (#2328, `OntarioHouses.Tower`, the shader's `ont_tower`): the office slab, glass tower,
  apartment tower and glass condo are never faded to a blank wall. They used to become plain pale boxes past about
  600 m, the trailer's skyline.
  - Their far stand-in's walls (`BuildProxies`) carry the near mesh's facade coordinates, storey count, frame and style.
  - Once a storey is under about two pixels (`detail` 0.6), `ont_tower_far` takes over. It box-filters each storey's
    glass band over the pixel, so the floors read as stripes and then as the facade's mean tone, night lights
    included.
- **Phones and standalone headsets** (`STANDALONE`) skip the Ontario facade and draw the plain flat windows. The full
  shader is already at the edge of the Adreno compiler (#2159).

## The parts at the front door (`BuildingMeshBuilder.Ontario.cs`)

Built in `Build(tile, doors)` with the doors, once per tile mesh, from the main door (`Slot` 0), in its frame:

- **Porch** (`PorchOf`):
  - which styles: Victorian, cottages, gable-fronts;
  - size: 2.2 m deep, as wide as the door's own wall plane allows (`FrontSpan`: the wall triangles in the door's plane
    joined round it), capped at ±2.8 m;
  - parts: deck 2 cm over the sill, the stoop's steps moved to its front, white columns every 2.6 m, railings except
    across the steps, a beam, and a shed roof in the house's shingles;
  - it is skipped where the eave above the door (`EaveAbove`) leaves no room for it;
  - collision: the deck and steps are collided (`PorchFaces`, added beside `StoopFaces` in `ChunkManager` and
    `LeafStand`). The columns and the roof are not.
- **Dormer**: on Victorian and cottage houses, on the biggest pitched plane facing the street, if it is 24° or steeper
  and at least 25 m². It is a gabled box a third of the way up the slope with a white front and a sash window. Its
  back runs into the main roof, which hides it.
- **Garage door**: on ranch and modern houses, a 4.9 x 2.15 m door with four raised panels, beside the front door on
  whichever side its wall has room, at the ground the stoop reaches.

## Checks

- Model viewer: `--models,<dir> --modelsonly "Ontario building"` (`OntarioShowcase`, one sample per style, the glass condo included; a sample
  moves itself along x until the catalogue picks its style, since a cottage's brick or siding is its hash).
- Unit tests: `OntarioHousesTests`.
- Switzerland unchanged: no Swiss tile has a style, and Cartoon refshots against `main` (`general/regression-net`).

## Not done (later)

- Driveways, rolled kerbs and boulevards: these belong to the ground and road stages (P6a's street look).
- Cross-gabled roof forms: a roof is the surveyed DSM's eave and ridge through FranceBuildings' rule (`tools/geo-buildings`).
- Bay windows, and stone (not brick) downtown fronts.
