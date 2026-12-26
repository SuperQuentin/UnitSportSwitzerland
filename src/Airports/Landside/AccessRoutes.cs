using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// A junction's paved middle, on the site's plane: the roads that end at its edge meet in it. <paramref name="Paving"/> is what is paved, as
/// triangles; without it the round of <paramref name="Radius"/> is.
/// </summary>
public sealed record AccessJunction(SitePoint At, double Radius, int Layer, IReadOnlyList<SitePoint[]>? Paving = null)
{
    /// <summary>How far a point is from the paving, metres; 0 in it.</summary>
    public double From(SitePoint p)
    {
        if (Paving is not { Count: > 0 } paving) return Math.Max(0, At.DistanceTo(p) - Radius);
        double far = double.MaxValue;
        foreach (var t in paving)
        {
            if (SiteGeometry.InRing(t, p)) return 0;
            far = Math.Min(far, SiteGeometry.NearestOnRing(t, p).Distance);
        }
        return far;
    }

    /// <summary>
    /// How badly a road's end sits at this junction, metres: it ends at the paving's edge, so of two pavings that meet or overlap its own is
    /// the one whose edge it lies on, not the one it is deeper in.
    /// </summary>
    public double Misfit(SitePoint p) => Paving is { Count: > 0 } && From(p) is > 0 and var d ? d : Paving is { Count: > 0 } ? Edge(p) : At.DistanceTo(p) - Radius;

    private double Edge(SitePoint p)
    {
        // the paving's outline: the sides only one triangle has
        double far = double.MaxValue;
        for (int i = 0; i < Paving!.Count; i++)
            for (int k = 0; k < Paving[i].Length; k++)
            {
                var (a, b) = (Paving[i][k], Paving[i][(k + 1) % Paving[i].Length]);
                bool shared = false;
                for (int o = 0; o < Paving.Count && !shared; o++) shared = o != i && Array.IndexOf(Paving[o], a) >= 0 && Array.IndexOf(Paving[o], b) >= 0;
                if (!shared) far = Math.Min(far, SiteGeometry.Project(p, a, b).At.DistanceTo(p));
            }
        return far;
    }
}

public enum RouteTurn { Straight, HalfLeft, Left, HalfRight, Right, Back }

/// <summary>
/// A road sign to the airport (#2633): it stands right of the way driven, <paramref name="Ahead"/> metres before the place it
/// speaks of (<paramref name="Speaks"/>), facing who comes. <paramref name="On"/> is the road it stands beside, <paramref name="Onto"/> the one it sends to.
/// <paramref name="Through"/>: what it speaks of is several junctions close together, and the arrow is the way out of them all.
/// </summary>
public sealed record RouteSign(SitePoint At, SitePoint OnRoad, double Drives, SitePoint Speaks, RouteTurn Turn, double Ahead, RoadClass On, RoadClass Onto, bool Motorway, bool Through = false);

