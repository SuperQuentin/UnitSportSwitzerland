namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// No building site beside the ground aircraft use (#3033). The game lays a fenced yard round every building under construction, up to
/// <see cref="Yard"/> from it, worked out by each peer from the leaf's bytes alone: it knows roads and buildings, not stands. So where
/// the airport's network is made, such a building is stored as a finished one when its yard could reach a stand or a taxiway.
/// </summary>
public static class AirsideYards
{
    /// <summary>How far a building's yard reaches from its walls at most, m (the game's <c>SiteObstacles</c> looks as far).</summary>
    public const double Yard = 30;

    /// <summary>Whether a yard round a building could reach where aircraft stand or roll.</summary>
    /// <param name="plan">The building's corners seen from above, three to a triangle.</param>
    public static bool Reaches(AirportSite site, IReadOnlyList<SitePoint> plan)
    {
        foreach (var s in site.Stands)
        {
            // an aircraft of its size, nose to tail behind the stop: about as long as wide
            double half = StandRules.Of(s.Size).Span / 2, h = s.Heading * Math.PI / 180;
            if (Near(plan, s.At, s.At - new SitePoint(Math.Sin(h), Math.Cos(h)) * (half * 2), half + Yard)) return true;
        }
        foreach (var e in site.Taxi.Edges)
        {
            double half = StandRules.Of(e.Code).Span / 2;
            var from = site.Taxi.Nodes[e.A].At;
            foreach (var to in e.Via.Append(site.Taxi.Nodes[e.B].At))
            {
                if (Near(plan, from, to, half + Yard)) return true;
                from = to;
            }
        }
        return false;
    }

    /// <summary>Whether a triangle's edge comes this near a line.</summary>
    private static bool Near(IReadOnlyList<SitePoint> plan, SitePoint a, SitePoint b, double reach)
    {
        for (int t = 0; t + 2 < plan.Count; t += 3)
            for (int k = 0; k < 3; k++)
            {
                var (p, q) = (plan[t + k], plan[t + (k + 1) % 3]);
                if (Math.Max(p.X, q.X) < Math.Min(a.X, b.X) - reach || Math.Min(p.X, q.X) > Math.Max(a.X, b.X) + reach
                    || Math.Max(p.Y, q.Y) < Math.Min(a.Y, b.Y) - reach || Math.Min(p.Y, q.Y) > Math.Max(a.Y, b.Y) + reach) continue;
                if (SiteGeometry.Intersect(p, q, a, b) != null || Off(p, a, b) < reach || Off(q, a, b) < reach || Off(a, p, q) < reach || Off(b, p, q) < reach) return true;
            }
        return false;
    }

    private static double Off(SitePoint p, SitePoint a, SitePoint b)
    {
        var d = p - SiteGeometry.Project(p, a, b).At;
        return Math.Sqrt(d.X * d.X + d.Y * d.Y);
    }

    /// <summary>
    /// Stores the buildings under construction whose yard reaches aircraft as finished, in a region's leaves; how many there were.
    /// Leaves without one keep their bytes. A second run finds none.
    /// </summary>
    public static int Finish(string region, AirportSite site)
    {
        int finished = 0;
        foreach (var path in Directory.GetFiles(region, "*.cubl"))
        {
            var changed = new Dictionary<CubeKey, List<LeafSection>>();
            CubeKey? bundle = null;
            foreach (var (key, bytes) in CubeBundle.ReadAllEntries(path))
            {
                if (CubeLeafCodec.ReadSection(bytes, LeafKind.Buildings) is not { } section) continue;
                var middle = Ellipsoid.Wgs84.ToGeodetic(key.Anchor.ToEcef(0, 0, 0));
                var c = site.FromGeo(middle.LatDeg, middle.LonDeg);
                if (Math.Abs(c.X) > Far || Math.Abs(c.Y) > Far) continue;
                var tile = LeafBuildings.Decode(section);
                List<Building>? list = null;
                for (int i = 0; i < tile.Buildings.Count; i++)
                {
                    var b = tile.Buildings[i];
                    if (b.Kind != BuildingKind.UnderConstruction || !Reaches(site, Plan(key, b, site))) continue;
                    (list ??= [.. tile.Buildings])[i] = new Building
                    {
                        Kind = BuildingKind.Other, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles, Shaft = b.Shaft, Dwellings = b.Dwellings,
                    };
                    finished++;
                }
                if (list == null) continue;
                tile.Buildings.Clear();
                tile.Buildings.AddRange(list);
                changed[key] = [LeafBuildings.Encode(tile)];
                bundle = BundleOf(path, key);
            }
            if (bundle is { } at) CubeBundle.UpdateLeaves(path, at, changed, [LeafKind.Buildings], changed.Keys.ToHashSet());
        }
        return finished;
    }

    /// <summary>Leaves farther from the airport's reference point than this hold none of it, m.</summary>
    private const double Far = 8000;

    private static List<SitePoint> Plan(CubeKey leaf, Building b, AirportSite site)
    {
        var plan = new List<SitePoint>(b.Triangles.Length / 3);
        for (int i = 0; i + 2 < b.Triangles.Length; i += 3)
        {
            var g = Ellipsoid.Wgs84.ToGeodetic(leaf.Anchor.ToEcef(b.Triangles[i], b.Triangles[i + 1], b.Triangles[i + 2]));
            plan.Add(site.FromGeo(g.LatDeg, g.LonDeg));
        }
        return plan;
    }

    /// <summary>The bundle a file is, from its name: the ancestor of a leaf of it.</summary>
    private static CubeKey BundleOf(string path, CubeKey leaf)
    {
        for (var k = leaf; ; k = k.Parent)
            if (CubeBundle.LeafFileName(k) == Path.GetFileName(path)) return k;
            else if (k.Level == 0) throw new InvalidDataException($"{path} is not named after the bundle of {leaf}");
    }
}
