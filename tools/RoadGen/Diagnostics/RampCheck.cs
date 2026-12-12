namespace UnitSport.Tools.RoadGen.Diagnostics;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Network;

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

        log($"RESULT {(failed == 0 ? "ok" : "FAILED")}: motorway ramps self-check, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    private static (RampPlanner.Stats, List<RoadPaint>, List<RoadAreaProp>, RampPlanner.Widening, RoadSegment) Scene(params RoadSegment[] ramps)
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
        var widening = RampPlanner.Plan(segments, paint, areas, [paint], stats);
        return (stats, paint, areas, widening, main);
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