/// <summary>
/// Which roads lead to an airport and where a sign must say so (#2633). A graph of the streamed roads, searched backwards from the
/// terminal's kerb; the way in from every large road near it is signed at each place a driver could leave it. Pure.
/// </summary>
public sealed class AccessRoutes
{
    /// <summary>Road ends this near one another are one; an end this far past a junction's paving still belongs to it, metres.</summary>
    private const double Snap = 1.6, JunctionReach = 2.5;
    /// <summary>Two junctions with no more road than this between them are one to a driver: no sign finds room there, metres.</summary>
    private const double Close = 15;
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
        /// <summary>The way on to the kerb from its end, and what that costs; the kerb's own road has none.</summary>
        public Edge? Next;
        public double Rest = double.MaxValue;
        public bool Kerb;
    }

    private readonly List<SitePoint> _nodes = [];
    private readonly List<List<Edge>> _out = [], _in = [];
    /// <summary>Where a driver of each route is first seen, before its first sign.</summary>
    private readonly List<Edge> _starts = [];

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
        Search(kerb);
        var ways = Gateways().Select(Way).Where(w => w.Count > 0).ToList();
        foreach (var w in ways)
        {
            var whole = Before(w[0], Fast(w[0].Road.Class) ? 900 : 300);
            _starts.Add(whole.Count > 0 ? whole[0] : w[0]);
            Routes.Add(whole.Concat(w).SelectMany((e, i) => i == 0 ? e.Line : e.Line.Skip(1)).ToList());
        }
        if (ways.Count == 0) Notes.Add($"no large road leads here: {EndsOfSearch()}");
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
                    if (end.DistanceTo(roads[k].Line[0]) < Snap || end.DistanceTo(roads[k].Line[^1]) < Snap) { hit = null; break; }
                    if (s < 0.5 || s > SiteGeometry.Length(roads[k].Line) - 0.5) continue;
                    hit = (k, s, AccessWalks.Along(roads[k].Line, s).At, off);
                }
                if (hit is not { } h || junctions.Any(j => Holds(j, end))) continue;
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

    /// <summary>Whether a road that ends here ends at the junction.</summary>
    private static bool Holds(AccessJunction j, SitePoint end) => j.At.DistanceTo(end) <= j.Radius + JunctionReach && j.From(end) <= JunctionReach;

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
                var hits = near.Where(n => Holds(n.J, p)).OrderBy(n => n.J.Layer == layer ? 0 : 1).ThenBy(n => n.J.Misfit(p)).ThenBy(n => n.Node).ToList();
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

    /// <summary>
    /// The quickest way to the kerb from the end of every road, searched from the kerb against the traffic. From road to road, not from
    /// junction to junction: nobody turns back where a road was only cut (a leaf's edge), nor drives in at the kerb's far end to do so.
    /// </summary>
    private void Search(SiteKerb kerb)
    {
        var queue = new PriorityQueue<Edge, (double, int)>();
        int order = 0;
        // (step by step: the road may be cut anywhere along it)
        var line = LandsideRules.Every(kerb.Line, 4).ToList();
        // the edges the kerb lies on, driven as the kerb is; arriving at the head of one is arriving
        double heading = line[0].HeadingTo(line[^1]);
        foreach (var e in _out.SelectMany(o => o))
        {
            if (e.Road.Layer != kerb.Layer) continue;
            int on = line.Count(p => SiteGeometry.NearestOnLine(e.Line, p).Distance < 6);
            if (on < 2 && on < line.Count) continue;
            var (a, b) = (KerbPlan.Project(e.Line, line[0], out _), KerbPlan.Project(e.Line, line[^1], out _));
            // (against the mapped way only where the road is driven no other: what the leaves say of a one-way street is what is driven)
            if (e.Back != null && (b < a || SiteGeometry.AngleBetween(heading, e.Line[0].HeadingTo(e.Line[^1])) > 120 && e.Length < 200)) continue;
            (e.Kerb, e.Rest) = (true, 0);
            queue.Enqueue(e, (0, order++));
        }
        if (queue.Count == 0) Notes.Add("the kerb lies on no road");
        while (queue.TryDequeue(out var on, out var d))
        {
            if (d.Item1 > on.Rest) continue;
            // (arriving at the head of the kerb's road is arriving)
            double cost = on.Kerb ? 0 : on.Rest + on.Cost;
            if (cost > 1500) continue;
            foreach (var e in _in[on.From])
            {
                if (e == on.Back || cost >= e.Rest) continue;
                (e.Rest, e.Next) = (cost, on);
                queue.Enqueue(e, (cost, order++));
            }
        }
    }

    /// <summary>In words, how far back from the kerb the roads could be followed: for the log, where a way in is cut.</summary>
    private string EndsOfSearch()
    {
        var known = _out.SelectMany(o => o).Where(e => e.Rest < double.MaxValue).ToList();
        var ends = known.Where(e => _in[e.From].All(i => i == e.Back)).OrderBy(e => e.Rest).Select(e => $"{_nodes[e.From]} {e.Road.Class}").Take(6);
        return $"{known.Count} roads do, that begin at {string.Join(", ", ends)}";
    }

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
            if (!Large(e.Road.Class) || e.Next is not { } on || Large(on.Road.Class) && !(Fast(e.Road.Class) && !Fast(on.Road.Class))) continue;
            // (whoever comes back by the road they were on was driving away from the airport)
            // (nor past the turning: where this road begins, another is the better way)
            if (_out[e.From].Any(o => o != e && o.Rest + o.Cost < e.Rest + e.Cost - 1)) continue;
            var way = Way(e);
            if (way.Count == 0 || way.Any(w => w.Back != null && way.Contains(w.Back))) continue;
            starts.Add((e, e.Rest));
        }
        // each kind of large road for itself: the motorway's way in may be long after the main road's
        var list = new List<Edge>();
        foreach (bool fast in new[] { true, false })
        {
            var kind = starts.Where(s => Fast(s.Large.Road.Class) == fast).OrderBy(s => s.Cost).ThenBy(s => s.Large.Line[0].X).ThenBy(s => s.Large.Line[0].Y).ToList();
            if (kind.Count > 0) list.AddRange(kind.Where(s => s.Cost <= kind[0].Cost + 150).Take(fast ? 4 : 6).SelectMany(s => Signable(s.Large, 0)).Distinct());
        }
        return list;
    }

    /// <summary>A stretch between two junctions close together has no room for the way in's first sign: the large roads that come to it have; with none, nobody begins there.</summary>
    private IEnumerable<Edge> Signable(Edge e, int deep)
    {
        if (e.Length >= Close || deep > 4) return [e];
        return _in[e.From].Where(p => p != e.Back && p.Next == e && Large(p.Road.Class)).SelectMany(p => Signable(p, deep + 1));
    }

    private List<Edge> Way(Edge start)
    {
        var list = new List<Edge> { start };
        for (var e = start.Next; e != null && list.Count < 400; e = e.Next)
        {
            list.Add(e);
            if (e.Kerb) return list;
        }
        return [];
    }

    /// <summary>The road a driver came by, as far back as it is plainly the one before.</summary>
    private List<Edge> Before(Edge e, double metres)
    {
        var list = new List<Edge>();
        for (double far = e.Length; far < metres && Came(e) is { } b && !list.Contains(b); far += b.Length) list.Insert(0, e = b);
        return list;
    }

    private Edge? Came(Edge e)
    {
        var into = _in[e.From].Where(p => p != e.Back && p.Road.Class == e.Road.Class && Unsigned(p) == e).ToList();
        return into.Count == 1 ? into[0] : null;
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
    private RouteTurn TurnAt(Edge from, Edge on, bool through = false)
    {
        // (where the arrow that says it best would be read as another way out, the next best that is read right)
        var best = ToldApart(from, on, through);
        double mine = ((HeadingAt(on.Line, false) - HeadingAt(from.Line, true)) % 360 + 540) % 360 - 180;
        // an arrow down over a road means its lane, not a turn: a sharp turn is signed by its side where that is read as meant (#2937)
        if (best == RouteTurn.Back && (mine < 0 ? RouteTurn.Left : RouteTurn.Right) is var side && Read(from, side, through) == on) return side;
        return Enum.GetValues<RouteTurn>().OrderBy(t => t == best ? 0 : 1).ThenBy(t => SiteGeometry.AngleBetween(Degrees(t), mine))
            .Where(t => t == best || SiteGeometry.AngleBetween(Degrees(t), mine) < 60).Where(t => Read(from, t, through) == on).DefaultIfEmpty(best).First();
    }

    private static double Degrees(RouteTurn t) => t switch { RouteTurn.HalfLeft => -45, RouteTurn.HalfRight => 45, RouteTurn.Left => -90, RouteTurn.Right => 90, RouteTurn.Back => 180, _ => 0 };

    /// <summary>The way a driver takes who read an arrow: the one that lies most as it points.</summary>
    private Edge? Read(Edge from, RouteTurn turn, bool through)
    {
        double heading = HeadingAt(from.Line, true) + Degrees(turn);
        return (through ? Exits(from) : _out[from.To].Where(o => o != from.Back)).OrderBy(o => SiteGeometry.AngleBetween(heading, HeadingAt(o.Line, false))).ThenBy(o => o.Road.Class).FirstOrDefault();
    }

    private RouteTurn ToldApart(Edge from, Edge on, bool through)
    {
        double heading = HeadingAt(from.Line, true);
        double Round(Edge e) => ((HeadingAt(e.Line, false) - heading) % 360 + 540) % 360 - 180;
        double mine = Round(on);
        var turn = TurnOf(0, mine);
        foreach (var o in through ? Exits(from) : _out[from.To])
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

    /// <summary>The ways out of junctions so close together that they are one (<see cref="Close"/>), for who comes by a road.</summary>
    private List<Edge> Exits(Edge from)
    {
        var (exits, seen) = (new List<Edge>(), new HashSet<int> { from.To });
        var next = new Queue<Edge>(_out[from.To].Where(e => e != from.Back));
        while (next.TryDequeue(out var e))
        {
            if (e.Length >= Close || e.Kerb) { if (e != from.Back) exits.Add(e); continue; }
            if (!seen.Add(e.To)) continue;
            foreach (var o in _out[e.To]) if (o != e.Back) next.Enqueue(o);
        }
        return exits;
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
        // (the signs before a junction, by the road that comes to it; and the roads too short for one)
        var before = new Dictionary<Edge, List<RouteSign>>();
        var tight = new HashSet<Edge>();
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
                if (tight.Contains(e)) { if (Through(way, ref i)) since = 0; continue; }
                if (!done.Add(e)) { since = 0; continue; }
                // (a motorway's, a while before; and once more where the ramp leaves)
                double[] metres = leaves ? [400, 60] : [e.Road.Class == RoadClass.Major ? 70 : e.Road.Class == RoadClass.Road ? 40 : 22];
                foreach (double b in metres)
                    if (Place(way, i, b, on, leaves, keepClear) is { } sign) { Signs.Add(sign); before.TryAdd(e, []); before[e].Add(sign); since = 0; }
                if (since > 0 && e.Length < Close && tight.Add(e) && Through(way, ref i)) since = 0;
                if (since > 0) Notes.Add($"no room for the sign at {_nodes[e.To]}, off {e.Road.Class} of {e.Length:F0} m: {string.Join(", ", _why.Distinct())}");
            }
        }

        // One sign for junctions close together, before the first of them, instead of those that spoke of each. The way goes on behind them.
        bool Through(List<Edge> way, ref int i)
        {
            int first = i, last = i + 1;
            while (first > 0 && way[first].Length < Close) first--;
            while (last + 1 < way.Count && way[last].Length < Close) last++;
            var from = way[first];
            var had = before.GetValueOrDefault(from) ?? [];
            if (!had.Any(s => s.Through))
            {
                Signs.RemoveAll(had.Contains);
                double metres = from.Road.Class == RoadClass.Major ? 70 : from.Road.Class == RoadClass.Road ? 40 : 22;
                bool leaves = Fast(from.Road.Class) && !Fast(way[last].Road.Class);
                if (Place(way, first, leaves ? 60 : metres, way[last], leaves, keepClear, through: true) is not { } sign) { Signs.AddRange(had); return false; }
                Signs.Add(sign);
                before[from] = [sign];
                done.Add(from);
            }
            i = last - 1;
            return true;
        }
    }

    /// <summary>What was in the way of the last sign tried.</summary>
    private readonly List<string> _why = [];

    /// <summary>Beside the road, so far before the end of an edge: nearer or further where a bridge, a tunnel or another sign is in the way.</summary>
    private RouteSign? Place(List<Edge> way, int at, double before, Edge on, bool leaves, IReadOnlyList<SitePoint> keepClear, bool through = false)
    {
        _why.Clear();
        var node = way[at];
        var turn = TurnAt(node, on, through);
        // before a junction where others join the way in, they would not pass it: only where there is no room behind that
        foreach (bool early in new[] { false, true })
        foreach (double shift in new[] { 0.0, -8, 8, -15, 15, -25, 25, -35, -45, -55, 40, 60, 90 })
        {
            double back = before + shift;
            if (back < 6) continue;
            // up the road the driver came by, as long as it is plainly the one before
            var (e, rest) = (node, back);
            bool joined = false;
            for (int hops = 0; rest > e.Length - 4 && hops < 12; hops++)
            {
                rest -= e.Length;
                // (where the way in comes by another road, a sign on this one would not be passed)
                if (Came(e) is not { } b || at - hops > 0 && way[at - hops - 1] != b) { rest = double.MaxValue; break; }
                joined |= _in[e.From].Count(p => p != e.Back && p.Next == e) > 1;
                e = b;
            }
            if (rest > e.Length - 4) { _why.Add("the road before is not plain"); continue; }
            if (joined != early) continue;
            var road = e.Road;
            if (road.Tunnel || road.Bridge) { _why.Add("a bridge or tunnel"); continue; }
            var (p, heading) = AccessWalks.Along(e.Line, e.Length - rest);
            bool drawn = e.Line[0] == road.Line[0];
            // over a sidewalk rather than behind it: the houses there stand up to its edge, and one would hide the board from the lane
            double walk = drawn ? road.WalkRight : road.WalkLeft;
            double off = road.Width / 2 + (Fast(road.Class) ? walk + 2.2 : walk > 0 ? Math.Min(walk + 0.9, 1.5) : 0.9);
            var foot = p + SitePoint.Dir(heading + 90) * off;
            if (Signs.Any(s => s.At.DistanceTo(foot) < 12) || keepClear.Any(k => k.DistanceTo(foot) < (Fast(road.Class) ? 45 : 9))) { _why.Add("another sign or post"); continue; }
            // never on another road beside it
            if (_out.SelectMany(o => o).Any(o => o.Road != road && o.Road.Layer == road.Layer && SiteGeometry.NearestOnLine(o.Line, foot).Distance < o.Road.Width / 2 + 0.6)) { _why.Add("another road"); continue; }
            return new RouteSign(foot, p, heading, _nodes[node.To], turn, back, road.Class, on.Road.Class, leaves, through);
        }
        return null;
    }

    /// <summary>Where the last driver of <see cref="DriveBySigns"/> gave up.</summary>
    public SitePoint LostAt { get; private set; }
    /// <summary>The junctions that driver came through.</summary>
    public List<SitePoint> Driven { get; } = [];

    // ---- the proof ------------------------------------------------------------------------------

    /// <summary>
    /// A driver with no map: from the start of a signed way, taking what the last sign passed said at the next junction, and the straightest way on
    /// where none did. How far from the kerb's road they give up, 0 when they arrive.
    /// </summary>
    public double DriveBySigns(int route)
    {
        var e = _starts[route];
        // (what was read and not come to yet: a sign may stand before a side street that has nothing to do with it)
        var told = new List<RouteSign>();
        LostAt = default;
        Driven.Clear();
        for (int hops = 0; hops < 400; hops++)
        {
            foreach (var s in Signs)
                if (SiteGeometry.NearestOnLine(e.Line, s.OnRoad).Distance < 0.05 && SiteGeometry.AngleBetween(s.Drives, AccessWalks.Along(e.Line, KerbPlan.Project(e.Line, s.OnRoad, out _)).Heading) < 30 && !told.Contains(s))
                    told.Add(s);
            if (e.Kerb) return 0;
            Driven.Add(_nodes[e.To]);
            if (Unsigned(e) is not { } on) break;
            if (told.FindLast(s => s.Speaks.DistanceTo(_nodes[e.To]) < 0.01) is { } here)
            {
                on = Read(e, here.Turn, here.Through) ?? on;
                told.RemoveAll(s => s.Speaks.DistanceTo(_nodes[e.To]) < 0.01);
            }
            e = on;
        }
        LostAt = _nodes[e.To];
        return Math.Max(1, LostAt.DistanceTo(Routes[route][^1]));
    }
}
