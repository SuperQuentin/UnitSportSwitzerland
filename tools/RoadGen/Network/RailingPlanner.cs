using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

namespace UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Plans road railings (#126) into the v3 <c>LPRP</c> layer, after <see cref="EmbankmentPlanner"/>
/// placed the retaining walls. Three kinds, conventions in <see cref="RoadRailing"/>:
/// <list type="bullet">
/// <item>on the crown of every generated fill wall: a guardrail beside the main roads, a fence
/// (railing) beside smaller ones and in towns;</item>
/// <item>above a drop with no wall: where the ground <see cref="RoadRailing.DropReach"/> out from
/// the edge lies more than <see cref="RoadRailing.MinDrop"/> below the road, a guardrail
/// <see cref="RoadRailing.EdgeClearance"/> out from the edge;</item>
/// <item>in a motorway or expressway median: where the other carriageway's paved edge is at most
/// <see cref="RoadRailing.MaxMedian"/> away, each carriageway writes its own beam of the double
/// guardrail, <see cref="RoadRailing.MedianHalfGap"/> off the median's middle, so no pairing
/// decision has to agree between the two.</item>
/// </list>
/// A run stops wherever another line comes under it (a junction arm, a driveway), and runs shorter
/// than <see cref="RoadRailing.MinRunM"/> are dropped. Bridges keep their parapets.
///
/// <para>
/// Beside a motorway, expressway or ramp (#2197, ASTRA 11005 and 11001, in <see cref="RoadRailing"/>):
/// ASTRA's box-profile system <see cref="RoadRailing.HlsEdgeClearance"/> out from the edge, the
/// two-box 1.15 m system on its walls, the DDLS in its median (ramps' too, 11001 6.3.2: opposing
/// ramp lanes are separated); a drop counts out to <see cref="RoadRailing.HlsDropReach"/>, and another
/// line within that reach (a parallel road or railway, a stream: VSS 40 561's "paralleler
/// Verkehrsträger", "Gewässer") is a hazard to guard, where beside other roads it only ends the
/// search. Then every run's ends: two runs that meet end to start join; an end at another rail, a
/// bridge or a tunnel mouth goes on at full height; every other end gets a terminal.
/// </para>
/// </summary>
public static class RailingPlanner
{
    public sealed class Stats
    {
        public int Tiles, Wall, Drop, Median, Fence, Hazard, Joined, Terminals, Connected;
        public double WallM, DropM, MedianM, FenceM, HazardM, Ms;
        public long Points, Bytes;

        public string Format() => string.Create(CultureInfo.InvariantCulture, $"""
              railings (#126): guardrail on walls {Wall:N0} ({WallM / 1000:F2} km), above drops {Drop:N0} ({DropM / 1000:F2} km), median beams {Median:N0} ({MedianM / 1000:F2} km), fences {Fence:N0} ({FenceM / 1000:F2} km)
                motorway hazards (#2197) {Hazard:N0} ({HazardM / 1000:F2} km); ends: {Joined:N0} joined, {Connected:N0} carried on (rail, bridge, tunnel), {Terminals:N0} terminals
                points {Points:N0}; LPRP {Bytes / 1024.0:F0} KB, {Bytes / Math.Max(1, Tiles) / 1024.0:F2} KB/tile; planning {Ms / Math.Max(1, Tiles):F1} ms/tile
            """);
    }

    private enum Kind : byte { None, Drop, Median, Hazard }

    /// <summary>A planned run and what its ends need to know.</summary>
    private sealed class Run(RoadLinearProp prop, bool onWall, bool hls)
    {
        public RoadLinearProp Prop = prop;
        public readonly bool OnWall = onWall, Hls = hls;
        public bool Gone;
    }

    private const double Step = EmbankmentPlanner.Step;

    public static List<RoadLinearProp> Plan(TileId id, IReadOnlyList<RoadSegment> segments,
        IReadOnlyList<RoadLinearProp> walls, IReadOnlyList<int> wallOwners,
        Func<double, double, double> ground, Stats stats, IReadOnlyList<RoadAreaProp>? paved = null,
        RampPlanner.Widening? widening = null, IReadOnlyList<RoadTransition>? transitions = null)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        // a segment carrying a transition (#2381): its edges where its strips put them (a pocket opening, a lane closing)
        var transitionOf = new Dictionary<RoadSegment, RoadTransition>(ReferenceEqualityComparer.Instance);
        foreach (var t in transitions ?? []) transitionOf.TryAdd(t.Segment, t);
        var pavement = paved is { Count: > 0 } ? new Pavement(paved) : null;
        var props = new List<Run>();
        double Ground(double x, double z) => ground(Plane.West(id) + x, Plane.North(id) - z);
        var lines = new EmbankmentPlanner.LineIndex(segments);

        for (int w = 0; w < walls.Count; w++)
            if (walls[w].Type == LinearPropType.RetainingWallFill && walls[w].Variant == RoadEmbankment.VariantGenerated)
                OnWall(segments[wallOwners[w]], walls[w], props, stats);

        for (int si = 0; si < segments.Count; si++)
        {
            var seg = segments[si];
            if (!RoadRailing.GetsGuardrail(seg.Class) || !RoadEmbankment.IsAtGrade(seg)
                || (seg.Flags & (RoadFlags.Ford | RoadFlags.Stairs)) != 0 || seg.PointCount < 2) continue;
            var stations = EmbankmentPlanner.Stations(seg);
            if (stations.Count < 2) continue;
            var own = new List<RoadLinearProp>();
            for (int w = 0; w < walls.Count; w++)
                if (wallOwners[w] == si) own.Add(walls[w]);

            var transition = transitionOf.GetValueOrDefault(seg);
            foreach (bool right in (ReadOnlySpan<bool>)[false, true])
            {
                double edge = RoadEmbankment.EdgeOffset(seg, right);
                // (stations every Step from the first point, the last at the end: the transition's stations are plan metres along too)
                double EdgeAt(int i) => transition is not { Strips.Count: > 0 } t ? edge
                    : right ? t.BoundaryAt(t.Strips.Count, Math.Min(i * Step, t.Stations[^1])) : -t.BoundaryAt(0, Math.Min(i * Step, t.Stations[^1]));
                var kinds = new Kind[stations.Count];
                var offsets = new double[stations.Count];
                for (int i = 0; i < stations.Count; i++)
                {
                    // the edge pushed out past added lanes and gores (#2192's lookup) and any flush pavement beside it
                    var st = stations[i];
                    double here = EdgeAt(i);
                    double e = Math.Max(here + (widening?.Extra(seg, right, st.X, st.Z) ?? 0), pavement?.Edge(st, right, here) ?? here);
                    kinds[i] = Judge(segments, si, st, right, e, own, lines, Ground, out offsets[i]);
                }
                for (int i = 1; i < kinds.Length - 1; i++)
                    if (kinds[i] == Kind.None && kinds[i - 1] != Kind.None && kinds[i - 1] == kinds[i + 1])
                    {
                        kinds[i] = kinds[i - 1];
                        offsets[i] = (offsets[i - 1] + offsets[i + 1]) * 0.5;
                    }
                EmitRuns(seg, si, stations, kinds, offsets, right, lines, props, stats);
            }
        }

        Join(props, lines, stats);
        var mouths = StructureEnds(segments);
        var result = new List<RoadLinearProp>(props.Count);
        foreach (var run in props)
            if (!run.Gone) result.Add(Ends(run, props, mouths, stats));

        stats.Tiles++;
        foreach (var p in result) stats.Points += p.PointCount;
        if (result.Count > 0) stats.Bytes += result.Sum(p => 16L + 16L * p.PointCount);
        stats.Ms += clock.Elapsed.TotalMilliseconds;
        return result;
    }

    /// <summary>What one side of one station needs, and the rail face's offset from the centreline.</summary>
    private static Kind Judge(IReadOnlyList<RoadSegment> segments, int self, EmbankmentPlanner.Station st, bool right,
        double edge, List<RoadLinearProp> walls, EmbankmentPlanner.LineIndex lines, Func<double, double, double> ground,
        out double offset)
    {
        offset = 0;
        var seg = segments[self];
        var (sx, sz) = st.Side(right);

        // a wall on this side carries its own railing (fill) or rises over the road (cut)
        double face = RoadEmbankment.FaceOffset(seg, right, LinearPropType.RetainingWallFill);
        foreach (var w in walls)
            if (NearLine(w, st.X + sx * face, st.Z + sz * face, 1.5)) return Kind.None;

        // the median: this carriageway's inner side, the other one close and running the other way
        sbyte oneWay = seg.Attributes.OneWay;
        bool hls = RoadRailing.IsHls(seg.Class);
        if (hls && oneWay != 0 && right == oneWay < 0)
        {
            double tx = st.Fx * oneWay, tz = st.Fz * oneWay;
            for (double d = edge + 0.1; d <= edge + RoadRailing.MaxMedian + 0.3; d += 0.1)
            {
                if (lines.Cover(st.X + sx * d, st.Z + sz * d, self, st.X, st.Z, edge + 1.0) is not { } c) continue;
                if (Partner(c, tx, tz, d, out offset)) return Kind.Median;
                break;
            }
        }

        // a drop: the ground a few metres out far below the road, and no other line in between;
        // beside a motorway another line in that reach is itself the hazard (a parallel road, a
        // railway, a stream), unless it is part of the motorway (a carriageway, a ramp)
        double reach = hls ? RoadRailing.HlsDropReach : RoadRailing.DropReach;
        offset = edge + (hls ? RoadRailing.HlsEdgeClearance : RoadRailing.EdgeClearance);
        for (double d = 0.5; d <= reach; d += 0.5)
            if (lines.Cover(st.X + sx * (edge + d), st.Z + sz * (edge + d), self, st.X, st.Z, edge + 1.0) is { } other)
                return hls && !RoadRailing.IsHls(segments[other.Seg].Class) && d > offset - edge + 0.5 ? Kind.Hazard : Kind.None;
        double g = ground(st.X + sx * (edge + reach), st.Z + sz * (edge + reach));
        if (double.IsNaN(g) || st.Y - g <= RoadRailing.MinDrop) return Kind.None;
        return Kind.Drop;

        bool Partner((int Seg, double Height, double Fx, double Fz) c, double tx, double tz, double hit, out double off)
        {
            off = 0;
            var o = segments[c.Seg];
            if (!RoadRailing.IsHls(o.Class) || o.Attributes.OneWay == 0) return false;
            // the other carriageway's traffic runs against this one's
            if ((c.Fx * tx + c.Fz * tz) * o.Attributes.OneWay > -0.7) return false;
            // a line's cover starts 0.3 m short of its paved edge (LineIndex)
            double other = hit + 0.3;
            if (other - edge > RoadRailing.MaxMedian) return false;
            off = (edge + other) * 0.5 - RoadRailing.MedianHalfGap;
            return off > edge + 0.05;
        }
    }

    /// <summary>Two runs of one system that meet, the first's end at the second's start, this close and in line, become one.</summary>
    private const double JoinGap = 20.0;

    /// <summary>A rail end this close to another rail's end, heading on the same way, goes on into it (no terminal).</summary>
    private const double ConnectGap = 2.0;

    /// <summary>
    /// Joins each run whose end meets the start of another of the same system (a run of the same
    /// carriageway broken by a station that judged otherwise, or the ramp's rail that goes on round a
    /// junction's outer edge), when the chord between them runs on in line and crosses no other line.
    /// </summary>
    private static void Join(List<Run> runs, EmbankmentPlanner.LineIndex lines, Stats stats)
    {
        bool merged = true;
        while (merged)
        {
            merged = false;
            foreach (var a in runs)
            {
                if (a.Gone || a.Prop.Type == LinearPropType.Fence) continue;
                Run? best = null;
                double bestD = double.MaxValue;
                var (ax, az, adx, adz) = End(a.Prop, last: true);
                foreach (var b in runs)
                {
                    if (b == a || b.Gone || b.Prop.Type != a.Prop.Type || b.Prop.Variant != a.Prop.Variant || b.OnWall != a.OnWall) continue;
                    var (bx, bz, bdx, bdz) = End(b.Prop, last: false);
                    double cx = bx - ax, cz = bz - az, d = Math.Sqrt(cx * cx + cz * cz);
                    if (d > JoinGap || d >= bestD) continue;
                    if (adx * bdx + adz * bdz < 0.8) continue;
                    if (d > 0.3)
                    {
                        cx /= d; cz /= d;
                        if (adx * cx + adz * cz < 0.9 || bdx * cx + bdz * cz < 0.9) continue;
                        bool clear = true;
                        for (double t = 0.5; t < d && clear; t += 1.0)
                            clear = lines.Covering(ax + cx * t, az + cz * t, -1, 0, 0, 0) is null;
                        if (!clear) continue;
                    }
                    best = b;
                    bestD = d;
                }
                if (best is null) continue;
                var pa = a.Prop.Points;
                var pb = best.Prop.Points;
                int skip = bestD < 0.05 ? 4 : 0;
                var flat = new float[pa.Length + pb.Length - skip];
                pa.CopyTo(flat, 0);
                Array.Copy(pb, skip, flat, pa.Length, pb.Length - skip);
                a.Prop = new RoadLinearProp
                {
                    Type = a.Prop.Type, Variant = a.Prop.Variant, Flags = a.Prop.Flags,
                    Thickness = a.Prop.Thickness, Param = a.Prop.Param, Points = flat,
                };
                best.Gone = true;
                stats.Joined++;
                merged = true;
            }
        }
    }

    /// <summary>
    /// The ends of every bridge and tunnel line: a rail that reaches one goes on onto the structure (a bridge)
    /// or stops at the portal's collar (a tunnel).
    /// </summary>
    private static List<(double X, double Z, double Reach, bool Tunnel)> StructureEnds(IReadOnlyList<RoadSegment> segments)
    {
        var ends = new List<(double, double, double, bool)>();
        foreach (var seg in segments)
        {
            if ((seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0 || seg.PointCount < 2
                || RoadFormat.IsAerial(seg.Class) || RoadFormat.IsWatercourse(seg.Class) || RoadFormat.IsWall(seg.Class)) continue;
            double reach = seg.Width * 0.5 + 3.0;
            var p = seg.Points;
            int n = seg.PointCount - 1;
            bool tunnel = (seg.Flags & RoadFlags.Tunnel) != 0;
            ends.Add((p[0], p[2], reach, tunnel));
            ends.Add((p[n * 3], p[n * 3 + 2], reach, tunnel));
        }
        return ends;
    }

    /// <summary>
    /// The run with its ends decided: an end that meets another rail heading on the same way, or a
    /// bridge or tunnel mouth, goes on at full height; every other end ramps down to the ground over
    /// a terminal (swung away from the road unless it stands on a wall's crown).
    /// </summary>
    private static RoadLinearProp Ends(Run run, List<Run> runs, List<(double X, double Z, double Reach, bool Tunnel)> mouths, Stats stats)
    {
        var prop = run.Prop;
        if (prop.Type == LinearPropType.Fence || prop.PointCount < 2) return prop;
        double length = 0;
        var p = prop.Points;
        for (int i = 1; i < prop.PointCount; i++)
            length += Math.Sqrt(Sq(p[i * 4] - p[i * 4 - 4]) + Sq(p[i * 4 + 2] - p[i * 4 - 2]));
        double terminal = Math.Min(run.Hls ? RoadRailing.TerminalLength : RoadRailing.MinorTerminalLength, length / 3);
        double flare = run.OnWall ? 0 : (run.Hls ? RoadRailing.TerminalFlare : RoadRailing.MinorTerminalFlare)
            * terminal / (run.Hls ? RoadRailing.TerminalLength : RoadRailing.MinorTerminalLength);
        var pts = new List<float[]>(prop.PointCount + 8);
        for (int i = 0; i < prop.PointCount; i++) pts.Add([p[i * 4], p[i * 4 + 1], p[i * 4 + 2], p[i * 4 + 3]]);
        bool changed = false;
        foreach (bool last in (ReadOnlySpan<bool>)[false, true])
        {
            if (Carried(run, last, runs, mouths, out double collar))
            {
                stats.Connected++;
                if (collar > 0)
                {
                    // at a tunnel: the rail stops where the portal's collar begins
                    if (last) pts.Reverse();
                    pts = Trim(pts, Math.Min(collar, length / 2));
                    if (last) pts.Reverse();
                    changed = true;
                }
                continue;
            }
            if (last) pts.Reverse();
            pts = RoadRailing.Terminal(pts, terminal, flare, outward: last ? -1 : 1);
            if (last) pts.Reverse();
            stats.Terminals++;
            changed = true;
        }
        if (!changed) return prop;
        return new RoadLinearProp
        {
            Type = prop.Type, Variant = prop.Variant, Flags = prop.Flags,
            Thickness = prop.Thickness, Param = prop.Param, Points = pts.SelectMany(v => v).ToArray(),
        };
    }

    /// <summary>
    /// Whether an end goes on at full height; at a tunnel mouth <paramref name="collar"/> is how much of it to
    /// cut off so it stops at the collar's front, <see cref="RoadRailing.PortalCollar"/> before the mouth plane.
    /// </summary>
    private static bool Carried(Run run, bool last, List<Run> runs, List<(double X, double Z, double Reach, bool Tunnel)> mouths,
        out double collar)
    {
        collar = 0;
        var (x, z, dx, dz) = End(run.Prop, last);
        foreach (var (mx, mz, reach, tunnel) in mouths)
            if (Sq(mx - x) + Sq(mz - z) <= reach * reach)
            {
                // the mouth plane lies this far ahead of the end, along the run's heading
                if (tunnel) collar = Math.Max(0, RoadRailing.PortalCollar - ((mx - x) * dx + (mz - z) * dz));
                return true;
            }
        foreach (var other in runs)
        {
            if (other == run || other.Gone || other.Prop.Type == LinearPropType.Fence) continue;
            // this run's end meets the other's start (or its start the other's end), heading on the same way
            var (ox, oz, odx, odz) = End(other.Prop, !last);
            if (Sq(ox - x) + Sq(oz - z) <= ConnectGap * ConnectGap && dx * odx + dz * odz > 0.5) return true;
        }
        return false;
    }

    /// <summary>The points with the first <paramref name="cut"/> metres taken off.</summary>
    private static List<float[]> Trim(List<float[]> pts, double cut)
    {
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            float[] a = pts[i], b = pts[i + 1];
            double l = Math.Sqrt(Sq(b[0] - a[0]) + Sq(b[2] - a[2]));
            if (cut < l)
            {
                float t = (float)(cut / Math.Max(1e-9, l));
                var start = new float[] { a[0] + (b[0] - a[0]) * t, a[1] + (b[1] - a[1]) * t, a[2] + (b[2] - a[2]) * t, a[3] + (b[3] - a[3]) * t };
                var rest = new List<float[]>(pts.Count - i) { start };
                rest.AddRange(pts.Skip(i + 1));
                return rest;
            }
            cut -= l;
        }
        return pts;
    }

    /// <summary>A run's first or last point in plan and its heading there (a unit vector along the point order).</summary>
    private static (double X, double Z, double Dx, double Dz) End(RoadLinearProp prop, bool last)
    {
        var p = prop.Points;
        int n = prop.PointCount;
        int i = last ? n - 1 : 0, j = last ? n - 2 : 1;
        double dx = p[i * 4] - p[j * 4], dz = p[i * 4 + 2] - p[j * 4 + 2];
        if (!last) { dx = -dx; dz = -dz; }
        double l = Math.Max(1e-9, Math.Sqrt(dx * dx + dz * dz));
        return (p[i * 4], p[i * 4 + 2], dx / l, dz / l);
    }


    private static bool NearLine(RoadLinearProp w, double x, double z, double radius)
    {
        var p = w.Points;
        for (int i = 0; i < w.PointCount - 1; i++)
        {
            double ax = p[i * 4], az = p[i * 4 + 2], bx = p[i * 4 + 4], bz = p[i * 4 + 6];
            double dx = bx - ax, dz = bz - az, l2 = dx * dx + dz * dz;
            double t = l2 < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (z - az) * dz) / l2, 0, 1);
            double px = ax + dx * t - x, pz = az + dz * t - z;
            if (px * px + pz * pz <= radius * radius) return true;
        }
        return false;
    }

    private static void EmitRuns(RoadSegment seg, int self, List<EmbankmentPlanner.Station> stations, Kind[] kinds,
        double[] offsets, bool right, EmbankmentPlanner.LineIndex lines, List<Run> props, Stats stats)
    {
        int i = 0;
        while (i < kinds.Length)
        {
            if (kinds[i] == Kind.None) { i++; continue; }
            int j = i;
            while (j + 1 < kinds.Length && kinds[j + 1] == kinds[i]) j++;
            var pts = new List<(double X, double Z, double Foot)>();
            for (int k = i; k <= j; k++)
            {
                var st = stations[k];
                var (sx, sz) = st.Side(right);
                double x = st.X + sx * offsets[k], z = st.Z + sz * offsets[k];
                // the inside of a tight bend folds the offset line back on itself
                if (pts.Count > 0 && (x - pts[^1].X) * st.Fx + (z - pts[^1].Z) * st.Fz <= 0.05) continue;
                // another line under the rail (a driveway, a junction arm): a gap
                if (lines.Covering(x, z, self, st.X, st.Z, offsets[k] + 1.0) is not null)
                {
                    Write(seg, kinds[i], right, pts, props, stats);
                    pts.Clear();
                    continue;
                }
                pts.Add((x, z, st.Y));
            }
            Write(seg, kinds[i], right, pts, props, stats);
            i = j + 1;
        }
    }

    private static void Write(RoadSegment seg, Kind kind, bool right, List<(double X, double Z, double Foot)> pts,
        List<Run> props, Stats stats)
    {
        if (pts.Count < 2) return;
        double length = 0;
        for (int k = 1; k < pts.Count; k++) length += Math.Sqrt(Sq(pts[k].X - pts[k - 1].X) + Sq(pts[k].Z - pts[k - 1].Z));
        if (length < (RoadRailing.IsHls(seg.Class) ? RoadRailing.HlsMinRunM : RoadRailing.MinRunM) - 1e-9) return;
        // the road on the right of the point order: a right-side rail runs against the road
        var ordered = new List<(double X, double Z, double Foot)>(pts);
        if (right) ordered.Reverse();

        bool hls = RoadRailing.IsHls(seg.Class);
        bool fence = kind == Kind.Drop && !hls && seg.Attributes.Has(RoadAttrFlags.Urban);
        var simple = Simplify(ordered);
        RoadLinearProp prop;
        if (kind == Kind.Median)
        {
            // one DDLS per median: the beam whose points head east (or due south) draws the shared
            // post row and the spacers, its partner (heading the other way) only its plank
            double hx = simple[^1].X - simple[0].X, hz = simple[^1].Z - simple[0].Z;
            bool owner = hx > 1e-6 || (Math.Abs(hx) <= 1e-6 && hz > 0);
            prop = Prop(LinearPropType.MedianDouble, simple, RoadRailing.GuardrailTop,
                owner ? RoadRailing.MedianPosts : RoadRailing.MedianPlank, (float)RoadRailing.MedianHalfGap, RoadRailing.MedianPostSpacing);
            stats.Median++; stats.MedianM += length;
        }
        else if (fence)
        {
            prop = Prop(LinearPropType.Fence, simple, RoadRailing.FenceTop);
            stats.Fence++; stats.FenceM += length;
        }
        else
        {
            prop = hls ? Prop(LinearPropType.Guardrail, simple, RoadRailing.BoxTop, RoadRailing.VariantBox, BoxPostSetback)
                : Prop(LinearPropType.Guardrail, simple, RoadRailing.GuardrailTop);
            if (kind == Kind.Hazard) { stats.Hazard++; stats.HazardM += length; }
            else { stats.Drop++; stats.DropM += length; }
        }
        props.Add(new Run(prop, false, hls || kind == Kind.Median));
    }

    /// <summary>A box system's posts stand behind its box (150 mm deep) and a 5 cm bracket.</summary>
    private const float BoxPostSetback = RoadRailing.BoxDepth + 0.05f;

    /// <summary>
    /// A railing on a fill wall's crown, the posts in its middle and the face toward the road. The
    /// wall's points run with the road on their left; the railing's with the road on their right.
    /// </summary>
    private static void OnWall(RoadSegment seg, RoadLinearProp wall, List<Run> props, Stats stats)
    {
        if (!RoadRailing.GetsRailing(seg.Class) || wall.PointCount < 2) return;
        bool hls = RoadRailing.IsHls(seg.Class);
        bool guard = hls || RoadRailing.GetsGuardrail(seg.Class) && !seg.Attributes.Has(RoadAttrFlags.Urban);
        float setback = hls ? BoxPostSetback : RoadRailing.PostSetback;
        double into = wall.Thickness * 0.5 + setback;
        var p = wall.Points;
        int n = wall.PointCount;
        var pts = new List<(double X, double Z, double Foot)>(n);
        double length = 0;
        for (int i = 0; i < n; i++)
        {
            int a = Math.Max(0, i - 1), b = Math.Min(n - 1, i + 1);
            double dx = p[b * 4] - p[a * 4], dz = p[b * 4 + 2] - p[a * 4 + 2], l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-9) continue;
            // left of the wall's points (X east, Z south): toward the road
            double lx = dz / l, lz = -dx / l;
            double top = p[i * 4 + 1] + p[i * 4 + 3] + RoadEmbankment.FillCrownLift;
            pts.Add((p[i * 4] + lx * into, p[i * 4 + 2] + lz * into, top));
            if (pts.Count > 1) length += Math.Sqrt(Sq(pts[^1].X - pts[^2].X) + Sq(pts[^1].Z - pts[^2].Z));
        }
        if (pts.Count < 2) return;
        pts.Reverse();
        var prop = hls ? Prop(LinearPropType.Guardrail, pts, RoadRailing.DoubleBoxTop, RoadRailing.VariantDoubleBox, setback)
            : guard ? Prop(LinearPropType.Guardrail, pts, RoadRailing.GuardrailTop)
            : Prop(LinearPropType.Fence, pts, RoadRailing.FenceTop);
        props.Add(new Run(prop, true, hls));
        if (guard) { stats.Wall++; stats.WallM += length; }
        else { stats.Fence++; stats.FenceM += length; }
    }

    private static RoadLinearProp Prop(LinearPropType type, List<(double X, double Z, double Foot)> pts, float top,
        byte variant = 0, float setback = RoadRailing.PostSetback, float spacing = 0)
    {
        var flat = new float[pts.Count * 4];
        for (int k = 0; k < pts.Count; k++)
        {
            flat[k * 4] = (float)pts[k].X;
            flat[k * 4 + 1] = (float)pts[k].Foot;
            flat[k * 4 + 2] = (float)pts[k].Z;
            flat[k * 4 + 3] = top;
        }
        return new RoadLinearProp
        {
            Type = type,
            Variant = variant,
            Flags = PropFlags.Solid,
            Thickness = setback,
            Param = spacing > 0 ? spacing : type == LinearPropType.Fence ? RoadRailing.FencePostSpacing : RoadRailing.GuardrailPostSpacing,
            Points = flat,
        };
    }

    /// <summary>Keeps the points a straight chord cannot carry: plan within 5 cm, foot within 3 cm.</summary>
    private static List<(double X, double Z, double Foot)> Simplify(List<(double X, double Z, double Foot)> pts)
    {
        var kept = new List<(double X, double Z, double Foot)> { pts[0] };
        int a = 0;
        while (a < pts.Count - 1)
        {
            int b = a + 1;
            while (b + 1 < pts.Count && Carries(pts, a, b + 1)) b++;
            kept.Add(pts[b]);
            a = b;
        }
        return kept;
    }

    private static bool Carries(List<(double X, double Z, double Foot)> pts, int a, int b)
    {
        var (ax, az, af) = pts[a];
        var (bx, bz, bf) = pts[b];
        double dx = bx - ax, dz = bz - az, len = Math.Sqrt(dx * dx + dz * dz);
        if (len < 1e-6) return false;
        for (int k = a + 1; k < b; k++)
        {
            var (x, z, f) = pts[k];
            double along = ((x - ax) * dx + (z - az) * dz) / len;
            if (along <= 0 || along >= len) return false;
            if (Math.Abs((x - ax) * dz - (z - az) * dx) / len > 0.05) return false;
            if (Math.Abs(af + (bf - af) * along / len - f) > 0.03) return false;
        }
        return true;
    }

    private static double Sq(double v) => v * v;

    /// <summary>
    /// Flush pavement beside the lines, such as a motorway's added lanes and paved gores (#2192): a rail
    /// stands outside it, so a side's edge is pushed out over it, station by station.
    /// </summary>
    private sealed class Pavement
    {
        private const double Cell = 16, Probe = 0.25, MaxWidth = 12;
        private readonly List<(double Ax, double Az, double Bx, double Bz, double Cx, double Cz)> tris = new();
        private readonly Dictionary<(int, int), List<int>> grid = new();

        public Pavement(IReadOnlyList<RoadAreaProp> areas)
        {
            foreach (var a in areas)
            {
                if (a.Type != AreaPropType.Pavement) continue;
                for (int k = 0; k + 2 < a.Indices.Length; k += 3)
                {
                    int i0 = a.Indices[k] * 3, i1 = a.Indices[k + 1] * 3, i2 = a.Indices[k + 2] * 3;
                    var t = ((double)a.Vertices[i0], (double)a.Vertices[i0 + 2], (double)a.Vertices[i1], (double)a.Vertices[i1 + 2],
                        (double)a.Vertices[i2], (double)a.Vertices[i2 + 2]);
                    int n = tris.Count;
                    tris.Add(t);
                    int x0 = (int)Math.Floor(Math.Min(t.Item1, Math.Min(t.Item3, t.Item5)) / Cell), x1 = (int)Math.Floor(Math.Max(t.Item1, Math.Max(t.Item3, t.Item5)) / Cell);
                    int z0 = (int)Math.Floor(Math.Min(t.Item2, Math.Min(t.Item4, t.Item6)) / Cell), z1 = (int)Math.Floor(Math.Max(t.Item2, Math.Max(t.Item4, t.Item6)) / Cell);
                    for (int x = x0; x <= x1; x++)
                        for (int z = z0; z <= z1; z++)
                        {
                            if (!grid.TryGetValue((x, z), out var list)) grid[(x, z)] = list = new List<int>();
                            list.Add(n);
                        }
                }
            }
        }

        /// <summary>The side's edge pushed out to where the pavement beyond it ends.</summary>
        public double Edge(EmbankmentPlanner.Station st, bool right, double edge)
        {
            var (sx, sz) = st.Side(right);
            double d = edge + Probe * 0.5;
            if (!Inside(st.X + sx * d, st.Z + sz * d)) return edge;
            while (d < edge + MaxWidth && Inside(st.X + sx * (d + Probe), st.Z + sz * (d + Probe))) d += Probe;
            // the pavement's own edge lies between d (in) and d + Probe (out): halve the gap to a centimetre
            double outside = d + Probe;
            for (int k = 0; k < 5; k++)
            {
                double m = (d + outside) * 0.5;
                if (Inside(st.X + sx * m, st.Z + sz * m)) d = m; else outside = m;
            }
            return (d + outside) * 0.5;
        }

        private bool Inside(double x, double z)
        {
            if (!grid.TryGetValue(((int)Math.Floor(x / Cell), (int)Math.Floor(z / Cell)), out var list)) return false;
            foreach (int n in list)
            {
                var t = tris[n];
                double d1 = Cross(x, z, t.Ax, t.Az, t.Bx, t.Bz), d2 = Cross(x, z, t.Bx, t.Bz, t.Cx, t.Cz), d3 = Cross(x, z, t.Cx, t.Cz, t.Ax, t.Az);
                if (!((d1 < 0 || d2 < 0 || d3 < 0) && (d1 > 0 || d2 > 0 || d3 > 0))) return true;
            }
            return false;
        }

        private static double Cross(double px, double pz, double ax, double az, double bx, double bz) =>
            (bx - ax) * (pz - az) - (bz - az) * (px - ax);
    }
}
