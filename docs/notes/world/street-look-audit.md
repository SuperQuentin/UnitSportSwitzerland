# Street look audit (street life S12, #2321)

Fixed street-level spots, shot after every street-life phase so that one look can be compared with the last
(`docs/plans/street-life.md`, epic #2250).

## Rerun

`tools/streetlook.sh <out_dir> [spot ...]` shoots the 17 spots:
- Cartoon, 2027-07-15 at 11:00 and 21:30, occasion none, clear weather, `--rings 3`;
- eye height 1.7 m, plus 4.5 m (a first floor) at three spots;
- the player settings: 120 walkers, 35 cars, detail high, full render scale, FXAA. The guard's test profile turns
  walkers off and the detail down, so it is overridden; `PLAYER=...` replaces it.

It runs through the guard in turns of 6 spots (`GUARD_NEED_MB`, default 5000):
- an exit of 75 (no RAM) or a first 137 (the RAM floor) requeues the spot;
- spots with a night shot already are skipped, so rerunning into the same folder completes it;
- `sheet-day.png` and `sheet-night.png` hold one row per place type.

The spot table, with LV95 positions and yaws, is at the top of the script.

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
- Guarda (GR) and Trub (BE).

The new spots were picked from GWR entrances: the densest 100 m cell of the locality and its main street there.

Guarda and Trub are not on D:. They were built on E: for the round, with `MapSetup --bbox ... --download` and a `terrain_location.json` that kept the source data on D:. Their tiles were deleted after the round.

MapSetup gave them no buildings at first: `--buildings` points at the old `mapsetup_selection.gpkg` from October, which doesn't cover them. The fix was a second `--features-only` pass with `--buildings-gdb <sheet zip>` per new sheet.

**Dusk needs `--sun real`.** Screenshot runs (`--shot`, `--shot-queue`) default to the fixed sun, which sets at 18:00 (`SunPath.DefaultModel`). A 21:15 shot is then deep night. The real sun gives the July sunset, which reads right. The table's 21:30 "night" is fine either way.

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
