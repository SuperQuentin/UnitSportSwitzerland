using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

public enum KerbUse { DropOff, Taxi, Bus }

/// <summary>
/// A stretch of a terminal's kerb and who stops there. <paramref name="Edge"/> runs along the carriageway's edge on the
/// terminal's side, in the direction of traffic; the bay is <paramref name="Depth"/> metres of the carriageway beside it, 0 where the
/// road is too narrow to give any away. The post stands at its start, facing who comes.
/// </summary>
public sealed record KerbBay(KerbUse Use, List<SitePoint> Edge, double Depth, bool TerminalOnRight, SitePoint Post, double Drives, string Label, Provenance Provenance);

/// <summary>
/// Who stops where in front of a terminal (#2633): the mapped bus stops and taxi rank where there are some, else set down by the
/// doors and taxis after it, the way they are driven past. Pure.
/// </summary>
public static class KerbPlan
{
    private const double DropMax = 60, DropMin = 15, TaxiLength = 30, TaxiMin = 12, BusLength = 22, Gap = 4;
    /// <summary>A bay's depth, and the carriageway that must stay beside it, metres.</summary>
    public const double Bay = 2.4;
    private const double Through = 3;

    /// <param name="keepClear">Points no bay may lie across: where the walks cross.</param>
    public static List<KerbBay> Of(SiteKerb kerb, SiteTerminal terminal, IReadOnlyList<SitePoint> doors, IReadOnlyList<SiteStop> stops, IReadOnlyList<AccessRoad> roads, IReadOnlyList<SitePoint> keepClear)
    {
        var bays = new List<KerbBay>();
        if (kerb.Line.Count < 2) return bays;
        var (line, width) = OnRoad(kerb.Line, roads);
        double length = SiteGeometry.Length(line);
        if (length < DropMin) return bays;
        // which side the building is on: of the point nearest to it
        var ring = terminal.Outline.Outer;
        var near = Enumerable.Range(0, 21).Select(i => AccessWalks.Along(line, length * i / 20)).MinBy(p => SiteGeometry.NearestOnRing(ring, p.At).Distance);
        bool right = SiteGeometry.Cross(SitePoint.Dir(near.Heading), SiteGeometry.NearestOnRing(ring, near.At).At - near.At) < 0;
        double depth = width >= Bay + Through ? Bay : 0;

        var taken = keepClear.Select(p => (S: Project(line, p, out double off), Off: off)).Where(c => c.Off < width / 2 + 3).Select(c => (From: c.S - Gap, To: c.S + Gap)).ToList();
        void Take(KerbUse use, double from, double to, string label, Provenance provenance)
        {
            taken.Add((from - Gap, to + Gap));
            var edge = Slice(line, from, to, (right ? 1 : -1) * width / 2);
            var (at, heading) = AccessWalks.Along(line, from);
            var post = at + SitePoint.Dir(heading + (right ? 90 : -90)) * (width / 2 + 0.8);
            bays.Add(new KerbBay(use, edge, depth, right, post, heading, label, provenance));
        }
        // the longest free stretch at or round a place, at most so long; null when shorter than the least
        (double From, double To)? Free(double about, double most, double least, double after = 0)
        {
            var cuts = taken.OrderBy(t => t.From).ToList();
            var gaps = new List<(double From, double To)>();
            double s = Math.Max(1, after);
            foreach (var t in cuts)
            {
                if (t.From - s >= least) gaps.Add((s, t.From));
                s = Math.Max(s, t.To);
            }
            if (length - 1 - s >= least) gaps.Add((s, length - 1));
            if (gaps.Count == 0) return null;
            var g = gaps.MinBy(g => about < g.From ? g.From - about : about > g.To ? about - g.To : 0);
            double len = Math.Min(most, g.To - g.From), from = Math.Clamp(about - len / 2, g.From, g.To - len);
            return (from, from + len);
        }

        foreach (var stop in stops.Where(s => s.Kind is LandsideStopKind.Bus or LandsideStopKind.TaxiRank).OrderBy(s => s.Id, StringComparer.Ordinal))
        {
            double s = Project(line, stop.At, out double off);
            if (off > width / 2 + 12) continue;
            bool bus = stop.Kind == LandsideStopKind.Bus;
            // (a bus stops with its door at the pole, a rank begins at its sign)
            if (Free(bus ? s - BusLength / 2 + 3 : s + TaxiLength / 2, bus ? BusLength : TaxiLength, TaxiMin) is not { } g || g.From > s + 15 || g.To < s - 15) continue;
            Take(bus ? KerbUse.Bus : KerbUse.Taxi, g.From, g.To, bus ? stop.Ref ?? "" : "", Provenance.Mapped);
        }
        var by = doors.Select(d => Project(line, d, out _)).Order().ToList();
        double middle = by.Count > 0 ? by[by.Count / 2] : length / 2;
        double end = 0;
        if (Free(middle, Math.Min(DropMax, length * 0.45), DropMin) is { } drop) { Take(KerbUse.DropOff, drop.From, drop.To, "", Provenance.Inferred); end = drop.To; }
        if (bays.All(b => b.Use != KerbUse.Taxi) && (Free(end + TaxiLength / 2 + Gap, TaxiLength, TaxiMin, end) ?? Free(end, TaxiLength, TaxiMin)) is { } taxi)
            Take(KerbUse.Taxi, taxi.From, taxi.To, "", Provenance.Inferred);
        return bays;
    }

