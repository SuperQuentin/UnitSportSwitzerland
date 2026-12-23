using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Airfield;

/// <summary>A holding position: where aircraft wait, and the way they look (toward the runway).</summary>
/// <param name="Runway">The runway it guards, null between taxiways.</param>
/// <param name="Taxiway">The taxiway's letter, empty when it has none.</param>
public sealed record HoldSpot(int Node, TaxiNodeKind Kind, SitePoint At, double Heading, double Width, SiteRunway? Runway, string Taxiway, Provenance Provenance);

/// <summary>
/// What an airfield's rules ask of the plan again and again: is this on a runway, a taxiway, an apron, in a building. The
/// taxiways are looked up in a grid, so an airport of a thousand of them is planned in a moment.
/// </summary>
public sealed class AirfieldGround
{
    public AirportSite Site { get; }
    /// <summary>Runways, the most important first (paved, then longest): its paint runs through where two cross.</summary>
    public IReadOnlyList<SiteRunway> Runways { get; }

    /// <summary>An edge's whole line, node to node.</summary>
    public IReadOnlyList<SitePoint[]> Lines { get; }

    /// <summary>The holding positions, in node order.</summary>
    public IReadOnlyList<HoldSpot> Holds { get; }

    /// <summary>Whether there is a paved runway: a grass airfield is not painted or lit.</summary>
    public bool Marked => Runways.Any(r => r.Surface == SiteSurface.Paved);

    private const double Cell = 64;
    private readonly Dictionary<(int, int), List<(int Edge, int Seg)>> _grid = new();
    private readonly List<(SiteArea Area, Box Box)> _aprons, _buildings;

    private readonly record struct Box(double X0, double Y0, double X1, double Y1)
    {
        public static Box Of(IReadOnlyList<SitePoint> ring) => new(ring.Min(p => p.X), ring.Min(p => p.Y), ring.Max(p => p.X), ring.Max(p => p.Y));
        public bool Has(SitePoint p, double grow) => p.X >= X0 - grow && p.X <= X1 + grow && p.Y >= Y0 - grow && p.Y <= Y1 + grow;
    }

