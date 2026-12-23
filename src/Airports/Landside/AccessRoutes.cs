using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>A junction's paved middle, on the site's plane: the roads that end at its edge meet in it.</summary>
public sealed record AccessJunction(SitePoint At, double Radius, int Layer);

public enum RouteTurn { Straight, HalfLeft, Left, HalfRight, Right, Back }

/// <summary>
/// A road sign to the airport (#2633): it stands right of the way driven, <paramref name="Ahead"/> metres before the place it
/// speaks of (<paramref name="Speaks"/>), facing who comes. <paramref name="On"/> is the road it stands beside, <paramref name="Onto"/> the one it sends to.
/// </summary>
public sealed record RouteSign(SitePoint At, SitePoint OnRoad, double Drives, SitePoint Speaks, RouteTurn Turn, double Ahead, RoadClass On, RoadClass Onto, bool Motorway);

/// <summary>
/// Which roads lead to an airport and where a sign must say so (#2633). A graph of the streamed roads, searched backwards from the
/// terminal's kerb; the way in from every large road near it is signed at each place a driver could leave it. Pure.
/// </summary>
public sealed class AccessRoutes
{
    /// <summary>Road ends this near one another are one; an end this far past a junction's paving still belongs to it, metres.</summary>
    private const double Snap = 1.6, JunctionReach = 2.5;
    /// <summary>The next sign that says "straight on" is never further than this behind the last one, metres.</summary>
    public const double Confirm = 900;

    private sealed class Edge
    {
        public required AccessRoad Road;
        /// <summary>In the direction driven.</summary>
        public required List<SitePoint> Line;
        public int From, To;
        public double Length, Cost;
        public Edge? Back;
    }

    private readonly List<SitePoint> _nodes = [];
    private readonly List<List<Edge>> _out = [], _in = [];
    private readonly double[] _dist;
    private readonly Edge?[] _next;

    /// <summary>The whole ways signed, from a large road to the kerb, as they are driven.</summary>
    public List<List<SitePoint>> Routes { get; } = [];
    public List<RouteSign> Signs { get; } = [];
    public List<string> Notes { get; } = [];

    /// <summary>What a metre of road costs, as time: a driver from afar is kept on the large roads.</summary>
    private static double Speed(RoadClass c) => c switch
    {
        RoadClass.Motorway => 33, RoadClass.Expressway => 27, RoadClass.Major => 17, RoadClass.Ramp or RoadClass.Link => 14, RoadClass.Road => 13, RoadClass.Minor => 8, _ => 4,
    };

    private static bool Fast(RoadClass c) => c is RoadClass.Motorway or RoadClass.Expressway;
    /// <summary>What counts as large: a driver finds it on any map.</summary>
    public static bool Large(RoadClass c) => Fast(c) || c == RoadClass.Major;

    /// <param name="keepClear">Where other signs and posts stand already.</param>
    public AccessRoutes(IReadOnlyList<AccessRoad> roads, IReadOnlyList<AccessJunction> junctions, SiteKerb kerb, IReadOnlyList<SitePoint> keepClear)
    {
        Join(Stitched(roads, junctions), junctions);
        (_dist, _next) = (new double[_nodes.Count], new Edge?[_nodes.Count]);
        Array.Fill(_dist, double.MaxValue);
        Search(kerb);
        var ways = Gateways().Select(Way).Where(w => w.Count > 0).ToList();
        foreach (var w in ways) Routes.Add(w.SelectMany((e, i) => i == 0 ? e.Line : e.Line.Skip(1)).ToList());
        if (ways.Count == 0) Notes.Add("no large road leads here");
        PutSigns(ways, keepClear);
    }

    // ---- the graph ------------------------------------------------------------------------------

