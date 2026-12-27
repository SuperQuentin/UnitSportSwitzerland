using System;
using System.Collections.Generic;
using System.Linq;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Traffic;

// Plain C# (linked into the unit tests).

/// <summary>One direction of a taxi edge.</summary>
internal sealed class Lane
{
    public required int Index, From, To;
    public required TaxiEdge Edge;
    /// <summary>From <see cref="From"/> to <see cref="To"/>, both ends in it.</summary>
    public required SitePoint[] Line;
    public required double Length;
    /// <summary>The headings it leaves and arrives with, radians, over its first and last metres.</summary>
    public required double Leaves, Arrives;
    public bool OnRunway => Edge.Kind == TaxiEdgeKind.Runway;
}

/// <summary>
/// An airport's ground as air traffic uses it (#2606), worked out once from its <see cref="AirportSite"/>: which way each taxiway
/// runs, the ways through them an aircraft can turn, the runways and which of them cannot be used at once.
/// </summary>
public sealed class AirfieldMap
{
    /// <summary>A sharper turn than this is not made on a taxiway (radians); one past <see cref="Sharp"/> only when there is no other way.</summary>
    private const double Sharp = 1.95, Most = 2.85;

    public AirportSite Site { get; }
    /// <summary>The runways aircraft use, by index: paved ones long enough.</summary>
    public IReadOnlyList<SiteRunway> Runways { get; }
    internal Lane[] Lanes { get; }
    private readonly List<Lane>[] _out;
    private readonly bool[,] _together;

    public AirfieldMap(AirportSite site)
    {
        Site = site;
        var paved = site.Runways.Where(r => r.Surface == SiteSurface.Paved && r.Length >= 1100).ToList();
        double longest = paved.Count > 0 ? paved.Max(r => r.Length) : 0;
        Runways = [.. paved.Where(r => r.Length >= Math.Min(1800, longest))];
        var g = site.Taxi;
        var lanes = new List<Lane>();
        _out = new List<Lane>[g.Nodes.Count];
        for (int i = 0; i < _out.Length; i++) _out[i] = [];
        foreach (var e in g.Edges)
        {
            SitePoint[] line = [g.Nodes[e.A].At, .. e.Via, g.Nodes[e.B].At];
            Add(e, e.A, e.B, line);
            if (!e.OneWay) Add(e, e.B, e.A, [.. line.Reverse()]);
        }
        Lanes = [.. lanes];
        _together = new bool[Runways.Count, Runways.Count];
        for (int i = 0; i < Runways.Count; i++)
            for (int k = 0; k < Runways.Count; k++) _together[i, k] = i != k && Meet(Runways[i], Runways[k]);

        void Add(TaxiEdge e, int from, int to, SitePoint[] line)
        {
            double length = 0;
            for (int i = 1; i < line.Length; i++) length += line[i - 1].DistanceTo(line[i]);
            if (length < 0.05) length = 0.05;
            var lane = new Lane { Index = lanes.Count, From = from, To = to, Edge = e, Line = line, Length = length, Leaves = Toward(line, 15), Arrives = Toward([.. line.Reverse()], 15) + Math.PI };
            lanes.Add(lane);
            _out[from].Add(lane);
        }
    }

    /// <summary>The heading from a line's start to the point this far along it.</summary>
    private static double Toward(IReadOnlyList<SitePoint> line, double reach)
    {
        var q = Along(line, reach);
        return Math.Atan2(q.X - line[0].X, q.Y - line[0].Y);
    }

    /// <summary>The point this far along a line (its end when it is shorter).</summary>
    internal static SitePoint Along(IReadOnlyList<SitePoint> line, double at)
    {
        for (int i = 1; i < line.Count; i++)
        {
            double len = line[i - 1].DistanceTo(line[i]);
            if (at <= len && len > 0) return line[i - 1] + (line[i] - line[i - 1]) * (at / len);
            at -= len;
        }
        return line[^1];
    }

    internal IReadOnlyList<Lane> Out(int node) => _out[node];
    internal TaxiNode Node(int i) => Site.Taxi.Nodes[i];

