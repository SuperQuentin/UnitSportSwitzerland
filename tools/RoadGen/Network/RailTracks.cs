namespace UnitSport.Tools.RoadGen.Network;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Separate tracks (#2063 phase 2, <c>docs/plans/rail-network.md</c>). swissTLM3D draws every track of a line as a row of its own: a
/// double-track line's "axis" row (the one with <c>anzahl_spuren</c> 2, read as <see cref="RoadFlags.DoubleTrack"/>) is one of the
/// two tracks, and the other is its own row about 3.8 m away (CH median; base tunnels: the other tube, tens of metres off). Drawing
/// the axis as two tracks round it put a phantom pair on every double-track line. Per rail line (not trams, not funiculars):
/// <list type="bullet">
/// <item>an axis with a parallel rail beside it (within <see cref="FarReach"/>) is one track: <see cref="RoadFlags.DoubleTrack"/>
/// cleared, the single-track width, its partner's side;</item>
/// <item>an axis with none gets its missing partner generated <see cref="Spacing"/> to the side where a track ends beside each of its
/// own ends (both neighbours show where the second track runs); with no such end it keeps today's doubled drawing;</item>
/// <item>a row whose nearest parallel rail is mostly an axis is that axis' partner;</item>
/// <item>direction of running: Swiss double track runs on the left, so a track with its partner on its right is run along its
/// drawing (+1), with its partner on its left against it (-1); everything else both ways;</item>
/// <item>ballast half-widths cut halfway to a close parallel track, so two beds meet instead of overlapping.</item>
/// </list>
/// Pure: the lines come in on the plane, with a predicate for the part of the plane the block loaded (only samples there count, so
/// a line running out of the loaded tiles is judged on what was read).
/// </summary>
public static class RailTracks
{
    /// <summary>Along-line sample step (m).</summary>
    public const double Step = 5;
    /// <summary>A parallel rail this close (m) is a neighbour for the ballast; the partner band is <see cref="NearMin"/>-<see cref="NearMax"/>.</summary>
    public const double NearMin = 2.5, NearMax = 6.5;
    /// <summary>Any parallel rail this close (m) makes an axis a single track (a base tunnel's other tube, a station's spread tracks).</summary>
    public const double FarReach = 60;
    /// <summary>Generated partner spacing (m), centre to centre: the CH medians of TLM's pairs (standard 3.8, metre gauge 4.0).</summary>
    public const double Spacing = 3.8, NarrowSpacing = 4.0;
    /// <summary>With a parallel rail in the partner band each side, the partner is the nearer by at least this (m), else both count (#2191).</summary>
    public const double NearerBy = 0.2;
    /// <summary>Parallel: within this angle's cosine.</summary>
    private const double Parallel = 0.96;
    /// <summary>A generated partner's end moves onto a rail end within this (m) of where it would end.</summary>
    private const double SnapEnd = 2.5;
    /// <summary>The narrowest ballast half-width a neighbour leaves (m).</summary>
    private const double MinBallast = 1.2;
    private const double Cell = 20;

    /// <summary>One rail line on the plane: its segment (flags, width), plan, and whether the block writes it.</summary>
    public sealed record Input(RoadSegment Segment, IReadOnlyList<Vec2> Plan, bool Write);

    /// <summary>What the line becomes: flags, width, its record.</summary>
    public readonly record struct Decision(RoadFlags Flags, float Width, RoadRail Rail);

    /// <summary>A generated partner of input <paramref name="Of"/>: its plan (one point per the axis' point, ends maybe snapped).</summary>
    public sealed record Generated(int Of, List<Vec2> Plan, RoadFlags Flags, float Width, RoadRail Rail);

    public sealed class Stats
    {
        public int Lines, Axes, AxesNear, AxesFar, Generated, KeptDouble, Partners, BallastCut, Running;
        public double AxisKm, GeneratedKm, KeptKm, PartnerKm, RunningKm, Ms;
        /// <summary>Phase 3: tracks matched to OSM (and their km), with a track number, with a speed; tracks by role.</summary>
        public int OsmLines, TrackRefs, Speeds;
        public double OsmKm;
        public readonly int[] Roles = new int[Enum.GetValues<RailRole>().Length];

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    separate tracks (#2063): {Lines:N0} rail lines; {Axes:N0} double-track axes ({AxisKm:F1} km): {AxesNear:N0} with their partner within {NearMax} m, {AxesFar:N0} with a parallel rail further off (one track each now), {Generated:N0} partners generated ({GeneratedKm:F2} km), {KeptDouble:N0} kept doubled ({KeptKm:F2} km, no track ends beside them); {Partners:N0} rows found as an axis' partner ({PartnerKm:F1} km); {Running:N0} tracks with a direction of running ({RunningKm:F1} km); {BallastCut:N0} ballast sides cut short by a neighbour; {Ms:N0} ms")
            + string.Create(CultureInfo.InvariantCulture,
                $"\n      OSM rail overlay: {OsmLines:N0} tracks matched ({OsmKm:F1} km), {TrackRefs:N0} with a track number, {Speeds:N0} with a speed; roles: {string.Join(", ", Enum.GetValues<RailRole>().Where(r => Roles[(int)r] > 0).Select(r => $"{r} {Roles[(int)r]:N0}"))}");
    }

    private readonly record struct Sample(Vec2 At, Vec2 Dir, double Left, int LeftLine, double Right, int RightLine, bool Far, bool FarLeft);

    /// <summary>The rails this stage plans: ballasted heavy rail, not trams (#1057 keeps their own pairing) nor funiculars.</summary>
    public static bool Handles(RoadSegment s) =>
        s.Class == RoadClass.Railway && (s.Flags & (RoadFlags.Tramway | RoadFlags.Funicular)) == 0;

    /// <param name="loaded">A plane point the block read (its tiles and halo): only samples there count.</param>
    public static (Decision[] Decisions, List<Generated> Generated) Plan(IReadOnlyList<Input> lines, Func<Vec2, bool> loaded, Stats stats)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var grid = new Dictionary<(int, int), List<(int Line, Vec2 A, Vec2 B)>>();
        for (int i = 0; i < lines.Count; i++)
        {
            var p = lines[i].Plan;
            for (int k = 1; k < p.Count; k++)
            {
                var (a, b) = (p[k - 1], p[k]);
                for (int gx = Floor(Math.Min(a.X, b.X)); gx <= Floor(Math.Max(a.X, b.X)); gx++)
                    for (int gy = Floor(Math.Min(a.Y, b.Y)); gy <= Floor(Math.Max(a.Y, b.Y)); gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var list)) grid[(gx, gy)] = list = new();
                        list.Add((i, a, b));
                    }
            }
        }

        var samples = new List<Sample>[lines.Count];
        for (int i = 0; i < lines.Count; i++) samples[i] = SampleLine(i, lines[i].Plan, grid, loaded);
        bool IsAxis(int i) => (lines[i].Segment.Flags & RoadFlags.DoubleTrack) != 0;

        var decisions = new Decision[lines.Count];
        var generated = new List<Generated>();
        for (int i = 0; i < lines.Count; i++)
        {
            var seg = lines[i].Segment;
            bool narrow = (seg.Flags & RoadFlags.NarrowGauge) != 0;
            float single = narrow ? 3.6f : 4.6f;
            var s = samples[i];
            double km = Polyline.Length(lines[i].Plan) / 1000;
            bool count = lines[i].Write;
            if (count) stats.Lines++;

            RailFlags partner = RailFlags.None;
            var flags = seg.Flags;
            float width = seg.Width;
            byte tracks = 1;
            if (IsAxis(i))
            {
                if (count) { stats.Axes++; stats.AxisKm += km; }
                int nearL = s.Count(x => x.Left is >= NearMin and <= NearMax), nearR = s.Count(x => x.Right is >= NearMin and <= NearMax);
                int farL = s.Count(x => x.Far && x.FarLeft), farR = s.Count(x => x.Far && !x.FarLeft);
                if (nearL + nearR >= Math.Max(2, s.Count / 20))
                {
                    // the partner is the nearer neighbour (#2191): on four tracks an inner axis has one each side, and counting
                    // samples with a neighbour on either side paired it with the other line's track (Lausanne west: SE, NW, NW, SE)
                    int voteL = s.Count(x => x.Left is >= NearMin and <= NearMax && !(x.Right is >= NearMin and <= NearMax && x.Right <= x.Left - NearerBy));
                    int voteR = s.Count(x => x.Right is >= NearMin and <= NearMax && !(x.Left is >= NearMin and <= NearMax && x.Left <= x.Right - NearerBy));
                    partner = voteL >= voteR ? RailFlags.PartnerLeft : RailFlags.PartnerRight;
                    if (count) stats.AxesNear++;
                }
                else if (farL + farR >= Math.Max(2, s.Count * 3 / 10))
                {
                    partner = farL >= farR ? RailFlags.PartnerLeft : RailFlags.PartnerRight;
                    if (count) stats.AxesFar++;
                }
                else if (PartnerOf(i, lines) is { } gen)
                {
                    generated.Add(gen);
                    partner = gen.Rail.Has(RailFlags.PartnerLeft) ? RailFlags.PartnerRight : RailFlags.PartnerLeft;   // the axis sees it on the other side
                    if (count) { stats.Generated++; stats.GeneratedKm += Polyline.Length(gen.Plan) / 1000; }
                }
                if (partner != RailFlags.None)
                {
                    flags &= ~RoadFlags.DoubleTrack;
                    width = single;
                }
                else if (count) { stats.KeptDouble++; stats.KeptKm += km; }
                tracks = 2;
            }
            else
            {
                // an axis' partner: its nearest parallel rail is mostly a double-track axis
                int axisL = s.Count(x => x.LeftLine >= 0 && x.Left <= NearMax && IsAxis(x.LeftLine) && !(x.Right < x.Left && x.RightLine >= 0 && !IsAxis(x.RightLine)));
                int axisR = s.Count(x => x.RightLine >= 0 && x.Right <= NearMax && IsAxis(x.RightLine) && !(x.Left < x.Right && x.LeftLine >= 0 && !IsAxis(x.LeftLine)));
                if (s.Count > 0 && Math.Max(axisL, axisR) * 5 >= s.Count * 2)
                {
                    partner = axisL >= axisR ? RailFlags.PartnerLeft : RailFlags.PartnerRight;
                    tracks = 2;
                    if (count) { stats.Partners++; stats.PartnerKm += km; }
                }
            }

            // left-hand running: the partner on the right means this is the left track as drawn
            sbyte running = partner == RailFlags.PartnerRight ? (sbyte)1 : partner == RailFlags.PartnerLeft ? (sbyte)-1 : (sbyte)0;
            if (running != 0 && count) { stats.Running++; stats.RunningKm += km; }
            float half = (flags & RoadFlags.DoubleTrack) != 0 ? width * 0.5f : single * 0.5f;
            ushort left = Ballast(s.Select(x => x.Left), half, ref stats.BallastCut, count);
            ushort right = Ballast(s.Select(x => x.Right), half, ref stats.BallastCut, count);
            var rail = new RoadRail(running != 0 ? RailRole.Main : RailRole.Unknown, running,
                partner | (running == 0 ? RailFlags.Bidirectional : RailFlags.None), tracks, 0, left, right);
            decisions[i] = new Decision(flags, width, rail);
        }
        stats.Ms += clock.Elapsed.TotalMilliseconds;
        return (decisions, generated);

        static int Floor(double v) => (int)Math.Floor(v / Cell);
    }

    /// <summary>Half-width (cm): halfway to a neighbour close enough to overlap, on the lower quartile of the samples that see one.</summary>
    private static ushort Ballast(IEnumerable<double> distances, float half, ref int cut, bool count)
    {
        var all = distances.ToList();
        var close = all.Where(d => d < 2 * half + 0.3).OrderBy(d => d).ToList();
        double h = half;
        if (all.Count > 0 && close.Count * 5 >= all.Count)
        {
            h = Math.Clamp(close[close.Count / 4] * 0.5, MinBallast, half);
            if (h < half - 0.01 && count) cut++;
        }
        return (ushort)Math.Round(h * 100);
    }

    private static List<Sample> SampleLine(int self, IReadOnlyList<Vec2> plan, Dictionary<(int, int), List<(int Line, Vec2 A, Vec2 B)>> grid,
        Func<Vec2, bool> loaded)
    {
        var result = new List<Sample>();
        double carry = 0;
        for (int k = 1; k < plan.Count; k++)
        {
            var (a, b) = (plan[k - 1], plan[k]);
            double len = a.DistanceTo(b);
            if (len < 1e-6) continue;
            var dir = (b - a) / len;
            var left = dir.Perp;
            double t = carry;
            for (; t < len; t += Step)
            {
                var p = a + dir * t;
                if (!loaded(p)) continue;
                double dl = double.MaxValue, dr = double.MaxValue, far = double.MaxValue;
                int ll = -1, rl = -1;
                bool farLeft = false;
                int cx = (int)Math.Floor(p.X / Cell), cy = (int)Math.Floor(p.Y / Cell), reach = (int)Math.Ceiling(FarReach / Cell);
                for (int gx = cx - reach; gx <= cx + reach; gx++)
                    for (int gy = cy - reach; gy <= cy + reach; gy++)
                    {
                        if (!grid.TryGetValue((gx, gy), out var edges)) continue;
                        foreach (var (line, ea, eb) in edges)
                        {
                            if (line == self) continue;
                            var v = eb - ea;
                            double vl = v.Length;
                            if (vl < 1e-6 || Math.Abs(v.Dot(dir)) < Parallel * vl) continue;
                            // where the normal through p crosses the edge
                            double den = v.Cross(left);
                            if (Math.Abs(den) < 1e-9) continue;
                            double u = (p - ea).Cross(left) / den;
                            if (u < 0 || u > 1) continue;
                            double w = (ea + v * u - p).Dot(left);
                            double d = Math.Abs(w);
                            if (d < 0.5 || d > FarReach) continue;
                            if (w > 0 && d < dl) { dl = d; ll = line; }
                            if (w < 0 && d < dr) { dr = d; rl = line; }
                            if (d < far) { far = d; farLeft = w > 0; }
                        }
                    }
                result.Add(new Sample(p, dir, dl, ll, dr, rl, far <= FarReach, farLeft));
            }
            carry = t - len;   // the next sample's distance into the next edge
        }
        return result;
    }

    /// <summary>
    /// A lone axis' missing partner: on the side where another rail line ends beside the axis' ends (at a lateral
    /// <see cref="NearMin"/>-<see cref="NearMax"/>, within 3 m along), its ends moved onto those ends; null when no end shows a side.
    /// </summary>
    private static Generated? PartnerOf(int i, IReadOnlyList<Input> lines)
    {
        var plan = lines[i].Plan;
        if (plan.Count < 2 || Polyline.Length(plan) < 20) return null;
        var seg = lines[i].Segment;
        int votes = 0;
        var snaps = new Vec2?[2];
        var sides = new int[2];
        for (int e = 0; e < 2; e++)
        {
            var end = e == 0 ? plan[0] : plan[^1];
            var inner = e == 0 ? plan[1] : plan[^2];
            var dir = e == 0 ? (inner - end).Normalized() : (end - inner).Normalized();   // along the drawing
            double best = double.MaxValue;
            for (int j = 0; j < lines.Count; j++)
            {
                if (j == i || lines[j].Plan.Count < 2) continue;
                foreach (var q in new[] { lines[j].Plan[0], lines[j].Plan[^1] })
                {
                    var d = q - end;
                    double along = d.Dot(dir), lateral = d.Dot(dir.Perp);
                    if (Math.Abs(along) > 3 || Math.Abs(lateral) < NearMin || Math.Abs(lateral) > NearMax) continue;
                    if (Math.Abs(along) + Math.Abs(lateral) >= best) continue;
                    best = Math.Abs(along) + Math.Abs(lateral);
                    sides[e] = Math.Sign(lateral);
                    snaps[e] = q;
                }
            }
            votes += sides[e];
        }
        if (sides[0] == 0 && sides[1] == 0) return null;
        int side = votes != 0 ? Math.Sign(votes) : sides[0] != 0 ? sides[0] : sides[1];   // +1 left of the drawing
        bool narrow = (seg.Flags & RoadFlags.NarrowGauge) != 0;
        double spacing = narrow ? NarrowSpacing : Spacing;
        var offset = Offset(plan, side * spacing);
        for (int e = 0; e < 2; e++)
        {
            if (sides[e] != side || snaps[e] is not { } q) continue;
            int at = e == 0 ? 0 : offset.Count - 1;
            if (offset[at].DistanceTo(q) <= SnapEnd) offset[at] = q;
        }
        var flags = seg.Flags & ~RoadFlags.DoubleTrack;
        // the partner sees the axis on the other side; it is run against the axis' preferred way
        var partnerSide = side > 0 ? RailFlags.PartnerRight : RailFlags.PartnerLeft;
        sbyte running = partnerSide == RailFlags.PartnerRight ? (sbyte)1 : (sbyte)-1;
        float half = (narrow ? 3.6f : 4.6f) * 0.5f;
        ushort ballast = (ushort)Math.Round(Math.Min(half, spacing * 0.5) * 100), outer = (ushort)Math.Round(half * 100);
        var rail = new RoadRail(RailRole.Main, running, partnerSide | RailFlags.Generated, 2, 0,
            side > 0 ? outer : ballast, side > 0 ? ballast : outer);
        return new Generated(i, offset, flags, narrow ? 3.6f : 4.6f, rail);
    }

    /// <summary>The polyline moved <paramref name="by"/> to its left (negative: right), mitred at each vertex.</summary>
    public static List<Vec2> Offset(IReadOnlyList<Vec2> plan, double by)
    {
        var result = new List<Vec2>(plan.Count);
        for (int k = 0; k < plan.Count; k++)
        {
            var before = k > 0 ? (plan[k] - plan[k - 1]).Normalized() : (plan[1] - plan[0]).Normalized();
            var after = k < plan.Count - 1 ? (plan[k + 1] - plan[k]).Normalized() : before;
            var n = (before.Perp + after.Perp);
            double nl = n.Length;
            n = nl < 1e-9 ? before.Perp : n / nl;
            double cos = Math.Max(0.5, n.Dot(before.Perp));
            result.Add(plan[k] + n * (by / cos));
        }
        return result;
    }
}
