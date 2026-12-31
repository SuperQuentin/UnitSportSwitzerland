# Street look audit (street life S12, #2321)

Fixed street-level spots, shot after every street-life phase so that one look can be compared with the last
(`docs/plans/street-life.md`, epic #2250).

## Rerun

`tools/streetlook.sh <out_dir> [spot ...]` shoots the 19 spots (Servette and Eaux-Vives, two shop streets, since #2715):
- Cartoon, 2027-07-15, occasion none, clear weather, `--rings 3`; day at 11:00 on the fixed day (compares with the earlier rounds), night in its own launch on `--sun real` at 23:00, and dusk at 21:45 for Pâquis and Saillon (`DUSK`);
- eye height 1.7 m, plus 4.5 m (a first floor) at three spots;
- the player settings: 120 walkers, 35 cars, detail high, full render scale, FXAA. The guard's test profile turns
  walkers off and the detail down, so it is overridden; `PLAYER=...` replaces it.

It runs through the guard in turns of 6 spots (`GUARD_NEED_MB`, default 5000), **one launch per turn** that travels from
spot to spot (the queue's `at E,N` lines, #2716, `core/commands`); `PER_SPOT=1` starts the game at each spot instead
(same pictures: at most 0.07 % of the pixels differ, over three spots up to 90 km apart; 14 s more a spot on an idle machine,
minutes when starting is slow). 17 spots take 9 min; `SETTLE=4` (7.5 min) is enough without walkers and traffic:
- an exit of 75 (no RAM) requeues the turn's spots; a launch that ends early keeps the spots it finished, and the one it
  stopped at goes again after a first 137 (the RAM floor);
- spots with a night shot already are skipped, so rerunning into the same folder completes it;
- `sheet-day.png` and `sheet-night.png` hold one row per place type.

The spot table, with LV95 positions and yaws, is at the top of the script.

It shows the earth world, the game's default, since #2676; `FRAME=flat` gives the flat LV95 tiles of every audit before it
(never pair an earth shot with a flat one: the ground, the light and the far view differ). `LEAVES=` names other cube leaves.
A spot outside the leaves' LV95 range fails and its pictures are deleted (#2709): it would show the generated fill, not the place.

Tiles: `D:/UnitSportSwitzerland/terrain_chunks` (`CHUNKS=`). Those tiles predate S4's parking bays, so there are no
parked cars until the tiles are rebuilt.

## Baseline, Dec 15 2026 (main bbe3dbf81, after #2319 and #2330)

Shots: `E:/UnitSportSwitzerland/streetlook/main-bbe3dbf81/`.

All 17 spots were shot with the full settings. Rows marked "old" were first seen on the earlier low-detail run (`main-43d3023ff`) and were confirmed on this one.

Fix size: S = an hour or two, M = a day, L = a phase.

| Spot | What's wrong | Probable system | Fix |
|---|---|---|---|
| all | Not one parked car on a street (only a car park at Pâquis). | The D: tiles predate S4 (`PARK` bays): rebuild the tiles. | S (rebuild) |
| nyon-grandrue, carouge, lutry, la-oldtown, ge-oldtown | Old towns and Carouge show no shopfront, door or sign at street level, though S7 gives old towns a 95% shop share on main streets. | S7 `StreetShops`: the spots' cells, the "main street" test or the facade side; to investigate. | M |
| jussy | A small box with a roller door and a blank white plate over it. The red sign with a white cross on the house behind is a Swiss flag (S10), which is right. | Not S7: the plate colours are a #273 play shop's sign (`BankSigns`, blue for Sport), its `Label3D` letters showing as a white block; #2386. | S |
| ge-oldtown, ge-paquis, nyon-grandrue, carouge, lutry, la-oldtown | Long street-facing walls with no window or door, two to five storeys high (the largest "game" tell). | Fixed by #2385: no party-wall rule. They were whole blocks matched to a minor GWR record (annex, garage, works), which gave them no storeys or a garage stripe. In towns they are now read as buildings (`terrain/town-blocks`). The blank plinth band under the ground floor on a sloping street (Nyon) is now a stone base with cellar vents, or semi-basement windows in towns (#2423, `terrain/floor-lift`). | M |
| la-flon | ~~The right-hand building's ground and first floors are missing over a passage.~~ No passage (#2387): the building is closed in the data and from 1.5 m off. The eye stood 0.75 m beside the facade, and the shot camera's 1 m near plane (the spectator's) cut the wall within a metre ahead, so the next street showed through. Eye-level shots now take a player's 5 cm near plane (`ShotRunner.StreetNear`). | Shot runner, not the world. | fixed |
| la-flon | About 300 m of one identical facade (window rhythm, colour, height) along the street. Confirmed (#2387): one building in the data, EGID 2118554, two storeys and about 210 m along the street, drawn in one style; no facade is copied. | Facades: one style per long building; no bays, breaks or colour steps (with #2385). | M |
| cheserex, jussy, bretigny (old), iserables (old), ovronnaz-chalets (old), nyon-grandrue, ge-paquis | Grey lumpy paving covers yards, slopes and verges where grass, gravel or a narrow footway should be. Village lanes carry 2 m pavements. | RoadGen sidewalk and plaza fill, by settlement class (village: none or a verge). | M |
| la-oldtown, lutry, carouge, ge-oldtown | Terrain rises in mounds against the facades and over the pavement edge on sloped streets. | Terrain flattening under sidewalks and building plinths (follow-up of #2271). | M |
| lutry, nyon-gare | At night one lamp floods the whole lane or footway with a flat orange pool, too bright and too even. | S1 street lights: the light pool size and strength in narrow streets. | S |
| ge-paquis | At night an orange blob of light lies on the road with no lamp above it. | S1 street lights or a venue's open-door light (#134); to check. | S |
| ovronnaz (old) | A building-site container office and scaffolding at the roadside in a mountain village. | Building sites (#609) placed in a village centre. | S |
| iserables (old) | Dozens of white dots, some glowing, float in the day sky; gone at night. | Sky, or far glows drawn by day; #2396. | S |
| ovronnaz (old) | A thin vertical yellow streak in the sky, day and night. | A far billboard or glow; #2396. | S |
| iserables-east (old) | A large blank grey wall or terrain cut on the left of the street. | Retaining walls or terrain cuts with no texture. | M |
| ge-oldtown, hermance, jussy | Few things at the footway edge: no bins, bikes, planters or benches in the shot. | S6 clutter density by class (#2371 is moving it to the back edge). | S |

What already reads right:
- Café terraces (Pâquis).
- The new walkers and the people who stay, at day and night.
- Doors with steps and flower boxes in Hermance.
- Lit windows at night.
- Old-town setts and wall lamps.
- Trolleybus wires, cycle lanes and road markings.
- Avenue trees.
- Chalets, fences and hedges in the villages.

## Top gaps by city feel (Dec 15)

1. Street-facing walls with no windows or doors.
2. No shopfronts in old towns and Carouge.
3. No parked cars (tile rebuild).
4. Grey paving spilling over villages, and terrain mounds against facades.
5. Night lamp pools flooding narrow lanes.

Filed:
- #2385: blank walls;
- #2386: old-town shopfronts;
- #2387: the Flon passage;
- #2388: paving spill and terrain mounds;
- #2389: lamp pools;
- #2396: the sky dots and the streak.

Plan rows S14-S18 are in `docs/plans/street-life.md`.

## Round 3, Dec 17 2026 (main e57619d9f): villages first

Shots: `E:/UnitSportSwitzerland/streetlook/r3-real/` (day 11:00 and dusk 21:15, real sun) and `r3-e57619d9f/` (the same with the fixed sun).

Spots (20):
- 5 cities and towns from the table;
- 7 Geneva, Vaud and Lavaux villages: hermance, jussy, plus Gy, Coinsins, Grens, Grandvaux and Epesses;
- 6 Valais villages: iserables, ovronnaz-chalets, plus Saillon, Chamoson, Riddes and La Tzoumaz;
  (the `ovronnaz` and `ovronnaz-chalets` spots, at 2584_1110, are La Tzoumaz's centre in Riddes, not Ovronnaz: the register
  puts them in Riddes and real Ovronnaz in Leytron at 2579-2580/1116; the names are kept for this table's history, r7 adds
  real Ovronnaz on Route des Bains);
- Guarda (GR) and Trub (BE).

The new spots were picked from GWR entrances: the densest 100 m cell of the locality and its main street there.

Guarda and Trub are not on D:. They were built on E: for the round, with `MapSetup --bbox ... --download` and a `terrain_location.json` that kept the source data on D:. Their tiles were deleted after the round.

MapSetup gave them no buildings at first: `--buildings` points at the old `mapsetup_selection.gpkg` from October, which doesn't cover them. The fix was a second `--features-only` pass with `--buildings-gdb <sheet zip>` per new sheet.

**Night and dusk need `--sun real`.** Screenshot runs (`--shot`, `--shot-queue`) default to the fixed sun, which sets at 18:00 (`SunPath.DefaultModel`): its 21:30 is deep night, not a July evening (rounds before r7 took that for the real evening). The real sun at Geneva on 15 July: +2.7° at 21:00, −1.7° at 21:30, −3.8° at 21:45, −5.9° at 22:00, −13° at 23:00. Never compare a fixed-sun night with a real-sun one.

Top gaps, villages first. S22 colours, S23 plot edges and S24 signs were already in flight and are left out.

1. #2529 (S25): lowland and valley villages are built from the town block, with no farmhouse. Regional looks reach only mountain places.
2. #2530 (S26): vineyards are painted ground, with no vines or stone terraces (Lavaux Corniche).
3. #2531 (S27): lowland barns wear the industrial facade (red band, roller door, "GARAGE").
4. #2532 (S28): on sloping village plots, doors stand off the wall, one window is tilted, grey pads show under houses and a tractor hangs on a bank.
5. #2533 (S29): Guarda gets five-storey log chalets instead of Engadin houses.

Runners-up:
- building sites in village cores (scaffolding in a Grandvaux lane, a crane over Trub);
- the day-sky dots, still at Isérables (#2396);
- walkers walking into the camera at spots on a pavement.

## Round 4, Dec 22 2026 (main be5efc928): S25-S29 judged

The round-3 spots were reshot by day on main (21 spots). Dusk was skipped: round 3's dusk finding was only the shot tool's fixed sun. Out of `E:/UnitSportSwitzerland/streetlook/r4-be5efc928` (`-de` for Guarda and Trub, `-vines` for the Corniche).

Light settings were used because RAM was tight: `PLAYER="--walkers 60 --traffic 20 --detail high --render-scale 1 --aa fxaa"`, `RINGS=2`, `GUARD_NEED_MB=3000`. Guarda and Trub were rebuilt on E: from the sources already on D: (`MapSetup --no-download` plus the `--buildings-gdb` pass). D: had not been rebuilt, so zone signs and parking bays are missing there; that is not a gap.

Verdicts:
- **S25 farmhouses (#2529): partly closed.** Coinsins, Gy and Trub have farmhouses with barn ends. Two problems remain:
  - Hermance's terraced lane turned into windowless barn boards, a regression (S30).
  - The Valais valley cores are unchanged (S33).
- **S26 vines (#2530): closed.** The Corniche shows vine rows on posts and dry-stone terrace walls down to the lake.
- **S27 lowland barns (#2531): closed.** Gy's GARAGE box and banded sheds, Jussy's banded garage and Coinsins' remise are boarded barns on stone, with barn doors.
- **S28 slopes (#2532): partly closed.** The tractor and the grey pads are gone. Epesses' door still stands off its wall on the slope, with no path to it (folded into S31).
- **S29 Engadin (#2533): closed.** Guarda shows white Engadin houses with sgraffito bands, deep windows, a woodpile and a setted lane.

Top gaps:
1. #2569 (S30): the farmhouse dress blanks terraced village houses (Hermance).
2. #2570 (S31): village houses rise from raw grass; doors have no path or steps.
3. #2571 (S32): the villages are empty by day.
4. #2572 (S33): the Valais valley cores are still plain render.
5. #2573 (S34): town ground floors have no door or shop (Carouge).

Spots moved after round 4 (S31's worker, #2570): the Epesses and Saillon cameras stood inside a house (buildings #66 and #192), whose culled walls showed its own door from behind as a free-standing frame. That is what rounds 3 and 4 logged as "a door off its wall" (S28). Epesses is now at 2546992,1149088 and Saillon at 2580411,1113466. To check a spot: `--groundcheck --ground-tiles E,N --ground-at E,N` flags a point inside a solid and prints the nearest clear one.

Not filed: asphalt village cores (Hermance, Saillon) are covered by #2282, street ground from OSM surface tags, which is still open.

## Every street picture is taken on earth (from Dec 23 2026)

The game's default frame is `--frame earth`: the cube leaves, with `--leaves D:/UnitSportSwitzerland/test_b3/b4/terrain_chunks_cube` (B4, Geneva to Riddes) and `--chunks D:/UnitSportSwitzerland/terrain_chunks`. Rounds 1 to 5 were shot with `--frame flat --globe off`, which is a world players don't get. On earth, some phases are not built yet (village dressing S23/S31, village ground S17, vineyards S26, being ported). A gap counts only once an earth picture shows it.

Don't switch frames by appending `ARGS="--frame earth"` to a flat launch:
- `--frame` is last-wins (`GameSettings.ApplyCommandLine`), so that part works.
- `--globe off` is read first-wins (`CmdArgs.Value` takes the first occurrence), so a later flag cannot undo it.
Launch earth without `--globe off`.

## Round 5, Dec 23 2026 (main ef2ca9010): S30-S34 judged, 10 new spots

**Flat frame. Its verdicts and gaps are provisional until the earth reshoot in `r5-earth-ef2ca9010` confirms them.**


The round 4 spots were reshot by day on main after S30-S34 and #2575 (11 spots). Ten new spots were added that nobody had tuned for. The output is in `E:/UnitSportSwitzerland/streetlook/r5-ef2ca9010`: `cmp/` has r4/r5 pairs, and `gap-s35..s39-*.png` are the evidence sheets. The settings are the same as round 4: `--walkers 60 --traffic 20 --detail high --render-scale 1 --aa fxaa`, `RINGS=2`. D: was not rebuilt, so zone signs, steadier bays and OSM paving (#2282) are missing there; that is not a gap.

New spots, two of each kind. They are at eye height, on the street, all checked to be out of any house:
- **City:** Geneva, Rue de la Servette 2499452,1118551 yaw 63; Rue des Eaux-Vives 2501264,1117823 yaw -51.
- **Suburb or estate:** Le Lignon 2496267,1117554 yaw -47; Renens, Chemin de Sur la Croix 2535335,1154767 yaw -139.
- **Small town:** Coppet, Grand-Rue 2504080,1130191 yaw -35; Cully, Rue Davel 2545664,1148818 yaw 124.
- **Lowland village:** Anières, Rue Centrale 2506443,1125670 yaw 79; Genolier 2504820,1143870 yaw -60.
- **Mountain village:** Basse-Nendaz 2587717,1114199 yaw 115; Saint-Cergue 2501676,1144672 yaw -51.

How they were picked: a street index built from the D: address files, `addr_E_N.adr` (street → median entrance E/N and count). For each place, the densest 100 m entrance cell and its main street. The camera goes on the nearest at-grade centreline's edge on the entrance side, looks along the road, and is kept only if it is clear of every building outline (`BuildingOutline.Compute`). The scripts are on E: (`scratch/s4/r5/addr_index.py`, `spot/Program.cs`).

Verdicts:
- **S30 Hermance (#2569): closed.** The lane has windows, shutters and render again.
- **S31 doors and paths (#2570, #2575): partly closed.** At Nyon a door now sits on the paving, and at Riddes the door has its step. Chamoson's and La Tzoumaz's houses still rise from grass or humps. S31's moved Epesses and Saillon cameras now face a wall from 1 to 5 m and show nothing of the street, so they are reshot from La Place and Rue du Bourg.
- **S32 people in villages (#2571): closed.** Walkers or riders at Gy, Chamoson, Riddes, La Tzoumaz, Anières, Coppet and Cully. The Hermance and Coinsins frames are still empty; Hermance's lane is #2620.
- **S33 Valais cores (#2572): closed.** Saillon has stone masonry with red shutters, and Riddes and Chamoson have ashlar and quoins.
- **S34 town ground floors (#2573): pending.** The Carouge shot stalled (its tile never loaded, 1 fps on a busy machine) and is reshot. Nyon has a door on the ground floor now.
- **Regression:** glowing dots in the 11:00 sky (S35).

New spots, does it feel real, and the first thing that breaks it:
- **Servette:** a city, almost. The junction asphalt is a patchwork of greys (S38), and the square beside it is lumpy (S37).
- **Eaux-Vives:** yes, a real city street: trolley wires, balconies, people. The first break is minor: the ground floors are plain.
- **Le Lignon:** no. A window grid on a white cliff over a bare lawn (S39).
- **Renens:** yes, a suburb, with fences and gardens. The first break is the grey wedges along the embankment (S37).
- **Coppet:** no. One whole side of the Grand-Rue is a sheer blank wall (S36).
- **Cully:** yes, a small town, with setts and a jeweller's. The first break is the paving swelling over a hump, with a bare wedge beside it (S37).
- **Anières:** yes, a village, if plain.
- **Genolier:** yes, a village edge; the embankment cuts are a little raw.
- **Basse-Nendaz:** yes, a mountain village, with chalets, a stone wall and a slope.
- **Saint-Cergue:** yes, a Jura village edge, with fences and spruce.

Top gaps: S35 #2671, S36 #2672, S37 #2673, S38 #2674, S39 #2675.

Not filed: pedestrian areas mapped as polygons could not be judged, because D: has no OSM surface layer yet. Look at them again after the D: rebuild.

## Round 5 on earth, Dec 24-25 2026 (main ef2ca9010, then r6 on main 82498a4bc)

The round 5 spots were reshot on earth (B4 leaves, 2027-07-15 11:00). The per-spot table is `E:/UnitSportSwitzerland/streetlook/r5-earth-ef2ca9010/table.md`, and r6's pictures are in `r6-earth-82498a4bc`. Long launches there can run out of memory or stop with "not complete", so `scratch/s4/r5/run-r6.sh` runs one guarded launch per spot and retakes once.

- **Sky dots (S35, #2671):** none at any valid earth spot, so it was closed as flat-only.
- **Le Lignon (S39, #2675):** confirmed on earth, the same window-grid cliff. The earth leaves need their address section (doors) before an estate reads as one; D:'s B4 leaves predate it.
- **Paquis, Rue du Môle (r6):** the kerbside bays are filled on earth.
- **Eaux-Vives (r6):** the olive carriageway and the blank right-hand wall are gone on main.
- **Coinsins (r6):** the Vaud arched timber barns are back (#2721). The yard is still paved (#2686).
- **Cully (r6, S37 #2673):** the lane is cobbled to the walls, but a pale hump remains where it meets the side pavement.
- **Servette (r6):** still grey and white, with no stone plinth band and only thin balcony tabs.
- **Walkers on earth:** none stand at S1's walker places at any spot, although earth has about as many places as flat.
- **Traffic on earth:** 35 cars per focus gives 1.2-1.7 cars per km in a Geneva disc, too few for a city (S42).

## Why Servette and Eaux-Vives looked plain on earth (Dec 27 2026, #3031, #3036)

The cause was traced block by block. The game's look rules were run on the 18 solids ahead of the two cameras (within
160 m) from three sources:
- D:'s flat tiles;
- D:'s B4 leaves;
- 21 leaves rebuilt headless with main over a Servette/Eaux-Vives box.

The rules are `BuildingPlace`, `RegionalLooks.PlaceOf`/`Pick`, `FacadeColours.Of`/`EraOf`, `TownBlocks.DressOf` and
`Balconies.StyleOf`, after `TownBlocks.Apply`. The box was rebuilt with `--cube-buildings ... --settlement-tiles
D:/UnitSportSwitzerland/terrain_chunks`, then `--cube-addresses`. Each solid's class, canton, colour, era, dress, look
and balconies were printed and compared.

**Colour, era, dress and balconies: data, cured by the rebuild.** On B4's leaves 13 of 18 solids read CityResidential
where the tile reads CityCentre: those leaves predate #2786's settlement section. The class picks an undated block's
era, so Servette's 1011327 is Postwar grey on flat and Modern terracotta on B4. On the rebuilt box, all 18 match the tile.

The r5 flat picture's terracotta and cream were seed draws from before #2721, which seeds each building from its Earth
id. They do not come back. Earth after the rebuild matches today's flat.

`TownBlocksOnLeafTests.A_leaf_with_its_settlement_section_picks_the_same_look_as_its_tile` keeps this on a small
fixture, and fails for a leaf without the section.

**The plinth band and cellar windows: code.** `FloorLift.Apply` never ran on leaf stand-ins. #3031 lifts them in
`LeafStand.Make`, and `--leafliftcheck` measures it:
- Lausanne: 1379 of 1688 buildings lifted, 0.19 % of 5942 doors worse;
- Geneva: 1638 of 1983 lifted, 0.18 % of 11,614 doors worse;
- the lift itself costs about 110 ms a leaf.

**Eaux-Vives' plain blocks on the right: the register.** They are filed as works or warehouses (GKLAS 1251/1252), and
`FacadeColours` rendered only homes, shops and public buildings. #3036's `TownWorks` renders such a block in a town row
or among homes. The long yellow block on the left (1013562) already had its yellow, interwar dress and sills; they do not
read at 100 m.

## Round 7, Dec 27-28 2026: the staged rebuild (S3), then main

Shots:
- `E:/UnitSportSwitzerland/streetlook/r7-staged-548907723/`: the six spots that were the swap's picture check, on S3's staged leaves;
- `r7-staged-2eaa7da10/`: the other spots on the same leaves, nights on the real sun;
- `r7-main-25b6dd568/`: Chamoson, Isérables and Ovronnaz again on main, after #3317 and #3247.

New spots in `streetlook-r7.sh`: works-eauxvives, mermillod (Cardinal-Mermillod 36-40), five lit junctions (`lights-*`),
Isérables, the real Ovronnaz (Route des Bains; the old "ovronnaz" spots are La Tzoumaz), La Tzoumaz and Versoix.

| Spot | What's wrong | Owner | State |
|---|---|---|---|
| gy | Two purple 0.5 m cubes floating beside a house and a tree crown. | The Cartoon fruit tree's plums. | fixed, #3233 |
| iserables, new-nendaz | White dots and discs in the day sky. | `ThermalCues`, the glider's rising-air specks, shown to everyone. | fixed, #3247 (pilots only); gone on main |
| ge-paquis (night) | The office block is a wall of light: every window lit, one colour. | Night windows by use. | #3288 |
| ge-paquis (night) | A lamp's light pool on the road with no lamp in view. | S1 street lights (as in round 1). | open |
| nyon-grandrue | The corner shop's lit windows stand behind a bare green slope that reaches the sill: no pavement before the shop. A dark grass patch in the square in front. | S2 paving. | S2's list |
| epesses-place | Both sidewalks end in mid-air, 20 cm slabs over grass where the slope falls away. The lane meets the facade on grass. A roof seam stands up between two roofs of one house. | S1 slope bases, S2 paving; S3 joints. | open |
| iserables | The valley-side sidewalk runs along the drop with no wall or railing under its edge. | S2 low walls. | S2's list |
| new-nendaz | The right sidewalk ends square into grass where the street widens. | S2 paving. | open |
| coppet-wall | A raised 15 cm slab before a garage door, square to the facade, not to the street. | F door steps. | open |
| chamoson | The tall stone house on the right still shows broad bare-stone patches through its plaster on main (with #3317). A low wall stands loose on the grass beside the pavement. | Plaster; S2 low walls. | open |
| saillon-bourg | One far house with bare stone through its plaster, about 1 in 12 houses in view (under the 1-in-8 line). | Plaster. | kept |
| ~~works-eauxvives~~ | ~~The junction cap a lighter grey triangle than the street; a corner sidewalk's raised end face over the road.~~ | | struck |
| lights-acacias, lights-2500530, lights-2499087 | No head facing the approach in view. | #3395: 13 such approaches counted; 4 now take a mast arm, the 9 others have a [WARN] line (#3415). | #3395 |
| lights-acacias, lights-2538291 | The red cycle band runs mid-carriageway, and crosses the yellow zebra, with bike dashes over the yellow lines. | S3 crossing bands. | open |
| lights-2500347 | Loose white paint shards (a wedge, stop-line pieces) by the tram pole. | RoadGen paint on a tram junction. | open |

Clean: carouge (shop doors and awnings; one walker's bucket-shaped hat), mermillod, new-servette, paquis-bays,
saillon-bourg, new-stcergue, new-genolier, ovronnaz (no yellow streak), versoix. Nights on the real sun read right: 23:00
is night with stars and lit windows, Saillon at 21:45 is blue-grey dusk, Pâquis at 21:45 has a violet sky.
