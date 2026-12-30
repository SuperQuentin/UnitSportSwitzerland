using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The built surfaces in front of a terminal, in its frame (<see cref="Terminal.TerminalPlace.Frame"/>): how high a street, its
/// sidewalk or a car park lies where something is painted on it. Open ground is not here: that is the terrain's to say.
/// </summary>
public sealed class LandsideHeights
{
    private const float Cell = 20;
    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, int Rank);
    private readonly Dictionary<(int, int), List<Face>> _cells = [];

    /// <summary>A flat piece; of two over one another the one of the higher rank counts.</summary>
    public void Add(Vector3 a, Vector3 b, Vector3 c, int rank)
    {
        var f = new Face(a, b, c, rank);
        int x0 = Of(Math.Min(a.X, Math.Min(b.X, c.X))), x1 = Of(Math.Max(a.X, Math.Max(b.X, c.X)));
        int z0 = Of(Math.Min(a.Z, Math.Min(b.Z, c.Z))), z1 = Of(Math.Max(a.Z, Math.Max(b.Z, c.Z)));
        for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!_cells.TryGetValue((x, z), out var list)) _cells[(x, z)] = list = [];
                list.Add(f);
            }
    }

    /// <summary>A band along a line, some metres to its right (negative: left).</summary>
    public void Band(IReadOnlyList<Vector3> line, float from, float to, float up, int rank)
    {
        for (int i = 1; i < line.Count; i++)
        {
            var d = line[i] - line[i - 1];
            var flat = new Vector3(d.X, 0, d.Z);
            if (flat.LengthSquared() < 1e-6f) continue;
            flat = flat.Normalized();
            // (a little past each end: the joints of a bend)
            var (right, a, b) = (new Vector3(-flat.Z, 0, flat.X), line[i - 1] - flat * 0.4f + Vector3.Up * up, line[i] + flat * 0.4f + Vector3.Up * up);
            Add(a + right * from, a + right * to, b + right * to, rank);
            Add(a + right * from, b + right * to, b + right * from, rank);
        }
    }

    private static int Of(float v) => (int)MathF.Floor(v / Cell);

    /// <summary>The surface's height at a point, NaN on open ground.</summary>
    public float At(Vector2 p)
    {
        var (best, y) = (int.MinValue, float.NaN);
        if (!_cells.TryGetValue((Of(p.X), Of(p.Y)), out var list)) return y;
        foreach (var f in list)
        {
            if (f.Rank < best) continue;
            float det = (f.B.Z - f.C.Z) * (f.A.X - f.C.X) + (f.C.X - f.B.X) * (f.A.Z - f.C.Z);
            if (MathF.Abs(det) < 1e-5f) continue;
            float u = ((f.B.Z - f.C.Z) * (p.X - f.C.X) + (f.C.X - f.B.X) * (p.Y - f.C.Z)) / det;
            float v = ((f.C.Z - f.A.Z) * (p.X - f.C.X) + (f.A.X - f.C.X) * (p.Y - f.C.Z)) / det;
            if (u < -0.001f || v < -0.001f || u + v > 1.001f) continue;
            float h = u * f.A.Y + v * f.B.Y + (1 - u - v) * f.C.Y;
            if (f.Rank == best && h <= y) continue;
            (best, y) = (f.Rank, h);
        }
        return y;
    }
}

/// <summary>What the world's leaves hold in front of a terminal, as <see cref="LandsidePlan"/> takes it. For a worker thread.</summary>
public static class LandsideReader
{
    /// <summary>The leaves are found by a sample this often, metres (a level-14 leaf is ~610 m a side).</summary>
    private const double Step = 200;
    /// <summary>A bridge or underpass no wider than this has one lane, which walkers share, metres.</summary>
    private const float SharedLane = 4;

