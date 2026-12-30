using System;
using System.Collections.Concurrent;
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
        var lanes = Near(leaf, site);
        if (lanes.Count == 0 && !LaneDeckRoads.Any(leaf, site)) return roads;
        var copy = LeafRoads.Copy(roads);
        if (lanes.Count > 0)
        {
            LeafRecords.Map(copy, new Lay(leaf.Anchor, site.Frame(), lanes));
            KerbRoads.WholeCaps(roads, copy);
        }
        LaneDeckRoads.Lay(leaf, copy, site);
        return copy;
    }

    /// <summary>A leaf's ground, no higher than the lanes on them and up a bank beside them.</summary>
    public static void Dress(CubeLeafContent leaf)
    {
        foreach (var site in Sites()) Dress(leaf, site);
    }

    /// <param name="where">The part of the ground that is asked for; null: all.</param>
    public static void Dress(CubeLeafContent leaf, AirportSite site, Func<SitePoint, bool>? where = null)
    {
        if (site.Landside.Lanes.Count == 0 || leaf.Heights is not { } ground || Near(leaf.Key, site) is not { Count: > 0 } lanes) return;
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        var caps = new LaneCaps(lanes);
        float[]? heights = null;
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k])) continue;
            var (x, y, z) = plane.ToLocal(anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
            var p = new SitePoint(x, -z);
            if (where?.Invoke(p) == false) continue;
            double to = caps.Most(p, y);
            if (to < y) (heights ??= [.. ground.Heights])[k] += (float)(to - y);
        }
        if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    private static List<SiteLane> Near(CubeKey leaf, AirportSite site) => Near(leaf, site, site.Landside.Lanes);

    private static List<SiteLane> Near(CubeKey leaf, AirportSite site, List<SiteLane> lanes)
    {
        if (lanes.Count == 0) return [];
        var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
        var at = new SitePoint(x, -z);
        return lanes.Where(l => l.Line.Any(p => p.DistanceTo(at) < LeafReach + Bank)).ToList();
    }

    /// <summary>The lanes of a region folder's airport and the streets over them, from its own roads as <see cref="KerbRoads"/> leaves them.</summary>
    public static (List<SiteLane> Lanes, List<SiteDeck> Decks) Of(AirportSite site, LeafStore leaves)
    {
        var kerbs = site.Landside.Kerbs.Where(k => k.Layer <= 0 && k.Line.Count > 1 && double.IsFinite(k.Ground)).ToList();
        if (kerbs.Count == 0) return ([], []);
        var (streets, meetings) = Streets(site, leaves, kerbs);
        var lanes = StreetGrades.Of(streets, meetings, kerbs);
        return (lanes, Decks(site, leaves, kerbs, lanes));
    }

    /// <summary>
    /// A leaf's streets as the game lays them for this airport, before its terminals stand. Each leaf is read once and kept with the answer: every
    /// terminal's street asks for the eight round one, some hundred reads a leaf. For looking at, not to change. Any thread.
    /// </summary>
    public static Func<CubeKey, RoadTile?> Laid(AirportSite site, LeafStore leaves)
    {
        var before = TerminalPlace.Streets(site);
        var (read, made) = (new ConcurrentDictionary<CubeKey, Lazy<RoadTile?>>(), new ConcurrentDictionary<CubeKey, Lazy<RoadTile?>>());
        RoadTile? Raw(CubeKey key) => read.GetOrAdd(key, k => new(() => leaves.RawRoadsOf(k))).Value;
        return key => made.GetOrAdd(key, k => new(() => Low(k))).Value;

        RoadTile? Low(CubeKey key)
        {
            if (Raw(key) is not { } tile) return null;
            foreach (var (place, street) in before) tile = KerbRoads.Lowered(key, tile, place, street, Raw);
            return Roads(key, tile, site);
        }
    }

    /// <summary>The streets that what is laid lower for the kerbs cut in two, by <see cref="KerbRoads"/> or by these lanes.</summary>
    private static List<SiteDeck> Decks(AirportSite site, LeafStore leaves, IReadOnlyList<SiteKerb> kerbs, List<SiteLane> lanes)
    {
        var before = TerminalPlace.Streets(site);
        var plane = site.Frame();
        var (streets, meetings) = (new List<LaneDecks.Street>(), new List<StreetGrades.Meeting>());
        foreach (var key in Keys(site, kerbs))
        {
            if (leaves.RawRoadsOf(key) is not { } raw) continue;
            var tile = raw;
            foreach (var (place, street) in before) tile = KerbRoads.Lowered(key, tile, place, street, leaves.RawRoadsOf);
            if (Near(key, site, lanes) is { Count: > 0 } near)
            {
                tile = LeafRoads.Decode(LeafRoads.Encode(tile));
                LeafRecords.Map(tile, new Lay(key.Anchor, plane, near));
            }
            for (int s = 0; s < raw.Segments.Count; s++)
            {
                if (Street(raw.Segments[s]) && Laid(site, key, raw.Segments[s]) is var (line, was) && line.Any(q => Within(kerbs, q)))
                    streets.Add(new(line, was, Laid(site, key, tile.Segments[s]).Up, raw.Segments[s].Width / 2, (tile.Segments[s].Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0));
            }
            meetings.AddRange(raw.Junctions.Select(c => Meeting(plane, key, c)).OfType<StreetGrades.Meeting>().Where(m => Within(kerbs, m.At)));
        }
        return LaneDecks.Of(streets, meetings);
    }

    private static bool Street(RoadSegment s) => s.Class <= RoadClass.Square && s.Class is not (RoadClass.Railway or RoadClass.Path or RoadClass.Track) && s.PointCount > 1;

    private static bool Within(IReadOnlyList<SiteKerb> kerbs, SitePoint p) => kerbs.Any(k => SiteGeometry.NearestOnLine(k.Line, p).Distance < StreetGrades.Reach + 30);

    private static (List<SitePoint> Line, List<double> Up) Laid(AirportSite site, CubeKey key, RoadSegment s)
    {
        var (plane, line, up) = (site.Frame(), new List<SitePoint>(), new List<double>());
        for (int i = 0; i < s.PointCount; i++)
        {
            var (x, y, z) = plane.ToLocal(key.Anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]));
            line.Add(new(x, -z));
            up.Add(y);
        }
        return (line, up);
    }

    private static StreetGrades.Meeting? Meeting(EnuFrame plane, CubeKey key, RoadJunction c)
    {
        if (c.VertexCount == 0) return null;
        var ring = Enumerable.Range(0, c.VertexCount).Select(k => plane.ToLocal(key.Anchor.ToEcef(c.Vertices[k * 3], c.Vertices[k * 3 + 1], c.Vertices[k * 3 + 2]))).ToList();
        var middle = new SitePoint(ring.Average(q => q.X), -ring.Average(q => q.Z));
        return new(middle, ring.Max(q => new SitePoint(q.X, -q.Z).DistanceTo(middle)), ring.Average(q => q.Y));
    }

    private static List<CubeKey> Keys(AirportSite site, IReadOnlyList<SiteKerb> kerbs)
    {
        double reach = StreetGrades.Reach + 30;
        var keys = new HashSet<CubeKey>();
        foreach (var p in kerbs.SelectMany(k => LandsideRules.Every(k.Line, 30)))
            for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++) { var g = site.ToGeo(p + new SitePoint(i, j) * (reach / 2)); keys.Add(LeafFrames.LeafAt(g.Lat, g.Lon)); }
        return [.. keys.OrderBy(k => (k.Face, k.X, k.Y))];
    }

    /// <summary>The streets round the kerbs, as <see cref="KerbRoads"/> leaves them.</summary>
    public static (List<StreetGrades.Street> Streets, List<StreetGrades.Meeting> Meetings) Streets(AirportSite site, LeafStore leaves, IReadOnlyList<SiteKerb> kerbs)
    {
        var before = TerminalPlace.Streets(site);
        var plane = site.Frame();
        var (streets, meetings) = (new List<StreetGrades.Street>(), new List<StreetGrades.Meeting>());
        foreach (var key in Keys(site, kerbs))
        {
            if (leaves.RawRoadsOf(key) is not { } tile) continue;
            foreach (var (place, street) in before) tile = KerbRoads.Lowered(key, tile, place, street, leaves.RawRoadsOf);
            foreach (var s in tile.Segments)
            {
                if (!Street(s)) continue;
                var (line, up) = Laid(site, key, s);
                if (line.Any(q => Within(kerbs, q))) streets.Add(new(line, up, s.Width / 2, (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0));
            }
            meetings.AddRange(tile.Junctions.Select(c => Meeting(plane, key, c)).OfType<StreetGrades.Meeting>().Where(m => Within(kerbs, m.At)));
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
