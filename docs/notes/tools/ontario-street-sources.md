# Ontario street look: sources and numbers (#2223, P6a of #2183; #2242, P6a-2)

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
| OTM Book 18 Cycling Facilities | Dec 2021 | https://otc.org/wp-content/uploads/2022/01/OTM-Book-18-Cycling-Facilities-2021.pdf (404 by Dec 2026; mirror https://altago.com/wp-content/uploads/cwug-OTM-Book-18-Oct-5-2021-Digital-final-1.pdf, over 10 MB, not read for #2323) |
| US MUTCD 11th ed. Part 3H (colored pavement; s. 3H.06 green) | 2023, rev. 1 | https://mutcd.fhwa.dot.gov/pdfs/11th_Editionr1/mutcd11theditionr1hl.pdf (read through https://roundabout-tech.github.io/mutcd-docs/part-3h-colored-pavement/) |
| NCDOT special provision "Green Bike Lane Pavement Markings" (the daytime green chromaticity box) | rev. 2026-04-21 | https://connect.ncdot.gov/resources/safety/Signing%20and%20Delineation%20Library/Green%20Bike%20Lane%20Pavement%20Markings.pdf |
| O.Reg. 402/15 (pedestrian crossover signs) | current | https://www.ontario.ca/laws/regulation/150402 |

## Signals (Book 12): `SignalBuilder.Ontario.cs`, `TileRewriter.FarSide.cs`

- `SignalPlan.FarSide` (style bit 128) and `OverheadKind.MastArm`; `SignalPoleColour.Galvanised`.
- Heads over the lanes on a mast arm from the **far-right** corner, 12 m (15 preferred) to 55 m past the stop line (s. 5.3).
  The corner is the left kerb of the exit straight ahead, and an exit carries lanes away (#2505: at Highbury Ave N and Oxford
  St E, 7 arms, the opposite carriageway, arriving only, was taken as the exit and a one-head arm hung from the median).
  Clearance 4.5 m least, 5.0 m desirable over lanes (we use 5.0, to the lowest backplate of the arm's tallest stack).
- **The user's heads (#2242, from the MTO Driver's Handbook "Traffic lights"; `docs/plans/ontario-london.md`)** override
  Book 12's head per lane and far-left secondary: **two heads per approach**, hung over the road only (none on poles), over
  the approach's lane halves (a lone lane: its two edges). A protected left is a **4th section under the left head's ball**
  (left arrow, amber or green, dark otherwise: `SignalPlan.ArrowSection`), a right arrow likewise under the right head; no
  separate turn heads. Kinds in `OverheadHead.Moves`: `NaHeadKind` (`LeftHead`, `RightHead`, `OwnLeft`, `Transit`); the groups
  from #2246's `SignalPlan.HeadsOf`, so the cycle stays the plan's. Lamps are instance colours: the 4th section is an amber and
  a green lens in one place, the lit one drawn over the dark one; NA arrows are lit on black in every colour (no masked disc).
- **BRT (Highbury Ave N)**: the left lane's own 3-section left-arrow head (red, amber, green arrows), and over the centre bus
  lane two ball heads 1.0 m apart on the transit group under a TRANSIT SIGNAL plaque (750 x 450 mm black-bordered white:
  its size is not in Book 12, taken). The pair hangs higher by its plaque.
- Viewer: Terrain > Traffic light > "Ontario heads, 2-5" (each MTO display held: `RoadProps(hold:)` stops the lamps) and "BRT".
- 300 mm lenses; backboards: traffic yellow preferred, dark green or black by local policy (London: black), a 75 mm
  yellow retroreflective border (s. 4.6).