    /// <summary>The name of the taxiway a place is on, empty when none is near or it has none.</summary>
    public string TaxiwayAt(double x, double y)
    {
        var at = new SitePoint(x, y);
        double near = 40;
        string name = "";
        foreach (var lane in Lanes)
        {
            if (lane.Edge.Kind is not (TaxiEdgeKind.Taxiway or TaxiEdgeKind.Taxilane) || lane.Edge.Ref.Length == 0) continue;
            for (int i = 1; i < lane.Line.Length; i++)
            {
                SitePoint a = lane.Line[i - 1], b = lane.Line[i];
                double dx = b.X - a.X, dy = b.Y - a.Y, sq = dx * dx + dy * dy;
                double t = sq > 0 ? Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / sq, 0, 1) : 0;
                double d = at.DistanceTo(new(a.X + dx * t, a.Y + dy * t));
                if (d < near) (near, name) = (d, lane.Edge.Ref);
            }
        }
        return name;
    }

    // ---- runways ----------------------------------------------------------------------------------

    /// <summary>Two runways that cannot be used at the same moment: they cross, or run side by side too close.</summary>
    public bool Tied(int a, int b) => a == b || _together[a, b];

    private static bool Meet(SiteRunway a, SiteRunway b)
    {
        var (p, r) = (a.A.At, a.B.At - a.A.At);
        var (q, s) = (b.A.At, b.B.At - b.A.At);
        double cross = r.X * s.Y - r.Y * s.X;
        if (Math.Abs(cross) < 0.05 * r.Length * s.Length)
            return Math.Abs((q.X - p.X) * r.Y - (q.Y - p.Y) * r.X) / r.Length < 300;
        double t = ((q.X - p.X) * s.Y - (q.Y - p.Y) * s.X) / cross, u = ((q.X - p.X) * r.Y - (q.Y - p.Y) * r.X) / cross;
        // a crossing just past an end is one too: that is where a take-off climbs
        double et = 500 / r.Length, eu = 500 / s.Length;
        return t > -et && t < 1 + et && u > -eu && u < 1 + eu;
    }

    public int RunwayIndex(string? id)
    {
        for (int i = 0; i < Runways.Count; i++) if (Runways[i].Id == id) return i;
        return -1;
    }

    /// <summary>How far along a runway from an end a point is, and how far beside its centreline.</summary>
    public static (double Along, double Side) On(RunwayEnd from, RunwayEnd to, SitePoint p)
    {
        double len = from.At.DistanceTo(to.At), ux = (to.At.X - from.At.X) / len, uy = (to.At.Y - from.At.Y) / len;
        double x = p.X - from.At.X, y = p.Y - from.At.Y;
        return (x * ux + y * uy, x * uy - y * ux);
    }

    public static RunwayEnd Other(SiteRunway r, RunwayEnd end) => end == r.A ? r.B : r.A;

    /// <summary>
    /// The stop bar an aircraft is coming to, or is passing over: the nearest one across its way, up to 90 m ahead of its nose wheel and
    /// 25 m behind it; -1 for none. <paramref name="heading"/> in radians.
    /// </summary>
    public static int BarAhead(IReadOnlyList<Airfield.StopBar> bars, SitePoint nose, double heading)
    {
        double ux = Math.Sin(heading), uy = Math.Cos(heading), best = double.PositiveInfinity;
        int at = -1;
        for (int i = 0; i < bars.Count; i++)
        {
            double x = bars[i].At.X - nose.X, y = bars[i].At.Y - nose.Y, ahead = x * ux + y * uy, far = Math.Sqrt(x * x + y * y);
            if (ahead is < -25 or > 90 || Math.Abs(x * uy - y * ux) > 40 || far >= best) continue;
            var toward = SitePoint.Dir(bars[i].Heading);
            if (toward.X * ux + toward.Y * uy < 0.3) continue;   // one for the way out of the runway, or for another taxiway
            (best, at) = (far, i);
        }
        return at;
    }

    /// <summary>The nodes on a runway's centreline, by the way from an end.</summary>
    internal List<(int Node, double Along)> NodesOn(SiteRunway r, RunwayEnd from)
    {
        var l = new List<(int, double)>();
        var to = Other(r, from);
        for (int i = 0; i < Site.Taxi.Nodes.Count; i++)
        {
            var n = Site.Taxi.Nodes[i];
            if (n.Kind != TaxiNodeKind.Runway) continue;
            var (along, side) = On(from, to, n.At);
            // where two runways cross, the node names only one of them
            if (n.Runway == r.Id || Math.Abs(side) < 3 && along > -3 && along < r.Length + 3) l.Add((i, along));
        }
        l.Sort((a, b) => a.Item2.CompareTo(b.Item2));
        return l;
    }

    // ---- ways through -----------------------------------------------------------------------------

    /// <summary>The cheapest ways from some lanes to every other: a turn too sharp for an aircraft is not made.</summary>
    internal sealed class Ways(double[] cost, int[] back)
    {
        public double Cost(Lane l) => cost[l.Index];

        public List<Lane> To(Lane last, Lane[] lanes)
        {
            var l = new List<Lane>();
            for (int i = last.Index; i >= 0; i = back[i]) l.Add(lanes[i]);
            l.Reverse();
            return l;
        }
    }

    internal static double TurnBetween(double arrives, double leaves) => Math.Abs(RailBuilder.Wrap(leaves - arrives));

    /// <summary>What a turn costs, in metres of straight taxiing; infinite when it cannot be made.</summary>
    internal static double TurnCost(double turn) => turn < 0.8 ? 0 : turn < 1.75 ? 30 : turn < Sharp ? 100 : turn < Most ? 900 : double.PositiveInfinity;

    /// <param name="starts">The lanes it may start on, with what each costs already.</param>
    /// <param name="avoid">Lanes that must not be used.</param>
    internal Ways Search(IEnumerable<(Lane Lane, double Cost)> starts, Func<Lane, bool>? avoid = null)
    {
        var cost = new double[Lanes.Length];
        Array.Fill(cost, double.PositiveInfinity);
        var back = new int[Lanes.Length];
        Array.Fill(back, -1);
        var queue = new PriorityQueue<int, double>();
        foreach (var (l, c) in starts)
        {
            double at = c + Weight(l);
            if (at < cost[l.Index]) { cost[l.Index] = at; queue.Enqueue(l.Index, at); }
        }
        while (queue.TryDequeue(out int i, out double c))
        {
            if (c > cost[i]) continue;
            var l = Lanes[i];
            // a stand is an end, never a way through
            if (Node(l.To).Kind == TaxiNodeKind.Stand) continue;
            foreach (var next in _out[l.To])
            {
                if (next.Edge == l.Edge || avoid?.Invoke(next) == true) continue;
                double w = c + Weight(next) + TurnCost(TurnBetween(l.Arrives, next.Leaves));
                if (w >= cost[next.Index]) continue;
                cost[next.Index] = w;
                back[next.Index] = i;
                queue.Enqueue(next.Index, w);
            }
        }
        return new Ways(cost, back);
    }

    private double Weight(Lane l) => l.Length * l.Edge.Kind switch { TaxiEdgeKind.Runway => 3, TaxiEdgeKind.LeadIn => 1.5, TaxiEdgeKind.Taxilane => 1.1, _ => 1 }
        + (Node(l.To).Kind == TaxiNodeKind.Runway && !l.OnRunway ? 250 : 0);

    /// <summary>The way ahead from a point on a lane for a distance, always on by the straightest: where an aircraft is pushed to.</summary>
    internal List<SitePoint> Onward(Lane lane, double at, double distance)
    {
        var path = new List<SitePoint> { Along(lane.Line, at) };
        double left = distance, passed = 0;
        var l = lane;
        for (int hops = 0; hops < 30; hops++)
        {
            for (int i = 1; i < l.Line.Length; i++)
            {
                double len = l.Line[i - 1].DistanceTo(l.Line[i]);
                if (passed + len <= at) { passed += len; continue; }
                double skip = Math.Max(0, at - passed), rest = len - skip;
                if (rest >= left) { path.Add(l.Line[i - 1] + (l.Line[i] - l.Line[i - 1]) * ((skip + left) / len)); return path; }
                left -= rest;
                passed += len;
                path.Add(l.Line[i]);
            }
            Lane? next = null;
            double best = 0.9;
            foreach (var o in _out[l.To])
            {
                double turn = TurnBetween(l.Arrives, o.Leaves);
                if (o.Edge == l.Edge || o.Edge.Kind is TaxiEdgeKind.LeadIn or TaxiEdgeKind.Runway || turn >= best) continue;
                (best, next) = (turn, o);
            }
            if (next == null)
            {
                // the taxiway ends: straight on over the apron
                var q = path[^1];
                path.Add(q + new SitePoint(Math.Sin(l.Arrives), Math.Cos(l.Arrives)) * left);
                return path;
            }
            (l, at, passed) = (next, 0, 0);
        }
        return path;
    }
}