    /// <summary>The roads of the leaves within some metres of a point, for the road signs: with their junctions, and where signs and poles stand.</summary>
    /// <param name="roadsOf">A leaf's roads alone (<see cref="EarthLeaves.RoadsOf"/>): with all else a leaf holds, London's took minutes.</param>
    public static AccessNetwork ReadRoads(AirportSite site, SitePoint round, double radius, Func<CubeKey, RoadTile?> roadsOf, HashSet<CubeKey> read, Func<CubeKey, (CubeTile? Heights, IReadOnlyList<TreeInstance>? Trees)>? woodsOf = null)
    {
        var net = new AccessNetwork([], [], [], []);
        var roads = net.Roads;
        int n = (int)Math.Ceiling(radius / Step);
        for (int j = -n; j <= n; j++)
            for (int i = -n; i <= n; i++)
            {
                if (i * i + j * j > n * n) continue;
                var g = site.ToGeo(round + new SitePoint(i * Step, j * Step));
                ReadLeaf(site, LeafFrames.LeafAt(g.Lat, g.Lon), roadsOf, read, net);
            }
        ReadGround(site, net, woodsOf);
        return net;
    }

    /// <summary>
    /// The leaves the large roads run on into, out to some metres from a point: a motorway is found by the road that leads to it. All
    /// leaves out there would be hundreds.
    /// </summary>
    public static AccessNetwork Follow(AirportSite site, SitePoint round, double radius, Func<CubeKey, RoadTile?> roadsOf, HashSet<CubeKey> read, IReadOnlyList<AccessRoad> known, Func<CubeKey, (CubeTile? Heights, IReadOnlyList<TreeInstance>? Trees)>? woodsOf = null)
    {
        var net = new AccessNetwork([], [], [], []);
        var roads = net.Roads;
        var ends = new Queue<SitePoint>(known.Where(r => AccessRoutes.Large(r.Class)).SelectMany(Past));
        while (ends.TryDequeue(out var end))
        {
            if (end.DistanceTo(round) > radius) continue;
            var g = site.ToGeo(end);
            int had = roads.Count;
            ReadLeaf(site, LeafFrames.LeafAt(g.Lat, g.Lon), roadsOf, read, net);
            for (int i = had; i < roads.Count; i++)
                if (AccessRoutes.Large(roads[i].Class)) foreach (var p in Past(roads[i])) ends.Enqueue(p);
        }
        ReadGround(site, net, woodsOf);
        return net;

        // a little past either end
        static IEnumerable<SitePoint> Past(AccessRoad r) => [r.Line[0] + SitePoint.Dir(r.Line[1].HeadingTo(r.Line[0])) * 30, r.Line[^1] + SitePoint.Dir(r.Line[^2].HeadingTo(r.Line[^1])) * 30];
    }

    /// <summary>
    /// The ground and the trees beside the large roads, each cell from the leaf it lies in, which is often not the road's (#3386). Read here, with the
    /// roads: whoever plans on a thread of the terminals' own must never wait for a leaf.
    /// </summary>
    private static void ReadGround(AirportSite site, AccessNetwork net, Func<CubeKey, (CubeTile? Heights, IReadOnlyList<TreeInstance>? Trees)>? woodsOf)
    {
        if (woodsOf == null) return;
        var plane = site.Frame();
        var cells = net.Roads.Where(AccessSight.Matters).SelectMany(AccessSight.Along).ToHashSet();
        foreach (var part in cells.GroupBy(c => { var g = site.ToGeo(new SitePoint(c.X * AccessSight.Cell, c.Y * AccessSight.Cell)); return LeafFrames.LeafAt(g.Lat, g.Lon); }))
        {
            var (heights, trees) = woodsOf(part.Key);
            var anchor = part.Key.Anchor;
            foreach (var tree in trees ?? [])
            {
                var (e, foot, south) = plane.ToLocal(anchor.ToEcef(tree.X, tree.Y, tree.Z));
                var at = new SitePoint(Math.Round(e, 1), Math.Round(-south, 1));
                if (cells.Contains(((int)Math.Round(at.X / AccessSight.Cell), (int)Math.Round(at.Y / AccessSight.Cell)))) net.Sight.Add(new(at, Math.Round(foot, 1), Math.Round(tree.Height, 1), tree.Kind));
            }
            if (heights is not { } t) continue;
            var leaf = new LeafSurface(CubeGeometry.Vertices(t.Key, t.Bits, t.Heights), t.Side);
            foreach (var c in part)
            {
                var (x, _, z) = anchor.ToLocal(plane.ToEcef(c.X * AccessSight.Cell, 0, -c.Y * AccessSight.Cell));
                float up = leaf.At((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));
                if (!float.IsNaN(up)) net.Sight.Cells[c] = (float)plane.ToLocal(anchor.ToEcef(x, up, z)).Item2;
            }
        }
    }

