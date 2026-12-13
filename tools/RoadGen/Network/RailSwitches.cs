namespace UnitSport.Tools.RoadGen.Network;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// Switches, crossings and buffer stops (#2063 phase 4, <c>docs/plans/rail-network.md</c>) from the written rail tracks. swissTLM3D
/// splits a track where another leaves it, so a switch is where three track ends meet; four is a crossing or a slip.
/// <list type="bullet">
/// <item>Turnout: of the three legs the two most nearly opposite are the trunk and the straight route, the trunk being the one
/// facing away from the third (the diverging leg); its hand is the side the diverging leg leaves to. Its radius is fitted on the
/// diverging leg's offset from the straight line over its first <see cref="FitM"/> m (R = s²/2y), its speed from the SBB table
/// (<see cref="RoadSwitch.DivergingSpeed"/>); the frog is where the two track centres are a gauge plus a rail head apart.</item>
/// <item>Four legs in two straight pairs: a diamond, or a slip where OSM names one; one leg facing three: a three-way switch.</item>
/// <item>OSM's switch node within <see cref="OsmReach"/> gives the kind and the ref, and the toe where it lies back along the trunk;
/// a track end with OSM's buffer stop within <see cref="OsmReach"/> is a buffer stop.</item>
/// </list>
/// Pure: the tracks come in on the plane with their heights and ids.
/// </summary>
public static class RailSwitches
{
    /// <summary>Track ends this close are one node (m).</summary>
    public const double NodeSnap = 0.3;
    public const double FitM = 25, FarM = 20, OsmReach = 20;
    /// <summary>OSM's node (at the toe) is taken along the trunk/straight line: this far back, this far ahead, this far across (m).</summary>
    private const double OsmBack = 35, OsmAhead = 5, OsmAcross = 2;
    /// <summary>Two legs at least this opposite (cosine) run straight through.</summary>
    private const double Straight = -0.985;
    private const double RailHead = 0.07;

    /// <summary>A written track: its plan, heights, flags, id, whether the block writes it, its rail record (#2063 phase 5: running, partner, number).</summary>
    /// <param name="LineM">The along-line metre (its line keys) at the plan's first point, increasing along it; null with no keys (#2063 phase 6, the block grid and signal ids).</param>
    public sealed record Track(IReadOnlyList<Vec2> Plan, Func<Vec2, double> Height, RoadFlags Flags, ulong TrackId, bool Write, RoadRail? Rail = null,
        double? LineM = null);

    /// <summary>An OSM rail node on the plane (<c>osm_rail_nodes.tsv</c>: switch or buffer_stop).</summary>
    public sealed record OsmNode(string Kind, Vec2 At, string Value, string Ref, long Id);

    /// <summary>A planned node on the plane: the record (its x, y, z and points tile-local, see <c>Local</c>) and where it is.</summary>
    public sealed record Planned(RoadSwitch Switch, Vec2 At, bool Write);

    public sealed class Stats
    {
        public int Nodes, Turnouts, ThreeWay, Diamonds, SingleSlips, DoubleSlips, BufferStops, OsmMatched, OsmKindAgrees, Odd;
        public readonly int[] Speeds = new int[256];
        /// <summary>Fitted radii by band: under 150, 150-250, 250-400, 400-650, 650-1000, 1000-2000, over 2000 m.</summary>
        public readonly int[] Radii = new int[7];
        private static readonly string[] Bands = ["<150", "150-250", "250-400", "400-650", "650-1000", "1000-2000", ">2000"];
        public static int BandOf(double r) => r < 150 ? 0 : r < 250 ? 1 : r < 400 ? 2 : r < 650 ? 3 : r < 1000 ? 4 : r < 2000 ? 5 : 6;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    switches (#2063): {Nodes:N0} rail nodes: {Turnouts:N0} turnouts, {ThreeWay:N0} three-way, {Diamonds:N0} diamonds, {SingleSlips:N0} single and {DoubleSlips:N0} double slips, {BufferStops:N0} buffer stops; {OsmMatched:N0} with OSM's node near ({OsmKindAgrees:N0} of the same kind); {Odd:N0} left out (legs that make no switch); diverging km/h: {string.Join(", ", Enumerable.Range(0, 256).Where(k => Speeds[k] > 0).Select(k => $"{k} {Speeds[k]:N0}"))}; radii m: {string.Join(", ", Enumerable.Range(0, 7).Where(k => Radii[k] > 0).Select(k => $"{Bands[k]} {Radii[k]:N0}"))}");
    }

