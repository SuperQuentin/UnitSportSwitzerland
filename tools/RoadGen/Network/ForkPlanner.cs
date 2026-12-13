using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;

namespace UnitSport.Tools.RoadGen.Network;

using P3 = (double X, double Y, double Z);

/// <summary>
/// Motorway forks and merges (#2244): where a one-way motorway, expressway or ramp splits into two one-way roads, or two
/// become one, with no lane added beside a carriageway that goes on (that case is <see cref="RampPlanner"/>'s), the two roads
/// get the painted gore between them, as SSV 6.20 and ASTRA draw it at a Verzweigung, a lane split or two ramps joining:
/// <list type="bullet">
/// <item>the geometric nose G on the joining road's lane line where its lanes divide between the two;</item>
/// <item>the gore's outline from G to each road's facing Randlinie, and the outer Randlinien and Leitlinien across the
/// junction cap between the pieces;</item>
/// <item>pavement between the two ribbons up to the physical nose P (where their paved edges stand
/// <see cref="RampPlanner.NoseGap"/> apart), its Sperrfläche chevrons pointing to G.</item>
/// </list>
/// Values and the Perly case in <c>docs/notes/tools/motorway-ramps.md</c>. Records lie on whole lines in the block frame,
/// like the ramps'.
/// </summary>
public static class ForkPlanner
{
    /// <summary>The two roads' ends lie within this of the joining road's end (across the junction cap), m.</summary>
    public const double ForkReach = 60;
    /// <summary>Each of the two heads within this of the joining road, degrees.</summary>
    public const double ForkTurnDeg = 40;
    /// <summary>How far beside the joining road's edge a branch's end may lie, beyond the two half widths, m.</summary>
    public const double ForkSide = 8;
    /// <summary>How far from the node the left and right branch are told apart, m.</summary>
    public const double SideProbe = 20;

    public sealed class Stats
    {
        public int Splits, Merges, Chevrons, Crowded, Ramps, NoGore;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    motorway forks (#2244): {Splits:N0} splits and {Merges:N0} merges with their gores, {Chevrons:N0} chevrons; left as they were: a ramp with its added lane {Ramps:N0}, three or more roads at the node {Crowded:N0}, no room for a gore {NoGore:N0}\n");
    }