    /// <summary>The roads cut where another ends on them with no junction paved there, and those ends led to the cut.</summary>
    private static List<AccessRoad> Stitched(IReadOnlyList<AccessRoad> all, IReadOnlyList<AccessJunction> junctions)
    {
        var roads = all.Where(r => r.Drivable && !r.Restricted && r.Line.Count > 1).ToList();
        var boxes = roads.ConvertAll(r => (X0: r.Line.Min(p => p.X), X1: r.Line.Max(p => p.X), Y0: r.Line.Min(p => p.Y), Y1: r.Line.Max(p => p.Y)));
        var cuts = new Dictionary<int, List<double>>();
        var lines = roads.ConvertAll(r => r.Line.ToList());
        for (int i = 0; i < roads.Count; i++)
            foreach (bool first in new[] { true, false })
            {
                var end = first ? roads[i].Line[0] : roads[i].Line[^1];
                (int Road, double S, SitePoint At, double Far)? hit = null;
                for (int k = 0; k < roads.Count; k++)
                {
                    double reach = roads[k].Width / 2 + 1.5;
                    var b = boxes[k];
                    if (k == i || roads[k].Layer != roads[i].Layer || end.X < b.X0 - reach || end.X > b.X1 + reach || end.Y < b.Y0 - reach || end.Y > b.Y1 + reach) continue;
                    double s = KerbPlan.Project(roads[k].Line, end, out double off);
                    if (off > reach || off >= (hit?.Far ?? double.MaxValue)) continue;
                    // (its own end: the nodes join those)
                    if (s < 5 || s > SiteGeometry.Length(roads[k].Line) - 5) { if (off < Snap) { hit = null; break; } continue; }
                    hit = (k, s, AccessWalks.Along(roads[k].Line, s).At, off);
                }
                if (hit is not { } h || junctions.Any(j => j.At.DistanceTo(end) <= j.Radius + JunctionReach)) continue;
                if (!cuts.TryGetValue(h.Road, out var list)) cuts[h.Road] = list = [];
                list.Add(h.S);
                if (h.Far > 0.01) lines[i].Insert(first ? 0 : lines[i].Count, h.At);
            }
        var made = new List<AccessRoad>();
        for (int i = 0; i < roads.Count; i++)
        {
            if (!cuts.TryGetValue(i, out var at)) { made.Add(roads[i] with { Line = lines[i] }); continue; }
            // (lengths along the road as it was: a point put before its first one moves them)
            double moved = lines[i][0] == roads[i].Line[0] ? 0 : lines[i][0].DistanceTo(roads[i].Line[0]);
            var piece = new List<SitePoint> { lines[i][0] };
            var stops = new Queue<double>(at.Select(s => s + moved).Distinct().Order());
            double done = 0;
            for (int k = 1; k < lines[i].Count; k++)
            {
                double d = lines[i][k].DistanceTo(lines[i][k - 1]);
                while (stops.TryPeek(out double s) && s <= done + d)
                {
                    stops.Dequeue();
                    var p = AccessWalks.Along(lines[i], s).At;
                    if (piece[^1].DistanceTo(p) < 0.01 && piece.Count == 1) continue;
                    piece.Add(p);
                    made.Add(roads[i] with { Line = piece });
                    piece = [p];
                }
                if (piece[^1].DistanceTo(lines[i][k]) > 0.01) piece.Add(lines[i][k]);
                done += d;
            }
            if (piece.Count > 1) made.Add(roads[i] with { Line = piece });
        }
        return made;
    }