    private readonly record struct End(int Track, bool AtStart, Vec2 At, Vec2 Out);

    /// <param name="local">A plane point and its height into tile-local x, y, z of the frame the records are in.</param>
    public static List<Planned> Plan(IReadOnlyList<Track> tracks, IReadOnlyList<OsmNode> osm,
        Func<Vec2, double, (float X, float Y, float Z)> local, Stats stats)
    {
        // every track end with the direction it leaves the node by
        var ends = new List<End>();
        for (int t = 0; t < tracks.Count; t++)
        {
            var p = tracks[t].Plan;
            if (p.Count < 2 || Polyline.Length(p) < 1) continue;
            ends.Add(new End(t, true, p[0], Leaving(p, true)));
            ends.Add(new End(t, false, p[^1], Leaving(p, false)));
        }
        // nodes: ends within NodeSnap, in a stable order
        var cells = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < ends.Count; i++)
        {
            var key = ((long)Math.Floor(ends[i].At.X / NodeSnap), (long)Math.Floor(ends[i].At.Y / NodeSnap));
            if (!cells.TryGetValue(key, out var l)) cells[key] = l = new();
            l.Add(i);
        }
        var taken = new bool[ends.Count];
        var result = new List<Planned>();
        var order = Enumerable.Range(0, ends.Count).OrderBy(i => ends[i].At.X).ThenBy(i => ends[i].At.Y).ToList();
        foreach (int i in order)
        {
            if (taken[i]) continue;
            var group = new List<int>();
            var (cx, cy) = ((long)Math.Floor(ends[i].At.X / NodeSnap), (long)Math.Floor(ends[i].At.Y / NodeSnap));
            for (long dx = -1; dx <= 1; dx++)
                for (long dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((cx + dx, cy + dy), out var l))
                        foreach (int j in l)
                            if (!taken[j] && ends[j].At.DistanceTo(ends[i].At) <= NodeSnap) group.Add(j);
            foreach (int j in group) taken[j] = true;
            group.Sort((a, b) => ends[a].Track != ends[b].Track ? ends[a].Track.CompareTo(ends[b].Track) : ends[a].AtStart.CompareTo(ends[b].AtStart));
            var at = ends[i].At;
            bool write = group.Any(j => tracks[ends[j].Track].Write);
            var planned = group.Count switch
            {
                1 => Buffer(ends[group[0]], tracks, osm, local),
                3 => Turnout(group.Select(j => ends[j]).ToList(), tracks, osm, local),
                4 => Crossing(group.Select(j => ends[j]).ToList(), tracks, osm, local),
                _ => null,
            };
            if (planned is null)
            {
                if (group.Count >= 3 && write) stats.Odd++;
                continue;
            }
            result.Add(new Planned(planned, at, write));
            if (!write) continue;
            stats.Nodes++;
            switch (planned.Kind)
            {
                case SwitchKind.Turnout: stats.Turnouts++; stats.Speeds[planned.DivergingKmh]++; stats.Radii[Stats.BandOf(planned.RadiusM)]++; break;
                case SwitchKind.ThreeWay: stats.ThreeWay++; break;
                case SwitchKind.Diamond: stats.Diamonds++; break;
                case SwitchKind.SingleSlip: stats.SingleSlips++; break;
                case SwitchKind.DoubleSlip: stats.DoubleSlips++; break;
                case SwitchKind.BufferStop: stats.BufferStops++; break;
            }
            if (planned.OsmId != 0)
            {
                stats.OsmMatched++;
                if (planned.Kind != SwitchKind.BufferStop && KindOf(osm.FirstOrDefault(n => n.Id == planned.OsmId)?.Value) == planned.Kind) stats.OsmKindAgrees++;
            }
        }
        return result;
    }