    private static bool IsRoad(RoadSegment s) =>
        s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp && s.Attributes.OneWay != 0 && s.PointCount >= 2
        && (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0 && s.Surface == RoadSurface.Paved;

    public static void Plan(List<RoadSegment> segments, List<RoadPaint> paint, List<RoadAreaProp> areas, RampPlanner.Widening ramps, Stats stats)
    {
        var roads = segments.Where(IsRoad).ToList();
        var pts = roads.Select(RampPlanner.Travel).ToList();
        int n = roads.Count;
        double cos = Math.Cos(ForkTurnDeg * Math.PI / 180);
        var near = new List<int>(4);
        for (int u = 0; u < n; u++)
        {
            foreach (bool split in (ReadOnlySpan<bool>)[true, false])
            {
                // a split: two roads start where u ends; a merge: two end where u starts
                var node = split ? pts[u][^1] : pts[u][0];
                var (fx, fz) = RampPlanner.Heading(pts[u], split);
                near.Clear();
                for (int j = 0; j < n; j++)
                {
                    if (j == u) continue;
                    var q = split ? pts[j][0] : pts[j][^1];
                    double dx = q.X - node.X, dz = q.Z - node.Z, d = Math.Sqrt(dx * dx + dz * dz);
                    double along = (dx * fx + dz * fz) * (split ? 1 : -1), lat = Math.Abs(dx * -fz + dz * fx);
                    if (d > ForkReach || along < -2 || lat > (roads[u].Width + roads[j].Width) * 0.5 + ForkSide) continue;
                    var (gx, gz) = RampPlanner.Heading(pts[j], !split);
                    if (gx * fx + gz * fz < cos) continue;
                    near.Add(j);
                }
                if (near.Count < 2) continue;
                if (near.Count > 2) { stats.Crowded++; continue; }
                if (ramps.Handles(roads[near[0]]) || ramps.Handles(roads[near[1]]) || ramps.Handles(roads[u])) { stats.Ramps++; continue; }
                // which branch is on the left of travel: their points a little way from the node, in u's frame
                double Side(int j)
                {
                    var p = AtFromNode(pts[j], split, SideProbe);
                    return (p.X - node.X) * -fz + (p.Z - node.Z) * fx;   // + right of travel
                }
                int left = near[0], right = near[1];
                if (Side(left) > Side(right)) (left, right) = (right, left);
                if (Fork(roads[u], pts[u], roads[left], pts[left], roads[right], pts[right], split, paint, areas, stats))
                {
                    if (split) stats.Splits++;
                    else stats.Merges++;
                }
                else stats.NoGore++;
            }
        }
    }

    /// <summary>The point <paramref name="m"/> metres along a road from its end at the node (its start at a split, its end at a merge).</summary>
    private static P3 AtFromNode(List<P3> p, bool split, double m)
    {
        var walk = split ? p : Enumerable.Reverse(p).ToList();
        double left = m;
        for (int i = 1; i < walk.Count; i++)
        {
            double l = RampPlanner.Dist(walk[i - 1], walk[i]);
            if (l >= left) return Lerp(walk[i - 1], walk[i], left / l);
            left -= l;
        }
        return walk[^1];
    }

    private static bool Fork(RoadSegment u, List<P3> up, RoadSegment l, List<P3> lp, RoadSegment r, List<P3> rp, bool split,
        List<RoadPaint> paint, List<RoadAreaProp> areas, Stats stats)
    {
        var (uHalf, uLaneRight, uLane, uLanes) = RampPlanner.Layout(u);
        var (lHalf, lLaneRight, lLane, lLanes) = RampPlanner.Layout(l);
        var (rHalf, rLaneRight, rLane, rLanes) = RampPlanner.Layout(r);
        double uLaneLeft = uLaneRight - uLanes * uLane, lLaneLeft = lLaneRight - lLanes * lLane, rLaneLeft = rLaneRight - rLanes * rLane;
        double uEdge = PaintEmitter.HighSpeedEdge(u.Class), lEdge = PaintEmitter.HighSpeedEdge(l.Class), rEdge = PaintEmitter.HighSpeedEdge(r.Class);

        // the facing edges (travel frame): the left road's right side, the right road's left side, walked away from the node
        var lLine = Away(Offset(lp, lLaneRight + lEdge * 0.5), split);
        var rLine = Away(Offset(rp, rLaneLeft - rEdge * 0.5), split);
        var lPaved = Away(Offset(lp, lHalf), split);
        var rPaved = Away(Offset(rp, -rHalf), split);
        var lAxis = Away(lp, split);

        // samples along the left road's line until the paved edges stand NoseGap apart (the physical nose)
        var samples = new List<(P3 A, P3 B, P3 Ap, P3 Bp, double PavedGap)>();
        var lineChain = RampPlanner.Chain.Of(lLine);
        var pavedChain = RampPlanner.Chain.Of(lPaved);
        var axisChain = RampPlanner.Chain.Of(lAxis);
        if (lineChain.P.Count < 2 || rLine.Count < 2) return false;
        double limit = Math.Min(lineChain.Length, RampPlanner.NoseMax);
        foreach (double w in RampPlanner.Stations(0, limit))
        {
            var a = lineChain.Off(w, 0);
            var (b, bAtEnd) = Nearest(rLine, a);
            double ps = Math.Min(w * pavedChain.Length / Math.Max(1e-9, lineChain.Length), pavedChain.Length);
            var ap = pavedChain.Off(ps, 0);
            var (bp, _) = Nearest(rPaved, ap);
            // the gap measured across the left road (toward the right road positive)
            var at = axisChain.At(Math.Min(w * axisChain.Length / Math.Max(1e-9, lineChain.Length), axisChain.Length));
            double toward = split ? 1 : -1;   // walked against travel at a merge: the right of travel is the walk's left
            double gap = ((bp.X - ap.X) * at.Nx + (bp.Z - ap.Z) * at.Nz) * toward;
            samples.Add((a, b, ap, bp, gap));
            if (gap >= RampPlanner.NoseGap || bAtEnd) break;
        }
        if (samples.Count < 2 || samples[^1].PavedGap < RampPlanner.NoseGap * 0.5) return false;

        // G: on the joining road's lane line where its lanes divide (in proportion when the two do not add up to its lanes)
        double share = lLanes + rLanes == uLanes ? lLanes : uLanes * (double)lLanes / Math.Max(1, lLanes + rLanes);
        double divide = uLaneLeft + share * uLane;
        var node = split ? up[^1] : up[0];
        var (nx, nz) = RightNormal(up, split);
        P3 g = (node.X + nx * divide, node.Y, node.Z + nz * divide);

        // the gore's axis from G through the middles of the facing lines
        var axis = RampPlanner.Chain.Of(new[] { g }.Concat(samples.Select(s => Mid(s.A, s.B))));
        if (axis.P.Count < 3) return false;

        // 1. pavement between the ribbons where they stand apart, up to the nose
        var v = new List<float>();
        var idx = new List<ushort>();
        foreach (var s in samples)
        {
            if (s.PavedGap <= 0.02) { if (idx.Count > 0) Flush(); else v.Clear(); continue; }
            RampPlanner.Add(v, s.Ap);
            RampPlanner.Add(v, s.Bp);
            int k = v.Count / 6 - 1;
            if (k > 0)
            {
                ushort i0 = (ushort)((k - 1) * 2), i1 = (ushort)(i0 + 1), i2 = (ushort)(i0 + 2), i3 = (ushort)(i0 + 3);
                idx.AddRange([i0, i2, i3, i0, i3, i1]);
            }
        }
        if (idx.Count > 0) Flush();
        void Flush()
        {
            areas.Add(new RoadAreaProp { Type = AreaPropType.Pavement, Flags = PropFlags.None, Height = 0f, Vertices = v.ToArray(), Indices = idx.ToArray() });
            v = new();
            idx = new();
        }

        // 2. the outline from G to each road's facing Randlinie, and the cap's other lines
        Straight(paint, g, samples[0].A, (float)lEdge, 0, 0);
        Straight(paint, g, samples[0].B, (float)rEdge, 0, 0);
        var uOff = (P3 p, double t) => (p.X + nx * t, p.Y, p.Z + nz * t);
        var lStart = split ? lp[0] : lp[^1];
        var rStart = split ? rp[0] : rp[^1];
        var (lnx, lnz) = RightNormal(lp, !split);
        var (rnx, rnz) = RightNormal(rp, !split);
        P3 LOff(double t) => (lStart.X + lnx * t, lStart.Y, lStart.Z + lnz * t);
        P3 ROff(double t) => (rStart.X + rnx * t, rStart.Y, rStart.Z + rnz * t);
        Straight(paint, uOff(node, uLaneLeft - uEdge * 0.5), LOff(lLaneLeft - lEdge * 0.5), (float)lEdge, 0, 0);
        Straight(paint, uOff(node, uLaneRight + uEdge * 0.5), ROff(rLaneRight + rEdge * 0.5), (float)rEdge, 0, 0);
        if (lLanes + rLanes == uLanes)
            for (int k = 1; k < uLanes; k++)
            {
                if (k == lLanes) continue;   // the lane line that becomes the gore at G
                var to = k < lLanes ? LOff(lLaneLeft + k * lLane) : ROff(rLaneLeft + (k - lLanes) * rLane);
                Straight(paint, uOff(node, uLaneLeft + k * uLane), to, PaintEmitter.LineWidth, PaintEmitter.HighSpeedDash, PaintEmitter.HighSpeedGap);
            }

        // 3. chevrons from G toward the nose, each a V whose point is toward G
        var bounds = samples.Select(s => (S: axis.Project(Mid(s.A, s.B).X, Mid(s.A, s.B).Z).S,
            T0: axis.Project(s.A.X, s.A.Z).T, T1: axis.Project(s.B.X, s.B.Z).T)).ToList();
        (double Lo, double Hi) Across(double s)
        {
            if (s <= bounds[0].S)
            {
                double f = bounds[0].S < 1e-9 ? 1 : s / bounds[0].S;
                return (Math.Min(bounds[0].T0, bounds[0].T1) * f, Math.Max(bounds[0].T0, bounds[0].T1) * f);
            }
            for (int i = 0; i + 1 < bounds.Count; i++)
                if (s <= bounds[i + 1].S)
                {
                    double f = (s - bounds[i].S) / Math.Max(1e-9, bounds[i + 1].S - bounds[i].S);
                    double t0 = bounds[i].T0 + (bounds[i + 1].T0 - bounds[i].T0) * f, t1 = bounds[i].T1 + (bounds[i + 1].T1 - bounds[i].T1) * f;
                    return (Math.Min(t0, t1), Math.Max(t0, t1));
                }
            return (Math.Min(bounds[^1].T0, bounds[^1].T1), Math.Max(bounds[^1].T0, bounds[^1].T1));
        }
        double inset = Math.Max(lEdge, rEdge) * 0.5 + 0.1;
        var cv = new List<float>();
        var ci = new List<ushort>();
        double pieceStart = double.NaN;
        for (double s = RampPlanner.ChevronStep * 0.5; s < axis.Length - 0.5; s += RampPlanner.ChevronStep)
        {
            var (lo, hi) = Across(s);
            double w = hi - lo - 2 * inset;
            if (w < 1.0) continue;
            double mid = (lo + hi) * 0.5, back = Math.Min(w * 0.6, RampPlanner.ChevronStep * 0.8);
            var (blo, bhi) = Across(s + back);
            RampPlanner.Stroke(axis, cv, ci, (s, mid), (s + back, blo + inset), RampPlanner.ChevronStroke);
            RampPlanner.Stroke(axis, cv, ci, (s, mid), (s + back, bhi - inset), RampPlanner.ChevronStroke);
            stats.Chevrons++;
            if (double.IsNaN(pieceStart)) pieceStart = s;
            if (s - pieceStart >= RampPlanner.PieceLength) { Hatch(); pieceStart = double.NaN; }
        }
        Hatch();
        void Hatch()
        {
            if (ci.Count == 0) return;
            paint.Add(new RoadPaint { Shape = PaintShape.Triangles, Type = PaintType.Hatch, Rgba = PaintEmitter.White, Vertices = cv.ToArray(), Indices = ci.ToArray() });
            cv = new();
            ci = new();
        }
        return true;
    }

    /// <summary>The right normal of travel at a road's start (<paramref name="atEnd"/> false) or end.</summary>
    private static (double X, double Z) RightNormal(List<P3> p, bool atEnd)
    {
        var (fx, fz) = RampPlanner.Heading(p, atEnd);
        return (-fz, fx);
    }

    /// <summary>A road's points offset <paramref name="t"/> right of travel (per-vertex bisector normals).</summary>
    private static List<P3> Offset(List<P3> p, double t)
    {
        var c = RampPlanner.Chain.Of(p);
        var list = new List<P3>(c.P.Count);
        for (int i = 0; i < c.P.Count; i++) list.Add((c.P[i].X + c.N[i].X * t, c.P[i].Y, c.P[i].Z + c.N[i].Z * t));
        return list;
    }

    private static List<P3> Away(List<P3> p, bool split) => split ? p : Enumerable.Reverse(p).ToList();

    /// <summary>The nearest point of a polyline, and whether it is the polyline's far end (the line ran out).</summary>
    private static (P3 P, bool AtEnd) Nearest(List<P3> line, P3 q)
    {
        P3 best = line[0];
        double bestD = double.MaxValue;
        bool atEnd = false;
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var (a, b) = (line[i], line[i + 1]);
            double dx = b.X - a.X, dz = b.Z - a.Z, l2 = dx * dx + dz * dz;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((q.X - a.X) * dx + (q.Z - a.Z) * dz) / l2, 0, 1);
            var p = Lerp(a, b, t);
            double d = (p.X - q.X) * (p.X - q.X) + (p.Z - q.Z) * (p.Z - q.Z);
            if (d < bestD) { bestD = d; best = p; atEnd = i + 2 == line.Count && t >= 1 - 1e-9; }
        }
        return (best, atEnd);
    }

    /// <summary>A painted straight line (with stations every <see cref="RampPlanner.Step"/>, heights between the ends).</summary>
    private static void Straight(List<RoadPaint> paint, P3 a, P3 b, float width, float dash, float gap)
    {
        double l = RampPlanner.Dist(a, b);
        if (l < 0.5) return;
        var v = new List<float>();
        foreach (double s in RampPlanner.Stations(0, l)) RampPlanner.Add(v, Lerp(a, b, s / l));
        paint.Add(new RoadPaint
        {
            Shape = PaintShape.Polyline, Type = dash > 0 ? PaintType.WhiteDashed : PaintType.WhiteSolid, Rgba = PaintEmitter.White,
            Width = width, Dash = dash, Gap = gap, Vertices = v.ToArray(),
        });
    }

    private static P3 Mid(P3 a, P3 b) => ((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5, (a.Z + b.Z) * 0.5);
    private static P3 Lerp(P3 a, P3 b, double t) => (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
}