    private void Join(IReadOnlyList<AccessRoad> roads, IReadOnlyList<AccessJunction> junctions)
    {
        var cells = new Dictionary<(int, int), List<int>>();
        var layerOf = new List<int>();
        int New(SitePoint p, int layer)
        {
            _nodes.Add(p); _out.Add([]); _in.Add([]); layerOf.Add(layer);
            return _nodes.Count - 1;
        }
        var big = new Dictionary<(int, int), List<(AccessJunction J, int Node)>>();
        foreach (var j in junctions)
        {
            int node = New(j.At, j.Layer);
            double r = j.Radius + JunctionReach;
            for (int x = (int)Math.Floor((j.At.X - r) / 40); x <= (int)Math.Floor((j.At.X + r) / 40); x++)
                for (int y = (int)Math.Floor((j.At.Y - r) / 40); y <= (int)Math.Floor((j.At.Y + r) / 40); y++)
                {
                    if (!big.TryGetValue((x, y), out var list)) big[(x, y)] = list = [];
                    list.Add((j, node));
                }
        }
        int Node(SitePoint p, int layer)
        {
            if (big.TryGetValue(((int)Math.Floor(p.X / 40), (int)Math.Floor(p.Y / 40)), out var near))
            {
                var hits = near.Where(n => n.J.At.DistanceTo(p) <= n.J.Radius + JunctionReach).OrderBy(n => n.J.Layer == layer ? 0 : 1).ThenBy(n => n.J.At.DistanceTo(p) - n.J.Radius).ToList();
                if (hits.Count > 0) return hits[0].Node;
            }
            var c = ((int)Math.Floor(p.X / 4), (int)Math.Floor(p.Y / 4));
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((c.Item1 + dx, c.Item2 + dy), out var list))
                        foreach (int k in list)
                            if (_nodes[k].DistanceTo(p) <= Snap) return k;
            int made = New(p, layer);
            if (!cells.TryGetValue(c, out var mine)) cells[c] = mine = [];
            mine.Add(made);
            return made;
        }
        foreach (var r in roads)
        {
            if (!r.Drivable || r.Restricted || r.Line.Count < 2) continue;
            var line = r.Line.ToList();
            int a = Node(line[0], r.Layer), b = Node(line[^1], r.Layer);
            double length = SiteGeometry.Length(line);
            // (a stub inside a junction)
            if (a == b && length < 30) continue;
            Edge Way(List<SitePoint> l, int from, int to) => new() { Road = r, Line = l, From = from, To = to, Length = length, Cost = length / Speed(r.Class) + 1 };
            Edge? there = r.OneWay >= 0 ? Way(line, a, b) : null, back = r.OneWay <= 0 ? Way(Enumerable.Reverse(line).ToList(), b, a) : null;
            if (there != null) { there.Back = back; _out[a].Add(there); _in[b].Add(there); }
            if (back != null) { back.Back = there; _out[b].Add(back); _in[a].Add(back); }
        }
    }

    /// <summary>Every node's quickest way to the kerb, searched from the kerb against the traffic.</summary>
    private void Search(SiteKerb kerb)
    {
        var queue = new PriorityQueue<int, (double, int)>();
        var line = kerb.Line;
        // the edges the kerb lies on, driven as the kerb is; arriving at the head of one is arriving
        double heading = line[0].HeadingTo(line[^1]);
        foreach (var e in _out.SelectMany(o => o))
        {
            if (e.Road.Layer != kerb.Layer) continue;
            int on = line.Count(p => SiteGeometry.NearestOnLine(e.Line, p).Distance < 6);
            if (on < 2 && on < line.Count) continue;
            var (a, b) = (KerbPlan.Project(e.Line, line[0], out _), KerbPlan.Project(e.Line, line[^1], out _));
            if (b < a || SiteGeometry.AngleBetween(heading, e.Line[0].HeadingTo(e.Line[^1])) > 120 && e.Length < 200) continue;
            _next[e.From] = e;
            _dist[e.From] = 0;
            queue.Enqueue(e.From, (0, e.From));
        }
        if (queue.Count == 0) Notes.Add("the kerb lies on no road");
        while (queue.TryDequeue(out int n, out var d))
        {
            if (d.Item1 > _dist[n]) continue;
            foreach (var e in _in[n])
            {
                double cost = _dist[n] + e.Cost;
                if (cost >= _dist[e.From] || cost > 1500) continue;
                (_dist[e.From], _next[e.From]) = (cost, e);
                queue.Enqueue(e.From, (cost, e.From));
            }
        }
    }

    private bool Reaches(int node) => _dist[node] != double.MaxValue;

    // ---- the ways in ----------------------------------------------------------------------------

    /// <summary>
    /// Where the ways in begin: every edge that leaves a large road for a smaller one towards the airport, with the stretch of the
    /// large road before it. Of several that go on alike, the nearest few.
    /// </summary>
    private List<Edge> Gateways()
    {
        var starts = new List<(Edge Large, double Cost)>();
        foreach (var e in _out.SelectMany(o => o))
        {
            if (!Large(e.Road.Class) || !Reaches(e.To) || _next[e.To] is not { } on || on == e.Back || Large(on.Road.Class) && !(Fast(e.Road.Class) && !Fast(on.Road.Class))) continue;
            starts.Add((e, _dist[e.To]));
        }
        // each kind of large road for itself: the motorway's way in may be long after the main road's
        var list = new List<Edge>();
        foreach (bool fast in new[] { true, false })
        {
            var kind = starts.Where(s => Fast(s.Large.Road.Class) == fast).OrderBy(s => s.Cost).ThenBy(s => s.Large.Line[0].X).ThenBy(s => s.Large.Line[0].Y).ToList();
            if (kind.Count > 0) list.AddRange(kind.Where(s => s.Cost <= kind[0].Cost + 150).Take(fast ? 4 : 6).Select(s => s.Large));
        }
        return list;
    }

    private List<Edge> Way(Edge start)
    {
        var list = new List<Edge> { start };
        for (int n = start.To; _next[n] is { } e; n = e.To)
        {
            list.Add(e);
            if (_dist[n] == 0) return list;
            if (list.Count > 400) break;
        }
        return [];
    }

    // ---- signs ----------------------------------------------------------------------------------

    public static RouteTurn TurnOf(double from, double to)
    {
        double d = ((to - from) % 360 + 540) % 360 - 180;
        double a = Math.Abs(d);
        return a < 20 ? RouteTurn.Straight : a > 155 ? RouteTurn.Back : a < 55 ? d < 0 ? RouteTurn.HalfLeft : RouteTurn.HalfRight : d < 0 ? RouteTurn.Left : RouteTurn.Right;
    }

    /// <summary>The way a line is driven at its start or its end, over some metres.</summary>
    private static double HeadingAt(List<SitePoint> line, bool end)
    {
        double len = SiteGeometry.Length(line), arm = Math.Min(15, len / 2);
        return end ? AccessWalks.Along(line, len - arm).At.HeadingTo(line[^1]) : line[0].HeadingTo(AccessWalks.Along(line, arm).At);
    }

    /// <summary>The arrow for one of the ways on: two that lie alike (a motorway and its exit) are told apart by which is further round.</summary>
    private RouteTurn TurnAt(Edge from, Edge on)
    {
        double heading = HeadingAt(from.Line, true);
        double Round(Edge e) => ((HeadingAt(e.Line, false) - heading) % 360 + 540) % 360 - 180;
        double mine = Round(on);
        var turn = TurnOf(0, mine);
        foreach (var o in _out[from.To])
        {
            if (o == on || o == from.Back || TurnOf(0, Round(o)) != turn) continue;
            double other = Round(o);
            bool sharper = Math.Abs(mine) > Math.Abs(other);
            turn = turn switch
            {
                RouteTurn.Straight when sharper || Fast(o.Road.Class) && !Fast(on.Road.Class) => mine > other ? RouteTurn.HalfRight : RouteTurn.HalfLeft,
                RouteTurn.HalfRight when sharper => RouteTurn.Right,
                RouteTurn.HalfLeft when sharper => RouteTurn.Left,
                RouteTurn.Right when !sharper => RouteTurn.HalfRight,
                RouteTurn.Left when !sharper => RouteTurn.HalfLeft,
                _ => turn,
            };
            break;
        }
        return turn;
    }

    /// <summary>What a driver who is told nothing takes: the straightest way on, the larger road of two alike.</summary>
    private Edge? Unsigned(Edge from)
    {
        double heading = HeadingAt(from.Line, true);
        return _out[from.To].Where(e => e != from.Back).OrderBy(e => SiteGeometry.AngleBetween(heading, HeadingAt(e.Line, false)) + (e.Road.Class > from.Road.Class ? 15 : 0)).FirstOrDefault();
    }

    private void PutSigns(List<List<Edge>> ways, IReadOnlyList<SitePoint> keepClear)
    {
        var done = new HashSet<Edge>();
        foreach (var way in ways)
        {
            double since = Confirm;
            for (int i = 0; i + 1 < way.Count; i++)
            {
                var (e, on) = (way[i], way[i + 1]);
                since += e.Length;
                int others = _out[e.To].Count(o => o != e.Back && o != on);
                if (others == 0) continue;
                bool leaves = Fast(e.Road.Class) && !Fast(on.Road.Class);
                // told where it is not the way anybody would take, at every large crossing, and now and then
                bool must = i == 0 || leaves || Unsigned(e) != on || Large(e.Road.Class) && others > 1 || since > Confirm;
                if (!must) continue;
                if (!done.Add(e)) { since = 0; continue; }
                // (a motorway's, a while before; and once more where the ramp leaves)
                double[] before = leaves ? [400, 60] : [e.Road.Class == RoadClass.Major ? 70 : e.Road.Class == RoadClass.Road ? 40 : 22];
                foreach (double b in before)
                    if (Place(way, i, b, on, leaves, keepClear) is { } sign) { Signs.Add(sign); since = 0; }
                if (since > 0) Notes.Add($"no room for the sign at {_nodes[e.To]}");
            }
        }
    }

    /// <summary>Beside the road, so far before the end of an edge: nearer or further where a bridge, a tunnel or another sign is in the way.</summary>
    private RouteSign? Place(List<Edge> way, int at, double before, Edge on, bool leaves, IReadOnlyList<SitePoint> keepClear)
    {
        var node = way[at];
        var turn = TurnAt(node, on);
        foreach (double shift in new[] { 0.0, -8, 8, -15, 15, -25, 25, 40, 60, 90 })
        {
            double back = before + shift;
            if (back < 6) continue;
            // up the road the driver came by, as long as it is plainly the one before
            var (e, rest) = (node, back);
            for (int hops = 0; rest > e.Length - 4 && hops < 12; hops++)
            {
                rest -= e.Length;
                var into = _in[e.From].Where(p => p != e.Back && p.Road.Class == e.Road.Class && Unsigned(p) == e).ToList();
                if (into.Count != 1) { rest = double.MaxValue; break; }
                e = into[0];
            }
            if (rest > e.Length - 4) continue;
            var road = e.Road;
            if (road.Tunnel || road.Bridge) continue;
            var (p, heading) = AccessWalks.Along(e.Line, e.Length - rest);
            bool drawn = e.Line[0] == road.Line[0];
            double off = road.Width / 2 + (drawn ? road.WalkRight : road.WalkLeft) + (Fast(road.Class) ? 2.2 : 0.9);
            var foot = p + SitePoint.Dir(heading + 90) * off;
            if (Signs.Any(s => s.At.DistanceTo(foot) < 12) || keepClear.Any(k => k.DistanceTo(foot) < (Fast(road.Class) ? 45 : 9))) continue;
            // never on another road beside it
            if (_out.SelectMany(o => o).Any(o => o.Road != road && o.Road.Layer == road.Layer && SiteGeometry.NearestOnLine(o.Line, foot).Distance < o.Road.Width / 2 + 0.6)) continue;
            return new RouteSign(foot, p, heading, _nodes[node.To], turn, back, road.Class, on.Road.Class, leaves);
        }
        return null;
    }

    // ---- the proof ------------------------------------------------------------------------------

    /// <summary>
    /// A driver with no map: from the start of a signed way, taking what the last sign passed said at the next junction, and the straightest way on
    /// where none did. How far from the kerb's road they give up, 0 when they arrive.
    /// </summary>
    public double DriveBySigns(int route)
    {
        var e = _out.SelectMany(o => o).First(o => o.Line.Count <= Routes[route].Count && o.Line.SequenceEqual(Routes[route].Take(o.Line.Count)));
        RouteSign? told = null;
        for (int hops = 0; hops < 400; hops++)
        {
            foreach (var s in Signs)
                if (SiteGeometry.NearestOnLine(e.Line, s.OnRoad).Distance < 0.05 && SiteGeometry.AngleBetween(s.Drives, AccessWalks.Along(e.Line, KerbPlan.Project(e.Line, s.OnRoad, out _)).Heading) < 30
                    && (told == null || told.Speaks.DistanceTo(_nodes[e.To]) > 0.01)) told = s;
            if (_dist[e.From] == 0 && _next[e.From] == e) return 0;
            if (Unsigned(e) is not { } on) break;
            if (told != null && told.Speaks.DistanceTo(_nodes[e.To]) < 0.01)
            {
                var turns = _out[e.To].Where(o => o != e.Back && TurnAt(e, o) == told.Turn).ToList();
                if (turns.Count > 0 && !turns.Contains(on)) on = turns.OrderBy(o => o.Road.Class).First();
                told = null;
            }
            e = on;
        }
        return Math.Max(1, _nodes[e.To].DistanceTo(Routes[route][^1]));
    }
}