    /// <summary>The kind OSM's <c>railway:switch</c> names (<c>default</c> and anything else a turnout).</summary>
    public static SwitchKind KindOf(string? value) => value switch
    {
        "double_slip" => SwitchKind.DoubleSlip,
        "single_slip" => SwitchKind.SingleSlip,
        "three_way" => SwitchKind.ThreeWay,
        "crossing" => SwitchKind.Diamond,
        _ => SwitchKind.Turnout,
    };

    private static OsmNode? Near(IReadOnlyList<OsmNode> osm, Vec2 at, string kind)
    {
        OsmNode? best = null;
        double d = OsmReach;
        foreach (var n in osm)
        {
            if (n.Kind != kind) continue;
            double e = n.At.DistanceTo(at);
            if (e < d) (d, best) = (e, n);
        }
        return best;
    }

    /// <summary>OSM's switch nearest the node within <see cref="OsmBack"/> back along the trunk to <see cref="OsmAhead"/> ahead, <see cref="OsmAcross"/> across.</summary>
    private static OsmNode? Along(IReadOnlyList<OsmNode> osm, Vec2 at, Vec2 dir)
    {
        OsmNode? best = null;
        double d = double.MaxValue;
        foreach (var n in osm)
        {
            if (n.Kind != "switch") continue;
            var v = n.At - at;
            double along = v.Dot(dir), across = Math.Abs(v.Cross(dir));
            if (along < -OsmBack || along > OsmAhead || across > OsmAcross) continue;
            double e = v.Length;
            if (e < d) (d, best) = (e, n);
        }
        return best;
    }

    /// <summary>The unit direction a track leaves its end by, over its first few metres.</summary>
    private static Vec2 Leaving(IReadOnlyList<Vec2> p, bool atStart)
    {
        var a = atStart ? p[0] : p[^1];
        double along = 0;
        var b = a;
        for (int k = 1; k < p.Count && along < 5; k++)
        {
            var q = atStart ? p[k] : p[p.Count - 1 - k];
            along += q.DistanceTo(b);
            b = q;
        }
        return (b - a).Normalized();
    }

    /// <summary>The point <paramref name="m"/> metres out along a track from its end at the node.</summary>
    private static Vec2 Out(IReadOnlyList<Vec2> p, bool atStart, double m)
    {
        double along = 0;
        var prev = atStart ? p[0] : p[^1];
        for (int k = 1; k < p.Count; k++)
        {
            var q = atStart ? p[k] : p[p.Count - 1 - k];
            double l = q.DistanceTo(prev);
            if (along + l >= m) return prev + (q - prev) * ((m - along) / Math.Max(l, 1e-9));
            along += l;
            prev = q;
        }
        return prev;
    }

    private static SwitchLeg Leg(SwitchLegRole role, End e, IReadOnlyList<Track> tracks, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        var t = tracks[e.Track];
        var far = Out(t.Plan, e.AtStart, FarM);
        var (x, y, z) = local(far, t.Height(far));
        return new SwitchLeg(role, -1, e.AtStart, x, y, z);
    }

    private static ulong IdOf(IEnumerable<End> legs, IReadOnlyList<Track> tracks)
    {
        ulong h = 14695981039346656037UL;
        foreach (ulong id in legs.Select(e => tracks[e.Track].TrackId).Order())
            for (int b = 0; b < 8; b++)
            {
                h ^= (id >> (8 * b)) & 0xFF;
                h *= 1099511628211UL;
            }
        return h == 0 ? 1 : h;
    }

    private static float GaugeOf(RoadFlags f) => (f & RoadFlags.NarrowGauge) != 0 ? 1.0f : 1.435f;