    private static void ReadLeaf(AirportSite site, CubeKey key, Func<CubeKey, RoadTile?> roadsOf, HashSet<CubeKey> read, AccessNetwork net)
    {
        var (roads, junctions, posts, paving) = net;
        if (!read.Add(key)) return;
        var plane = site.Frame();
        if (roadsOf(key) is not { } tile) return;
        var anchor = key.Anchor;
        SitePoint P(double x, double y, double z) { var (e, _, s) = plane.ToLocal(anchor.ToEcef(x, y, z)); return new(Math.Round(e, 2), Math.Round(-s, 2)); }
        foreach (var s in tile.Segments)
        {
            if (s.Class > RoadClass.Square || s.Class is RoadClass.Track or RoadClass.Path || (s.Attributes.Flags & RoadAttrFlags.BusOnly) != 0) continue;
            var line = Enumerable.Range(0, s.PointCount).Select(k => P(s.Points[3 * k], s.Points[3 * k + 1], s.Points[3 * k + 2])).ToList();
            var a = s.Attributes;
            roads.Add(new AccessRoad(line, s.Class, s.Width, a.OneWay, a.Layer, (s.Flags & RoadFlags.Restricted) != 0, a.Left.Reach, a.Right.Reach, (s.Flags & RoadFlags.Tunnel) != 0, (s.Flags & RoadFlags.Bridge) != 0));
        }
        foreach (var t in tile.Transitions)
            if (Drawn(t.Segment)) Beyond(t.Segment, t.Stations, t.CarriagewayAt);
        foreach (var s in tile.Segments)
            if (Drawn(s) && (s.Attributes.Flags & RoadAttrFlags.InTransition) == 0 && s.Attributes is var a && (a.Left.ShiftStartCm | a.Left.ShiftEndCm | a.Right.ShiftStartCm | a.Right.ShiftEndCm) != 0)
                Beyond(s, [], at => (-s.Width / 2 - a.Left.ShiftAt(at / LengthOf(s)), s.Width / 2 + a.Right.ShiftAt(at / LengthOf(s))));
        foreach (var c in tile.Junctions)
        {
            if (c.VertexCount == 0) continue;
            var ring = Enumerable.Range(0, c.VertexCount).Select(k => P(c.Vertices[3 * k], c.Vertices[3 * k + 1], c.Vertices[3 * k + 2])).ToList();
            var middle = new SitePoint(ring.Average(p => p.X), ring.Average(p => p.Y));
            var faces = new List<SitePoint[]>(c.Indices.Length / 3);
            for (int k = 0; k + 2 < c.Indices.Length; k += 3) faces.Add([ring[c.Indices[k]], ring[c.Indices[k + 1]], ring[c.Indices[k + 2]]]);
            junctions.Add(new AccessJunction(middle, ring.Max(p => p.DistanceTo(middle)), c.Layer, faces));
        }
        foreach (var p in tile.PointProps) posts.Add(P(p.X, p.Y, p.Z));
        foreach (var m in tile.MotorwaySigns) posts.Add(P(m.X, m.Y, m.Z));

        // a turn lane's own surface beside its road
        foreach (var a in tile.AreaProps.Where(a => a.Type == AreaPropType.Pavement))
            for (int k = 0; k + 2 < a.Indices.Length; k += 3)
                paving.Add(new(0, [.. new[] { a.Indices[k], a.Indices[k + 1], a.Indices[k + 2] }.Select(i => P(a.Vertices[3 * i], a.Vertices[3 * i + 1], a.Vertices[3 * i + 2]))]));
        // railings and walls, by their tops
        foreach (var l in tile.LinearProps)
            for (int k = 0; k + 1 < l.PointCount; k++)
            {
                var (a, b) = (Top(k), Top(k + 1));
                net.Sight.Screens.Add(new(a.At, b.At, a.Up, b.Up));
                (SitePoint At, double Up) Top(int i)
                {
                    var (e, up, s) = plane.ToLocal(anchor.ToEcef(l.Points[4 * i], l.Points[4 * i + 1] + l.Points[4 * i + 3], l.Points[4 * i + 2]));
                    return (new(Math.Round(e, 2), Math.Round(-s, 2)), up);
                }
            }

        static bool Drawn(RoadSegment s) => s.Class is not (RoadClass.Track or RoadClass.Path) && s.Class <= RoadClass.Square && s.PointCount > 1;
        static double LengthOf(RoadSegment s)
        {
            double len = 0;
            for (int k = 1; k < s.PointCount; k++) len += Math.Sqrt(Math.Pow(s.Points[3 * k] - s.Points[3 * k - 3], 2) + Math.Pow(s.Points[3 * k + 2] - s.Points[3 * k - 1], 2));
            return Math.Max(len, 0.01);
        }
        // the lanes outside a road's plain width, from station to station (#3386)
        void Beyond(RoadSegment s, float[] stations, Func<double, (float Left, float Right)> edges)
        {
            const double step = 10, least = 0.1;
            var line = Enumerable.Range(0, s.PointCount).Select(k => P(s.Points[3 * k], s.Points[3 * k + 1], s.Points[3 * k + 2])).ToList();
            double length = LengthOf(s), half = s.Width / 2;
            var at = stations.Select(x => (double)x).Concat(Enumerable.Range(0, (int)(length / step) + 1).Select(k => k * step)).Append(length).Where(x => x <= length).Distinct().Order().ToList();
            SitePoint Beside(double x, double off) { var (p, heading) = AccessWalks.Along(line, x); return p + SitePoint.Dir(heading + 90) * off; }
            for (int k = 1; k < at.Count; k++)
            {
                var (a, b) = (edges(at[k - 1]), edges(at[k]));
                if (Math.Max(a.Right, b.Right) > half + least) paving.Add(new(s.Attributes.Layer, [Beside(at[k - 1], 0), Beside(at[k], 0), Beside(at[k], b.Right), Beside(at[k - 1], a.Right)]));
                if (Math.Min(a.Left, b.Left) < -half - least) paving.Add(new(s.Attributes.Layer, [Beside(at[k - 1], a.Left), Beside(at[k], b.Left), Beside(at[k], 0), Beside(at[k - 1], 0)]));
            }
        }
    }

