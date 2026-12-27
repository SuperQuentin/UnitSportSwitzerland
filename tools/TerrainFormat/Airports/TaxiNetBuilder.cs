namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// The taxi graph from the mapped lines (#2580): runways, taxiways, taxilanes and stands' lead-ins laid down point by point,
/// joined where they share a point (OSM's way) or cross, the gaps closed by inferred links, the holding positions put on it,
/// then every plain point folded into its edge. Works in raw points and segments; <see cref="ToGraph"/> makes the result.
/// </summary>
internal sealed class TaxiNetBuilder
{
    /// <summary>What a segment was laid down as; its pieces keep it when it is split.</summary>
    public sealed record Kind(TaxiEdgeKind Edge, string Ref, double Width, AircraftCode Code, bool WidthInferred, bool OneWay, Provenance Provenance);

    private sealed class Seg
    {
        public int A, B;
        public required Kind Kind;
        public bool Dead;
    }

    private readonly List<SitePoint> _points = new();
    private readonly Dictionary<SitePoint, int> _index = new();
    private readonly List<Seg> _segs = new();
    private readonly List<List<int>> _at = new();   // a point's segments
    private readonly Dictionary<int, TaxiNode> _marks = new();

    public IReadOnlyList<SitePoint> Points => _points;

    public int Point(SitePoint p)
    {
        if (_index.TryGetValue(p, out int i)) return i;
        i = _points.Count;
        _points.Add(p);
        _at.Add(new());
        _index[p] = i;
        return i;
    }

    public void Mark(int point, TaxiNode node)
    {
        node.At = _points[point];
        _marks[point] = node;
    }

    public TaxiNode? MarkAt(int point) => _marks.GetValueOrDefault(point);

    public void Add(IReadOnlyList<SitePoint> line, Kind kind)
    {
        for (int i = 1; i < line.Count; i++) Add(Point(line[i - 1]), Point(line[i]), kind);
    }

    public void Add(int a, int b, Kind kind)
    {
        if (a == b || _at[a].Any(s => !_segs[s].Dead && Other(s, a) == b)) return;   // mapped twice
        _at[a].Add(_segs.Count);
        _at[b].Add(_segs.Count);
        _segs.Add(new Seg { A = a, B = b, Kind = kind });
    }

    private int Other(int seg, int point) => _segs[seg].A == point ? _segs[seg].B : _segs[seg].A;

    private IEnumerable<int> Around(int point) => _at[point].Where(s => !_segs[s].Dead);

    /// <summary>The point at <paramref name="at"/> on a segment, splitting it unless it is (nearly) one of its ends.</summary>
    private int Split(int seg, SitePoint at)
    {
        var s = _segs[seg];
        if (_points[s.A].DistanceTo(at) < 0.5) return s.A;
        if (_points[s.B].DistanceTo(at) < 0.5) return s.B;
        int p = Point(at);
        s.Dead = true;
        Add(s.A, p, s.Kind);
        Add(p, s.B, s.Kind);
        return p;
    }

    /// <summary>Joins lines that cross without sharing a point: anything over a runway, a lead-in over a taxiway.</summary>
    public void JoinCrossings()
    {
        for (int i = 0; i < _segs.Count; i++)
        {
            for (int j = 0; j < i && !_segs[i].Dead; j++)
            {
                if (_segs[j].Dead) continue;
                var (a, b) = (_segs[i], _segs[j]);
                if (a.A == b.A || a.A == b.B || a.B == b.A || a.B == b.B) continue;
                bool wanted = a.Kind.Edge != b.Kind.Edge || a.Kind.Edge == TaxiEdgeKind.Runway;
                if (!wanted || SiteGeometry.Intersect(_points[a.A], _points[a.B], _points[b.A], _points[b.B]) is not { } x) continue;
                // the second split meets the first one's point
                int p = Split(i, x.At);
                Split(j, _points[p]);
                if (_points[p] != x.At) JoinTo(p, j);
            }
        }
    }

