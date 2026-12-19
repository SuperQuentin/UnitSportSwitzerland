namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;

public static partial class TileRewriter
{
    // ---- bus stops (#2064) ---------------------------------------------------------------------

    /// <summary>
    /// A timetabled line's stop (#2064): where its buses' fronts stop (on the route, LV95 or the run's plane), the way they
    /// drive there (a unit vector), and the side of the road its platform is on (+1 right).
    /// </summary>
    /// <param name="Id">The GTFS stop place (<see cref="TransitStop.Id"/>).</param>
    /// <param name="DeparturesPerHour">How busy the place is (<see cref="TransitStop.DeparturesPerHour"/>).</param>
    /// <param name="Shelter">OSM's <c>shelter</c> on the platform: yes, no, or empty (#2071).</param>
    /// <param name="Bench">OSM's <c>bench</c> on the platform: yes, no, or empty (#2071).</param>
    public readonly record struct BusStop(string Name, Vec2 At, Vec2 Dir, int Side, string Id = "", int DeparturesPerHour = 0,
        string Shelter = "", string Bench = "");

    /// <summary>
    /// The stops of the region's lines (<c>transit_lines.json</c>, <see cref="TransitLineFile"/>) in LV95: each pattern's stops
    /// at their place on its route, the way the buses drive there. None without the file.
    /// </summary>
    public static List<BusStop> ReadBusStops(string path) => File.Exists(path) ? ParseBusStops(File.ReadAllText(path)) : [];

    /// <summary>The bus stops of a <c>transit_lines.json</c> text (<see cref="ReadBusStops"/>); none for an empty one.</summary>
    public static List<BusStop> ParseBusStops(string json)
    {
        var stops = new List<BusStop>();
        if (string.IsNullOrWhiteSpace(json)) return stops;
        // the trams stop at the tram stop signs RoadGen already stands by their tracks (#1057, #2070)
        foreach (var line in TransitLineFile.FromJson(json).Lines.Where(l => l.Mode == TransitMode.Bus))
            foreach (var pattern in line.Patterns)
                foreach (var stop in pattern.Stops)
                {
                    var (pos, fwd) = pattern.PointAt(stop.DistanceM);
                    var (e, n, _) = SwissGeodesy.FromEcef(pos);
                    var (e1, n1, _) = SwissGeodesy.FromEcef(new EcefPos(pos.X + fwd.X, pos.Y + fwd.Y, pos.Z + fwd.Z));
                    var dir = new Vec2(e1 - e, n1 - n);
                    if (dir.Length < 1e-6) continue;
                    stops.Add(new BusStop($"{line.Number} {stop.Name}", new Vec2(e, n), dir / dir.Length, stop.Side, stop.Id, stop.DeparturesPerHour,
                        stop.Shelter, stop.Bench));
                }
        return stops;
    }

    /// <summary>
    /// The routes of the region's trolleybus lines (#1107, <see cref="TransitLine.Trolleybus"/>) in LV95, each pattern's in driving
    /// order: which moves the overhead strings across a junction core (<see cref="Network.TrolleyJunctions"/>). Empty without the
    /// file or with no trolleybus line in it.
    /// </summary>
    public static List<Vec2[]> ReadTrolleyRoutes(string path)
    {
        var routes = new List<Vec2[]>();
        if (!File.Exists(path)) return routes;
        foreach (var line in TransitLineFile.FromJson(File.ReadAllText(path)).Lines.Where(l => l.Trolleybus))
            foreach (var pattern in line.Patterns)
            {
                var pts = new List<Vec2>(pattern.Route.Count);
                foreach (var p in pattern.Route)
                {
                    var (e, n, _) = SwissGeodesy.FromEcef(p.Pos);
                    pts.Add(new Vec2(e, n));
                }
                if (pts.Count >= 2) routes.Add([.. pts]);
            }
        return routes;
    }
}
