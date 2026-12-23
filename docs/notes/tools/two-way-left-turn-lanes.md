# Two-way left-turn lanes (#2516)

Ontario's centre "suicide lane" (OTM Book 11 Fig. 34, p. 82; s. 3.12, p. 104). Both directions use it to wait to turn left.

- **Model:** a `StripKind.TurnLane` strip (text code `turn`, design kind `turnLane`) between the two directions of an explicit section. It has travel 0, so the lane graph and car graph leave it out. It is flat asphalt, not raised like an `Island`.
- **Source:** `OsmRoads.TurnLane.cs`, Ontario streets only, built the same way as #2439's merged medians (the overlay's `profile` column).
  - Read from `lanes:both_ways` ≥ 1, `turn:lanes:both_ways` with `left`, or `centre_turn_lane=yes`.
  - **Not inferred.** A 23-point aerial sample of London's arterials (Dec 2026) found a centre lane at 2 of 2 tagged ways, 1 of 10 untagged odd lane counts and 0 of 10 untagged even ones. Most of London's odd counts are a double yellow plus a left pocket that OSM counts as a lane. London tags 17 ways, mostly Oxford St.
- **Paint:**
  - Each edge: a broken yellow line (3 m line, 3 m gap) on the lane's side and a solid one on the through lane's side. On explicit pieces: `TileRewriter.ExplicitPaint`. On approaches: `TransitionPaint` styles `TurnLaneLeft` / `TurnLaneRight`.
  - Arrow pairs: two `PaintArrow.Left` arrows tail to tail, 3 m apart, on pieces of 20 m or more (`TileRewriter.TurnLaneArrowMinLength`; a pair is 16 m of paint, and London's lanes come cut at every side street and junction approach), about every 75 m. The network stage logs `two-way left-turn lanes (#2516): N pieces, km, under 20 m with no arrow pair, arrow pairs` (London, Dec 22: 69 pieces, 1.19 km, 44 under 20 m, 25 pairs). Ontario's OTM arrow redraw (#2507) gives them the Ontario shape.
- **Junction:**
  - Where a left turn may be made, `MouthPlanner.Wanted` makes the arriving left pocket from the lane, at its width. `TransitionPlanner.EndOf` closes the pocket over its storage and taper while the lane opens. The centre line moves across, there is no lead-in hatch and the carriageway keeps its width.
  - Only that pocket turns left. Without OSM's `turn:lanes`, #711 shares an approach's turns out over its own lanes before the pocket is known (two lanes: left+through, through+right). Beside a centre-lane pocket those lanes drop the left, so the lane beside goes straight on, as on a London stroad. OSM's tagged lanes stay as tagged. ON-J34 had a second left until Dec 22; London had none (its 2 centre-lane mouths have one own lane). Test: `Beside_the_centre_lanes_pocket_no_lane_turns_left`.
  - An arm with no left turn tapers the lane out toward the mouth (the generic 1:6 ease).
- **Runtime:** turns at junctions use the pocket. Mid-block use (entrances, waiting, both directions) is #2522.
- **Tests:** `TwoWayLeftTurnLaneTests`, `--osm-check`, and the test region's ON-J34.
