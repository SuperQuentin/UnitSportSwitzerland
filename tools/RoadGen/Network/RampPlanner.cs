using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;

namespace UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Motorway entrances and exits (#2192): where a ramp leaves or joins a one-way motorway or expressway carriageway, the
/// carriageway gets its deceleration or acceleration lane and the painted gore, after ASTRA 11001 (2022) section 6.2 and
/// SN 640 261 as VSS 2000/348 quotes it (values and sources in <c>docs/notes/tools/motorway-ramps.md</c>).
///
/// <para>
/// Before this a ramp met the carriageway at a plain node: the junction trimmed both, the ramp ribbon started beside the
/// carriageway's shoulder and a grass wedge opened between them; nothing was painted. The centrelines and the network stay as
/// they are (traffic still drives them); what is added lies on whole lines in the block frame, as the railings do:
/// </para>
/// <list type="bullet">
/// <item>the added lane as flush <see cref="AreaPropType.Pavement"/> strips along the carriageway's right edge (its shoulder
/// becomes part of the lane, a new shoulder lies outside it), with the taper where it opens or closes;</item>
/// <item>the gore paved from the geometric nose G to the physical nose P (where the two ribbons stand a metre apart), its
/// Sperrfläche (SSV 6.20) chevrons pointing to G;</item>
/// <item>the carriageway's right Randlinie cut along the lane: a double line (SSV 6.04: broken on the side that may cross) along
/// it, the lane's own Randlinie outside it, the gore's outline joining the ramp's edge lines; across the junction cap the
/// carriageway's lines carry on.</item>
/// </list>
/// An exit (Ausfahrt): taper <see cref="ExitTaper"/>, lane <see cref="ExitParallel"/> to G, the gore. An entrance (Einfahrt):
/// the gore, a solid line <see cref="EntrySolid"/> past G, a double line to <see cref="EntryParallel"/>, the taper
/// <see cref="EntryTaper"/>. Lanes closer than <see cref="WeaveJoin"/> join into one weaving lane (Verflechtungsstreifen, a
/// Leitlinie along it). Left-hand ramps, ramps meeting a bridge or a tunnel, two-lane additions and strips that would run
/// over another road are left as they were, and counted.
/// </summary>
public static class RampPlanner
{
    // ---- the rules (ASTRA 11001 6.2, SN 640 261; docs/notes/tools/motorway-ramps.md) ----------------------------------------

    /// <summary>An exit's taper (L_D, SN 640 261 / 15002 Abb. 6.4's 75 m) and its full-width lane before the nose G, m.</summary>
    public const double ExitTaper = 75, ExitParallel = 100;
    /// <summary>An entrance past G: the acceleration area with a solid line (L_A 75 m), the full lane to 225 m (L_A + L_M), the taper (L_E 75 m).</summary>
    public const double EntrySolid = 75, EntryParallel = 225, EntryTaper = 75;
    /// <summary>Two added lanes this close (end of one taper to the start of the next) become one weaving lane, m.</summary>
    public const double WeaveJoin = 150;
    /// <summary>Gap of the double line between its two strokes (ASTRA 11001 Abb. 29), and each stroke's width (a Leitlinie's), m.</summary>
    public const float DoubleGap = 0.10f, DoubleStroke = 0.15f;
    /// <summary>The broken stroke of a double line beside an added lane, dash and gap, m (shorter than the main line's 6/12: ASTRA's figures draw it so; no value found).</summary>
    public const float DoubleDash = 3f, DoubleGapLength = 3f;
    /// <summary>G lies this many metres upstream (exit) or downstream (entrance) of the ramp's first metre per metre its edge line stands out from the carriageway's (about 1:20).</summary>
    public const double GoreRun = 20, GoreMin = 15, GoreMax = 90;
    /// <summary>The physical nose: where the ribbons' paved edges stand this far apart, at most <see cref="NoseMax"/> past the ramp's end, m.</summary>
    public const double NoseGap = 1.0, NoseMax = 150;
    /// <summary>Chevrons in the gore: one every this many metres, stroke width, m.</summary>
    public const double ChevronStep = 6, ChevronStroke = 0.4;
    /// <summary>How far apart a carriageway's pieces may end across a junction cap and still be one carriageway, m; and how far off line.</summary>
    public const double ChainGap = 75, ChainOffLine = 3.0, ChainTurnDeg = 15;
    /// <summary>A ramp end attaches to a carriageway whose axis is at most this far beyond the two half widths, heading within this.</summary>
    public const double AttachReach = 4.0, AttachTurnDeg = 35;
    /// <summary>Stations along strips and lines, m; strips and hatch are cut into pieces this long (a record goes whole to the tile of its middle).</summary>
    public const double Step = 2.5, PieceLength = 25;
    /// <summary>
    /// How far a span reaches along its carriageway from any of its records, m: a weaving lane from an entrance's node to the next
    /// exit's (an entrance's 300 m lane, <see cref="WeaveJoin"/>, an exit's 175 m and the two gores to <see cref="GoreMax"/>),
    /// rounded up. A block writes (and so plans on) every motorway and ramp line this close to its tiles (TileRewriter, #1660),
    /// so each block a span's records fall in sees all of it.
    /// </summary>
    public const double SpanReach = 800;

    public sealed class Stats
    {
        public int Exits, Entrances, Weaves, LeftHand, Structure, TwoLane, Unattached, Blocked, NoRoom, CapsCrossed, Chevrons, Strips;
        public double LaneM;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    motorway ramps (#2192): {Exits:N0} exits and {Entrances:N0} entrances with their lanes ({LaneM / 1000:F2} km of added lane, {Strips:N0} strip pieces), {Weaves:N0} joined into weaving lanes, {Chevrons:N0} gore chevrons, {CapsCrossed:N0} caps crossed by the carriageway's lines; left as they were: left-hand {LeftHand:N0}, at a bridge or tunnel {Structure:N0}, three lanes or more {TwoLane:N0}, over another road {Blocked:N0}, no room on the carriageway {NoRoom:N0}; ramp ends meeting no carriageway {Unattached:N0}\n");
    }

    // ---- a carriageway as one line through the caps ----------------------------------------------------------------------------

    internal sealed class Chain
    {
        public readonly List<(double X, double Y, double Z)> P = new();
        public readonly List<double> S = new();
        public readonly List<(double X, double Z)> N = new();   // right of travel, per vertex (bisector)
        /// <summary>Per edge: the piece it lies on (null across a cap) and that piece's drawing order against travel.</summary>
        public readonly List<RoadSegment?> EdgeSeg = new();
        public readonly List<RoadSegment> Pieces = new();
        public RoadClass Class;
        public double Half, LaneRight, Lane, Shoulder, EdgeWidth;
        public double Length => S[^1];

        /// <summary>A line through these points (consecutive duplicates dropped) with its stations and per-vertex right normals.</summary>
        public static Chain Of(IEnumerable<(double X, double Y, double Z)> points)
        {
            var c = new Chain();
            foreach (var q in points)
            {
                if (c.P.Count > 0 && Dist(c.P[^1], q) < 1e-3) continue;
                c.S.Add(c.P.Count == 0 ? 0 : c.S[^1] + Dist(c.P[^1], q));
                c.P.Add(q);
            }
            for (int q = 0; q < c.P.Count; q++)
            {
                var a = c.P[Math.Max(0, q - 1)];
                var b = c.P[Math.Min(c.P.Count - 1, q + 1)];
                double fx = b.X - a.X, fz = b.Z - a.Z, l = Math.Sqrt(fx * fx + fz * fz);
                c.N.Add(l < 1e-9 ? (0, 1) : (-fz / l, fx / l));
            }
            return c;
        }

        public (double X, double Y, double Z, double Nx, double Nz, double Fx, double Fz) At(double s)
        {
            s = Math.Clamp(s, 0, Length);
            int i = S.BinarySearch(s);
            if (i < 0) i = ~i - 1;
            i = Math.Clamp(i, 0, P.Count - 2);
            double l = S[i + 1] - S[i], t = l < 1e-9 ? 0 : (s - S[i]) / l;
            var (a, b) = (P[i], P[i + 1]);
            double fx = b.X - a.X, fz = b.Z - a.Z, fl = Math.Sqrt(fx * fx + fz * fz);
            if (fl > 1e-9) { fx /= fl; fz /= fl; }
            double nx = N[i].X + (N[i + 1].X - N[i].X) * t, nz = N[i].Z + (N[i + 1].Z - N[i].Z) * t, nl = Math.Sqrt(nx * nx + nz * nz);
            if (nl > 1e-9) { nx /= nl; nz /= nl; }
            return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t, nx, nz, fx, fz);
        }

        /// <summary>A point <paramref name="t"/> right of the axis at station <paramref name="s"/> (xyz, the axis' height).</summary>
        public (double X, double Y, double Z) Off(double s, double t)
        {
            var a = At(s);
            return (a.X + a.Nx * t, a.Y, a.Z + a.Nz * t);
        }

        /// <summary>Station and offset right of the axis of the nearest point, with the axis heading there.</summary>
        public (double S, double T, double Dist, double Fx, double Fz) Project(double x, double z)
        {
            (double S, double T, double Dist, double Fx, double Fz) best = (0, 0, double.MaxValue, 1, 0);
            for (int i = 0; i + 1 < P.Count; i++)
            {
                double ax = P[i].X, az = P[i].Z, dx = P[i + 1].X - ax, dz = P[i + 1].Z - az, l2 = dx * dx + dz * dz;
                if (l2 < 1e-12) continue;
                double u = Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
                double px = ax + dx * u, pz = az + dz * u, d = Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                if (d >= best.Dist) continue;
                double l = Math.Sqrt(l2), fx = dx / l, fz = dz / l;
                best = (S[i] + l * u, (x - px) * -fz + (z - pz) * fx, d, fx, fz);
            }
            return best;
        }
    }

    private static bool IsCarriageway(RoadSegment s) =>
        s.Class is RoadClass.Motorway or RoadClass.Expressway && s.Attributes.OneWay != 0 && s.PointCount >= 2
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0 && s.Surface == RoadSurface.Paved;

    /// <summary>A segment's points in its travel order, plan (x, z) with heights.</summary>
    internal static List<(double X, double Y, double Z)> Travel(RoadSegment s)
    {
        var p = s.Points;
        var list = new List<(double, double, double)>(s.PointCount);
        for (int i = 0; i < s.PointCount; i++) list.Add((p[i * 3], p[i * 3 + 1], p[i * 3 + 2]));
        if (s.Attributes.OneWay < 0) list.Reverse();
        return list;
    }

    internal static (double X, double Z) Heading(List<(double X, double Y, double Z)> pts, bool atEnd)
    {
        int n = pts.Count;
        var (a, b) = atEnd ? (pts[Math.Max(0, n - 2)], pts[n - 1]) : (pts[0], pts[1]);
        // over the last (first) ~10 m
        if (atEnd) for (int k = n - 2; k >= 0; k--) { a = pts[k]; if (Dist(a, b) >= 10) break; }
        else for (int k = 1; k < n; k++) { b = pts[k]; if (Dist(a, b) >= 10) break; }
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Sqrt(dx * dx + dz * dz);
        return l < 1e-9 ? (1, 0) : (dx / l, dz / l);
    }

    internal static double Dist((double X, double Y, double Z) a, (double X, double Y, double Z) b) =>
        Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));

    /// <summary>A one-way high-speed carriageway's lane block in its travel frame: the right lane's outer edge, the lane width.</summary>
    internal static (double Half, double LaneRight, double Lane, int Lanes) Layout(RoadSegment s)
    {
        float half = s.Width * 0.5f, lane = RoadCrossSection.LaneWidth(s.Class);
        int lanes = Math.Max(s.Attributes.LanesForward, s.Attributes.LanesBackward);
        if (lanes <= 0) lanes = RoadCrossSection.DefaultLanes(s.Class, true);
        float block = lanes * lane;
        if (block > s.Width + 0.01f) return (half, half, lane, lanes);
        float left = -half + Math.Min(RoadCrossSection.InnerMargin(s.Class), s.Width - block);
        return (half, left + block, lane, lanes);
    }

    private static List<Chain> Chains(List<RoadSegment> carriageways)
    {
        var pts = carriageways.Select(Travel).ToList();
        int n = carriageways.Count;
        double cosTurn = Math.Cos(ChainTurnDeg * Math.PI / 180);
        // each piece's best successor: its travel start near this one's end, ahead, heading on, on line; mutual
        var next = new int[n];
        var prev = new int[n];
        Array.Fill(next, -1);
        Array.Fill(prev, -1);
        var bestDist = new double[n];
        for (int i = 0; i < n; i++)
        {
            var end = pts[i][^1];
            var (fx, fz) = Heading(pts[i], true);
            double best = double.MaxValue;
            for (int j = 0; j < n; j++)
            {
                if (j == i || carriageways[j].Class != carriageways[i].Class) continue;
                if (Math.Abs(carriageways[j].Width - carriageways[i].Width) > 0.3) continue;
                if (Layout(carriageways[j]).Lanes != Layout(carriageways[i]).Lanes) continue;
                var st = pts[j][0];
                double dx = st.X - end.X, dz = st.Z - end.Z, along = dx * fx + dz * fz, off = Math.Abs(dx * -fz + dz * fx);
                double d = Math.Sqrt(dx * dx + dz * dz);
                if (d > ChainGap || along < -1 || off > ChainOffLine + d * 0.05) continue;
                var (gx, gz) = Heading(pts[j], false);
                if (gx * fx + gz * fz < cosTurn) continue;
                if (d < best) { best = d; next[i] = j; }
            }
            bestDist[i] = best;
        }
        for (int i = 0; i < n; i++)
            if (next[i] >= 0)
            {
                int j = next[i];
                if (prev[j] < 0 || bestDist[i] < bestDist[prev[j]]) prev[j] = i;
            }
        for (int i = 0; i < n; i++) if (next[i] >= 0 && prev[next[i]] != i) next[i] = -1;

        var chains = new List<Chain>();
        var seen = new bool[n];
        for (int i = 0; i < n; i++)
        {
            if (seen[i] || (prev[i] >= 0 && !IsCycleHead(i, prev))) continue;
            var c = new Chain();
            var first = carriageways[i];
            var (half, laneRight, lane, _) = Layout(first);
            c.Class = first.Class;
            c.Half = half;
            c.LaneRight = laneRight;
            c.Lane = lane;
            c.Shoulder = RoadCrossSection.Shoulder(first.Class);
            c.EdgeWidth = PaintEmitter.HighSpeedEdge(first.Class);
            for (int k = i; k >= 0 && !seen[k]; k = next[k])
            {
                seen[k] = true;
                c.Pieces.Add(carriageways[k]);
                var list = pts[k];
                for (int q = 0; q < list.Count; q++)
                {
                    if (c.P.Count > 0 && Dist(c.P[^1], list[q]) < 1e-3) continue;
                    if (c.P.Count > 0) c.EdgeSeg.Add(q == 0 ? null : carriageways[k]);   // the first edge into a piece crosses its cap
                    c.S.Add(c.P.Count == 0 ? 0 : c.S[^1] + Dist(c.P[^1], list[q]));
                    c.P.Add(list[q]);
                }
            }
            if (c.P.Count < 2) continue;
            for (int q = 0; q < c.P.Count; q++)
            {
                var a = c.P[Math.Max(0, q - 1)];
                var b = c.P[Math.Min(c.P.Count - 1, q + 1)];
                double fx = b.X - a.X, fz = b.Z - a.Z, l = Math.Sqrt(fx * fx + fz * fz);
                c.N.Add(l < 1e-9 ? (0, 1) : (-fz / l, fx / l));
            }
            chains.Add(c);
        }
        return chains;

        // a ring of pieces (a carriageway closing on itself) starts at its lowest index
        bool IsCycleHead(int i, int[] p)
        {
            int k = p[i], guard = 0;
            while (k >= 0 && k != i && guard++ < n) k = p[k];
            return k == i && i == Enumerable.Range(0, n).Where(x => OnCycle(x, i)).Min();
        }
        bool OnCycle(int x, int head)
        {
            int k = head, guard = 0;
            do { if (k == x) return true; k = next[k]; } while (k >= 0 && k != head && guard++ < n);
            return false;
        }
    }

    // ---- attachments -------------------------------------------------------------------------------------------------------

    private sealed class Attachment
    {
        public required Chain Chain;
        public required RoadSegment Ramp;
        public bool Exit;
        /// <summary>The ramp's first (exit) or last (entrance) metre on the chain, and the nose G.</summary>
        public double End, G;
        /// <summary>The gore's outer outline (the ramp's left edge line) as (s, t) from G to P, and the ramp's paved left edge from End to P.</summary>
        public readonly List<(double S, double T)> Outline = new(), PavedLeft = new();
        /// <summary>The ramp's right edge line and paved right edge where its ribbon starts (ends), as offsets on the chain.</summary>
        public double RampRightLine, RampRightEdge, RampLeftLine;
        /// <summary>The added lane: where its taper starts, where it is full, where it stops being full, where its taper ends.</summary>
        public double From, Full, FullTo, To;
    }

    /// <summary>
    /// An exit the planner built a deceleration lane for, in the segments' frame (x east, z south), for the motorway signs
    /// (#2196): <see cref="Edge"/> the carriageway's right paved edge where the lane's taper starts (SSV Art. 86 counts the
    /// signs' distances from there; 4.62 stands there), the traffic's way and its right there, the nose G and the physical nose P.
    /// </summary>
    public readonly record struct ExitLane((double X, double Y, double Z) Edge, double Fx, double Fz, double Nx, double Nz,
        (double X, double Z) G, (double X, double Z) P);

    /// <summary>
    /// The pavement a plan added beside the lines it was planned on (#2197 asked for it): what stands beside a carriageway (a
    /// railing, its clearance) starts from the added lane's outer edge, and beside a ramp from the paved gore's far side.
    /// </summary>
    public sealed class Widening
    {
        private readonly List<(Chain Chain, double From, double To, Func<double, double> Outer)> lanes = new();
        private readonly List<(RoadSegment Ramp, Chain Chain, double S0, double S1, double Half)> gores = new();
        private readonly Dictionary<RoadSegment, List<int>> lanesOf = new(ReferenceEqualityComparer.Instance);

        internal void AddLane(Chain c, double from, double to, Func<double, double> outer)
        {
            lanes.Add((c, from, to, outer));
            foreach (var piece in c.Pieces)
            {
                if (!lanesOf.TryGetValue(piece, out var l)) lanesOf[piece] = l = new();
                l.Add(lanes.Count - 1);
            }
        }

        internal void AddGore(RoadSegment ramp, Chain c, double s0, double s1, double half) => gores.Add((ramp, c, s0, s1, half));

        public bool IsEmpty => lanes.Count == 0 && gores.Count == 0;

        /// <summary>Whether this ramp got its added lane and gore here (a fork gore then leaves its node alone, #2244).</summary>
        internal bool Handles(RoadSegment ramp)
        {
            foreach (var g in gores) if (ReferenceEquals(g.Ramp, ramp)) return true;
            return false;
        }

        /// <summary>
        /// Metres of added pavement beyond <paramref name="seg"/>'s paved edge on one side (<paramref name="right"/> in its drawing
        /// order) at a point (x, z) on its line; 0 where nothing was added. A carriageway's travel right along an added lane (past
        /// an exit's nose out to the ramp's right edge); a ramp's travel left, toward the carriageway, up to the physical nose: all
        /// of it paved to the carriageway's own edge.
        /// </summary>
        public double Extra(RoadSegment seg, bool right, double x, double z)
        {
            sbyte oneWay = seg.Attributes.OneWay;
            if (oneWay == 0) return 0;
            bool travelRight = right == oneWay > 0;
            double extra = 0;
            if (travelRight && lanesOf.TryGetValue(seg, out var ids))
                foreach (int k in ids)
                {
                    var (c, from, to, outer) = lanes[k];
                    var pr = c.Project(x, z);
                    if (pr.S >= from && pr.S <= to) extra = Math.Max(extra, outer(pr.S) - c.Half);
                }
            if (!travelRight)
                foreach (var (ramp, c, s0, s1, half) in gores)
                {
                    if (!ReferenceEquals(ramp, seg)) continue;
                    // up to the physical nose the gore is paved from the ramp's left edge to the carriageway's (the strip, the wedge)
                    var pr = c.Project(x, z);
                    if (pr.S >= s0 && pr.S <= s1) extra = Math.Max(extra, (pr.T - half) - c.Half);
                }
            return Math.Max(0, extra);
        }
    }

    public static Widening Plan(List<RoadSegment> segments, List<RoadPaint> paint, List<RoadAreaProp> areas, IEnumerable<List<RoadPaint>> allPaint, Stats stats,
        List<ExitLane>? exits = null)
    {
        var widening = new Widening();
        var carriageways = segments.Where(IsCarriageway).ToList();
        if (carriageways.Count == 0) return widening;
        var chains = Chains(carriageways);
        var byChain = chains.ToDictionary(c => c, _ => new List<Attachment>());
        double cosAttach = Math.Cos(AttachTurnDeg * Math.PI / 180);

        foreach (var ramp in segments)
        {
            if (ramp.Class != RoadClass.Ramp || ramp.Attributes.OneWay == 0 || ramp.PointCount < 2 || ramp.Surface != RoadSurface.Paved) continue;
            var rp = Travel(ramp);
            foreach (bool exit in (ReadOnlySpan<bool>)[true, false])
            {
                var end = exit ? rp[0] : rp[^1];
                var (hx, hz) = Heading(rp, !exit);
                Chain? on = null;
                (double S, double T, double Dist, double Fx, double Fz) at = default;
                double rampHalf = ramp.Width * 0.5;
                foreach (var c in chains)
                {
                    var pr = c.Project(end.X, end.Z);
                    if (Math.Abs(pr.T) > c.Half + rampHalf + AttachReach || pr.S <= 0 || pr.S >= c.Length) continue;
                    if (pr.Fx * hx + pr.Fz * hz < cosAttach) continue;
                    if (on is null || Math.Abs(pr.T) < Math.Abs(at.T)) { on = c; at = pr; }
                }
                if (on is null) { if (NearAnyCarriageway(carriageways, end)) stats.Unattached++; continue; }
                if (at.T < 0) { stats.LeftHand++; continue; }
                if ((ramp.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) { stats.Structure++; continue; }
                if (Layout(ramp).Lanes > 2) { stats.TwoLane++; continue; }   // a two-lane ramp still opens with one added lane; more is a lane drop
                var a = Attach(on, ramp, rp, exit, at.S);
                if (a is null) { stats.NoRoom++; continue; }
                byChain[on].Add(a);
            }
        }

        var index = new Clearance(segments);
        foreach (var (chain, list) in byChain)
        {
            if (list.Count == 0) continue;
            // an added lane that would run over another road (or off the carriageway's ends) is left out
            list.RemoveAll(a =>
            {
                if (a.From < 0 || a.To > chain.Length) { stats.NoRoom++; return true; }
                if (!index.Clear(chain, a, chain.Half + RampStripWidth(chain))) { stats.Blocked++; return true; }
                return false;
            });
            if (exits is not null)
                foreach (var a in list.Where(a => a.Exit))
                {
                    var at = chain.At(a.From);
                    var g = chain.Off(a.G, OuterStroke(chain));
                    (double S, double T) p = a.PavedLeft.Count > 0 ? a.PavedLeft.MaxBy(q => q.S) : (a.End, chain.Half);
                    var nose = chain.Off(p.S, p.T);
                    exits.Add(new ExitLane(chain.Off(a.From, chain.Half), at.Fx, at.Fz, at.Nx, at.Nz, (g.X, g.Z), (nose.X, nose.Z)));
                }
            // in the ramps' own order along the carriageway: an exit's lane opens before an entrance just behind it ends
            list.Sort((x, y) => x.End.CompareTo(y.End));
            // spans: runs of attachments whose lanes join
            var spans = new List<List<Attachment>>();
            foreach (var a in list)
            {
                if (spans.Count > 0 && a.From <= spans[^1].Max(b => b.To) + WeaveJoin && Joinable(spans[^1][^1], a)) spans[^1].Add(a);
                else spans.Add([a]);
            }
            foreach (var span in spans) Emit(chain, span, paint, areas, allPaint, stats, widening);
        }
        return widening;
    }

    /// <summary>A lane may run on from an entrance into a later exit (weaving); never from an exit into anything.</summary>
    private static bool Joinable(Attachment before, Attachment after) => !before.Exit && after.Exit;

    private static bool NearAnyCarriageway(List<RoadSegment> carriageways, (double X, double Y, double Z) p)
    {
        foreach (var c in carriageways)
            for (int i = 0; i < c.PointCount; i++)
                if (Math.Abs(c.Points[i * 3] - p.X) < 20 && Math.Abs(c.Points[i * 3 + 2] - p.Z) < 20) return true;
        return false;
    }

    /// <summary>The added lane's strip: from the carriageway's paved edge to the new shoulder's edge.</summary>
    private static double RampStripWidth(Chain c) => OuterEdge(c) - c.Half;

    /// <summary>Offsets right of the axis: the double line's strokes, the added lane's Randlinie, the new paved edge.</summary>
    private static double InnerStroke(Chain c) => c.LaneRight + DoubleStroke * 0.5;
    private static double OuterStroke(Chain c) => c.LaneRight + DoubleStroke + DoubleGap + DoubleStroke * 0.5;
    private static double AddedLaneRight(Chain c) => c.LaneRight + DoubleStroke * 2 + DoubleGap + c.Lane;
    private static double AddedEdgeLine(Chain c) => AddedLaneRight(c) + c.EdgeWidth * 0.5;
    private static double OuterEdge(Chain c) => AddedLaneRight(c) + c.EdgeWidth + c.Shoulder;
    private static double MainEdgeLine(Chain c) => c.LaneRight + c.EdgeWidth * 0.5;

    private static Attachment? Attach(Chain c, RoadSegment ramp, List<(double X, double Y, double Z)> rp, bool exit, double sNode)
    {
        var (rHalf, rLaneRight, rLane, rLanes) = Layout(ramp);
        double rLeftLane = rLaneRight - rLanes * rLane;
        double rEdge = PaintEmitter.HighSpeedEdge(ramp.Class);
        // the ramp's points from its end on the carriageway outward, with their right normals (travel frame of the ramp)
        var walk = exit ? rp : Enumerable.Reverse(rp).ToList();
        var a = new Attachment { Chain = c, Ramp = ramp, Exit = exit };
        double sign = exit ? 1 : -1;   // walking against the ramp's travel on an entrance: its right is our left
        (double X, double Z) RightN(int i)
        {
            var p0 = walk[Math.Max(0, i - 1)];
            var p1 = walk[Math.Min(walk.Count - 1, i + 1)];
            double fx = (p1.X - p0.X) * sign, fz = (p1.Z - p0.Z) * sign, l = Math.Sqrt(fx * fx + fz * fz);
            return l < 1e-9 ? (0, 0) : (-fz / l, fx / l);
        }
        (double S, double T) On(int i, double offset)
        {
            var n = RightN(i);
            var pr = c.Project(walk[i].X + n.X * offset, walk[i].Z + n.Z * offset);
            return (pr.S, pr.T);
        }

        var start = On(0, 0);
        a.End = start.S;
        a.RampLeftLine = On(0, rLeftLane - rEdge * 0.5).T;
        a.RampRightLine = On(0, rLaneRight + rEdge * 0.5).T;
        a.RampRightEdge = On(0, rHalf).T;
        if (a.RampRightEdge < c.Half + 0.5) return null;   // the ramp starts inside the carriageway: no gore to draw

        // G: the ramp's edge line comes off the double line's outer stroke on a 1:20 run
        double stand = Math.Max(0, a.RampLeftLine - OuterStroke(c));
        double gore = Math.Clamp(stand * GoreRun, GoreMin, GoreMax);
        a.G = a.End - sign * gore;

        // the outline from G to the ramp's first metre, then the ramp's left edge line to the physical nose
        a.Outline.Add((a.G, OuterStroke(c)));
        a.Outline.Add((a.End, a.RampLeftLine));
        double walked = 0;
        for (int i = 0; i < walk.Count; i++)
        {
            if (i > 0) walked += Dist(walk[i - 1], walk[i]);
            var line = On(i, rLeftLane - rEdge * 0.5);
            var edge = On(i, -rHalf);
            if (i > 0) a.Outline.Add(line);
            a.PavedLeft.Add(edge);
            if (edge.T - c.Half >= NoseGap || walked >= NoseMax || (exit ? line.S < a.End - 1 : line.S > a.End + 1)) break;
        }
        if (exit)
        {
            a.FullTo = a.G;
            a.Full = a.G - ExitParallel;
            a.From = a.Full - ExitTaper;
            a.To = a.End;
        }
        else
        {
            a.From = a.End;
            a.Full = a.G;
            a.FullTo = a.G + EntryParallel;
            a.To = a.FullTo + EntryTaper;
        }
        return a;
    }

    // ---- clearance ---------------------------------------------------------------------------------------------------------

    /// <summary>Other at-grade roads' ribbons, to keep a strip off them.</summary>
    private sealed class Clearance
    {
        private const double Cell = 20;
        private readonly Dictionary<(int, int), List<(double Ax, double Az, double Bx, double Bz, double Half, RoadSegment Seg)>> _cells = new();

        public Clearance(List<RoadSegment> segments)
        {
            foreach (var s in segments)
            {
                if (s.Class > RoadClass.Lane && s.Class != RoadClass.Ramp) continue;
                if ((s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0 || s.PointCount < 2) continue;
                double half = s.Width * 0.5;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var e = (s.Points[i * 3], s.Points[i * 3 + 2], s.Points[i * 3 + 3], s.Points[i * 3 + 5], half, s);
                    int c0 = (int)Math.Floor((Math.Min(e.Item1, e.Item3) - half) / Cell), c1 = (int)Math.Floor((Math.Max(e.Item1, e.Item3) + half) / Cell);
                    int r0 = (int)Math.Floor((Math.Min(e.Item2, e.Item4) - half) / Cell), r1 = (int)Math.Floor((Math.Max(e.Item2, e.Item4) + half) / Cell);
                    for (int r = r0; r <= r1; r++)
                        for (int c = c0; c <= c1; c++)
                            (_cells.TryGetValue((c, r), out var l) ? l : _cells[(c, r)] = new()).Add(e);
                }
            }
        }

        /// <summary>No other road's ribbon under the strip's outer half along the parallel lane and the tapers (the gore is the ramp's own).</summary>
        public bool Clear(Chain chain, Attachment a, double outer)
        {
            double lo = a.Exit ? a.From : a.G, hi = a.Exit ? a.G : a.To;
            for (double s = lo; s <= hi; s += Step * 2)
            {
                var p = chain.Off(s, (chain.Half + outer) * 0.5 + 0.5);
                if (!_cells.TryGetValue(((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Z / Cell)), out var list)) continue;
                foreach (var e in list)
                {
                    if (ReferenceEquals(e.Seg, a.Ramp) || chain.Pieces.Contains(e.Seg)) continue;
                    double dx = e.Bx - e.Ax, dz = e.Bz - e.Az, l2 = dx * dx + dz * dz;
                    double u = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - e.Ax) * dx + (p.Z - e.Az) * dz) / l2, 0, 1);
                    double qx = e.Ax + dx * u - p.X, qz = e.Az + dz * u - p.Z;
                    if (qx * qx + qz * qz < e.Half * e.Half)
                    {
                        // a ramp of the same interchange alongside is no obstacle where it is ours already (the other ramp's own gore)
                        if (e.Seg.Class == RoadClass.Ramp) continue;
                        return false;
                    }
                }
            }
            return true;
        }
    }

    // ---- what is written ---------------------------------------------------------------------------------------------------

    private static void Emit(Chain c, List<Attachment> span, List<RoadPaint> paint, List<RoadAreaProp> areas, IEnumerable<List<RoadPaint>> allPaint, Stats stats, Widening widening)
    {
        double from = span.Min(a => a.From), to = span.Max(a => a.To);
        bool weave = span.Count > 1;
        if (weave) stats.Weaves++;
        foreach (var a in span) { if (a.Exit) stats.Exits++; else stats.Entrances++; }

        // the strip's outer edge right of the axis at a station: tapers, full lane, and toward the ramps' own edges at the gores
        var first = span[0];
        var last = span[^1];
        double fullFrom = first.Exit ? first.Full : first.G, fullTo = last.Exit ? last.G : last.FullTo;
        double full = OuterEdge(c);
        double Outer(double s)
        {
            if (first.Exit && s < first.Full) return c.Half + (full - c.Half) * Math.Clamp((s - first.From) / (first.Full - first.From), 0, 1);
            if (!first.Exit && s < first.G) return Lerp(first.RampRightEdge, full, (s - first.End) / (first.G - first.End));
            if (!last.Exit && s > last.FullTo) return c.Half + (full - c.Half) * Math.Clamp((last.To - s) / (last.To - last.FullTo), 0, 1);
            if (last.Exit && s > last.G) return Lerp(full, last.RampRightEdge, (s - last.G) / (last.End - last.G));
            return full;
        }
        widening.AddLane(c, from, to, Outer);
        foreach (var a in span)
            if (a.PavedLeft.Count > 0)
                widening.AddGore(a.Ramp, c, a.PavedLeft.Min(p => p.S), a.PavedLeft.Max(p => p.S), a.Ramp.Width * 0.5);
        // the added lane's Randlinie, on the same plan
        double EdgeLine(double s)
        {
            double line = AddedEdgeLine(c), main = MainEdgeLine(c);
            if (first.Exit && s < first.Full) return main + (line - main) * Math.Clamp((s - first.From) / (first.Full - first.From), 0, 1);
            if (!first.Exit && s < first.G) return Lerp(first.RampRightLine, line, (s - first.End) / (first.G - first.End));
            if (!last.Exit && s > last.FullTo) return main + (line - main) * Math.Clamp((last.To - s) / (last.To - last.FullTo), 0, 1);
            if (last.Exit && s > last.G) return Lerp(line, last.RampRightLine, (s - last.G) / (last.End - last.G));
            return line;
        }

        // 1. the strip, in pieces
        var stations = Stations(from, to);
        for (int k0 = 0; k0 + 1 < stations.Count; )
        {
            int k1 = k0;
            while (k1 + 1 < stations.Count && stations[k1 + 1] - stations[k0] <= PieceLength) k1++;
            if (k1 == k0) k1++;
            var v = new List<float>();
            var idx = new List<ushort>();
            for (int k = k0; k <= k1; k++)
            {
                double s = stations[k], o = Math.Max(c.Half, Outer(s));
                Add(v, c.Off(s, c.Half - 0.05));
                Add(v, c.Off(s, o));
                if (k > k0)
                {
                    ushort i0 = (ushort)((k - k0 - 1) * 2), i1 = (ushort)(i0 + 1), i2 = (ushort)(i0 + 2), i3 = (ushort)(i0 + 3);
                    idx.AddRange([i0, i2, i3, i0, i3, i1]);
                }
            }
            areas.Add(new RoadAreaProp { Type = AreaPropType.Pavement, Flags = PropFlags.None, Height = 0f, Vertices = v.ToArray(), Indices = idx.ToArray() });
            stats.Strips++;
            k0 = k1;
        }
        stats.LaneM += fullTo - fullFrom;

        // 2. the gores: paved between the ribbons to the physical nose, chevrons from G to it
        foreach (var a in span) Gore(c, a, paint, areas, stats);

        // 3. the carriageway's right Randlinie: cut along the lane and the gores, drawn again as this layout wants it
        double cutFrom = span.Min(a => a.Exit ? a.From : a.PavedLeft.Min(p => p.S)), cutTo = span.Max(a => a.Exit ? a.PavedLeft.Max(p => p.S) : a.To);
        CutRightLine(c, cutFrom, cutTo, allPaint);
        float edgeW = (float)c.EdgeWidth;
        // before the span and after it to the cut's ends: the plain Randlinie
        Line(c, paint, cutFrom, from, _ => MainEdgeLine(c), edgeW, 0, 0);
        Line(c, paint, to, cutTo, _ => MainEdgeLine(c), edgeW, 0, 0);
        // along the gores: the Randlinie is the gore's inner outline
        foreach (var a in span)
        {
            if (a.Exit) Line(c, paint, a.G, a.To, _ => MainEdgeLine(c), edgeW, 0, 0);
            else Line(c, paint, a.From, a.G, _ => MainEdgeLine(c), edgeW, 0, 0);
        }
        // between the through lane and the added one
        double lineFrom = first.Exit ? first.From : first.G + EntrySolid, lineTo = last.Exit ? last.G : last.FullTo;
        if (!first.Exit) Line(c, paint, first.G, first.G + EntrySolid, _ => MainEdgeLine(c), edgeW, 0, 0);   // the acceleration area: no lane change yet
        if (weave)
            Line(c, paint, lineFrom, lineTo, _ => c.LaneRight + DoubleStroke * 0.5 + DoubleGap * 0.5, DoubleStroke, PaintEmitter.HighSpeedDash, PaintEmitter.HighSpeedGap);   // a weaving lane: a Leitlinie
        else
        {
            // a double line: broken on the side that may cross it (an exit's through lane, an entrance's added lane)
            bool brokenInside = first.Exit;
            Line(c, paint, lineFrom, lineTo, _ => InnerStroke(c), DoubleStroke, brokenInside ? DoubleDash : 0, brokenInside ? DoubleGapLength : 0);
            Line(c, paint, lineFrom, lineTo, _ => OuterStroke(c), DoubleStroke, brokenInside ? 0 : DoubleDash, brokenInside ? 0 : DoubleGapLength);
        }
        // the added lane's own Randlinie, from the ramp's right edge line round the strip
        Line(c, paint, from, to, EdgeLine, edgeW, 0, 0);

        // 4. across the junction caps inside the span: the carriageway's other lines carry on
        CrossCaps(c, from, to, paint, stats);
    }

    private static void Gore(Chain c, Attachment a, List<RoadPaint> paint, List<RoadAreaProp> areas, Stats stats)
    {
        // the outline as a function of station, from G to P
        var outline = a.Outline.OrderBy(p => p.S).ToList();
        double OutlineAt(double s)
        {
            if (s <= outline[0].S) return outline[0].T;
            for (int i = 0; i + 1 < outline.Count; i++)
                if (s <= outline[i + 1].S) return Lerp(outline[i].T, outline[i + 1].T, (s - outline[i].S) / Math.Max(1e-9, outline[i + 1].S - outline[i].S));
            return outline[^1].T;
        }
        var paved = a.PavedLeft.OrderBy(p => p.S).ToList();
        double PavedAt(double s)
        {
            if (paved.Count == 0) return c.Half;
            if (s <= paved[0].S) return paved[0].T;
            for (int i = 0; i + 1 < paved.Count; i++)
                if (s <= paved[i + 1].S) return Lerp(paved[i].T, paved[i + 1].T, (s - paved[i].S) / Math.Max(1e-9, paved[i + 1].S - paved[i].S));
            return paved[^1].T;
        }
        double pS = a.Exit ? outline[^1].S : outline[0].S;   // the physical nose
        double lo = Math.Min(a.End, pS), hi = Math.Max(a.End, pS);

        // paved between the carriageway's edge and the ramp's, from the ramp's first metre to the nose
        if (hi - lo > 1)
        {
            var st = Stations(lo, hi);
            var v = new List<float>();
            var idx = new List<ushort>();
            for (int k = 0; k < st.Count; k++)
            {
                double t = Math.Max(c.Half, PavedAt(st[k]) + 0.05);
                Add(v, c.Off(st[k], c.Half - 0.05));
                Add(v, c.Off(st[k], t));
                if (k > 0)
                {
                    ushort i0 = (ushort)((k - 1) * 2), i1 = (ushort)(i0 + 1), i2 = (ushort)(i0 + 2), i3 = (ushort)(i0 + 3);
                    idx.AddRange([i0, i2, i3, i0, i3, i1]);
                }
            }
            areas.Add(new RoadAreaProp { Type = AreaPropType.Pavement, Flags = PropFlags.None, Height = 0f, Vertices = v.ToArray(), Indices = idx.ToArray() });
            stats.Strips++;
        }

        // the outline itself (the ramp's left edge line carried to G)
        Line(c, paint, Math.Min(a.G, a.End), Math.Max(a.G, a.End), OutlineAt, (float)PaintEmitter.HighSpeedEdge(a.Ramp.Class), 0, 0);

        // chevrons: a V every ChevronStep from the nose toward G, its point on the gore's middle, pointing to G
        double inner = MainEdgeLine(c) + c.EdgeWidth * 0.5;
        double gLo = Math.Min(a.G, pS), gHi = Math.Max(a.G, pS), dir = a.Exit ? -1 : 1;   // toward G
        var cv = new List<float>();
        var ci = new List<ushort>();
        void Flush()
        {
            if (ci.Count == 0) return;
            paint.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Hatch, Rgba = PaintEmitter.White, Vertices = cv.ToArray(), Indices = ci.ToArray() });
            cv.Clear();
            ci.Clear();
        }
        double pieceStart = double.NaN;
        for (double s = gLo + ChevronStep * 0.5; s < gHi - 0.5; s += ChevronStep)
        {
            double outer = OutlineAt(s) - PaintEmitter.HighSpeedEdge(a.Ramp.Class) * 0.5;
            double w = outer - inner;
            if (w < 1.0) continue;   // where the gore is still a sliver near G
            double mid = (inner + outer) * 0.5, back = Math.Min(w * 0.6, ChevronStep * 0.8);
            // the arms go back from the point (toward the nose) to each edge
            Stroke(c, cv, ci, (s, mid), (s - dir * back, inner + 0.1), ChevronStroke);
            Stroke(c, cv, ci, (s, mid), (s - dir * back, outer - 0.1), ChevronStroke);
            stats.Chevrons++;
            if (double.IsNaN(pieceStart)) pieceStart = s;
            if (s - pieceStart >= PieceLength) { Flush(); pieceStart = double.NaN; }
        }
        Flush();
    }

    /// <summary>A stroke as a thin quad from (s, t) to (s, t), plan width <paramref name="width"/>.</summary>
    internal static void Stroke(Chain c, List<float> v, List<ushort> idx, (double S, double T) p0, (double S, double T) p1, double width)
    {
        var a = c.Off(p0.S, p0.T);
        var b = c.Off(p1.S, p1.T);
        double dx = b.X - a.X, dz = b.Z - a.Z, l = Math.Sqrt(dx * dx + dz * dz);
        if (l < 1e-6) return;
        double nx = -dz / l * width * 0.5, nz = dx / l * width * 0.5;
        ushort i = (ushort)(v.Count / 3);
        Add(v, (a.X + nx, a.Y, a.Z + nz));
        Add(v, (a.X - nx, a.Y, a.Z - nz));
        Add(v, (b.X - nx, b.Y, b.Z - nz));
        Add(v, (b.X + nx, b.Y, b.Z + nz));
        idx.AddRange([i, (ushort)(i + 1), (ushort)(i + 2), i, (ushort)(i + 2), (ushort)(i + 3)]);
    }

    /// <summary>A painted line along the chain from station <paramref name="s0"/> to <paramref name="s1"/>, offset by a function of the station.</summary>
    private static void Line(Chain c, List<RoadPaint> paint, double s0, double s1, Func<double, double> offset, float width, float dash, float gap)
    {
        s0 = Math.Max(0, s0);
        s1 = Math.Min(c.Length, s1);
        if (s1 - s0 < 0.5) return;
        var v = new List<float>();
        foreach (double s in Stations(s0, s1)) Add(v, c.Off(s, offset(s)));
        paint.Add(new RoadPaint
        {
            Shape = PaintShape.Polyline, Type = dash > 0 ? PaintType.WhiteDashed : PaintType.WhiteSolid, Rgba = PaintEmitter.White,
            Width = width, Dash = dash, Gap = gap, Vertices = v.ToArray(),
        });
    }

    /// <summary>
    /// Removes the carriageway's right Randlinie between two chain stations from the paint already laid along its pieces (what is
    /// left of each is kept, on its piece).
    /// </summary>
    private static void CutRightLine(Chain c, double s0, double s1, IEnumerable<List<RoadPaint>> allPaint)
    {
        foreach (var list in allPaint)
            for (int k = list.Count - 1; k >= 0; k--)
            {
                var q = list[k];
                if (q.Segment is not { } seg || !c.Pieces.Contains(seg) || q.Dash != 0) continue;
                // the right edge of travel: offset sign follows the drawing direction
                double travelOffset = q.Offset * seg.Attributes.OneWay;
                if (Math.Abs(travelOffset - MainEdgeLine(c)) > 0.2) continue;
                var line = q.Vertices;
                int n = line.Length / 3;
                if (n < 2) continue;
                // the line's own metres (along its offset polyline, drawing order) where the chain's stations s0 and s1 fall
                var at = new List<(double Along, double S)>(n);
                double along = 0;
                for (int i = 0; i < n; i++)
                {
                    if (i > 0) along += Math.Sqrt(Sq(line[i * 3] - line[i * 3 - 3]) + Sq(line[i * 3 + 2] - line[i * 3 - 1]));
                    at.Add((along, c.Project(line[i * 3], line[i * 3 + 2]).S));
                }
                double lo = double.MaxValue, hi = double.MinValue;
                void Inside(double a) { lo = Math.Min(lo, a); hi = Math.Max(hi, a); }
                for (int i = 0; i < n; i++)
                {
                    if (at[i].S >= s0 && at[i].S <= s1) Inside(at[i].Along);
                    if (i == 0) continue;
                    var (a0, sa) = at[i - 1];
                    var (a1, sb) = at[i];
                    foreach (double target in (ReadOnlySpan<double>)[s0, s1])
                        if ((sa - target) * (sb - target) < 0) Inside(a0 + (a1 - a0) * (target - sa) / (sb - sa));
                }
                if (hi < lo) continue;
                // keep what lies outside the cut, on its piece (From/To are the line's own metres from the piece's start)
                list.RemoveAt(k);
                double f = q.From, t = float.IsPositiveInfinity(q.To) ? q.From + along : q.To;
                if (lo > 1) list.Insert(k, RoadPaint.AlongSegment(seg, q.Type, q.Rgba, q.Width, 0, 0, q.Offset, f, f + lo, q.Variant));
                if (t - (f + hi) > 1) list.Insert(k, RoadPaint.AlongSegment(seg, q.Type, q.Rgba, q.Width, 0, 0, q.Offset, f + hi, t, q.Variant));
            }
    }

    /// <summary>The carriageway's left Randlinie and Leitlinien across each junction cap between two stations (the gaps in its pieces).</summary>
    private static void CrossCaps(Chain c, double s0, double s1, List<RoadPaint> paint, Stats stats)
    {
        var first = c.Pieces[0];
        var (half, laneRight, lane, lanes) = Layout(first);
        double laneLeft = laneRight - lanes * lane;
        float edgeW = (float)c.EdgeWidth;
        for (int e = 0; e < c.EdgeSeg.Count; e++)
        {
            if (c.EdgeSeg[e] is not null) continue;
            double a = c.S[e], b = c.S[e + 1];
            if (b < s0 || a > s1 || b - a < 0.5) continue;
            stats.CapsCrossed++;
            Line(c, paint, a, b, _ => laneLeft - c.EdgeWidth * 0.5, edgeW, 0, 0);
            for (int k = 1; k < lanes; k++)
            {
                double off = laneLeft + k * lane;
                Line(c, paint, a, b, _ => off, PaintEmitter.LineWidth, PaintEmitter.HighSpeedDash, PaintEmitter.HighSpeedGap);
            }
        }
    }

    internal static List<double> Stations(double from, double to)
    {
        var list = new List<double>();
        if (to <= from) return list;
        int n = Math.Max(1, (int)Math.Ceiling((to - from) / Step));
        for (int i = 0; i <= n; i++) list.Add(from + (to - from) * i / n);
        return list;
    }

    internal static void Add(List<float> v, (double X, double Y, double Z) p)
    {
        v.Add((float)p.X);
        v.Add((float)p.Y);
        v.Add((float)p.Z);
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * Math.Clamp(double.IsFinite(t) ? t : 1, 0, 1);
    private static double Sq(double x) => x * x;
}