    /// <summary>The mapped kerb put on the road as built, the way that road is driven, and its width.</summary>
    private static (List<SitePoint> Line, double Width) OnRoad(List<SitePoint> kerb, IReadOnlyList<AccessRoad> roads)
    {
        var cars = roads.Where(r => r.Drivable && !r.NoFeet && r.Layer == 0 && r.Line.Count > 1).ToList();
        var line = new List<SitePoint>();
        var widths = new List<double>();
        // (metres of a one-way road driven as the kerb is mapped, less those driven against it)
        double with = 0;
        foreach (var p in LandsideRules.Every(kerb, 5))
        {
            var (at, d, w) = (p, 12.0, 0.0);
            AccessRoad? on = null;
            foreach (var r in cars)
                if (SiteGeometry.NearestOnLine(r.Line, p) is var n && n.Distance < d) (at, d, w, on) = (n.At, n.Distance, r.Width, r);
            if (w > 0) widths.Add(w);
            if (on is { OneWay: not 0 })
                with += Math.Sign(SiteGeometry.Dot(SitePoint.Dir(kerb[0].HeadingTo(kerb[^1])), SitePoint.Dir(AccessWalks.Along(on.Line, Project(on.Line, p, out _)).Heading))) * on.OneWay;
            if (line.Count == 0 || line[^1].DistanceTo(at) > 1) line.Add(at);
        }
        widths.Sort();
        if (with < 0) line.Reverse();
        return line.Count > 1 ? (line, widths.Count > 0 ? widths[widths.Count / 2] : 6) : (kerb, 6);
    }

    internal static double Project(IReadOnlyList<SitePoint> line, SitePoint p, out double off)
    {
        double best = 0, done = 0;
        off = double.MaxValue;
        for (int i = 1; i < line.Count; i++)
        {
            var q = SiteGeometry.Project(p, line[i - 1], line[i]).At;
            if (q.DistanceTo(p) < off) (off, best) = (q.DistanceTo(p), done + q.DistanceTo(line[i - 1]));
            done += line[i].DistanceTo(line[i - 1]);
        }
        return best;
    }

    /// <summary>A stretch of a line, some metres to its right (negative: left), a point every 3 m at most.</summary>
    internal static List<SitePoint> Slice(IReadOnlyList<SitePoint> line, double from, double to, double right)
    {
        int n = Math.Max(1, (int)Math.Ceiling((to - from) / 3));
        return Enumerable.Range(0, n + 1).Select(i => AccessWalks.Along(line, from + (to - from) * i / n)).Select(p => p.At + SitePoint.Dir(p.Heading + 90) * right).ToList();
    }
}
