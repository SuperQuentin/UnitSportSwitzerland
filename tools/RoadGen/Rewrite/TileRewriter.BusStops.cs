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
    public readonly record struct BusStop(string Name, Vec2 At, Vec2 Dir, int Side, string Id = "", int DeparturesPerHour = 0);

    /// <summary>A stop takes the carriageway whose centre passes within this of its route point (m).</summary>
    private const double BusStopReach = 12;

    /// <summary>Its sign stands this far past the carriageway's edge (m): at the kerb's back, on the footway.</summary>
    private const double BusStopPastKerb = 0.6;

    /// <summary>The sign's plate top over its foot (m), as the tram stop's.</summary>
    public const float BusStopHeight = 2.6f;

    /// <summary>
    /// The stops of the region's lines (<c>transit_lines.json</c>, <see cref="TransitLineFile"/>) in LV95: each pattern's stops
    /// at their place on its route, the way the buses drive there. None without the file.
    /// </summary>
    public static List<BusStop> ReadBusStops(string path)
    {
        var stops = new List<BusStop>();
        if (!File.Exists(path)) return stops;
        // the trams stop at the tram stop signs RoadGen already stands by their tracks (#1057, #2070)
        foreach (var line in TransitLineFile.FromJson(File.ReadAllText(path)).Lines.Where(l => l.Mode == TransitMode.Bus))
            foreach (var pattern in line.Patterns)
                foreach (var stop in pattern.Stops)
                {
                    var (pos, fwd) = pattern.PointAt(stop.DistanceM);
                    var (e, n, _) = SwissGeodesy.FromEcef(pos);
                    var (e1, n1, _) = SwissGeodesy.FromEcef(new EcefPos(pos.X + fwd.X, pos.Y + fwd.Y, pos.Z + fwd.Z));
                    var dir = new Vec2(e1 - e, n1 - n);
                    if (dir.Length < 1e-6) continue;
                    stops.Add(new BusStop($"{line.Number} {stop.Name}", new Vec2(e, n), dir / dir.Length, stop.Side, stop.Id, stop.DeparturesPerHour));
                }
        return stops;
    }

    /// <summary>
    /// A bus stop sign (#2064, <see cref="PointPropType.BusStop"/>) at every stop: beside the nearest car carriageway running
    /// the buses' way (either way for a two-way street), <see cref="BusStopPastKerb"/> past its edge on the stop's side, at the
    /// point nearest the stop, facing the arriving buses. The game's buses stop with their front level with it.
    /// </summary>
    private static void EmitBusStops(List<BusStop> stops, RoadGenResult result, HashSet<TileId> block, Dictionary<TileId, List<RoadPointProp>> signs, LayoutWriteStats stats)
    {
        foreach (var stop in stops)
        {
            // a block places the stops in its own tiles (and their signs, which may stand a few metres over its edge)
            if (!block.Contains(Plane.TileAt(stop.At.X, stop.At.Y))) continue;
            double bestD = BusStopReach;
            (Vec2 Foot, Vec2 Dir, float Y)? best = null;
            foreach (var ribbon in result.Ribbons)
            {
                if (ribbon.Stations.Count < 2 || result.Network.Links[ribbon.LinkId].Tag is not Source s || !PriorityPlanner.IsCarRoad(s.Segment.Class)) continue;
                for (int i = 0; i + 1 < ribbon.Stations.Count; i++)
                {
                    var a = ribbon.Stations[i].Position;
                    var ab = ribbon.Stations[i + 1].Position - a;
                    double l2 = ab.LengthSquared;
                    if (l2 < 1e-9) continue;
                    var along = ab / Math.Sqrt(l2);
                    double cos = along.Dot(stop.Dir);
                    if (Math.Abs(cos) < 0.7) continue;
                    double t = Math.Clamp((stop.At - a).Dot(ab) / l2, 0, 1);
                    var q = a + ab * t;
                    double d = q.DistanceTo(stop.At);
                    if (d >= bestD) continue;
                    // the edge on the stop's side of the buses: the ribbon's right where it runs their way
                    bool right = (cos > 0) == (stop.Side > 0);
                    var edge = right ? ribbon.Right : ribbon.Left;
                    if (edge.Count != ribbon.Stations.Count) continue;
                    var kerb = edge[i] + (edge[i + 1] - edge[i]) * t;
                    var outward = kerb - q;
                    if (outward.Length < 1e-6) continue;
                    bestD = d;
                    best = (kerb + outward / outward.Length * BusStopPastKerb, stop.Dir, s.SampleHeight(q));
                }
            }
            if (best is not var (foot, dir, y)) { stats.BusStopsUnplaced++; continue; }
            var home = Plane.TileAt(foot.X, foot.Y);
            if (!block.Contains(home)) continue;
            // facing the arriving buses: its front the way they come from (a prop's heading: 0 faces -Z, north)
            var facing = Plane.DirectionToTile(home, foot, -dir);
            float heading = (float)Math.Atan2(-facing.X, facing.Y);
            Get(signs, home).Add(new RoadPointProp(PointPropType.BusStop, 0, PropFlags.Solid,
                (float)(foot.X - Plane.West(home)), y, (float)(Plane.North(home) - foot.Y), heading, BusStopHeight));
            stats.BusStops++;
        }
    }
}
