# Lane audit: a built store's lanes per direction against OSM (#3360)

`TerrainPreprocessor --lane-audit STORE --cube-osm PBF [--out rows.tsv]` reads a built store's leaves and the PBF offline: no cut, no
Godot, about 4 minutes for London. It lists every car piece direction whose lanes differ from its own OSM way's, longest first. Each
row gives the place, length, class, direction, the store's range, OSM's count and lower bound, the way and its tags. Exit 1 when any
direction differs. `--lane-audit-check` runs the rules on a made-up place (`LaneAudit.SelfCheck`).

It is part of every London build's acceptance: run it on the new store and on the last accepted one, and look at what is new.

## Why

#3289's median join gave pieces the lanes of the way beyond a joined node. On Springbank Dr that meant 5 lanes southbound where OSM
has 2, and 2 northbound where it has 4. No check caught it; a hand-made table of the 104 median groups did. Lanes in the wrong
direction are worse than a gap, because traffic drives past them.

## Rules

- **OSM's count per direction** comes from `oneway` + `lanes`, or `lanes:forward`/`lanes:backward`, less `lanes:both_ways`.
  - A one-way street that tags a split keeps it: King St's contraflow bus lane is `lanes=3`, `lanes:forward=2`.
  - Untagged ways, and an odd two-way count without a split, are unknown and skipped.
- **Allowed to be missing from the store:**
  - turn-only lanes in `turn:lanes`: a tagged pocket is laid only near its junction, while the way tags it all along;
  - bus lanes in `lanes:bus`/`lanes:psv`, or marked `designated` in `bus:lanes`/`psv:lanes`. London's BRT loop (Queens Ave,
    Wellington St, Ridout St N: `bus:lanes=yes|yes|designated`, `lanes=3`) is built as 2 car lanes plus the bus lane, which is right;
  - a `busway` lane, or a cycleway that shares one.
- **The store's count per direction** comes from a transition's car lanes by travel at its two ends (wider than 1 m), else from the
  segment's attributes. The range runs from the fewest at an end, less that end's turn-only lanes (an inferred pocket), to the most at
  an end (a taper, a pocket opening).
- **A direction differs** when the two ranges do not meet.
- **Matching.** Each direction goes to the nearest parallel OSM way (within 20°) that carries traffic that way. The search starts from
  the middle of the direction's own half of the carriageway, so a divided road's piece meets its own carriageway's way. Motorway and
  expressway pieces match only motorways and trunks, ramps only links. Pieces under 8 m and roundabouts are skipped.

## London, main (ln3211, Dec 28 2026)

64 directions differ, 2.6 km of pieces:

- **Streets with fewer lanes:** 32 rows, the longest 60 m. Short pieces at junctions, and merged divided-road pieces (Wellington Rd
  42.972: a one-way `lanes=5` merged into a 2/2 piece). No whole block.
- **Streets with more lanes:** 20 rows. Divided roads whose merged piece carries the other carriageway's count (Wonderland S,
  Richmond, Fanshawe Park E, Oxford E). This is the same family as #3289's swap, and gets fixed with it.
- **Freeway:** 12 rows, 1.3 km. 1-lane links built with 2 lanes, and Highbury motorway pieces with an added lane outside a
  transition. These go with #3341 and #3354.