    /// <summary>A split that landed on an existing end: that end joined to the other segment when it is not on it already.</summary>
    private void JoinTo(int p, int seg)
    {
        var s = _segs[seg];
        if (s.Dead || s.A == p || s.B == p) return;
        var (at, _) = SiteGeometry.Project(_points[p], _points[s.A], _points[s.B]);
        int q = Split(seg, at);
        if (q != p) Add(p, q, s.Kind);
    }

    /// <summary>The nearest point on the net to a place, among the segments a filter keeps; null when there is none within reach.</summary>
    public (int Seg, SitePoint At, double Distance)? Nearest(SitePoint p, double reach, Func<int, TaxiEdgeKind, bool>? keep = null)
    {
        (int, SitePoint, double)? best = null;
        double d0 = reach;
        for (int i = 0; i < _segs.Count; i++)
        {
            var s = _segs[i];
            if (s.Dead || keep != null && !keep(i, s.Kind.Edge)) continue;
            var (at, _) = SiteGeometry.Project(p, _points[s.A], _points[s.B]);
            double d = at.DistanceTo(p);
            if (d < d0) (d0, best) = (d, (i, at, d));
        }
        return best;
    }

    /// <summary>The point of the net nearest a place, split into it.</summary>
    public int? Attach(SitePoint p, double reach, Func<int, TaxiEdgeKind, bool>? keep = null) =>
        Nearest(p, reach, keep) is { } n ? Split(n.Seg, n.At) : null;

    public bool Has(SitePoint p) => _index.TryGetValue(p, out int i) && Around(i).Any();

    /// <summary>
    /// Ends that stop short: a taxiway's loose end within <paramref name="reach"/> of another line (or on a runway's pavement) is
    /// linked to it, unless the line leads there already.
    /// </summary>
    public int LinkLooseEnds(double reach, Func<SitePoint, double> runwayReach, Kind link)
    {
        int made = 0;
        int count = _points.Count;
        for (int p = 0; p < count; p++)
        {
            var mine = Around(p).ToList();
            if (mine.Count != 1 || _segs[mine[0]].Kind.Edge is TaxiEdgeKind.Runway or TaxiEdgeKind.LeadIn) continue;
            var own = Near(p, 4 * reach);
            double onRunway = runwayReach(_points[p]);
            var near = Nearest(_points[p], Math.Max(reach, onRunway), (i, k) => !own.Contains(i) && k != TaxiEdgeKind.LeadIn);
            if (near is not { } n || n.Distance > (_segs[n.Seg].Kind.Edge == TaxiEdgeKind.Runway ? Math.Max(onRunway, reach) : reach)) continue;
            Add(p, Split(n.Seg, n.At), link);
            made++;
        }
        return made;
    }

    /// <summary>Whether a point's lead-ins get to a taxiway or a runway.</summary>
    public bool ReachesTaxiway(int from)
    {
        var seen = new HashSet<int> { from };
        var stack = new Stack<int>(seen);
        while (stack.TryPop(out int p))
            foreach (int s in Around(p))
            {
                if (_segs[s].Kind.Edge != TaxiEdgeKind.LeadIn) return true;
                if (seen.Add(Other(s, p))) stack.Push(Other(s, p));
            }
        return false;
    }

    /// <summary>The segments within a walk of a point.</summary>
    private HashSet<int> Near(int from, double walk)
    {
        var dist = new Dictionary<int, double> { [from] = 0 };
        var segs = new HashSet<int>();
        var queue = new PriorityQueue<int, double>();
        queue.Enqueue(from, 0);
        while (queue.TryDequeue(out int p, out double d))
        {
            if (d > dist[p]) continue;
            foreach (int s in Around(p))
            {
                segs.Add(s);
                int q = Other(s, p);
                double e = d + _points[p].DistanceTo(_points[q]);
                if (e <= walk && (!dist.TryGetValue(q, out double old) || e < old)) { dist[q] = e; queue.Enqueue(q, e); }
            }
        }
        return segs;
    }

