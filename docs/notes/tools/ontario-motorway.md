# Ontario 400-series interchange (#2488)

The signal test region's Ontario zone (#2482, N 1326-1331) holds a 400-series freeway at N 1331000, E 2910020-2915980
(`SignalTestRegion.OntarioMotorway.cs`, ids `ON-`):

- a **parclo A4** at E 2911500: the Swiss parclo's quadrant (`ParcloQuadrant`, #2372/#2381) turned onto the freeway.
  The 2+2 arterial `ON-PA*` crosses on a bridge. Each exit meets it at lights (`ON-J-parclo-south`/`-north`), and the
  loop and the right turn leave the arterial before the lights, free;
- a **diamond** at E 2914000: exits from the same quadrant, entrances its mirror, both at the terminals' lights
  (`ON-J-diamond-south`/`-north`);
- carriageways `ON-FE*`/`ON-FW*` cut at every ramp node, with a point every 50 m (`FreewayStep`). The region's traffic
  walks node by node, and a two-point kilometre carried an exit's walk to the freeway's far end, so the generator fell
  back onto the ramp. Both terminal pairs are in `TrafficPairs`, as the Swiss J25/J26.

## What the Ontario profile changes (the Swiss tiles stay byte-identical)

- **Freeway lines**: `MarkingRules.Freeway` (the Ontario row; null for the Swiss), read by `PaintEmitter.FreewayLines`,
  `RampPlanner`, `ForkPlanner`, `LaneDrops` and `TransitionPaint`, each from the block's rules
  (`Plane.Rules(BlockFrame.Lines)`). Sources:
  - OTM Book 11 s. 3.4 p. 40-42, Figs 10 and 13: 10 cm edge and lane lines, lanes 3 m / 9 m, the **left edge yellow**;
  - s. 3.5 p. 50 and 53: one 20 cm **continuity line**, 3 m / 3 m, along an auxiliary lane (the Swiss draw a double line
    there);
  - Figs 10-13: gore and merge lines 20 cm, **no chevrons** in a freeway gore (Fig 60 p. 129 is for non-freeway gores).
- **Ramp signs** (`TileRewriter.OntarioRampSigns.cs`, from `SignSet.OntarioOtm`):
  - at each gore, an **EXIT** sign (Book 8) 3 m past the gore point, and a **WRONG WAY** back to back with it, facing a
    driver coming the wrong way (Book 5 p. 100-101);
  - at each off-ramp's end at the arterial, a **DO NOT ENTER** at the mouth on the ramp's left and a second about 30 m in
    (Book 5), and two **ONE WAY** signs back to back on the right.
- **Advance guide sign** `Guide400`: about 1 km before the gore (Book 8 Fig 2.1 p. 13), nearer where the freeway is
  shorter, on the right. It shows route 401, `EXIT n` and `Regional Rd n % 100`, with n = the LV95 km mod 1000. These
  are placeholders, chosen without the user; real names come with OSM regions.
- **Arrows**: the wished-lane arrows (`EmitUnplannedLanes` in `TileRewriter.Wish.cs`) ask `MarkingRules.PaintsArrow` too, so
  Ontario paints no plain through arrows there.
- Signals at the terminals: the zone's far-side heads and protected-left rule (`ontario-street-sources`,
  `junction-control`), unchanged.

## Not done

- No exit-number tab (Book 8), no confirmation shield past the entrance, and no Wa-32 ramp-speed sign: their
  dimensions are unverified.
- Book 15 (temporary conditions) is cited only for the sign posts' types; nothing of it is placed.

## Checks

- `RoadGen --ramp-check`: the `ontario` scene (two continuity lines, no Swiss double line, no chevrons).
- `RoadGen --test-region DIR`: the stats line reads `freeway (#2488): 24 ramp signs, 4 guide signs`. Compare the Swiss
  `.road` files with a `main` build: they must be byte-identical.
- `--test-region DIR --rules ontario`: the whole region under Ontario, used by `OntarioMarkingsTests`.
- Shots: `--frame flat --chunks DIR --origin 2912000,1331000 --shot-queue`. In the queue, heights `g1.6` and `g90` are
  above the ground; a bare number is absolute and lands under the ground.