    private static RoadSwitch? Turnout(List<End> legs, IReadOnlyList<Track> tracks, IReadOnlyList<OsmNode> osm, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        // the most opposite pair runs straight through
        int a = 0, b = 1;
        double best = double.MaxValue;
        for (int i = 0; i < 3; i++)
            for (int j = i + 1; j < 3; j++)
            {
                double d = legs[i].Out.Dot(legs[j].Out);
                if (d < best) (best, a, b) = (d, i, j);
            }
        if (best > -0.9) return null;   // no straight route: three lines meeting, not a switch
        int c = 3 - a - b;
        // the trunk faces away from the diverging leg
        int trunk = legs[a].Out.Dot(legs[c].Out) < legs[b].Out.Dot(legs[c].Out) ? a : b, straight = trunk == a ? b : a;
        var at = legs[0].At;
        var dir = legs[straight].Out;
        var div = tracks[legs[c].Track];
        var str = tracks[legs[straight].Track];
        var hand = dir.Cross(legs[c].Out) > 0 ? SwitchHand.Left : SwitchHand.Right;
        float gauge = GaugeOf(str.Flags);
        // radius: the diverging leg's offset from the straight line, y = theta s + s^2 / 2R (TLM's diverging row may leave the
        // node at an angle: a fit through the node alone read every turnout too tight), from two stations
        double Offset(double s, out double along)
        {
            var q = Out(div.Plan, legs[c].AtStart, s);
            along = (q - at).Dot(dir);
            return Math.Abs((q - at).Cross(dir));
        }
        double y1 = Offset(FitM * 0.4, out double s1), y2 = Offset(FitM, out double s2);
        double curvature = s2 > s1 + 1 && s1 > 1 ? 2 * (y2 / s2 - y1 / s1) / (s2 - s1) : 0;
        // TLM often draws the diverging track as a straight diagonal, not an arc: then its angle (1:n) names the turnout, and Swiss
        // turnouts follow R = 2.3 n^2 closely (1:9 190 m, 1:12 330 m, 1:14 450 m, 1:18.5 790 m, 1:23 1,220 m, 1:33 2,500 m)
        double slope = s2 > s1 + 1 ? (y2 - y1) / (s2 - s1) : 0;
        double radius = curvature > 0 && 1 / curvature is >= 150 and <= 5000 ? 1 / curvature
            : slope > 0.01 ? 2.3 / (slope * slope) : 190;
        radius = Math.Clamp(radius, 60, 5000);
        // frog: the two track centres a gauge plus a rail head apart, measured on the legs as drawn
        double frog = 0;
        for (double s = 0.5; s <= 80; s += 0.5)
        {
            var q = Out(div.Plan, legs[c].AtStart, s);
            var p = Out(str.Plan, legs[straight].AtStart, (q - at).Dot(dir));
            if (q.DistanceTo(p) >= gauge + RailHead) { frog = (p - at).Dot(dir); break; }
        }
        // OSM's node (at the toe): kind, ref, and the toe, taken only along this switch's line (a ladder's next switch is near too)
        var node = Along(osm, at, dir);
        double toe = node is null ? 0 : Math.Max(0, (node.At - at).Dot(-dir));
        var (x, y0, z) = local(at, str.Height(at));
        var (dx, _, dz) = local(at + dir, str.Height(at));
        return new RoadSwitch
        {
            Kind = SwitchKind.Turnout, Hand = hand, X = x, Y = y0, Z = z, DirX = dx - x, DirZ = dz - z, ToeM = (float)toe, FrogM = (float)frog,
            RadiusM = (float)radius, DivergingKmh = RoadSwitch.DivergingSpeed((float)radius), Gauge = gauge,
            SwitchId = IdOf(legs, tracks), OsmId = node?.Id ?? 0, Ref = node is { Ref.Length: > 0 } ? node.Ref : null,
            Legs = [Leg(SwitchLegRole.Trunk, legs[trunk], tracks, local), Leg(SwitchLegRole.Straight, legs[straight], tracks, local),
                Leg(SwitchLegRole.Diverging, legs[c], tracks, local)],
        };
    }

