namespace UnitSport.Terrain.Format.Airports;

/// <summary>Ways through a <see cref="TaxiGraph"/> (#2580).</summary>
public sealed class TaxiRoutes
{
    /// <summary>What crossing another stand, or rolling along a runway, costs more than its length, m: only when there is no other way.</summary>
    private const double ThroughStand = 5000, AlongRunway = 3;

    private readonly TaxiGraph _graph;
    private readonly List<(int Edge, int To, double Cost)>[] _out;

    public TaxiRoutes(TaxiGraph graph)
    {
        _graph = graph;
        _out = new List<(int, int, double)>[graph.Nodes.Count];
        for (int i = 0; i < _out.Length; i++) _out[i] = new();
        for (int i = 0; i < graph.Edges.Count; i++)
        {
            var e = graph.Edges[i];
            double cost = LengthOf(e) * (e.Kind == TaxiEdgeKind.Runway ? AlongRunway : 1);
            _out[e.A].Add((i, e.B, cost));
            if (!e.OneWay) _out[e.B].Add((i, e.A, cost));
        }
    }

    public double LengthOf(TaxiEdge e)
    {
        double sum = 0;
        var p = _graph.Nodes[e.A].At;
        foreach (var q in e.Via) { sum += p.DistanceTo(q); p = q; }
        return sum + p.DistanceTo(_graph.Nodes[e.B].At);
    }

    /// <summary>The cheapest way from a node to the first node a test accepts, as the nodes passed; null when there is none.</summary>
    public List<int>? Find(int from, Func<TaxiNode, bool> goal)
    {
        var cost = new double[_out.Length];
        Array.Fill(cost, double.PositiveInfinity);
        var back = new int[_out.Length];
        Array.Fill(back, -1);
        cost[from] = 0;
        var queue = new PriorityQueue<int, double>();
        queue.Enqueue(from, 0);
        while (queue.TryDequeue(out int n, out double c))
        {
            if (c > cost[n]) continue;
            if (goal(_graph.Nodes[n]))
            {
                var path = new List<int>();
                for (int k = n; k >= 0; k = back[k]) path.Add(k);
                path.Reverse();
                return path;
            }
            double leave = n != from && _graph.Nodes[n].Kind == TaxiNodeKind.Stand ? ThroughStand : 0;
            foreach (var (_, to, w) in _out[n])
                if (c + leave + w < cost[to])
                {
                    cost[to] = c + leave + w;
                    back[to] = n;
                    queue.Enqueue(to, cost[to]);
                }
        }
        return null;
    }

    /// <summary>The way from a stand onto a runway; null when the graph has none.</summary>
    public List<int>? ToRunway(SiteStand stand, string runwayId) =>
        stand.Node < 0 ? null : Find(stand.Node, n => n.Kind == TaxiNodeKind.Runway && n.Runway == runwayId);
}