- Pedestrian heads: bottom at 2.75 m or more; hand Portland orange, walker lunar white; countdown numerals 135 mm or more.
- Push buttons at most 1.1 m high, within 1.5 m of the curb (APS).
- RoadGen stats line "far-side mast arms (#2223)": arms, heads, corners shared, BRT approaches with an own left head and
  with a transit pair, approaches out of the 12-55 m range, heads out of the 14 m arm's reach.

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
| Broken centre line (#2441) | none: one solid yellow line (`SolidCentre`; the user's London playtest; s. 3.4 p. 35 lists a single solid yellow among the dividing lines) | broken white |
| Bus lane surface (#2441) | red between its lines (`BusLaneRgba` = `BusRed`, `PaintType.BusSurface`; the user, as Toronto's RapidTO and US MUTCD 11th ed. s. 3H.07, not read; Book 11 (2000) has none: a white diamond, s. 3.9 Fig. 38, and only yellow or white surfaces, s. 3.12 p. 103) | none |
| Guide lines through a junction (#2441, #2516) | only between two lanes of one turn (`TurnGuidesOnly`, asked through `MarkingRules.PaintsGuide`; s. 3.8 "Guide Lines" p. 80: where more than one lane serves one turning movement). #2516 gated every writer, not only the junction cores: the priority writer's edge guides and centre line across a side street's mouth, the pair guides between two through lanes, the guides past a pocket and along a widened lane, a single left lane's guide (main's London had 1,844 such lines in 257 of 444 leaves). s. 3.4 agrees: dividing lines "discontinued through major roadway intersections" (p. 35), lane lines "normally break at intersections" (p. 39), edge lines "must not be continued through intersections" (p. 41); `TwoWayLeftTurnLaneTests.Ontario_junctions_keep_only_the_guides_of_turns` | every guide the junction rules draw |
| Bike lane through a junction (#2441) | not marked, no crossride (`BikeJunctionMarks`; s. 3.9 "Bicycles" p. 89: the bike lane's line ends before the cross street) | yellow dashes, red conflict |
| Lane-use arrows (#2441) | only turn-only lanes and odd shares: none on through, through+right in the rightmost lane, through+left in the leftmost (`ArrowsWhereUnexpected`; s. 3.12 "Symbols" p. 104: turn bays, a through lane becoming a turn lane) | every lane with moves |
| Arrow shapes (#2505, #2513) | Fig. 53 p. 110's three, their outlines read off the PDF's own vector paths (page 110, PyMuPDF `get_drawings`) and scaled by its 15 x 30 cm grid: through 6.90 m (0.27 m shaft, 0.74 m head), turn 5.98 m (head square to the side, 1.35 m across), through+turn 9.71 m (1.60 m across); a left one is its right's mirror. `Finish` redraws every SSV arrow at its tail, way and slope (`OtmArrows`, `PaintEmitter.OtmArrow`), its front where the SSV front was (5 m short of the stop line, Bern's; OTM gives no distance), so a longer one reaches further back. TAC's MUTCDC figures are paywalled, not used. Model viewer: Terrain > Lane arrow | SSV 6.06: wide short heads, a turn's 45 degrees forward, which read as straight on in the trailer |
| Solid centre before a stop line (#2505) | one line where the street's own is one (Fig. 8 (b): a two-way low-speed urban street, one yellow line); double only on streets of four lanes or more (`TransitionPaint`) | the Swiss rule |

Book 11 is the March 2000 edition (otcca.ca/otm/book-11.pdf, read as text with `pdftotext`); page numbers are its own.
`PaintEmitter.Emit`, `TransitionPaint` and the explicit sections (`TileRewriter.Explicit`, #2441: they painted a white centre) paint
the centre line from the rules; `MarkingRules.Finish` recolours the Swiss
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
| Rb-78 STOP HERE ON RED SIGNAL | 600 x 900 (one size), black on white, the arrow down to the left | Book 5 Dec 2021 p. 207-210 |
| Street-name blade | 200 high, white on green | Book 8 |
| 400-series guide | white on green | Book 8 |

| Ra-4 PEDESTRIAN X (Level 1 PXO) | 600 x 750, black X on white | Book 5 s. 4.2 p. 41 |
| Ra-5R/L PEDESTRIAN CROSSWALK (Level 2) | 600 x 750, black walking person on white | Book 5 s. 4.2 p. 42 |
| Ra-4t STOP FOR PEDESTRIANS tab | 450 x 600, under the Ra-4/Ra-5 | Book 5 s. 4.2 p. 41 |
| Ra-10 NO PASSING HERE TO CROSSING | 600 x 750, red top | Book 5 s. 4.2 p. 41; 30 m before each approach on the right (O.Reg. 402/15 s. 4(3)) |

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
wide along the road, 0.6 m bars and gaps (`MarkingRules.CrossingBar/CrossingGap`, Book 15 s. 6.2.4.5 Fig. 12; a junction's ladders too, Swiss 0.5/0.5 by SSV Art. 77) 0.3 m in from the road's edges, made as a zebra's yellow triangles so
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

### P6a-2 (#2242): the crossover's gaps

- One-way road (`PxoVariant.OneWayAlong/Against`, from the source line's one-way and the plan's direction): one row of teeth
  over the whole width (Book 15 Fig. 11), assemblies for its traffic only.
- Ra-10 30 m before the crosswalk on each approach's right, along the plan (`TileRewriter.Control`, `AlongPlan`).
- Overhead (`SignalBuilder.PxoOverheads`, drawn by `RoadSignBuilder`): Level 1 (Type A) a Wc-20 X 0.9 x 0.4 m on yellow with a
  300 mm beacon 0.3 m past each end; Type B an Ra-5 with a flasher bar under it; the sign's lower edge 4.6 m over the road
  (O.Reg. 402/15 s. 4: 4.5 m at least), on a pole 0.9 m behind each approach's kerb 2.5 m before the crosswalk, reaching over
  that way's half (the whole road when one-way).
- Flashers (`SignalBuilder.Lamps.Beacons`, `SignalLamps.ProcessBeacons`): any `FootPlayer` (bots too) within half the walk line
  plus 3 m starts them for the line's length at 1 m/s plus 5 s; the two lamps of a pair alternate each 0.5 s. Instance colours
  only, never a mesh rebuild.

## Street furniture, names, blades (#2242): `TileRewriter.StreetLook.cs`, `PointPropType.StreetFurniture`

Placed on whole lines in the block frame (`CollectStreetLines`, `PlaceStreetLook`) where the profile's `StreetLook` is Ontario:

| What | Rule | Source |
|---|---|---|
| Wooden poles | 40 m apart on the drawing's left of local straight ("grid") streets (straightness 0.985 over 80 m: the stand-in for pre-1970, ODB has no years), every other with a cobra head, wired to the previous one (`StreetPieces.Wired`) | London's older districts; spacing unverified |
| Steel lights | right side, 40 m on arterials (class Major and up, or 11 m wide), 55 m on locals; staggered on the left too on two-way arterials 13 m wide | TAC lighting practice, unverified |
| Light colour (#2470) | the cobra heads lit at night in 4000 K neutral white (`StreetLights.Led`), lens and pool, the Swiss lamps left out | Oakville's street-lighting standard (4000 K ± 250 K), Barrie's spec R300C (4000 K), the MTO's draft DEB-EED-2025-01 (new LED highway lighting at most 4000 K); no London source found |
| Hydrants | 150 m on the right | London DSRM ch. 7 |
| Offset | 0.6 m behind the kerb | Book 12 s. 5.6 |
| MAXIMUM | 35 m after a junction where the street is posted (arterials, or a limit unlike the profile's urban one), 100 m streets at least | Book 5 s. 7 |
| ONE WAY | a pair at each junction end of a one-way street that is not divided, 2.5 m in | Book 5 s. 9 |
| Name blades | two on one corner pole where differently named streets meet, 2.7 m and 2.95 m | London practice |
| Bus-stop poles | OSM `highway=bus_stop` where no timetabled totem stands within 25 m | OSM |
| Bollards | OSM `barrier=bollard` off the carriageway | OSM |

Names: OSM's `name` per way (`osm_names.tsv` beside the overlay, `--cube-roads`) into the tile's `RoadTile.Names` (`STNM`,
UTF-8), a blade's index + 1 in its flags above `OtmSigns.NameShift`; `TileCut.Renamed` moves it into the destination tile's
table. OSM furniture nodes: `osm_furniture.tsv` (on the region's TM). Nothing within 1.2 m of another prop, on a carriageway or
in a building. The game: `OntarioFurniture.Append` (with `StopBuilder`), lines between wired poles (three primaries, one
secondary, 1.2 % sag, none over 60 m), columns for collision; blades double-sided, the name shrunk to fit one line.

## Crossrides and boulevards (#2242)

- Crossrides (Book 18 s. 4.4.2): at far-side lights a riders' crossing gets white elephant's feet 0.5 m squares in place of
  the yellow dashes and no coloured surface (`TileRewriter.BikeCrossWrite`).
- #2323: at **every** junction of the Ontario profile, not only at far-side lights (`MarkingRules.Crossrides`): both junction
  writers (`BikeCrossWrite`, the old layout's `TileRewriter.Bikes`) paint no surface across the junction and white feet edges.
- #2323: green (`MarkingRules.BikeConflictRgba` = `ConflictGreen`, sRGB `4A9A3C`) where Ontario paints a surface: a bike
  lane's opening beside a right pocket (`TransitionPaint`, where the Swiss paint red) and a bike box (`ExteriorWrite`; the
  Swiss box has none, the user's Oct 17 rule). MUTCD 11th ed. s. 3H.06 para. 02 limits green to bike lanes, their extensions
  through junctions and through the weaving into a turn lane, two-stage turn boxes, bike boxes and detector backgrounds.
  The colour sits inside the daytime chromaticity box (0.230, 0.754), (0.266, 0.500), (0.367, 0.500), (0.444, 0.555)
  (NCDOT's provision; FHWA's own pages refused the connection): `4A9A3C` is x 0.314, y 0.515. The first pick `3F8F4E` was
  outside it (y 0.471).
- #2505 (the London trailer's stills): **no riders' lane or bike box nobody tagged.** The junction layout's "at the lights"
  rule (a through, left-turn and right-turn bike lane at every lit mouth, then a box or an advanced stop line) is the
  Swiss one; under `RulesProfile.BikesByRule` off (Ontario) the mouth adds none and `BikeStops` draws no box. OSM has no
  `cycleway=asl` in London and Book 18 leaves a box to the road authority. A tagged lane keeps its place beside a right
  pocket and its green opening. Dundas Place is `cycleway=shared_lane` (ways 466527664, 466431888).
- The 4 `SharkTooth` left on London's tiles are the 2 crossovers' yield lines (`PxoMarkings.AddYieldLines`, after `Finish`),
  not Swiss give-way teeth.
- Boulevards: `StreetPlanner.Boulevard` = 2 m grass between kerb and a 1.5 m sidewalk on streets below Major, where the room
  to the facade or next line holds both (London DSRM local/collector sections, unverified widths); `RoadSide.VergeDm` without
  a path, drawn by `RoadStreetSection.For`, stepped over by the walk lines.

## STOP HERE ON RED and ONE WAY arrows (#2438, the user's London playtest, 2026-12-16)

- Rb-78 at every signalled approach of a far-side (ontario) junction (`TileRewriter.StopHereOnRed`), not only where Book 5
  calls for it (an unusual or unclear stop point), by the user's rule: snow hides the line. On the drivers' right in line with
  the stop line (Book 5: right side, in line with the stop point; a second one on a one-way road's left or a median is not
  placed), 0.5 m past the carriageway, on a corner pole within 1.2 m. Its face: STOP HERE over the arrow and ON RED beside it
  (Book 5's text gives the arrow's direction and the left-side sign's mirror, not the drawing).
- ONE WAY arrows pointed against the traffic until #2438: RoadGen took (-fz, fx) for a viewer's right; the game draws in
  `RoadSignBuilder.Frame`, right = (fz, -fx). Checked on Queens Avenue (OSM way 26445203, one-way westbound): its far-side heads
  were right. `TileRewriter.OneWayArrow`, tests in `OntarioPlaytestSignalTests`.

## North American pedestrian heads (#2242, #2438)

Two 300 x 300 mm sections stacked in one yellow housing (#2438, the user's playtest: the countdown under the symbols): the hand
and the walking person overlaid in the upper lens, the countdown in the lower, each under its own visor; the housing's bottom
2.75 m over the walk. Book 12 (July 2024, s. 5.7 p. 163-166) allows the symbols overlaid, side by side or hand above person, and
prefers a separate countdown housing "immediately adjacent" to the hand, without saying where; under it is what London uses
(the user). UNVERIFIED: housing colour and visor shape (Book 12 does not set them; yellow kept from the P0 survey).

`SignalLamps` icons `Hand` (Portland orange), `NaWalker` (lunar white), `Countdown` (its own shader: seven-segment digits from
the instance's custom data, the seconds of `FlashingDontWalk` left, refreshed each whole second); Book 12 s. 2 p. 21-22, s. 5.7.

## Not verified / not done

- UNVERIFIED: the Ra-5 pictogram (a walking person over bars, simplified); the tab's gap under its sign (25 mm); backboard size; blade letter height; the STOP post's red strip length; wooden pole heights in London; the
  cobra-head davit height; the yellow hydrant barrel (only bollards are "hydrant yellow" in the DSRM).
- Not done: a ladder following a curved road (drawn straight and flat at the middle's height); poles by real building
  ages; London's 4.5 m pole-light cap on locals; push-button actuation by a bot's intent (a bot walking up starts them).
