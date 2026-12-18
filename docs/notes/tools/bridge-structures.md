# Road bridge structures: ASTRA rules (#2194)

`src/Terrain/BridgeBuilder.cs` draws every road `Bruecke` (motorway, expressway, ramp, and the other road
classes down to tracks) at runtime from the `.road` tile; footbridges (`Path`) and railways keep
`RoadMeshBuilder.AppendBridgeStructure`'s plain slab. No tile rebuild is needed: change the builder, relaunch.
Model viewer: `--models` > Terrain > Bridge (`BridgeShowcase`: twin viaduct, overpass, curved ramp, road bridge).

## Rules and sources

| Rule | Value | Source |
|---|---|---|
| Edge beam (Konsolkopf) width, Hochleistungsstrasse | 0.70 m | ASTRA 12004 Teil 4 "Brückenrand und Mittelstreifen" (2022 V2.03), Tab. 4.3 |
| Edge beam width, other roads | 0.50 m | 12004 Teil 4, Tab. 4.3 |
| Twin decks with a narrow gap | 500 + 250 mm allowed (our floor: 0.25 m) | 12004 Teil 4, Tab. 4.3 |
| Gap between twin decks' edges, new structures | ≥ 0.20 m | 12004 Teil 4 §3.2.3 (type H) |
| Kerb (Anschlag) over the surfacing | 70 mm on average | 12004 Teil 4 §3.2.3 |
| Motorway outer edge | Leitschranke 64/66, or Leitmauer 93 | 12004 Teil 4, Tab. 2.1 (H1 nothing below, H2 a road below) |
| Lanes and hard shoulder on a structure | as on the open road (3.75 m, 3.25 m) | ASTRA 11001 "Normalprofile" (2022 V4.00) §4.1.2-4.1.3 |
| Median on twin decks | may differ from the open road | 11001 §4.1.4 |
| Clear height under an overpass | 4.50 + 0.10 m = 4.60 m | 11001 §4.1.6 |
| Approach slab (Schleppplatte) | 0.30 m, full width | 12004 Teil 3 "Brückenende" |
| Geländer height (not drawn by us) | ≥ 1.10 m, 1.30 m with many cyclists | 12004 Teil 4, Tab. 4.10 |

URLs: 11001 `astra.admin.ch/dam/de/sd-web/CRXo51kI9--w/astra_11001_normalprofilerastplaetzeundraststaettendernationalst.pdf`;
12004 (zip of Teil 0-6) `astra.admin.ch/dam/de/sd-web/lB8dQGU9NjRZ/astra_12004_konstruktiveeinzelheitenvonbruecken2011.zip`;
Fachhandbuch Kunstbauten (ASTRA 22001) has no span or depth tables (searched, Dec 2026).

**Not from ASTRA (as-built practice, chosen by us):** deck depth 2.2 m box on motorway viaducts (spans 36 m),
1.3 m on low motorway decks (24 m), 1.5 / 0.9 m on other roads (28 / 18 m): roughly span/16-20. A deck is a
viaduct where it stands ≥ 10 m over the ground. Leitmauer 0.90 m high, 0.50 m base, 0.20 m crown, a toe.
Edge beam face 0.60 m (motorway) / 0.45 m deep, cantilever 0.28 m at the tip, 0.45 m at the web, box about half
the deck wide with inclined webs. Piers: one chamfered column the box's width (a head, bearings) under a box or
a narrow deck; two columns under a crosshead under a wide slab.

## How it is placed

- **Each carriageway is its own deck** (TLM draws them apart). Beside a twin deck (another road deck within
  1.5 m of height, reached by a lateral ray), the edge beam on that side narrows so both leave `TwinGap`.
- **A real end** (abutment, joint, end face) is an endpoint neither on the tile's edge nor shared with another
  bridge feature (a `Bruecke` ends where its attributes change, `tlm-bruecke-feature-does-end`). There: the deck's
  end face, a steel expansion joint across the carriageway, and, where the deck stands ≥ 0.3 m off the ground, a
  seat, a backwall up to the road and two wing walls whose crowns fall back toward the bank.
- **Piers by span, continuing across tile cuts**: a whole structure in the tile is split into equal spans; a piece
  cut by the tile counts its spans from the cut, half a span off it, so the neighbour's piece (counting from the
  same point) carries the rhythm on without a double pier on the edge.
- **Over a motorway**: a pier in every median the deck crosses (two carriageway crossings 4-40 m apart along it);
  other piers only well away. **No pier on a road or railway**: a pier is moved up to a third of a span to stand
  clear (1.5 m off the paved edge), else left out. Piers need 3-60 m under the deck.
- **Clearance**: a deck over a road is made shallower (≥ 0.6 m) to leave 4.60 m.
- **Collision**: the deck's walkable top runs out over the edge beams (`BuildBridgeCollisionFaces`); the
  Leitmauer and piers are visual only, as the old parapets were.

## Railings

The railing models are the railings work's (`RailingPlanner`, `RailingBuilder`). On road decks the concrete
topping (Leitmauer, parapet) is ours; a steel guardrail or Geländer on the Konsolkopf would replace the motorway
Leitmauer behind one switch. The beam's line and widths are public (`BridgeBuilder.Decks`).
