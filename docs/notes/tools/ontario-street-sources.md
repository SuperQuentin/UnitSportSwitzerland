# Ontario street look: sources and numbers (#2223, P6a of #2183)

What the Ontario rules profile (`RulesProfile.Ontario`, #2216) draws on the street, and where each number comes from.
Code asks the profile's columns (`SignalHeads`, `Markings`, `Signs`), never "is this Ontario". The Swiss look is
unchanged: the Swiss test region builds byte-identical to `main` (all 31 `.road` files).

## Sources

| Source | Edition | URL |
|---|---|---|
| OTM Book 12 Traffic Signals | July 2024 | https://otc.org/wp-content/uploads/2024/12/Ontario-Traffic-Manual-Book12-July-2024.pdf |
| OTM Book 5 Regulatory Signs | Dec 2021 | https://www.atstraffic.ca/wp-content/uploads/2022/03/Book-5-Regulatory-Signs.pdf |
| OTM Book 8 Guide and Information Signs | May 2010 | https://www.atstraffic.ca/wp-content/uploads/2022/03/Book-8-Guide-and-Information-Signs.pdf |
| OTM Book 1B Sign Design Principles | July 2001 | https://otcca.ca/otm/book-1b.pdf |
| OTM Book 11 Pavement Markings | March 2000 (current) | https://otcca.ca/otm/book-11.pdf |
| OTM Book 15 Pedestrian Crossing Treatments | June 2016 | https://otcca.ca/otm/book-15.pdf |
| City of London DSRM ch. 2 (transportation), ch. 7 (water) | 2024, 2025 | https://london.ca/sites/default/files/2024-07/2024_dsrm_ch02_transportation.pdf |

## Signals (Book 12): `SignalBuilder.Ontario.cs`, `TileRewriter.FarSide.cs`

- `SignalPlan.FarSide` (style bit 128) and `OverheadKind.MastArm`; `SignalPoleColour.Galvanised`.
- Primary heads over the lanes on a mast arm from the **far-right** corner, 12 m (15 preferred) to 55 m past the stop
  line, a head per through lane over the 1/2-3/4 point of its receiving lane (s. 5.3). Clearance 4.5 m least, 5.0 m
  desirable over lanes (we use 5.0); 2.75 m beside the road.
- Secondary head on the **far-left** corner, 5-22 m from the primary; on the mast pole when the far-left has no room.
- 300 mm lenses; backboards: traffic yellow preferred, dark green or black by local policy (London: black), a 75 mm
  yellow retroreflective border (s. 4.6).
- Pedestrian heads: bottom at 2.75 m or more; hand Portland orange, walker lunar white; countdown numerals 135 mm or more.
- Push buttons at most 1.1 m high, within 1.5 m of the curb (APS).
- RoadGen stats line "far-side mast arms (#2223)": arms, heads, corners shared, secondaries on the far-left, approaches out
  of the 12-55 m range, lanes out of the 14 m arm's reach.

## Markings (Book 11): `MarkingRules` (RoadGen `Meshing/`)

| Rule | Ontario | Swiss |
|---|---|---|
| Line width | 10 cm (s. 3.2.1) | 15 cm |
| Centre line | yellow (s. 3.3.1), `MarkingRules.CentreYellow` | white |
| No passing | two solid yellow, 10 cm apart (s. 3.3.2) | one solid white |
| Broken lines | 3 m / 6 m urban, 3 m / 9 m rural (s. 3.2.2) | 3 m / 6 m |
| Bike lines, their stop lines, bus lines | white (Book 18 s. 4.3) | yellow |
| Crosswalks | ladder: the bars closed by two 15 cm transverse lines (s. 4.3.4: 10-20 cm) | yellow zebra |
| Stop bar at a STOP | 45 cm (s. 4.2: 30-60 cm), where the Swiss paint give-way teeth | teeth |

`PaintEmitter.Emit` and `TransitionPaint` paint the centre line from the rules; `MarkingRules.Finish` recolours the Swiss
yellow and draws ladders and stop bars once every emitter has run (`TileRewriter`, where each tile's paint is gathered).
Readers that find zebras by `PaintType.YellowSolid` triangles (walkers, `KerbCheck`, the JSON export) still find them: the
type says "crosswalk bar", only the colour changed. Ladder bars stay 0.5 m / 0.5 m (OTM: 0.6 / 0.6, not changed yet).

## Signs (Books 5, 8, 1B): `OtmSigns` (TerrainFormat), `RoadSignBuilder.Ontario.cs`

| Sign | Size (mm) | Source |
|---|---|---|
| Ra-1 STOP | 750 across the flats (600/900/1200) | Book 5 s. 2.1 |
| Ra-1t ALL-WAY tab | 600 x 300 | Book 5 s. 2.1 |
| Ra-2 YIELD | 750 sides (900 fast roads) | Book 5 s. 2.2 |
| Rb-1 MAXIMUM | 600 x 750 | Book 5 s. 3.1 |
| Rb-79R NO RIGHT TURN ON RED | 600 x 900 | Book 5 |
| Rb-21 ONE WAY | 900 x 300 (600 x 1800 large) | Book 5 |
| Street-name blade | 200 high, white on green | Book 8 |
| 400-series guide | white on green | Book 8 |

| Ra-4 PEDESTRIAN X (Level 1 PXO) | 600 x 750, black X on white | Book 5 s. 4.2 p. 41 |
| Ra-5R/L PEDESTRIAN CROSSWALK (Level 2) | 600 x 750, black walking person on white | Book 5 s. 4.2 p. 42 |
| Ra-4t STOP FOR PEDESTRIANS tab | 450 x 600, under the Ra-4/Ra-5 | Book 5 s. 4.2 p. 41 |
| Ra-10 NO PASSING HERE TO CROSSING | 600 x 750, red top | Book 5 s. 4.2 p. 41 (not placed) |

Lower edge 2.0-3.0 m where people walk (Book 1B s. 12.3): 2.1 m. `PointPropType.OtmSign`, the kind in the variant, a
MAXIMUM's speed as `OtmSigns.SpeedBase + km/h / 10`. RoadGen maps the Swiss junction signs (`OtmSigns.Translate`): the
main-road diamond goes; the minor road's yield spot becomes what #2231's control says (`junction-control`). While RoadGen
builds, a give-way spot carries a hint in its variant's high bits (`OtmSigns.Hint*`, the Swiss size in the low four bits:
`RoadSigns.SizeMask`), set by `TileRewriter.OtmSignHints` right after `ControlPlanner.Decide`: STOP on a Stop arm, STOP +
ALL-WAY under an all-way stop (its through arms get spots of their own), YIELD on a tagged give-way arm, no hint (STOP) where
nothing was decided. A lit approach with `ArmFlags.NoTurnOnRedSign` gets a hinted spot too; the layout puts it on the main
pole, which far side has none of, so `FarSideHeads` writes it on the mast-arm pole with its top at the heads' bottom
(Book 5: Rb-79R by the signal it governs). Translate turns hints into kinds in `ProfileSigns`.

### Pedestrian crossovers (Book 15, Book 5 s. 4.2): `PxoMarkings` (RoadGen `Meshing/`)

From #2231's `PointPropType.Pxo` props (the walk line's middle, its heading, its length): a ladder `PxoRules.CrosswalkM` = 3 m
wide along the road, 0.6 m bars and gaps 0.3 m in from the road's edges, made as a zebra's yellow triangles so
`MarkingRules.Finish` whitens them and adds the ladder's two lines (and walkers and `KerbCheck` find them); a row of shark
teeth `PxoRules.YieldLineM` = 6 m before it over each way's half (Book 15 s. 6.2.4.3), added after `Finish` (which makes
junction teeth stop bars); four sign assemblies, each way's right and left kerb, 1 m upstream of the crosswalk (Book 5:
within 2 m) and 0.6 m out (at most 4 m): Ra-4 over Ra-4t on Type A, Ra-5R/L over Ra-4t on B-D, a dark two-lamp flasher bar
under the tab where `PxoVariant.Beacons` (A-C). A `crossing_ref=pxo*` row gets no zebra of its own (`CrossingNodes`).
The Ontario test region (`--rules ontario`) adds OSM rows for an all-way stop on J3, NO RIGHT TURN ON RED on J1's west
approach and a Type C crossover 250 m west of J1 (`SignalTestRegion.OntarioControlRows`); it writes 3 STOP + ALL-WAY, one
Rb-79R on J1's far-right mast pole, one ladder, two yield lines and four Ra-5 assemblies.

