using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The parking houses (<see cref="ParkHouses"/>, #3398) as leaves are read: the survey's closed solid gives way to a
/// <see cref="ParkHouseShape"/>, which is a building of the leaf like any other, so it is drawn, solid and in the far view on the server and
/// on every client; its bays and the way in are the leaf's roads'. Any thread.
/// </summary>
public static class ParkHouseLeaves
{
    /// <summary>A leaf's points are within this of its anchor; how far under the ground floor the ground lies; how far the way in goes on inside, metres.</summary>
    private const double LeafReach = 600, Under = 0.15, Inside = 5;
    /// <summary>A ribbon is drawn this far over its line: the way in lies so much under the floor.</summary>
    private const double Ribbon = 0.08;

    private sealed record Built(ParkHouseShape Shape, Vector3 Middle);
    private static readonly ConditionalWeakTable<SiteParkHouse, Built> Shapes = new();

    public static ParkHouseShape ShapeOf(SiteCarPark park) => Of(park).Shape;

    private static Built Of(SiteCarPark park) => Shapes.GetValue(park.House!, h =>
        new(new ParkHouseShape(h, park.Area), SiteGeometry.Centroid(park.Area.Outer) is var c ? new((float)c.X, 0, (float)-c.Y) : default));

    /// <summary>The houses near a leaf, of the airports whose terminals stand.</summary>
    private static IEnumerable<(AirportSite Site, SiteCarPark Park, SiteParkHouse House)> Near(CubeKey leaf)
    {
        foreach (var site in TerminalGround.Places.Select(p => p.Site).Distinct())
        {
            if (!site.Landside.CarParks.Exists(p => p.House != null)) continue;
            var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
            foreach (var p in site.Landside.CarParks)
                if (p.House is { } h && (SiteGeometry.InRing(p.Area.Outer, new(x, -z)) || SiteGeometry.NearestOnRing(p.Area.Outer, new(x, -z)).Distance < LeafReach)) yield return (site, p, h);
        }
    }

    private static double Past(SiteArea area, SitePoint p) => SiteGeometry.InRing(area.Outer, p) ? 0 : SiteGeometry.NearestOnRing(area.Outer, p).Distance;

    // ---- the building and the ground -------------------------------------------------------------

    public static void Dress(CubeLeafContent leaf)
    {
        foreach (var (site, park, house) in Near(leaf.Key))
        {
            Build(leaf, site, park, house);
            Lower(leaf, site, park, house);
        }
    }

    private static void Build(CubeLeafContent leaf, AirportSite site, SiteCarPark park, SiteParkHouse house)
    {
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        if (leaf.Buildings is { } had && had.Buildings.Exists(Gone)) leaf.Buildings = had.With(had.Buildings.FindAll(b => !Gone(b)));
        bool Gone(Building b) => b.TriangleCount > 0 && house.Solids.Exists(s => s.Egid == b.Egid && ForecourtLeaves.Middle(b, anchor, plane).DistanceTo(s.At) < 1);

        // whole in the leaf its middle lies in, as a survey's building is
        var (shape, middle) = Of(park);
        if (!Holds(leaf.Key, plane, middle)) return;
        var t = new float[shape.Faces.Count * 3];
        var (low, high) = (float.MaxValue, float.MinValue);
        for (int k = 0; k < shape.Faces.Count; k++)
        {
            var (x, y, z) = anchor.ToLocal(plane.ToEcef(shape.Faces[k].X, shape.Faces[k].Y, shape.Faces[k].Z));
            (t[k * 3], t[k * 3 + 1], t[k * 3 + 2]) = ((float)x, (float)y, (float)z);
            (low, high) = (Math.Min(low, (float)y), Math.Max(high, (float)y));
        }
        var own = leaf.Buildings ?? new BuildingTile { Id = default, Buildings = [], Profile = leaf.Profile };
        // all of it a lining: masonry without windows, a door or rooms (#3056)
        leaf.Buildings = own.With([.. own.Buildings, new Building { Kind = BuildingKind.Garage, MinY = low, MaxY = high, Triangles = t, Lining = t.Length / 9, Indoors = (shape.Lit / 3, shape.Lines / 3, shape.Lamps / 3) }]);
    }

    private static bool Holds(CubeKey leaf, EnuFrame plane, Vector3 middle) => CubeKey.FromEcef(plane.ToEcef(middle.X, 0, middle.Z), leaf.Level) == leaf;

    /// <summary>The slopes over the stairs of the houses that stand in a leaf, in its anchor's frame: solid, and not drawn.</summary>
    public static List<Vector3> Slopes(CubeKey leaf)
    {
        var slopes = new List<Vector3>();
        var anchor = leaf.Anchor;
        foreach (var (site, park, _) in Near(leaf))
        {
            var (plane, (shape, middle)) = (site.Frame(), Of(park));
            if (!Holds(leaf, plane, middle)) continue;
            foreach (var p in shape.Slopes) { var (x, y, z) = anchor.ToLocal(plane.ToEcef(p.X, p.Y, p.Z)); slopes.Add(new((float)x, (float)y, (float)z)); }
        }
        return slopes;
    }

    /// <summary>The ground stays under the ground floor, paved and bare. Where it lies lower the house stands on its own foot.</summary>
    private static void Lower(CubeLeafContent leaf, AirportSite site, SiteCarPark park, SiteParkHouse house)
    {
        if (leaf.Heights is not { } ground) return;
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        var cover = leaf.Cover is { } c && c.Length >= ground.Side * ground.Side ? c : null;
        float[]? heights = null;
        byte[]? paved = null;
        // a cell past the wall too, or the ground between two points comes up inside
        double cell = new Vector2(v[3] - v[0], v[5] - v[2]).Length() * 1.5;
        var ring = park.Area.Outer;
        var (x0, x1, y0, y1) = (ring.Min(p => p.X) - cell, ring.Max(p => p.X) + cell, ring.Min(p => p.Y) - cell, ring.Max(p => p.Y) + cell);
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k])) continue;
            var (x, y, z) = plane.ToLocal(anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
            var p = new SitePoint(x, -z);
            // no building site beside it grades it either: one at Zurich buried a door a metre deep
            if (Drive(house, p, cell)) (leaf.Laid ??= new bool[ground.Side * ground.Side])[k] = true;
            if (p.X < x0 || p.X > x1 || p.Y < y0 || p.Y > y1 || Past(park.Area, p) is var past && past > cell) continue;
            // no grade of a paving and no road lifts it again (#3365); but the way in has its ground to drive on
            if (past == 0 || !Drive(house, p, cell)) (leaf.Floored ??= new bool[ground.Side * ground.Side])[k] = true;
            if (y > house.Base - Under) (heights ??= [.. ground.Heights])[k] -= (float)(y - house.Base + Under);
            if (past == 0 && cover != null && cover[k] is not ((byte)CoverClass.Water or (byte)CoverClass.PavedArea or (byte)CoverClass.Runway)) (paved ??= [.. cover])[k] = (byte)CoverClass.PavedArea;
        }
        if (paved != null) leaf.Cover = paved;
        bool In(TreeInstance t) { var (x, _, z) = plane.ToLocal(anchor.ToEcef(t.X, 0, t.Z)); var p = new SitePoint(x, -z); return Past(park.Area, p) < 1.5 || Drive(house, p, 1.5); }
        if (leaf.Trees is { } trees && trees.Any(In)) leaf.Trees = trees.Where(t => !In(t)).ToList();
        if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    /// <summary>Whether a place lies in the way in, or this near it: not on the street it leaves.</summary>
    private static bool Drive(SiteParkHouse h, SitePoint p, double near)
    {
        var (at, t) = SiteGeometry.Project(p, h.Door, h.Street);
        return t < 0.99 && at.DistanceTo(p) < ParkHouses.Drive / 2 + near;
    }

    // ---- the bays and the way in -----------------------------------------------------------------

    /// <summary>A leaf's roads with the bays and the way in, a copy; the same tile where there are none.</summary>
    public static RoadTile Roads(CubeKey leaf, RoadTile roads)
    {
        RoadTile? copy = null;
        var anchor = leaf.Anchor;
        foreach (var (site, park, house) in Near(leaf))
        {
            var plane = site.Frame();
            var to = copy ??= LeafRoads.Copy(roads);
            bool Mine(SitePoint p) => CubeKey.FromEcef(plane.ToEcef(p.X, 0, -p.Y), leaf.Level) == leaf;
            float[] At(SitePoint p, double up) { var (x, y, z) = anchor.ToLocal(plane.ToEcef(p.X, up, -p.Y)); return [(float)x, (float)y, (float)z]; }
            SitePoint On(float x, float y, float z) { var (e, _, s) = plane.ToLocal(anchor.ToEcef(x, y, z)); return new(e, -s); }

            // the flat lot that was there, and what stands in the way
            bool In(float x, float y, float z) => On(x, y, z) is var p && (SiteGeometry.InRing(park.Area.Outer, p) || Drive(house, p, 0.3));
            bool Over(float[] v, int each) => v.Length >= each && In(v[0], v[1], v[2]) && In(v[^each], v[v.Length - each + 1], v[v.Length - each + 2]);
            to.Parking.RemoveAll(b => In(b.X, b.Y, b.Z));
            to.Paint.RemoveAll(m => Over(m.Vertices, 3));
            to.AreaProps.RemoveAll(a => a.Type is AreaPropType.ParkingPad or AreaPropType.ParkingIsland && Over(a.Vertices, 3));
            to.PointProps.RemoveAll(p => In(p.X, p.Y, p.Z));
            to.LinearProps.RemoveAll(l => l.Type is LinearPropType.Fence or LinearPropType.Guardrail && Enumerable.Range(0, Math.Max(0, l.Points.Length / 4 - 1)).Any(i =>
            {
                // (a stretch may be long: it is tried at every metre)
                var (a, b) = (new Vector3(l.Points[i * 4], l.Points[i * 4 + 1], l.Points[i * 4 + 2]), new Vector3(l.Points[i * 4 + 4], l.Points[i * 4 + 5], l.Points[i * 4 + 6]));
                int n = Math.Max(1, (int)a.DistanceTo(b));
                return Enumerable.Range(0, n + 1).Select(k => a.Lerp(b, (float)k / n)).Any(q => In(q.X, q.Y, q.Z));
            }));

            for (int k = 0; k < house.Floors; k++)
                foreach (var (at, heading) in house.Bays(k))
                {
                    if (!Mine(at)) continue;
                    double up = house.Up(k);
                    var p = At(at, up);
                    to.Parking.Add(new ParkingBay(p[0], p[1], p[2], (float)ParkingPlanner.ToGodotHeading(heading), ParkingBayKind.Car, ParkingBayFlags.Stacked));
                    var way = new SitePoint(Math.Cos(heading), Math.Sin(heading));
                    var side = new SitePoint(-way.Y, way.X) * (ParkingBay.StandardWidth / 2);
                    var deep = way * (ParkingBay.StandardDepth / 2);
                    if (k < house.Floors - 1) continue;   // (under a deck they are the house's own: ParkHouseShape)
                    // a bay's own two sides and its closed end; the next one's lie on them
                    to.Paint.Add(new RoadPaint
                    {
                        Shape = PaintShape.Polyline, Type = PaintType.WhiteSolid, Rgba = PaintEmitter.White, Width = (float)new ParkingPlanner.Options().LineWidth, Indices = [],
                        Vertices = [.. At(at - side + deep, up), .. At(at - side - deep, up), .. At(at + side - deep, up)],
                    });
                }
            var middle = (house.Street + house.Door) * 0.5;
            if (!Mine(middle)) continue;
            var inside = (house.Inside - house.Door) * (1 / Math.Max(0.1, house.Inside.DistanceTo(house.Door)));
            double floor = house.Base - Ribbon, run = house.Street.DistanceTo(house.Door);
            var line = new List<float>();
            int n = Math.Max(2, (int)Math.Ceiling(run / 4));
            for (int i = 0; i <= n; i++) line.AddRange(At(house.Street + (house.Door - house.Street) * ((double)i / n), house.StreetUp + (floor - house.StreetUp) * i / n));
            line.AddRange(At(house.Door + inside * Inside, floor));
            to.Segments.Add(new RoadSegment { Class = RoadClass.Lane, Surface = RoadSurface.Paved, Width = (float)ParkHouses.Drive, Points = [.. line] });
        }
        return copy ?? roads;
    }

    // ---- found as a region is read ---------------------------------------------------------------

    /// <summary>Plans the houses of a region folder's airport, from its own solids, streets and ground; says for each car park of several floors what became of it.</summary>
    /// <param name="laid">A leaf's streets as the lanes to the kerbs leave them.</param>
    public static List<string> Find(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid)
    {
        var said = new List<string>();
        var wanted = site.Landside.CarParks.FindAll(ParkHouses.Wanted);
        if (wanted.Count == 0) return said;
        // the streets of the whole landside: which are public is told by where they lead
        var all = wanted.SelectMany(p => p.Area.Outer).Concat(site.Landside.Kerbs.SelectMany(k => k.Line)).ToList();
        var round = new SitePoint((all.Min(p => p.X) + all.Max(p => p.X)) / 2, (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2);
        var tiles = new Dictionary<CubeKey, RoadTile?>();
        RoadTile? Tile(CubeKey key) => tiles.TryGetValue(key, out var t) ? t : tiles[key] = laid(key);
        var roads = LandsideReader.ReadRoads(site, round, all.Max(p => p.DistanceTo(round)) + 300, Tile, []).Roads;
        var reach = new StreetReach(site, roads);
        var held = new Dictionary<CubeKey, LeafSurface?>();
        var plane = site.Frame();
        CubeKey KeyAt(SitePoint p) { var g = site.ToGeo(p); return LeafFrames.LeafAt(g.Lat, g.Lon); }

        double Ground(SitePoint p)
        {
            var key = KeyAt(p);
            var anchor = key.Anchor;
            // on a street its own height
            foreach (var s in Tile(key)?.Segments ?? [])
            {
                if (s.Class > RoadClass.Square || (s.Flags & (RoadFlags.Tunnel | RoadFlags.Bridge)) != 0) continue;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var (a, b) = (plane.ToLocal(anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2])), plane.ToLocal(anchor.ToEcef(s.Points[i * 3 + 3], s.Points[i * 3 + 4], s.Points[i * 3 + 5])));
                    var (at, t) = SiteGeometry.Project(p, new(a.X, -a.Z), new(b.X, -b.Z));
                    if (at.DistanceTo(p) < 0.5) return a.Y + (b.Y - a.Y) * t;
                }
            }
            if (!held.TryGetValue(key, out var ground)) held[key] = ground = leaves.HeightsOf(key) is { } tile ? new(CubeGeometry.Vertices(tile.Key, tile.Bits, tile.Heights), tile.Side) : null;
            if (ground == null) return double.NaN;
            var (x, _, z) = anchor.ToLocal(plane.ToEcef(p.X, 0, -p.Y));
            float up = ground.At((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));
            return float.IsNaN(up) ? double.NaN : plane.ToLocal(anchor.ToEcef(x, up, z)).Item2;
        }

        var arrivals = TerminalPlace.Arrivals(site).Where(t => t.Outline.Outer.Count >= 3).ToList();
        foreach (var park in wanted)
        {
            var middle = SiteGeometry.Centroid(park.Area.Outer);
            var near = arrivals.Count == 0 ? middle : arrivals.Select(t => SiteGeometry.NearestOnRing(t.Outline.Outer, middle)).MinBy(n => n.Distance).At;
            var (solids, built) = Solids(site, park.Area, leaves, KeyAt);
            (park.House, string why) = ParkHouses.Of(park, roads, reach.Public, Ground, solids, near, built);
            said.Add($"{park.Id} {park.Name}: " + (park.House is { } h
                ? $"{h.Floors} of {park.Levels} floors, {Enumerable.Range(0, h.Floors).Sum(k => h.Bays(k).Count())} bays, way in {h.Street.DistanceTo(h.Door):0} m, for {h.Solids.Count} solids, round {h.Towers.Count} towers"
                : why + $" ({solids.Count} solids)"));
        }
        return said;
    }

    /// <summary>What the survey has in a car park's outline, or reaching into it; and whether one of its other buildings, or a terminal, stands at a place near it.</summary>
    private static (List<ParkHouses.Solid> In, Func<SitePoint, bool> Built) Solids(AirportSite site, SiteArea area, LeafStore leaves, Func<SitePoint, CubeKey> keyAt)
    {
        const double Step = 60;
        var ring = area.Outer;
        var (x0, x1, y0, y1) = (ring.Min(p => p.X) - Step, ring.Max(p => p.X) + Step, ring.Min(p => p.Y) - Step, ring.Max(p => p.Y) + Step);
        var keys = new HashSet<CubeKey>();
        for (double x = x0; x < x1 + Step; x += Step) for (double y = y0; y < y1 + Step; y += Step) keys.Add(keyAt(new(x, y)));
        var plane = site.Frame();
        var found = new List<ParkHouses.Solid>();
        var others = new List<(Building B, EnuFrame Anchor, double X0, double X1, double Y0, double Y1)>();
        foreach (var key in keys.OrderBy(k => (k.Face, k.X, k.Y)))
        {
            var anchor = key.Anchor;
            foreach (var b in leaves.StreetOf(key).Item2?.Buildings ?? [])
            {
                if (b.TriangleCount == 0) continue;
                var middle = ForecourtLeaves.Middle(b, anchor, plane);
                if (middle.X < x0 - 200 || middle.X > x1 + 200 || middle.Y < y0 - 200 || middle.Y > y1 + 200) continue;
                var hull = Hull(Enumerable.Range(0, b.Triangles.Length / 3).Select(k => plane.ToLocal(anchor.ToEcef(b.Triangles[k * 3], b.Triangles[k * 3 + 1], b.Triangles[k * 3 + 2]))).Select(q => new SitePoint(q.X, -q.Z)));
                if (hull.Count < 3) continue;
                // how much of it stands in the outline
                var (hx, hy, wx, wy) = (hull.Min(p => p.X), hull.Min(p => p.Y), hull.Max(p => p.X) - hull.Min(p => p.X), hull.Max(p => p.Y) - hull.Min(p => p.Y));
                var at = Enumerable.Range(0, 100).Select(i => new SitePoint(hx + wx * (i % 10 + 0.5) / 10, hy + wy * (i / 10 + 0.5) / 10)).Where(p => SiteGeometry.InRing(hull, p)).ToList();
                double share = at.Count == 0 ? 0 : (double)at.Count(p => SiteGeometry.InRing(ring, p)) / at.Count;
                if (share < 0.05 || at.Count(p => site.Terminals.Exists(t => t.Outline.Outer.Count >= 3 && SiteGeometry.InRing(t.Outline.Outer, p))) > at.Count / 2)
                {
                    others.Add((b, anchor, hx, hx + wx, hy, hy + wy));
                    continue;
                }
                found.Add(new(b.Egid, middle, new SiteArea { Outer = hull }, b.MaxY - b.MinY, share > 0.5));
            }
        }
        return (found, p => site.Terminals.Exists(t => t.Outline.Outer.Count >= 3 && SiteGeometry.InRing(t.Outline.Outer, p))
            || others.Exists(o => p.X > o.X0 && p.X < o.X1 && p.Y > o.Y0 && p.Y < o.Y1 && o.Anchor.ToLocal(plane.ToEcef(p.X, 0, -p.Y)) is var (x, _, z) && o.B.Covers((float)x, (float)z)));
    }

    /// <summary>The convex outline of points, anticlockwise.</summary>
    private static List<SitePoint> Hull(IEnumerable<SitePoint> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return p;
        List<SitePoint> Half(IEnumerable<SitePoint> order)
        {
            var h = new List<SitePoint>();
            foreach (var q in order)
            {
                while (h.Count > 1 && SiteGeometry.Cross(h[^1] - h[^2], q - h[^1]) <= 0) h.RemoveAt(h.Count - 1);
                h.Add(q);
            }
            h.RemoveAt(h.Count - 1);
            return h;
        }
        return [.. Half(p), .. Half(Enumerable.Reverse(p))];
    }
}