    /// <summary>
    /// All that collides on a leaf but its ground, its buildings' shells, as <see cref="LeafCollision.Prepare"/>
    /// puts it together, in the stand-in tile's frame.
    /// </summary>
    private static List<Vector3> Solid(LeafStand stand)
    {
        var faces = new List<Vector3>([.. stand.ExtraFaces, .. stand.SiteFaces]);
        if (stand.Roads is { } roads)
        {
            // a bridge's end is near the ground: its parapet and the open edge of its slab stop who comes past (#2999)
            faces.AddRange(RoadMeshBuilder.BuildBridgeCollisionFaces(roads));
            faces.AddRange([.. RoadWallBuilder.BuildCollisionFaces(roads), .. RailingBuilder.BuildCollisionFaces(roads), .. IslandBuilder.BuildCollisionFaces(roads), .. RoadSignBuilder.BuildCollisionFaces(roads),
                .. CatenaryBuilder.BuildCollisionFaces(roads), .. ParkingBuilder.BuildCollisionFaces(roads), .. StopBuilder.BuildCollisionFaces(roads),
                .. SignalBuilder.BuildCollisionFaces(roads), .. RoadStreetBuilder.BuildCollisionFaces(roads)]);
        }
        return faces;
    }

    public static async Task<(LandsideData Data, LandsideHeights Heights, List<SitePoint> StopPoles)> ReadAsync(Terminal.TerminalPlace place, IChunkSource source)
    {
        var (site, data, heights, poles) = (place.Site, new LandsideData(), new LandsideHeights(), new List<SitePoint>());
        var around = LandsidePlan.PlacesOf(site, place.Terminal).Select(p => p.At).Concat(place.Terminal.Outline.Outer).ToList();
        double x0 = around.Min(p => p.X) - 80, x1 = around.Max(p => p.X) + 80, y0 = around.Min(p => p.Y) - 80, y1 = around.Max(p => p.Y) + 80;
        var leaves = new List<CubeKey>();
        int nx = (int)Math.Ceiling((x1 - x0) / Step), ny = (int)Math.Ceiling((y1 - y0) / Step);
        for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++)
            {
                var g = site.ToGeo(new(x0 + (x1 - x0) * i / nx, y0 + (y1 - y0) * j / ny));
                var key = LeafFrames.LeafAt(g.Lat, g.Lon);
                if (!leaves.Contains(key)) leaves.Add(key);
            }
        var plane = site.Frame();
        foreach (var key in leaves)
        {
            var id = LeafStandIn.Id(key);
            var roads = await source.LoadRoadsAsync(id);
            var buildings = await source.LoadBuildingsAsync(id);
            var trees = await source.LoadTreesAsync(id);
            // (to the centimetre: the projection's last bits are the platform's)
            SitePoint P(EcefPos e) { var (x, _, z) = plane.ToLocal(e); return new(Math.Round(x, 2), Math.Round(-z, 2)); }
            EcefPos E(double x, double y, double z) => GlobalPos.OfTile(id, x, y, z).Ecef;
            Vector3 L(EcefPos e) { var (x, y, z) = place.Frame.ToLocal(e); return new((float)x, (float)y, (float)z); }
            bool Near(SitePoint p) => p.X > x0 - 60 && p.X < x1 + 60 && p.Y > y0 - 60 && p.Y < y1 + 60;

            if (roads != null)
            {
                foreach (var s in roads.Segments) Road(s);
                // (the grid as the leaf's stand has it: what a bridge's end lies on)
                if (source is StandInChunkSource leaf && await leaf.StandAsync(id) is { } under)
                    foreach (var s in roads.Segments) Deck(s, (x, z) => { var (e, n) = under.Id.Global(x, z); return under.Grid.SampleMeshHeight(e, n); });
                foreach (var j in roads.Junctions)
                    if (j.Layer == 0) Surface(j.Vertices, j.Indices, 0, 2, AccessSurface.Carriageway);
                foreach (var a in roads.AreaProps)
                    switch (a.Type)
                    {
                        case AreaPropType.ParkingPad: Surface(a.Vertices, a.Indices, a.Height, 1, AccessSurface.Parking); break;
                        case AreaPropType.Pavement: Surface(a.Vertices, a.Indices, a.Height, 2, AccessSurface.Carriageway); break;
                        case AreaPropType.Sidewalk: Surface(a.Vertices, a.Indices, a.Height, 3, AccessSurface.Sidewalk); break;
                        case AreaPropType.ParkingIsland: Surface(a.Vertices, a.Indices, a.Height, 3, AccessSurface.Blocked); break;
                    }
                foreach (var b in roads.Parking)
                {
                    // (a street's bays are on its carriageway)
                    if ((b.Flags & ParkingBayFlags.Kerbside) != 0) continue;
                    double dx = -Math.Sin(b.Heading) * b.Depth / 2, dz = -Math.Cos(b.Heading) * b.Depth / 2;
                    if (P(E(b.X - dx, b.Y, b.Z - dz)) is var tail && Near(tail))
                        data.CarBays.Add(new AccessBay(tail, P(E(b.X + dx, b.Y, b.Z + dz)), b.Width / 2, (b.Flags & (ParkingBayFlags.Disabled | ParkingBayFlags.Blocked)) == 0));
                }
                // a crossing painted already: solid yellow bars by the profile's own colour
                foreach (var p in roads.Paint)
                    if (p.Shape == PaintShape.Triangles && p.Type == PaintType.YellowSolid)
                        for (int k = 0; k + 5 < p.Vertices.Length; k += 12)
                        {
                            var at = P(E(p.Vertices[k], p.Vertices[k + 1], p.Vertices[k + 2]));
                            if (Near(at)) data.Patches.Add(([at + new SitePoint(-1, -1), at + new SitePoint(1, -1), at + new SitePoint(1, 1), at + new SitePoint(-1, 1)], AccessSurface.Zebra));
                        }
                foreach (var p in roads.PointProps)
                    if (p.Type is PointPropType.BusStop or PointPropType.TramStop) poles.Add(P(E(p.X, p.Y, p.Z)));
            }
            var standing = source is StandInChunkSource all ? await all.StandAsync(id) : null;
            float Floor(float x, float z) { var (e, n) = standing!.Id.Global(x, z); return (float)standing.Grid.SampleMeshHeight(e, n); }
            // a deck on columns (all of it a lining, #3240) is walked under: what stands of it is in the way, and what hangs too low
            var open = new List<Vector3>();
            foreach (var b in buildings?.Buildings ?? [])
            {
                var t = b.Triangles;
                bool deck = standing != null && b.TriangleCount > 0 && b.Lining >= b.TriangleCount;
                for (int k = 0; deck && k + 2 < t.Length; k += 3) open.Add(new(t[k], t[k + 1], t[k + 2]));
                for (int k = 0; k + 8 < t.Length; k += 9)
                {
                    float area = (t[k + 3] - t[k]) * (t[k + 8] - t[k + 2]) - (t[k + 5] - t[k + 2]) * (t[k + 6] - t[k]);
                    if (MathF.Abs(area) < 0.05f) continue;   // a wall, edge-on from above
                    if (deck && Math.Min(t[k + 1], Math.Min(t[k + 4], t[k + 7])) - Floor((t[k] + t[k + 3] + t[k + 6]) / 3, (t[k + 2] + t[k + 5] + t[k + 8]) / 3) > SolidGround.Head) continue;
                    SitePoint[] ring = [P(E(t[k], t[k + 1], t[k + 2])), P(E(t[k + 3], t[k + 4], t[k + 5])), P(E(t[k + 6], t[k + 7], t[k + 8]))];
                    if (Near(ring[0])) data.Buildings.Add(ring);
                }
            }
            if (standing is { } stand)
            {
                foreach (var (a, b) in SolidGround.Lines([.. Solid(stand), .. open], p => Floor(p.X, p.Z)))
                    if (P(E(a.X, a.Y, a.Z)) is var from && Near(from)) data.Solids.Add((from, P(E(b.X, b.Y, b.Z))));
                // (the tile is larger than its leaf: past the leaf's edge its grid is level)
                for (int z = 0; z < ChunkFormat.GridSize - 1; z++)
                    for (int x = 0; x < ChunkFormat.GridSize - 1; x++)
                    {
                        double h = stand.Grid.HeightMetersAt(x, z), dx = stand.Grid.HeightMetersAt(x + 1, z) - h, dz = stand.Grid.HeightMetersAt(x, z + 1) - h;
                        if (dx * dx + dz * dz <= SolidGround.Steep * SolidGround.Steep) continue;
                        if (P(E(x + 0.5, h, z + 0.5)) is var bank && Near(bank)) data.Steep.Add(bank);
                    }
            }
            foreach (var t in trees ?? [])
                if (P(E(t.X, t.Y, t.Z)) is var at && Near(at)) data.Trees.Add(at);

            void Road(RoadSegment s)
            {
                var (line, tall) = (new List<SitePoint>(s.PointCount), new List<Vector3>(s.PointCount));
                bool any = false;
                for (int i = 0; i < s.PointCount; i++)
                {
                    var e = E(s.Points[3 * i], s.Points[3 * i + 1], s.Points[3 * i + 2]);
                    line.Add(P(e));
                    tall.Add(L(e));
                    any |= Near(line[^1]);
                }
                if (!any || line.Count < 2) return;
                var a = s.Attributes;
                var road = new AccessRoad(line, s.Class, s.Width, a.OneWay, a.Layer, (s.Flags & RoadFlags.Restricted) != 0,
                    a.Left.SidewalkDm / 10f, a.Right.SidewalkDm / 10f, (s.Flags & RoadFlags.Tunnel) != 0, (s.Flags & RoadFlags.Bridge) != 0);
                data.Roads.Add(road);
                if (road.Layer != 0 || road.Tunnel || road.Bridge || s.Class == RoadClass.Railway) return;
                float half = s.Width / 2;
                heights.Band(tall, -half, half, 0, 2);
                if (road.WalkLeft > 0) heights.Band(tall, -half - a.Left.Reach, -half, a.Left.KerbCm / 100f, 1);
                if (road.WalkRight > 0) heights.Band(tall, half, half + a.Right.Reach, a.Right.KerbCm / 100f, 1);
            }

            // over a bridge or through an underpass on foot: a path's middle, a road's sidewalks, and a lane that has none where it is so
            // narrow that whoever drives there drives behind who walks
            void Deck(RoadSegment s, Func<double, double, double> ground)
            {
                var a = s.Attributes;
                if (a.Layer == 0 && (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) == 0 || s.PointCount < 2) return;
                float walk = s.Width / 2;
                if (s.Class is RoadClass.Path or RoadClass.Track) Side(0);
                else if (s.Class is not (RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Railway))
                {
                    // (a built deck ends with its roadway: its sidewalk is the roadway's edge, inside the parapet)
                    bool built = (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0;
                    if (a.Left.SidewalkDm > 0) Side(built ? 0.6f - walk : -walk - a.Left.SidewalkDm / 20f);
                    if (a.Right.SidewalkDm > 0) Side(built ? walk - 0.6f : walk + a.Right.SidewalkDm / 20f);
                    if (a.Left.SidewalkDm == 0 && a.Right.SidewalkDm == 0 && s.Width <= SharedLane) Side(0, shared: true);
                }

                void Side(float off, bool shared = false)
                {
                    var points = new List<Vector3>();
                    for (int i = 0; i < s.PointCount; i++) points.Add(new(s.Points[3 * i], s.Points[3 * i + 1], s.Points[3 * i + 2]));
                    var moved = points.Select((p, i) =>
                    {
                        var d = points[Math.Min(points.Count - 1, i + 1)] - points[Math.Max(0, i - 1)];
                        var flat = new Vector2(d.X, d.Z).Normalized();
                        return p + new Vector3(-flat.Y, 0, flat.X) * off;
                    }).ToList();
                    var line = moved.ConvertAll(p => P(E(p.X, p.Y, p.Z)));
                    if (!line.Any(Near)) return;
                    double Drop(int end, int before)
                    {
                        var on = moved[end] + (moved[end] - moved[before]).Normalized();
                        return Math.Round(moved[end].Y + ((s.Flags & RoadFlags.Bridge) != 0 ? RoadMeshBuilder.BridgeLift : 0) - ground(on.X, on.Z), 2);
                    }
                    data.Decks.Add(new AccessDeck(line, moved.ConvertAll(p => Math.Round(L(E(p.X, p.Y, p.Z)).Y, 2)), Drop(0, 1), Drop(moved.Count - 1, moved.Count - 2), Math.Abs(off), shared));
                }
            }

            void Surface(float[] v, ushort[] index, float up, int rank, AccessSurface kind)
            {
                for (int k = 0; k + 2 < index.Length; k += 3)
                {
                    var e = new EcefPos[3];
                    for (int c = 0; c < 3; c++) { int o = index[k + c] * 3; e[c] = E(v[o], v[o + 1] + up, v[o + 2]); }
                    SitePoint[] ring = [P(e[0]), P(e[1]), P(e[2])];
                    if (!Near(ring[0])) continue;
                    data.Patches.Add((ring, kind));
                    heights.Add(L(e[0]), L(e[1]), L(e[2]), rank);
                }
            }
        }
        return (data, heights, poles);
    }
}
