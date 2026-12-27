using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;
using UnitSport.Terrain.Leaves;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The lanes to a terminal's kerb laid at the height <see cref="StreetGrades"/> gives them (#2999), with the ground beside them, as a leaf
/// is read: after <see cref="TerminalGround"/> did its part, for the terminals that has. Any thread; every peer that has the airport's
/// network gets the same.
/// </summary>
public static class LaneGround
{
    /// <summary>What lies this near a lane's edge, at its height, is that lane's (a kerb, a lamp), metres.</summary>
    private const double Beside = 3, Same = 1;
    /// <summary>A leaf's points are within this of its anchor, and the ground beside a lane this far from it, metres.</summary>
    private const double LeafReach = 600, Bank = 20;

    private static IEnumerable<AirportSite> Sites() => TerminalGround.Places.Select(p => p.Site).Distinct();

    /// <summary>A leaf's roads with those lanes laid lower, a copy; the same tile where there are none.</summary>
    public static RoadTile Roads(CubeKey leaf, RoadTile roads)
    {
        foreach (var site in Sites()) roads = Roads(leaf, roads, site);
        return roads;
    }

    public static RoadTile Roads(CubeKey leaf, RoadTile roads, AirportSite site)
    {
        if (site.Landside.Lanes.Count == 0 || Near(leaf, site) is not { Count: > 0 } lanes) return roads;
        var copy = LeafRoads.Decode(LeafRoads.Encode(roads));
        copy.Profile = roads.Profile;
        LeafRecords.Map(copy, new Lay(leaf.Anchor, site.Frame(), lanes));
        KerbRoads.WholeCaps(roads, copy);
        LaneDeckRoads.Lay(leaf, copy, site);
        return copy;
    }

    /// <summary>A leaf's ground, no higher than the lanes on them and up a bank beside them.</summary>
    public static void Dress(CubeLeafContent leaf)
    {
        foreach (var site in Sites()) Dress(leaf, site);
    }

    public static void Dress(CubeLeafContent leaf, AirportSite site)
    {
        if (site.Landside.Lanes.Count == 0 || leaf.Heights is not { } ground || Near(leaf.Key, site) is not { Count: > 0 } lanes) return;
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        float[]? heights = null;
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k])) continue;
            var (x, y, z) = plane.ToLocal(anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
            double to = StreetGrades.Most(lanes, new(x, -z), y);
            if (to < y) (heights ??= [.. ground.Heights])[k] += (float)(to - y);
        }
        if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    private static List<SiteLane> Near(CubeKey leaf, AirportSite site)
    {
        var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
        var at = new SitePoint(x, -z);
        return site.Landside.Lanes.Where(l => l.Line.Any(p => p.DistanceTo(at) < LeafReach + Bank)).ToList();
    }

    /// <summary>The lanes of a region folder's airport and the streets over them, from its own roads as <see cref="KerbRoads"/> leaves them.</summary>
    public static (List<SiteLane> Lanes, List<SiteDeck> Decks) Of(AirportSite site, LeafStore leaves)
    {
        var kerbs = site.Landside.Kerbs.Where(k => k.Layer <= 0 && k.Line.Count > 1 && double.IsFinite(k.Ground)).ToList();
        if (kerbs.Count == 0) return ([], []);
        var (streets, meetings) = Streets(site, leaves, kerbs);
        var lanes = StreetGrades.Of(streets, meetings, kerbs);
        return (lanes, LaneDecks.Of(streets, meetings, lanes));
    }

    /// <summary>The streets round the kerbs, as <see cref="KerbRoads"/> leaves them.</summary>
    public static (List<StreetGrades.Street> Streets, List<StreetGrades.Meeting> Meetings) Streets(AirportSite site, LeafStore leaves, IReadOnlyList<SiteKerb> kerbs)
    {
        double reach = StreetGrades.Reach + 30;
        bool Within(SitePoint p) => kerbs.Any(k => SiteGeometry.NearestOnLine(k.Line, p).Distance < reach);
        var keys = new HashSet<CubeKey>();
        foreach (var p in kerbs.SelectMany(k => LandsideRules.Every(k.Line, 30)))
            for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++) { var g = site.ToGeo(p + new SitePoint(i, j) * (reach / 2)); keys.Add(LeafFrames.LeafAt(g.Lat, g.Lon)); }
        var places = TerminalPlace.Of(site);
        var plane = site.Frame();
        var (streets, meetings) = (new List<StreetGrades.Street>(), new List<StreetGrades.Meeting>());
        foreach (var key in keys.OrderBy(k => (k.Face, k.X, k.Y)))
        {
            if (leaves.RawRoadsOf(key) is not { } tile) continue;
            foreach (var p in places) if (p.Street is { } street) tile = KerbRoads.Lowered(key, tile, p, street, leaves.RawRoadsOf);
            foreach (var s in tile.Segments)
            {
                if (s.Class > RoadClass.Square || s.Class is RoadClass.Railway or RoadClass.Path or RoadClass.Track || s.PointCount < 2) continue;
                var (line, up) = (new List<SitePoint>(), new List<double>());
                for (int i = 0; i < s.PointCount; i++)
                {
                    var (x, y, z) = plane.ToLocal(key.Anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]));
                    line.Add(new(x, -z));
                    up.Add(y);
                }
                if (line.Any(Within)) streets.Add(new(line, up, s.Width / 2, (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0));
            }
            foreach (var c in tile.Junctions)
            {
                if (c.VertexCount == 0) continue;
                var ring = Enumerable.Range(0, c.VertexCount).Select(k => plane.ToLocal(key.Anchor.ToEcef(c.Vertices[k * 3], c.Vertices[k * 3 + 1], c.Vertices[k * 3 + 2]))).ToList();
                var middle = new SitePoint(ring.Average(q => q.X), -ring.Average(q => q.Z));
                if (Within(middle)) meetings.Add(new(middle, ring.Max(q => new SitePoint(q.X, -q.Z).DistanceTo(middle)), ring.Average(q => q.Y)));
            }
        }
        return (streets, meetings);
    }

    /// <summary>What stands on or beside a lane at its height goes down with it; a deck over it stays.</summary>
    private sealed class Lay(EnuFrame leaf, EnuFrame plane, List<SiteLane> lanes) : LeafRecords.IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (px, py, pz) = plane.ToLocal(leaf.ToEcef(x, y, z));
            double down = 0;
            foreach (var l in lanes)
                if (l.Near(new(px, -pz)) is var (far, up, was) && far < l.Half + Beside && System.Math.Abs(was - py) < Same) down = System.Math.Max(down, was - up);
            return (x, (float)(y - down), z);
        }

        public float Godot(float heading, float x, float y, float z) => heading;
        public float Math(float angle, float x, float y, float z) => angle;
    }
}