## Furniture: `OntarioFurniture.cs` (models only, World / Ontario furniture)

- Wooden distribution pole: 40 ft class 4 (10.4 m above ground), 8 ft crossarm, pin insulators, secondary rack,
  pole-top transformer; lines 35 m apart sagging 0.6-0.9 m.
- Cobra-head LED: davit on wooden poles at about 8 m; galvanised poles 9.1 m with a 2.4 m arm, single and twin (Oakville's
  tables as the GTA proxy). London's local streets cap pole lights at 4.5 m (DSRM ch. 2 s. 2.5.3 item 13): not modelled.
- Hydrant: yellow barrel, outlet caps in London's flow-class colour (DSRM ch. 7 Table 7-3, class A green).
- Crosswalk bollard, generic bus-stop pole.

## Not verified / not done

- UNVERIFIED: the Ra-5 pictogram (a walking person over bars, simplified); the tab's gap under its sign (25 mm); backboard size; blade letter height; the STOP post's red strip length; wooden pole heights in London; the
  cobra-head davit height; the yellow hydrant barrel (only bollards are "hydrant yellow" in the DSRM).
- Not done: placement of furniture, speed and ONE WAY signs; street-name blades (no street names in the road data yet);
  the PXO's Ra-10 NO PASSING sign 30 m upstream, Type A/B overhead signs, flashing (the flashers are dark), the yield
  lines on a one-way road (each way's half is drawn), a ladder following a curved road (drawn straight and flat at the
  middle's height); grass boulevards (a P2 cross-section rule); the NA hand icon and live
  countdown digits in the pedestrian head (static dark digits, the standing figure used for the hand).
