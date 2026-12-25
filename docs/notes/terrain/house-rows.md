# House rows: one solid, many houses (#2711, S40)

swissBUILDINGS3D often draws the houses of an old street as one solid: Coppet's Grand-Rue is twelve houses in
one record, so the game dressed 100 m of twelve houses in one colour and one window rhythm. The GWR register
still holds each house with its own door. `HouseRowRule` (`tools/TerrainFormat`, Godot-free) reads which solids
are rows and which houses stand in them; the mesh builder then gives each house its own stretch of the street wall.
The solid, its roof and its collision stay as they are.

## Which solids split (`HouseRowRule.Read`)

The doors on a solid come from `TownBlockRule.DoorOwners` (the same matching #2672's town-block rule uses:
entrances within reach of a wall, EGID 0 and sub-numbered `Secondary` doors skipped). Counted per distinct
other EGID, with year and class from address format v2 (#2724, `EntranceYear`, `EntranceClass`):

| Verdict | When | Split |
|---|---|---|
| Whole | fewer than 3 other buildings (a pair of semi-detached houses stays one) | no |
| Complex | fewer than 60 % of them are street buildings (`EntranceClass.StreetBuilding`: dwellings, shops, offices, hotels) | no |
| NoYears | fewer than 2 known years | no |
| OldRow | median year before 1920 | yes |
| OneDesign | years spread 5 or less, or from 1960 with one class and 12 or less (an estate built in phases) | no |
| MixedYears | everything else | yes |
| OldRecord | no class known (a v1 address file): the solid's own year is before 1920 and its kind is not Industrial, Civic, Commercial or Sacral | yes |

Years are compared by their range, never by the period's middle: GWR period 8011 ("before 1919") has its middle
in 1709. Spread = latest range start minus earliest range end, never below 0.

Measured with the rule itself over the 626 Vaud and Geneva tiles and S3's full v2 address set (#2775, 622 tiles;
3,521 solids with 3+ other plain-numbered doors, km = their street-facing wall): 638 old rows (95.0 km) and 897 mixed
(188.9 km) split; 1,753 one design (126.9 km), 209 complexes (25.2 km), 18 without years and 6 whole left whole.
The v1 fallback (no class in the file: the solid's own year before 1920) splits 197 of the 638 old rows (28.4 of
95.0 km, 30 %) and 34 mixed (6.8 km); it also splits 33 solids the full rule leaves whole (2.9 km: 26 complexes,
7 one design). Three sets of ten random mixed rows were read by hand: the first had 3 wrong or weak calls (fixed by
the phased-estate and complex rules), the second none, the third 2 partly right (a block of stairwells of one design
beside other years), fixed by `JoinDesigns`. Le Lignon's long block (2496_1117 #146, 64 stairwells) read mixed: 13 of
its stairwells are dated before 1919, 1946-1960 or 1996-2000 in the register. A slab of 12+ dated houses, 75 % of them
dated to 10 years or better within one 12-year window, is one design (`CoreShare`, `CoreHouses`); it moved 13 solids
(5.6 km) from mixed to one design. Not for shorter rows: of ten such rows, four had a real house of another age at the
end (1896 beside a 1966 block), which keeps its own stretch.

Neighbours of one design share a stretch (`SameDesign`, `JoinDesigns`): same known class, both from 1920, each year a
year or a period of at most 10 years, within 5 years of each other. Old houses never join.

## Where the cuts go (`HouseRowRule.Stretches`)

Along one street-wall run (`Along`: a door within 3 m of the run, projected onto it), each house sits at the mean
of its doors. Between neighbouring houses the cut lies halfway, moved to the nearest gap between window columns
(a multiple of the run's column width). A cut keeps `DoorClear` (0.7 m) from every door of the houses on both sides; if
no window gap does, it stays halfway, and with no room at all (a house's door between its neighbour's doors) the houses
share one stretch, so no door lands in a joint or in its neighbour's colours. A cut that would leave less than one
column on either side is skipped and the narrow house joins the next stretch. A run with no doors is one stretch of house -1 (the solid's own look).
`Rows` lists a tile's rows with their houses sorted by EGID, so every peer, flat or earth, cuts the same.

## Mesh (pending #2721)

Each stretch takes its own wall colour, shutters and window rhythm, seeded from `BuildingPlace.Of(tile, bi).Seed`
mixed with the house's EGID, plus a downpipe or thin joint at each cut. Earth reads the doors through E's
leaf address kind (#2708).

## Shop fronts stop at the joints (#2715)

`HouseRows.Read` puts the row's houses on the tile (`BuildingTile.Houses`, never in its bytes) where every peer loads it:
`CachingChunkSource.ReadTownBlocks` for a flat tile, `LeafStand` for a leaf's stand-in, both before the doors are laid.
`BuildingFootprint` takes the joints from `BuildingMeshBuilder.HouseJoints`: glass ends 0.3 m short of one, and no unit door
stands across one. Server and client must read the same address file, or their doors differ.