    /// <summary>
    /// Joins every part that is cut off to the largest one by the shortest link, a way round buildings first
    /// (<paramref name="blocked"/>): afterwards everything reaches everything.
    /// </summary>
    public int Connect(Func<SitePoint, SitePoint, bool> blocked, Kind link)
    {
        int made = 0;
        while (true)
        {
            var part = Parts(out int parts);
            if (parts <= 1) return made;
            // the main part is the one with the most points on it
            var sizes = new int[parts];
            foreach (int c in part) if (c >= 0) sizes[c]++;
            int main = Array.IndexOf(sizes, sizes.Max());
            (int P, int Seg, SitePoint At, double Cost)? best = null;
            for (int p = 0; p < _points.Count; p++)
            {
                if (part[p] < 0) continue;
                bool mine = part[p] == main;
                for (int s = 0; s < _segs.Count; s++)
                {
                    var seg = _segs[s];
                    if (seg.Dead || part[seg.A] == main == mine || seg.Kind.Edge == TaxiEdgeKind.LeadIn) continue;
                    var (at, _) = SiteGeometry.Project(_points[p], _points[seg.A], _points[seg.B]);
                    double d = at.DistanceTo(_points[p]);
                    if (best is { } b && d >= b.Cost) continue;
                    double cost = d + (d > 1 && blocked(_points[p], at) ? 5000 : 0);
                    if (best is not { } b2 || cost < b2.Cost) best = (p, s, at, cost);
                }
            }
            if (best is not { } x) return made;   // only lead-ins left apart: nothing to join to
            Add(x.P, Split(x.Seg, x.At), link);
            made++;
        }
    }

    private int[] Parts(out int count)
    {
        var part = new int[_points.Count];
        Array.Fill(part, -1);
        count = 0;
        var stack = new Stack<int>();
        for (int i = 0; i < part.Length; i++)
        {
            if (part[i] >= 0 || !Around(i).Any()) continue;
            stack.Push(i);
            part[i] = count;
            while (stack.TryPop(out int p))
                foreach (int s in Around(p))
                {
                    int q = Other(s, p);
                    if (part[q] < 0) { part[q] = count; stack.Push(q); }
                }
            count++;
        }
        return part;
    }

    /// <summary>
    /// Every way off a runway gets a holding position (#2580): the mapped one met on the way out, else one put at the ICAO
    /// distance from the centreline. Mapped ones met are tied to the runway. Returns the number inferred.
    /// </summary>
    public int PlaceHolds(SiteRunway runway, double distance)
    {
        double search = Math.Max(distance * 1.7, distance + 60);
        double Off(SitePoint p) => SiteGeometry.Project(p, runway.A.At, runway.B.At).At.DistanceTo(p);
        int made = 0;
        var on = Enumerable.Range(0, _points.Count).Where(p => Around(p).Any(s => _segs[s].Kind is { Edge: TaxiEdgeKind.Runway } k && k.Ref == runway.Id)).ToHashSet();
        foreach (int root in on.OrderBy(p => p))
        {
            var seen = new HashSet<int>(on);
            foreach (int s in Around(root).ToList())
                if (_segs[s].Kind.Edge != TaxiEdgeKind.Runway) Walk(root, s, seen);
        }
        return made;

        // whether every way out along this segment is guarded by a mapped position; if not, one is put at the distance
        void Walk(int from, int seg, HashSet<int> seen)
        {
            if (Guarded(from, seg, new HashSet<int>(seen))) return;
            Put(from, seg, seen);
        }

        // a mapped hold before the search distance on every branch (branches that end or come back need none)
        bool Guarded(int from, int seg, HashSet<int> seen)
        {
            int to = Other(seg, from);
            if (Tie(to)) return true;
            if (!seen.Add(to) || On(to)) return true;
            if (Off(_points[to]) > search) return false;
            bool all = true;
            foreach (int s in Around(to).Where(s => s != seg && _segs[s].Kind.Edge != TaxiEdgeKind.Runway).ToList()) all &= Guarded(to, s, seen);
            return all;
        }

        void Put(int from, int seg, HashSet<int> seen)
        {
            int to = Other(seg, from);
            if (Tie(to) || On(to)) return;
            double d0 = Off(_points[from]), d1 = Off(_points[to]);
            if (d0 < distance && d1 >= distance)
            {
                // where the way out crosses the distance
                double t = (distance - d0) / (d1 - d0);
                int p = Split(seg, _points[from] + (_points[to] - _points[from]) * t);
                if (!_marks.ContainsKey(p)) { Mark(p, new() { Kind = TaxiNodeKind.Hold, Runway = runway.Id, Provenance = Provenance.Inferred }); made++; }
                return;
            }
            if (!seen.Add(to) || d1 >= distance && d0 >= distance) return;
            foreach (int s in Around(to).Where(s => s != seg && _segs[s].Kind.Edge != TaxiEdgeKind.Runway).ToList())
                if (!Guarded(to, s, new HashSet<int>(seen))) Put(to, s, seen);
        }

        bool On(int p) => Around(p).Any(s => _segs[s].Kind.Edge == TaxiEdgeKind.Runway);

        bool Tie(int p)
        {
            if (MarkAt(p) is not { Kind: TaxiNodeKind.Hold or TaxiNodeKind.HoldIls } mark) return false;
            mark.Runway ??= runway.Id;
            return true;
        }
    }