    private static RoadSwitch? Crossing(List<End> legs, IReadOnlyList<Track> tracks, IReadOnlyList<OsmNode> osm, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        var at = legs[0].At;
        var node = Near(osm, at, "switch");
        var t0 = tracks[legs[0].Track];
        var (x, y, z) = local(at, t0.Height(at));
        // two straight pairs: a diamond (or the slip OSM names)
        for (int k = 1; k < 4; k++)
        {
            if (legs[0].Out.Dot(legs[k].Out) > Straight) continue;
            var rest = Enumerable.Range(1, 3).Where(r => r != k).ToArray();
            if (legs[rest[0]].Out.Dot(legs[rest[1]].Out) > Straight) continue;
            var kind = KindOf(node?.Value) is SwitchKind.DoubleSlip or SwitchKind.SingleSlip ? KindOf(node!.Value) : SwitchKind.Diamond;
            var dir = legs[k].Out;
            var (dx, _, dz) = local(at + dir, t0.Height(at));
            return new RoadSwitch
            {
                Kind = kind, X = x, Y = y, Z = z, DirX = dx - x, DirZ = dz - z, Gauge = GaugeOf(t0.Flags),
                SwitchId = IdOf(legs, tracks), OsmId = node?.Id ?? 0, Ref = node is { Ref.Length: > 0 } ? node.Ref : null,
                Legs = [Leg(SwitchLegRole.Straight, legs[0], tracks, local), Leg(SwitchLegRole.Straight, legs[k], tracks, local),
                    Leg(SwitchLegRole.Straight, legs[rest[0]], tracks, local), Leg(SwitchLegRole.Straight, legs[rest[1]], tracks, local)],
            };
        }
        // one leg facing the three others: a three-way switch
        for (int t = 0; t < 4; t++)
        {
            var others = Enumerable.Range(0, 4).Where(o => o != t).ToArray();
            if (others.Any(o => legs[t].Out.Dot(legs[o].Out) > -0.9)) continue;
            int straight = others.MinBy(o => legs[t].Out.Dot(legs[o].Out));
            var dir = legs[straight].Out;
            var (dx, _, dz) = local(at + dir, t0.Height(at));
            return new RoadSwitch
            {
                Kind = SwitchKind.ThreeWay, X = x, Y = y, Z = z, DirX = dx - x, DirZ = dz - z, Gauge = GaugeOf(t0.Flags),
                SwitchId = IdOf(legs, tracks), OsmId = node?.Id ?? 0, Ref = node is { Ref.Length: > 0 } ? node.Ref : null,
                Legs = [Leg(SwitchLegRole.Trunk, legs[t], tracks, local), Leg(SwitchLegRole.Straight, legs[straight], tracks, local),
                    .. others.Where(o => o != straight).Select(o => Leg(SwitchLegRole.Diverging, legs[o], tracks, local))],
            };
        }
        return null;
    }

    private static RoadSwitch? Buffer(End end, IReadOnlyList<Track> tracks, IReadOnlyList<OsmNode> osm, Func<Vec2, double, (float X, float Y, float Z)> local)
    {
        var node = Near(osm, end.At, "buffer_stop");
        if (node is null) return null;   // a line's end with no buffer stop mapped: the edge of the loaded data, or unmapped
        var t = tracks[end.Track];
        var (x, y, z) = local(end.At, t.Height(end.At));
        var into = -end.Out;
        var (dx, _, dz) = local(end.At + into, t.Height(end.At));
        return new RoadSwitch
        {
            Kind = SwitchKind.BufferStop, X = x, Y = y, Z = z, DirX = dx - x, DirZ = dz - z, Gauge = GaugeOf(t.Flags),
            SwitchId = IdOf([end], tracks), OsmId = node.Id, Ref = node.Ref.Length > 0 ? node.Ref : null,
            Legs = [Leg(SwitchLegRole.Trunk, end, tracks, local)],
        };
    }
}
