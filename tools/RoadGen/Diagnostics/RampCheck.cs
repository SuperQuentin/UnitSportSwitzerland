namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Meshing;

/// <summary>
/// Motorway entrances and exits self-check (#2192): <c>RoadGen --ramp-check</c>. Synthetic scenes, no tiles: a straight
/// two-lane carriageway eastward with a ramp leaving it on the right and one joining it further on, the same pair close
/// together (one weaving lane), and a ramp on the left (left as it was). Each scene runs <see cref="RampPlanner.Plan"/> and
/// checks the counts, the added lane's length against ASTRA 11001 6.2 (exit 75 + 100 m, entrance 75 + 150 + 75 m), that the
/// strips lie right of the carriageway's edge within a lane and a shoulder, and that the gore has its chevrons and the
/// through lane its double line.
/// </summary>
public static class RampCheck
{
    private const float Axis = 500, MotorwayWidth = 10.5f, RampWidth = 6f;

    public static int Run(Action<string> log)
    {
        var inv = CultureInfo.InvariantCulture;
        int failed = 0;
        void Expect(string scene, bool ok, string what)
        {
            if (!ok) failed++;
            log($"  {(ok ? "ok  " : "FAIL")} {scene}: {what}");
        }

        // 1. an exit at x 400, an entrance at x 850: apart
        {
            var exitRamp = Ramp([(400, 508), (440, 512), (500, 530), (600, 580)]);
            var (stats, paint, areas, widening, main) = Scene(exitRamp, Ramp([(650, 590), (750, 540), (810, 513), (850, 508)]));
            Expect("apart", stats.Exits == 1 && stats.Entrances == 1 && stats.Weaves == 0,
                string.Create(inv, $"1 exit, 1 entrance, no weave (got {stats.Exits}, {stats.Entrances}, {stats.Weaves})"));
            // full width: an exit's parallel 100 m to its nose, an entrance's 225 m from its nose (the tapers come on top)
            double want = RampPlanner.ExitParallel + RampPlanner.EntryParallel;
            Expect("apart", Math.Abs(stats.LaneM - want) < 1,
                string.Create(inv, $"{stats.LaneM:F0} m of added lane at full width, ASTRA's {want:F0} m"));
            Expect("apart", stats.Chevrons >= 4, $"{stats.Chevrons} gore chevrons (4 or more)");
            Expect("apart", paint.Any(p => p.Dash > 0 && Math.Abs(p.Width - RampPlanner.DoubleStroke) < 0.01f),
                "a broken double-line stroke beside the through lane");
            var (minT, maxT) = Band(areas);
            float edge = MotorwayWidth / 2;
            Expect("apart", areas.Count > 0 && minT > edge - 0.6 && maxT < edge + 4.5 + 3.5 + 0.5,
                string.Create(inv, $"strips right of the carriageway, {minT - edge:F2} to {maxT - edge:F2} m beyond its edge"));
            // the widening other planners read (#2197): the full lane's extra on the travel right (south), nothing on the left,
            // nothing far from the ramps; the exit ramp's gore on its travel left
            double fullLane = widening.Extra(main, right: true, 300, Axis), left = widening.Extra(main, right: false, 300, Axis);
            double away = widening.Extra(main, right: true, 1500, Axis);
            // the full lane: lane, lines and a new shoulder in place of the old shoulder
            Expect("apart", fullLane > 3.75 && fullLane <= maxT - edge + 0.01 && left == 0 && away == 0,
                string.Create(inv, $"widening: {fullLane:F2} m right of the full lane (strips up to {maxT - edge:F2}), {left:F2} left, {away:F2} far off"));
            // along the exit ramp (40 m at 1:10 from x 400, then 1:3.3): its gore on the travel left, never beyond the carriageway
            double gore = 0;
            for (float x = 400; x <= 500; x += 1)
            {
                float z = x <= 440 ? 508 + (x - 400) * 0.1f : 512 + (x - 440) * 0.3f;
                gore = Math.Max(gore, widening.Extra(exitRamp, right: false, x, z));
            }
            Expect("apart", gore > 0.2 && gore < 12, string.Create(inv, $"widening: the exit's gore, up to {gore:F2} m left of the ramp"));
        }

        // 1b. the gore's outline and the added lane's edges ease from G into the ramp's heading (#2480): level at G, the ramp's
        // slope where its ribbon starts, never swinging back past either end; an entrance's (G after the ramp's end) the same
        {
            static double Slope(double s, double s0, double t0, double s1, double t1, double m1) =>
                (RampPlanner.Ease(s + 0.01, s0, t0, s1, t1, m1) - RampPlanner.Ease(s - 0.01, s0, t0, s1, t1, m1)) / 0.02;
            bool ends = Math.Abs(RampPlanner.Ease(100, 100, 4, 140, 6, 0.1) - 4) < 1e-9 && Math.Abs(RampPlanner.Ease(140, 100, 4, 140, 6, 0.1) - 6) < 1e-9;
            double atG = Slope(100.02, 100, 4, 140, 6, 0.1), atEnd = Slope(139.98, 100, 4, 140, 6, 0.1);
            Expect("ease", ends && Math.Abs(atG) < 0.01 && Math.Abs(atEnd - 0.1) < 0.01,
                string.Create(inv, $"exit: from G level (slope {atG:F3}) into the ramp's 0.100 (slope {atEnd:F3}), ends kept"));
            double entG = Slope(139.98, 140, 4, 100, 6, -0.1), entEnd = Slope(100.02, 140, 4, 100, 6, -0.1);
            Expect("ease", Math.Abs(entG) < 0.01 && Math.Abs(entEnd + 0.1) < 0.01,
                string.Create(inv, $"entrance: level at G (slope {entG:F3}), the ramp's -0.100 at its end (slope {entEnd:F3})"));
            bool monotone = true;
            double prev = 4;
            for (double x = 100; x <= 140; x += 0.5)
            {
                double t = RampPlanner.Ease(x, 100, 4, 140, 6, 2.0);   // a ramp leaving far steeper than the chord
                if (t < prev - 1e-9 || t > 6 + 1e-9) monotone = false;
                prev = t;
            }
            Expect("ease", monotone, "a steep ramp: the line never swings back past G's offset or the ramp's");
        }

        // 1c. the same exit and entrance under Ontario's freeway lines (#2488, OTM Book 11 Figs 10, 13): a 20 cm continuity line
        // 3 m / 3 m in place of the double line, plain gores, 20 cm gore lines, nothing of the Swiss double line's strokes
        {
            var (stats, paint, _, _, _) = Scene(MarkingRules.Ontario, Ramp([(400, 508), (440, 512), (500, 530), (600, 580)]),
                Ramp([(650, 590), (750, 540), (810, 513), (850, 508)]));
            var fw = MarkingRules.Ontario.Freeway!;
            int continuity = paint.Count(p => p.Shape == PaintShape.Polyline && Math.Abs(p.Width - fw.Wide) < 0.001f && p.Dash == fw.ContinuityDash && p.Gap == fw.ContinuityGap);
            bool swissStrokes = paint.Any(p => Math.Abs(p.Width - RampPlanner.DoubleStroke) < 0.001f);
            Expect("ontario", stats.Exits == 1 && stats.Entrances == 1 && continuity == 2 && !swissStrokes,
                string.Create(inv, $"an exit and an entrance, {continuity} continuity lines (2), no double-line stroke"));
            Expect("ontario", stats.Chevrons == 0 && !paint.Any(p => p.Type == PaintType.Hatch), $"plain gores: {stats.Chevrons} chevrons (0)");
            int goreLines = paint.Count(p => p.Shape == PaintShape.Polyline && p.Dash == 0 && Math.Abs(p.Width - fw.Wide) < 0.001f);
            Expect("ontario", goreLines >= 4, $"{goreLines} solid 20 cm gore and merge lines (4 or more)");
        }

        // 1d. OSM's exit (#3341): the carriageway has three lanes up to the ramp's node at x 400, two after it, as OSM counts the
        // exit's lane as the carriageway's own; the two pieces chain across the node and the exit is planned
        {
            float lane = RoadCrossSection.LaneWidth(RoadClass.Motorway);
            var before = new RoadSegment
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = MotorwayWidth + lane,
                Points = [0, 0, Axis, 400, 0, Axis],
                Attributes = new RoadAttributes(OneWay: 1, LanesForward: 3),
            };
            var after = new RoadSegment
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = MotorwayWidth,
                Points = [400, 0, Axis, 1600, 0, Axis],
                Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2),
            };
            var exitRamp = Ramp([(400, 508), (440, 512), (500, 530), (600, 580)]);
            var stats = new RampPlanner.Stats();
            var paint = new List<RoadPaint>();
            var widening = RampPlanner.Plan([before, after, exitRamp], paint, new List<RoadAreaProp>(), [paint], stats);
            Expect("osmexit", stats.Exits == 1 && stats.ChainedAcrossRamps == 1 && stats.NoRoom == 0,
                $"an exit at the node where OSM drops its lane: {stats.Exits} exits (1), {stats.ChainedAcrossRamps} chained across a ramp (1), no room {stats.NoRoom} (0)");
            // without the ramp the pieces stay apart: a lane drop is not a ramp's
            var alone = new RampPlanner.Stats();
            RampPlanner.Plan([before, after], new List<RoadPaint>(), new List<RoadAreaProp>(), [new List<RoadPaint>()], alone);
            Expect("osmexit", alone.ChainedAcrossRamps == 0, $"no ramp, no chain across the change of lanes ({alone.ChainedAcrossRamps})");
        }

        // 2. an entrance at x 300 and an exit at x 420: one weaving lane
        {
            var (stats, _, _, _, _) = Scene(
                Ramp([(100, 590), (200, 540), (260, 513), (300, 508)]),
                Ramp([(420, 508), (460, 512), (520, 530), (620, 580)]));
            Expect("weave", stats.Exits == 1 && stats.Entrances == 1 && stats.Weaves == 1,
                string.Create(inv, $"an entrance and an exit 120 m apart join into one weaving lane (got {stats.Weaves} weaves)"));
        }

        // 3. a ramp on the left of travel: not built
        {
            var (stats, paint, areas, _, _) = Scene(Ramp([(400, 492), (440, 488), (500, 470), (600, 420)]));
            Expect("left", stats.LeftHand == 1 && stats.Exits == 0 && areas.Count == 0 && paint.Count == 0,
                $"a left-hand exit is left as it was (left-hand {stats.LeftHand}, {areas.Count} strips)");
        }

        // 4. a two-lane carriageway splitting into a one-lane branch (left) and a ramp (right) across a 20 m cap (#2244)
        {
            var (stats, ramps, paint, areas) = ForkScene(split: true);
            Expect("fork", stats.Splits == 1 && stats.Merges == 0 && ramps.Exits == 0,
                string.Create(inv, $"one split with its gore, no added lane (got {stats.Splits} splits, {stats.Merges} merges, {ramps.Exits} exits)"));
            Expect("fork", stats.Chevrons >= 3, $"{stats.Chevrons} chevrons (3 or more)");
            Expect("fork", areas.Count > 0 && areas.All(a => a.Vertices.Where((_, i) => i % 3 == 0).All(x => x > 400 && x < 600)),
                "pavement between the two roads, past the cap and before the nose");
            // G on the carriageway's lane line (z 500 - 5.25 + 0.5 + 3.75 = 499.0), at its end (x 400)
            Expect("fork", paint.Any(p => p.Shape == PaintShape.Polyline && Math.Abs(p.Vertices[0] - 400) < 0.01 && Math.Abs(p.Vertices[2] - 499.0) < 0.05),
                "the gore's outline starts at G on the lane line where the lanes divide");
        }

        // 5. the same mirrored: a branch and a ramp joining into a two-lane carriageway
        {
            var (stats, ramps, _, _) = ForkScene(split: false);
            Expect("merge", stats.Merges == 1 && stats.Splits == 0 && ramps.Entrances == 0 && stats.Chevrons >= 3,
                string.Create(inv, $"one merge with its gore and chevrons (got {stats.Merges} merges, {stats.Chevrons} chevrons)"));
        }

        // 6. two one-lane ramps merging into one lane (#2269): the right one's lane runs on beside the road after, then tapers
        {
            var (stats, ramps, paint, _, lanes) = MergeLaneScene(split: false);
            Expect("mergelane", ramps.ForkMerges == 1 && ramps.Entrances == 1 && stats.Merges == 0,
                string.Create(inv, $"one merge given an added lane, no fork gore (got {ramps.ForkMerges} fork merges, {ramps.Entrances} entrances, {stats.Merges} gores)"));
            double want = RampPlanner.ForkEntryParallel;
            Expect("mergelane", ramps.LaneM > want - 60 && ramps.LaneM < want + 1,
                string.Create(inv, $"{ramps.LaneM:F0} m of full lane past G, up to {want:F0} m"));
            // (#2451) the lane is the road after's own: a transition whose added lane runs on past the merge and closes before its end
            double maxX = 0;
            foreach (var t in lanes)
            {
                int k = t.Strips.FindIndex(x => x.Kind == StripKind.CarLane && x.Id == 11);
                if (k < 0) continue;
                for (int i = 0; i < t.Stations.Length; i++)
                    if (t.Strips[k].Widths[i] > 0.1f) maxX = Math.Max(maxX, t.Segment.Points[0] + t.Stations[i]);
            }
            Expect("mergelane", maxX > 800 && maxX < 1000, string.Create(inv, $"the lane runs on past the merge as the road's own and closes before it ends (to x {maxX:F0})"));
            Expect("mergelane", paint.Any(p => p.Dash > 0 && Math.Abs(p.Width - RampPlanner.DoubleStroke) < 0.01f), "a broken stroke of the double line");
        }

        // 7. the same mirrored: one lane splitting into two ramps widens to two lanes before the split
        {
            var (stats, ramps, _, _, lanes) = MergeLaneScene(split: true);
            Expect("splitlane", ramps.ForkSplits == 1 && ramps.Exits == 1 && stats.Splits == 0 && lanes.Count > 0,
                string.Create(inv, $"one split given an added lane before it (got {ramps.ForkSplits} fork splits, {ramps.Exits} exits, {stats.Splits} gores)"));
        }

        // 8. a two-lane motorway running on with one lane (#2451): the right lane closes over its taper to the node, the left one
        // lining up with the road after
        {
            var wide = new RoadSegment
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 10.5f, Points = [0, 0, Axis, 400, 0, Axis],
                Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2),
            };
            var narrow = new RoadSegment
            {
                Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 6.8f, Points = [400, 0, Axis, 1000, 0, Axis],
                Attributes = new RoadAttributes(OneWay: 1, LanesForward: 1),
            };
            var segments = new List<RoadSegment> { wide, narrow };
            var paint = new List<RoadPaint>();
            var dropStats = new LaneDrops.Stats();
            var drops = LaneDrops.Plan(segments, paint, [paint], dropStats);
            Expect("lanedrop", dropStats.Drops == 1 && drops.Count == 1 && segments[0].Attributes.Has(RoadAttrFlags.InTransition),
                string.Create(inv, $"one lane closing on the wider piece (got {dropStats.Drops} drops, {drops.Count} transitions)"));
            if (drops.Count == 1)
            {
                var t = drops[0];
                int right = t.Strips.FindIndex(x => x.Id == 11), first = t.Strips.FindIndex(x => x.Id == 10);
                double taper = t.Stations[^1] - t.Stations.Where((_, i) => t.Strips[right].Widths[i] > t.Strips[right].Widths[^1] + 3.7f).DefaultIfEmpty(0).Max();
                Expect("lanedrop", t.Strips[right].Widths[^1] < 0.01f && Math.Abs(taper - 2 * RoadCrossSection.LaneWidth(RoadClass.Motorway) / 2 * LaneDrops.TaperPerMetre) < 1,
                    string.Create(inv, $"the right lane closes to nothing over a 1:{LaneDrops.TaperPerMetre:F0} taper ({taper:F0} m)"));
                var (nh, nlr, nl, nn) = RampPlanner.Layout(narrow);
                double wantLeft = -nh + (nh + nlr - nn * nl);
                double gotLeft = t.BoundaryAt(first, t.Stations[^1]);
                Expect("lanedrop", Math.Abs(gotLeft - wantLeft) < 0.02, string.Create(inv, $"the lane going on meets the one-lane road's at the node ({gotLeft:F2} m, wants {wantLeft:F2})"));
                Expect("lanedrop", paint.Count(p => p.Transition == t && p.Dash > 0) == 1 && paint.Count(p => p.Transition == t && p.Dash == 0) == 2,
                    "two Randlinien and the lane line along the transition");
            }
        }

        log($"RESULT {(failed == 0 ? "ok" : "FAILED")}: motorway ramps self-check, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static (RampPlanner.Stats, List<RoadPaint>, List<RoadAreaProp>, RampPlanner.Widening, RoadSegment) Scene(params RoadSegment[] ramps) =>
        Scene(null, ramps);

    private static (RampPlanner.Stats, List<RoadPaint>, List<RoadAreaProp>, RampPlanner.Widening, RoadSegment) Scene(MarkingRules? rules, params RoadSegment[] ramps)
    {
        var main = new RoadSegment
        {
            Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = MotorwayWidth,
            Points = [0, 0, Axis, 800, 0, Axis, 1600, 0, Axis],
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2),
        };
        var segments = new List<RoadSegment> { main };
        segments.AddRange(ramps);
        var stats = new RampPlanner.Stats();
        var paint = new List<RoadPaint>();
        var areas = new List<RoadAreaProp>();
        var widening = RampPlanner.Plan(segments, paint, areas, [paint], stats, rules: rules);
        return (stats, paint, areas, widening, main);
    }

    /// <summary>
    /// A two-lane carriageway eastward along z 500 ending at x 400; a one-lane motorway branch bending left (north) and a ramp
    /// bending right from x 420 (a split). Mirrored in x for a merge: the two end at x 380, the carriageway starts at x 400.
    /// </summary>
    private static (ForkPlanner.Stats, RampPlanner.Stats, List<RoadPaint>, List<RoadAreaProp>) ForkScene(bool split)
    {
        (float X, float Z)[] Mirror((float X, float Z)[] p) => split ? p : p.Select(q => (800 - q.X, q.Z)).Reverse().ToArray();
        var main = new RoadSegment
        {
            Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = MotorwayWidth,
            Points = Mirror([(0, Axis), (400, Axis)]).SelectMany(p => new[] { p.X, 0f, p.Z }).ToArray(),
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: 2),
        };
        var branch = new RoadSegment
        {
            Class = RoadClass.Motorway, Surface = RoadSurface.Paved, Width = 6.8f,
            Points = Mirror([(420, 498), (500, 494), (600, 470), (700, 420)]).SelectMany(p => new[] { p.X, 0f, p.Z }).ToArray(),
            Attributes = new RoadAttributes(OneWay: 1, LanesForward: 1),
        };
        var ramp = Ramp(Mirror([(420, 502.5f), (500, 507), (600, 530), (700, 580)]));
        var segments = new List<RoadSegment> { main, branch, ramp };
        var ramps = new RampPlanner.Stats();
        var stats = new ForkPlanner.Stats();
        var paint = new List<RoadPaint>();
        var areas = new List<RoadAreaProp>();
        var widening = RampPlanner.Plan(segments, paint, areas, [paint], ramps);
        ForkPlanner.Plan(segments, paint, areas, widening, stats);
        return (stats, ramps, paint, areas);
    }

    /// <summary>
    /// Two one-lane ramps eastward ending at x 400 (one along z 500, one curving in from the south) and a one-lane ramp from
    /// x 420 to 1000: a merge whose lanes do not add up. Mirrored in x for a split: the one ramp ends at x 380.
    /// </summary>
    private static (ForkPlanner.Stats, RampPlanner.Stats, List<RoadPaint>, List<RoadAreaProp>, List<RoadTransition>) MergeLaneScene(bool split)
    {
        (float X, float Z)[] Mirror((float X, float Z)[] p) => split ? p.Select(q => (1000 - q.X, q.Z)).Reverse().ToArray() : p;
        // mirrored, the curving ramp would leave to the north (left): flip it south again so it stays the right one
        (float X, float Z)[] South((float X, float Z)[] p) => p.Select(q => (q.X, Axis + Math.Abs(q.Z - Axis))).ToArray();
        var through = Ramp(Mirror([(0, Axis), (400, Axis)]));
        var joining = Ramp(South(Mirror([(0, 600), (200, 560), (330, 515), (398, 506)])));
        var after = Ramp(Mirror([(420, Axis), (1000, Axis)]));
        var segments = new List<RoadSegment> { through, joining, after };
        var ramps = new RampPlanner.Stats();
        var stats = new ForkPlanner.Stats();
        var paint = new List<RoadPaint>();
        var areas = new List<RoadAreaProp>();
        var widening = RampPlanner.Plan(segments, paint, areas, [paint], ramps);
        ForkPlanner.Plan(segments, paint, areas, widening, stats);
        var lanes = widening.Transitions(segments, [paint], ramps);
        return (stats, ramps, paint, areas, lanes);
    }

    private static RoadSegment Ramp((float X, float Z)[] pts) => new()
    {
        Class = RoadClass.Ramp, Surface = RoadSurface.Paved, Width = RampWidth,
        Points = pts.SelectMany(p => new[] { p.X, 0f, p.Z }).ToArray(),
        Attributes = new RoadAttributes(OneWay: 1, LanesForward: 1),
    };

    /// <summary>The strips' extent right of the eastward axis (z grows southward, the right of travel).</summary>
    private static (float Min, float Max) Band(List<RoadAreaProp> areas)
    {
        float min = float.MaxValue, max = float.MinValue;
        foreach (var a in areas.Where(a => a.Type == AreaPropType.Pavement))
            for (int i = 2; i < a.Vertices.Length; i += 3)
            {
                min = Math.Min(min, a.Vertices[i] - Axis);
                max = Math.Max(max, a.Vertices[i] - Axis);
            }
        return (min, max);
    }
}