    /// <summary>Points where a taxiway meets a runway.</summary>
    public void MarkRunwayPoints()
    {
        for (int p = 0; p < _points.Count; p++)
        {
            string? runway = null;
            foreach (int s in Around(p)) if (_segs[s].Kind is { Edge: TaxiEdgeKind.Runway } k) runway = k.Ref;
            if (runway != null && !_marks.ContainsKey(p)) Mark(p, new() { Kind = TaxiNodeKind.Runway, Runway = runway });
        }
    }

    /// <summary>The graph: marked points, ends, forks and changes of kind are nodes, the rest folds into the edges.</summary>
    public TaxiGraph ToGraph()
    {
        var graph = new TaxiGraph();
        var node = new Dictionary<int, int>();
        bool IsNode(int p)
        {
            var a = Around(p).ToList();
            if (a.Count != 2) return a.Count > 0;
            if (_marks.TryGetValue(p, out var m) && m.Kind != TaxiNodeKind.Runway) return true;
            return _segs[a[0]].Kind != _segs[a[1]].Kind;
        }
        int Node(int p)
        {
            if (node.TryGetValue(p, out int i)) return i;
            node[p] = i = graph.Nodes.Count;
            graph.Nodes.Add(_marks.GetValueOrDefault(p) ?? new TaxiNode { At = _points[p], Provenance = Around(p).All(s => _segs[s].Kind.Provenance == Provenance.Inferred) ? Provenance.Inferred : Provenance.Mapped });
            return i;
        }
        var done = new bool[_segs.Count];
        void Trace(int start, int seg)
        {
            var via = new List<SitePoint>();
            var kind = _segs[seg].Kind;
            int p = start, s = seg;
            while (true)
            {
                done[s] = true;
                p = Other(s, p);
                if (IsNode(p) || p == start) break;
                via.Add(_points[p]);
                s = Around(p).First(x => x != s);
            }
            bool forward = _segs[seg].A == start;
            var edge = new TaxiEdge
            {
                A = Node(forward ? start : p), B = Node(forward ? p : start), Via = forward ? via : via.AsEnumerable().Reverse().ToList(),
                Kind = kind.Edge, Ref = kind.Ref, Width = kind.Width, Code = kind.Code, WidthInferred = kind.WidthInferred, OneWay = kind.OneWay, Provenance = kind.Provenance,
            };
            graph.Edges.Add(edge);
        }
        for (int p = 0; p < _points.Count; p++)
            if (IsNode(p))
                foreach (int s in Around(p).ToList())
                    if (!done[s]) Trace(p, s);
        for (int s = 0; s < _segs.Count; s++)
            if (!_segs[s].Dead && !done[s]) Trace(_segs[s].A, s);   // a ring with no node on it
        return graph;
    }
}