    public AirfieldGround(AirportSite site)
    {
        Site = site;
        Runways = site.Runways.Where(r => r.Length > 50 && r.Width > 5)
            .OrderBy(r => r.Surface == SiteSurface.Paved ? 0 : 1).ThenByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal).ToList();
        var nodes = site.Taxi.Nodes;
        Lines = site.Taxi.Edges.Select(e => PathLine.Clean([nodes[e.A].At, .. e.Via, nodes[e.B].At])).ToList();
        for (int i = 0; i < Lines.Count; i++)
        {
            if (site.Taxi.Edges[i].Kind == TaxiEdgeKind.Runway) continue;
            double half = site.Taxi.Edges[i].Width / 2;
            for (int s = 1; s < Lines[i].Length; s++)
            {
                var (a, b) = (Lines[i][s - 1], Lines[i][s]);
                for (int x = At(Math.Min(a.X, b.X) - half); x <= At(Math.Max(a.X, b.X) + half); x++)
                    for (int y = At(Math.Min(a.Y, b.Y) - half); y <= At(Math.Max(a.Y, b.Y) + half); y++)
                    {
                        if (!_grid.TryGetValue((x, y), out var list)) _grid[(x, y)] = list = new();
                        list.Add((i, s));
                    }
            }
        }
        _aprons = site.Aprons.Where(a => a.Area.Outer.Count >= 3).Select(a => (a.Area, Box.Of(a.Area.Outer))).ToList();
        _buildings = site.Terminals.Select(t => t.Outline).Concat(site.Buildings.Select(b => b.Outline)).Where(o => o.Outer.Count >= 3).Select(o => (o, Box.Of(o.Outer))).ToList();
        Holds = FindHolds();
    }

    private List<HoldSpot> FindHolds()
    {
        var at = new Dictionary<int, List<int>>();
        for (int i = 0; i < Site.Taxi.Edges.Count; i++)
        {
            var e = Site.Taxi.Edges[i];
            if (e.Kind is TaxiEdgeKind.Runway or TaxiEdgeKind.LeadIn) continue;
            foreach (int n in (int[])[e.A, e.B]) { if (!at.TryGetValue(n, out var l)) at[n] = l = new(); l.Add(i); }
        }
        var holds = new List<HoldSpot>();
        for (int n = 0; n < Site.Taxi.Nodes.Count; n++)
        {
            var node = Site.Taxi.Nodes[n];
            if (node.Kind is not (TaxiNodeKind.Hold or TaxiNodeKind.HoldIls or TaxiNodeKind.HoldTaxi) || !at.TryGetValue(n, out var edges)) continue;
            var runway = Runways.FirstOrDefault(r => r.Id == node.Runway);
            if ((node.Kind != TaxiNodeKind.HoldTaxi && runway == null) || OnRunway(node.At)) continue;
            // the way toward the runway: along the edge that leads closest to it
            double heading = 0, best = double.MaxValue;
            foreach (int i in edges)
            {
                double h = HeadingFrom(i, n);
                double off = runway == null ? 0 : SiteGeometry.AngleBetween(h, node.At.HeadingTo(SiteGeometry.Project(node.At, runway.A.At, runway.B.At).At));
                if (off < best) (best, heading) = (off, h);
            }
            if (runway != null && best > 90) heading = SiteGeometry.Normalize(heading + 180);   // its line ends here, the runway is behind
            if (holds.Any(o => o.Kind == node.Kind && o.At.DistanceTo(node.At) < 8 && SiteGeometry.AngleBetween(o.Heading, heading) < 45)) continue;
            string reference = edges.Select(i => Site.Taxi.Edges[i].Ref).FirstOrDefault(SignText.IsTaxiway) ?? "";
            holds.Add(new(n, node.Kind, node.At, heading, edges.Max(i => Site.Taxi.Edges[i].Width), runway, reference, node.Provenance));
        }
        return holds;
    }

    /// <summary>The way an edge leaves one of its nodes, looked at a few metres out.</summary>
    public double HeadingFrom(int edge, int node)
    {
        var line = LineFrom(edge, node);
        return line[0].HeadingTo(PathLine.Walk(line, Math.Min(6, SiteGeometry.Length(line) / 2)).At);
    }

    /// <summary>An edge's line starting at one of its nodes.</summary>
    public IReadOnlyList<SitePoint> LineFrom(int edge, int node) =>
        Site.Taxi.Edges[edge].A == node ? Lines[edge] : Lines[edge].AsEnumerable().Reverse().ToArray();

    private static int At(double v) => (int)Math.Floor(v / Cell);

    /// <summary>Along and across a runway from its end A.</summary>
    public static (double Along, double Across) On(SiteRunway r, SitePoint p)
    {
        var u = (r.B.At - r.A.At) * (1 / r.Length);
        return (SiteGeometry.Dot(p - r.A.At, u), SiteGeometry.Cross(u, p - r.A.At));
    }

    public static bool InRunway(SiteRunway r, SitePoint p, double grow = 0)
    {
        var (along, across) = On(r, p);
        return along >= -grow && along <= r.Length + grow && Math.Abs(across) <= r.Width / 2 + grow;
    }

    public bool OnRunway(SitePoint p, double grow = 0)
    {
        foreach (var r in Runways) if (InRunway(r, p, grow)) return true;
        return false;
    }

    public bool OnApron(SitePoint p)
    {
        foreach (var (area, box) in _aprons) if (box.Has(p, 0) && SiteGeometry.Contains(area, p)) return true;
        return false;
    }

    public bool InBuilding(SitePoint p, double grow = 0)
    {
        foreach (var (area, box) in _buildings)
            if (box.Has(p, grow) && (SiteGeometry.Contains(area, p) || (grow > 0 && SiteGeometry.NearestOnRing(area.Outer, p).Distance < grow))) return true;
        return false;
    }

    /// <summary>Whether a taxiway other than <paramref name="but"/> has pavement here, <paramref name="grow"/> metres wider (or narrower) than it is.</summary>
    public bool OnTaxiway(SitePoint p, int but = -1, double grow = 0)
    {
        if (!_grid.TryGetValue((At(p.X), At(p.Y)), out var list)) return false;
        foreach (var (e, s) in list)
        {
            if (e == but) continue;
            double half = Site.Taxi.Edges[e].Width / 2 + grow;
            if (half > 0 && SiteGeometry.Project(p, Lines[e][s - 1], Lines[e][s]).At.DistanceTo(p) < half) return true;
        }
        return false;
    }

    /// <summary>Whether another taxi line runs within a few metres of here and about the same way: a turn that is mapped needs none drawn.</summary>
    public bool LineBeside(SitePoint p, double heading, double within, int but1, int but2)
    {
        if (!_grid.TryGetValue((At(p.X), At(p.Y)), out var list)) return false;
        foreach (var (e, s) in list)
        {
            if (e == but1 || e == but2) continue;
            if (SiteGeometry.Project(p, Lines[e][s - 1], Lines[e][s]).At.DistanceTo(p) > within) continue;
            double turn = SiteGeometry.AngleBetween(Lines[e][s - 1].HeadingTo(Lines[e][s]), heading);
            if (Math.Min(turn, 180 - turn) < 25) return true;
        }
        return false;
    }

    /// <summary>On anything an aircraft rolls on.</summary>
    public bool Paved(SitePoint p, double grow = 0) => OnRunway(p, grow) || OnTaxiway(p, -1, grow) || OnApron(p);
}
