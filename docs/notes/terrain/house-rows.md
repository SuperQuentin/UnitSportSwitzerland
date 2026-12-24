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

Measured over the 626 Vaud and Geneva tiles (3,521 solids with 3+ other plain-numbered doors): 659 old rows
(96 km of wall), 946 mixed (197 km) split; 1,703 one design, 61 phased estates, 133 complexes, 19 without years
left whole. Two sets of ten random mixed rows were read by hand: one set had 3 wrong or weak calls, which the
phased-estate and complex rules fixed; the second set was all right. The v1 fallback covers 225 of the
659 old rows (34 of 96 km).

## Where the cuts go (`HouseRowRule.Stretches`)

Along one street-wall run (`Along`: a door within 3 m of the run, projected onto it), each house sits at the mean
of its doors. Between neighbouring houses the cut lies halfway, moved to the nearest gap between window columns
(a multiple of the run's column width). A cut that would leave less than one column on either side is skipped and
the narrow house joins the next stretch. A run with no doors is one stretch of house -1 (the solid's own look).
`Rows` lists a tile's rows with their houses sorted by EGID, so every peer, flat or earth, cuts the same.

## Mesh (pending #2721)

Each stretch takes its own wall colour, shutters and window rhythm, seeded from `BuildingPlace.Of(tile, bi).Seed`
mixed with the house's EGID, plus a downpipe or thin joint at each cut. Earth reads the doors through E's
leaf address kind (#2708).
