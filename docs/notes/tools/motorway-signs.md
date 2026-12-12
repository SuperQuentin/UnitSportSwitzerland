# Motorway signs at interchanges (#2196)

RoadGen stands the Swiss signs round every Anschluss (exit) and Verzweigung (motorway junction) of the
Nationalstrassen: OSM gives where the exits leave and where they lead, the rules below give which sign stands where.

## The rules (SSV, SR 741.21, text of 1 Oct 2026)

Sources (plain files, no JavaScript): SSV German
`https://fedlex.data.admin.ch/filestore/fedlex.data.admin.ch/eli/cc/1979/1961_1961_1961/20261001/de/html/fedlex-data-admin-ch-eli-cc-1979-1961_1961_1961-20261001-de-html-2.html`
(French: `/fr/` and `-fr-html-2`; sign pictures in `.../html/image/image2NN.png`, 4.60 = image209 .. 4.69 = image218,
4.01 = image116). UVEK-V SR 741.211.1 (Wegweisung bei Anschlüssen und Verzweigungen, 2026):
`https://fedlex.data.admin.ch/filestore/fedlex.data.admin.ch/eli/cc/2026/475/20261001/de/html/fedlex-data-admin-ch-eli-cc-2026-475-20261001-de-html.html`.
The placement norm VSS 40 845a is paywalled and was not read; ASTRA 23001 (FHB BSA) covers the supports.

- **Anschluss** (Art. 86), distances counted from the start of the deceleration lane:
  4.60 at 1000 m (blue: the exit's name, "1000 m"; the 4.59 number plate under it); 4.61 at 500 m (green field
  "↑ the next exit" over a blue one "↗ the exit's places, 500 m"; no plate); 4.62 where the deceleration lane starts
  (blue: name and at most two places, ↗; the plate under it); 4.63 in the gore (blue square, big ↗,
  AUSFAHRT / SORTIE / USCITA).
- **Verzweigung** (Art. 87): 4.66 at 1500 m (green fork, "1500 m", the junction's name plate and a 4.59.1 plate); 4.67
  at 1000 m and 4.68 at 500 m (green, ↑ the carriageway's places over ↗ the branch's); 4.69 lane signs over the lanes
  where the lanes divide; 4.64 in the gore (↙ the carriageway's places, ↘ the branch's).
- Route numbers: 4.58, a white number on red. Lower edge at least 1.50 m by the road and 4.50 m over it (Art. 103);
  signs on the right edge (Art. 103 Abs. 1). Lettering ASTRA Frutiger.
- 4.01 / 4.03 where an entrance ramp starts; 4.02 / 4.04 on an exit ramp before the ordinary road (Art. 85).
- **No countdown boards.** The 300/200/100 m posts are German and Austrian: SSV Anhang 2 lists none, and Art. 101
  forbids a signal the law does not list. RoadGen stands none.

## Data

- `TerrainPreprocessor --motorway-signs <pbf> --out <chunks>` (also run inside the OSM overlay stage after the rail stage):
  `MotorwaySignStage` reads the PBF twice (motorway, motorway_link, trunk, trunk_link ways, then their nodes and every
  `highway=motorway_junction`) into `<chunks>_temp/motorway_signs.tsv` (`MotorwaySitesReader`, LV95, ODbL header).
- `MotorwayGraph` (pure, `tools/RoadGen/Import`): a directed graph of the ways; at each junction node the exits leave
  the main carriageway. An exit reaching a main way of **another ref set** is a Verzweigung (a ramp looping back onto
  the same motorway, Nyon's, is not). Destinations: the first link's `destination`, else the nearest town in
  `places.json` (40+ buildings), else the junction's name; the through destinations: the branch's onward refs, or for an
  Anschluss the next exit's name down the carriageway. Number: `ref` of the junction node (OSM's swapped
  `ref=Lutry name=12` is turned round). Advance sites are walked back upstream and dropped past an earlier exit.
  Ramp signs: a link starting where nothing arrives, reaching a main way within 3 km and within 1500 m of a junction
  (rest areas left out); an exit ramp's end.
- Nationwide (Dec 2026 PBF): 936 junction nodes, 806 exits (698 Anschlüsse, 108 Verzweigungen); destinations from OSM
  679, a town 2, the junction's name 115; 4,459 sites.

## Placement (`TileRewriter.MotorwaySigns.cs`) and format

- A site finds its carriageway ribbon (Motorway / Expressway, ramp for ramp signs, |cos| ≥ 0.8), stepped along it
  off bridges and out of tunnels (up to 200 m). A roadside foot stands 1.6 m past the right edge (0.8 m on a ramp),
  the panel reaching away from the road; a 4.69 gantry spans edge to edge. The gore sign searches 160 m along the
  exit and ±8 m across for a clear spot (`PriorityPlanner.Clearance`, margin 1.1 m).
- A 4.62 waits for the ramps' plan (#2192, `RampPlanner.Plan`'s `ExitLane`s): it stands 1.6 m past the carriageway's
  edge where its exit's deceleration lane starts (the taper's start, G - 175 m), the point SSV Art. 86 counts from;
  one with no planned lane within 250 m ahead / 150 m behind keeps the site's spot. The 4.60/4.61 distances still
  count from OSM's split - 150 m (some tens of metres off).
- Section `MWSG` (`MotorwaySign`, version 1), strings UTF-8; `TileCut` cuts by the foot, `LeafRecords` maps it to the
  cube frames. `RoadGen --format-check` round trips it.
- The game: `MotorwaySignBuilder` lays each signal out after the SSV picture (panels, arrows, plates, posts, gantry
  truss into the road mesh; words as `Label3D` through `RoadSignBuilder.Labels`; collision). Model viewer:
  `--modelsonly "Motorway sign"`. Language of AUSFAHRT/SORTIE/USCITA from the canton.
- Trees keep clear of a sign and 40 m before it (`CoverStage.SignClearings`, both the LV95 and the cube tree stage):
  a tree at the foot of Nyon's 4.61 hid it.

## Seen

Nyon (A1, LV95 2505500,1139000) on a 16-tile rewrite of the D: copy: 10 of 10 sites placed (4.60 ×2, 4.61 ×2,
4.62 ×2, 4.63 ×2, 4.01, 4.02). Driver shots: `--frame flat --at 2505000,1138500 --origin 2505000,1138500
--shot-queue ...` (without `--frame flat` the shot stood in the generated fill). The real ramps' gore and deceleration
lane came from the OSM split before #2192's ramp geometry; the 4.62 now stands at its taper.
