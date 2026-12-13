# Geo buildings' years (#2226, P6b of #2183)

`GeoEras` gives each geo building (`tools/geo-buildings`) a `YearBuilt` that the house catalogue reads
(`terrain/ontario-houses`):

- **OSM `start_date`** where it is tagged (`ParseStartDate`): `1890`, `1890-05-01`, `~1890`, `1890s` (taken as 1895),
  `C19` (taken as 1850), `before 1900`. `OsmAreas` keeps the tag since cache version 3.
- **Otherwise, for a house, its lot pattern** (`Estimate`): what the houses within 70 m look like.
  - At least a quarter of them have 2+ storeys: the old city, 1895. If their median footprint is 165 m² or more,
    it is a new street of big two-storey houses, 2000.
  - Mostly bungalows with a median under 115 m²: postwar, 1955.
  - Mostly bungalows, bigger (the garage inside the footprint): the car suburb, 1975. At 240 m² or more, 2000.
- **Other uses** keep their tag, or 0. The catalogue reads them by size.

Nothing names a place, so the same rule reads any North American town. The stage reports
`geo years: N from start_date, M houses from their lot pattern; <era> <count>, ...`. `GEO_ERAS_CSV=<file>` writes each
house's lot features and year, for tuning.

## London's numbers (Dec 2026)

Only **5** of London's buildings carry `start_date`, so the lot pattern dates the rest. Garden sheds do not help: the
1970s suburbs have as many detached outbuildings per house (0.6-0.9) as the Victorian streets (0.55). The rule was
first written on them and put 75 % of Old North in the postwar era.

Measured on neighbourhoods of known age (boxes in latitude and longitude). The 2-storey share and the median footprint
are the median house's neighbourhood values. The last column is the share of houses the final rule puts in the right era.

| Neighbourhood (era) | 2-storey share | median m² | right era |
|---|---|---|---|
| Old North (1880-1930) | 0.38 | 120 | 67 % |
| Woodfield (Victorian) | 0.50 | 125 | 83 % |
| Old East Village (1880-1910) | 0.42 | 110 | 79 % |
| Wortley Village (Victorian) | 0.63 | 118 | 96 % |
| East end (postwar) | 0.13 | 96 | 78 % |
| White Oaks (1970s) | 0.05 | 135 | 82 % |
| Westmount (1970s) | 0.07 | 178 | 84 % |
| Huron Heights (1960s-70s) | 0.05 | 132 | 78 % (as 1975) |

The whole region: 17,062 houses in 1895, 9,915 in 1955, 26,380 in 1975, 6,544 in 2000.
