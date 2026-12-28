using System;
using System.Collections.Generic;
using System.Linq;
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
/// The bays of an airport's open car parks (<see cref="OpenParks"/>, #3266): planned as a region is read, between the streets, houses, trees
/// and posts it has there, and laid on the ground as a leaf is read, on the server and on every client alike. Any thread.
/// </summary>
public static class OpenParkLeaves
{
    /// <summary>A leaf's points are within this of its anchor, metres.</summary>
    private const double LeafReach = 600;
    /// <summary>What hangs this high over the ground stands in no car's way.</summary>
    private const double Head = 3;
    /// <summary>Kept free beside a street, a wall, a post and a trunk.</summary>
    private const double Kerb = 0.3, Wall = 0.3, Post = 0.4, Trunk = 0.8;
    /// <summary>A place with its share of the aisles, m2, and how much of a car park has to be marked to be left as it is.</summary>
    private const double Each = 28, Enough = 0.5;
    /// <summary>The aisle before a bay.</summary>
    private const float Aisle = 6;

    // ---- as a leaf is read -----------------------------------------------------------------------

    private static IEnumerable<(AirportSite Site, SiteCarPark Park, SiteParkLot Lot)> Near(CubeKey leaf)
    {
        foreach (var site in TerminalGround.Places.Select(p => p.Site).Distinct())
        {
            if (site.Landside.Lots.Count == 0) continue;
            var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
            foreach (var lot in site.Landside.Lots)
                if (site.Landside.CarParks.Find(p => p.Id == lot.Park) is { } park && Reaches(park.Area, new(x, -z), LeafReach)) yield return (site, park, lot);
        }
    }

    private static bool Reaches(SiteArea area, SitePoint p, double far) => SiteGeometry.InRing(area.Outer, p) || SiteGeometry.NearestOnRing(area.Outer, p).Distance < far;

    /// <summary>The car parks are paved, whatever the survey has there.</summary>
    public static void Dress(CubeLeafContent leaf)
    {
        if (leaf is not { Heights: { } ground, Cover: { } cover }) return;
        float[]? v = null;
        bool own = false;
        foreach (var (site, park, _) in Near(leaf.Key))
        {
            v ??= CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
            var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
            var (x0, x1, y0, y1) = Box(park.Area.Outer, 0);
            for (int k = 0; k < cover.Length; k++)
            {
                if (float.IsNaN(ground.Heights[k]) || cover[k] is (byte)CoverClass.Water or (byte)CoverClass.Runway or (byte)CoverClass.ParkingPaved) continue;
                var (x, _, z) = plane.ToLocal(anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
                if (x < x0 || x > x1 || -z < y0 || -z > y1 || !SiteGeometry.Contains(park.Area, new(x, -z))) continue;
                if (!own) (cover, own) = ([.. cover], true);
                cover[k] = (byte)CoverClass.ParkingPaved;
            }
        }
        if (own) leaf.Cover = cover;
    }

    /// <summary>A leaf's roads with the bays that lie in it, a copy; the same tile where there are none.</summary>
    /// <param name="heights">A leaf's ground as the game has it.</param>
    public static RoadTile Roads(CubeKey leaf, RoadTile roads, Func<CubeKey, CubeTile?> heights)
    {
        RoadTile? copy = null;
        LeafSurface? ground = null;
        var anchor = leaf.Anchor;
        foreach (var (site, _, lot) in Near(leaf))
        {
            var plane = site.Frame();
            bool Mine(SitePoint p) => CubeKey.FromEcef(plane.ToEcef(p.X, 0, -p.Y), leaf.Level) == leaf;
            foreach (var row in lot.Rows)
            {
                foreach (var b in OpenParks.Bays(lot, row))
                    if (Mine(b) && On(b) is { Y: not float.NaN } p) Copy().Parking.Add(new ParkingBay(p.X, p.Y, p.Z, (float)ParkingPlanner.ToGodotHeading(row.Heading), ParkingBayKind.Car, row.Flags));
                foreach (var (a, b) in OpenParks.Lines(lot, row))
                {
                    var middle = (a + b) * 0.5;
                    if (!Mine(middle) || On(middle) is not { Y: not float.NaN } m) continue;
                    // it follows the ground; what is past the leaf's edge goes on level
                    int n = Math.Max(1, (int)Math.Ceiling(a.DistanceTo(b) / 1.25));
                    var line = Enumerable.Range(0, n + 1).Select(i => On(a + (b - a) * ((double)i / n))).Select(q => float.IsNaN(q.Y) ? q with { Y = m.Y } : q);
                    Copy().Paint.Add(new RoadPaint
                    {
                        Shape = PaintShape.Polyline, Type = PaintType.WhiteSolid, Rgba = PaintEmitter.White, Width = (float)new ParkingPlanner.Options().LineWidth, Indices = [],
                        Vertices = [.. line.SelectMany(q => new[] { q.X, q.Y, q.Z })],
                    });
                }
            }

            Vector3 On(SitePoint p)
            {
                ground ??= heights(leaf) is { } tile ? Surface(tile) : null;
                var (x, _, z) = anchor.ToLocal(plane.ToEcef(p.X, 0, -p.Y));
                return new((float)x, ground == null ? float.NaN : At(ground, x, z), (float)z);
            }
        }
        return copy ?? roads;

        RoadTile Copy() => copy ??= LeafRoads.Copy(roads);
    }

    private static LeafSurface Surface(CubeTile tile) => new(CubeGeometry.Vertices(tile.Key, tile.Bits, tile.Heights), tile.Side);
    private static float At(LeafSurface ground, double x, double z) => ground.At((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));

    // ---- found as a region is read ---------------------------------------------------------------

    /// <summary>The rows of a region folder's airport: of every open car park nobody marked, or only a corner of.</summary>
    /// <param name="laid">A leaf's streets as the lanes to the kerbs leave them.</param>
    public static List<SiteParkLot> Find(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid)
    {
        var lots = new List<SiteParkLot>();
        var held = new Dictionary<CubeKey, Leaf>();
        // (a car park may be mapped twice, one in the other)
        var taken = site.Landside.Forecourts.SelectMany(c => c.Parks).Select(p => p.Area).ToList();
        foreach (var park in site.Landside.CarParks.Where(OpenParks.Open).OrderByDescending(p => SiteGeometry.AreaOf(p.Area)))
        {
            var middle = SiteGeometry.Centroid(park.Area.Outer);
            if (taken.Any(t => t.Outer.SequenceEqual(park.Area.Outer) || SiteGeometry.Contains(t, middle))) continue;
            var ground = new Place(site, leaves, laid, held, park.Area);
            if (ground.Marked || OpenParks.Plan(park, ground.Borders(middle), ground) is not { } lot) continue;
            lots.Add(lot);
            taken.Add(park.Area);
        }
        return lots;
    }

    /// <summary>A leaf on the airport's plane: its ground, its bays and what stands on it.</summary>
    private sealed record Leaf(LeafSurface? Ground, List<SitePoint> Bays, List<Bar> Bars, List<(SitePoint A, SitePoint B, SitePoint C, double Low)> Walls);

    /// <summary>A stretch of a street, a fence, a post or a trunk.</summary>
    private readonly record struct Bar(SitePoint A, SitePoint B, double Half, double Low, bool Street);

    private static Leaf Read(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid, CubeKey key)
    {
        var (anchor, plane) = (key.Anchor, site.Frame());
        (SitePoint At, double Up) P(double x, double y, double z) { var (e, up, s) = plane.ToLocal(anchor.ToEcef(x, y, z)); return (new(e, -s), up); }
        var content = new CubeLeafContent { Key = key, Heights = leaves.HeightsOf(key) };
        LaneGround.Dress(content, site);
        ForecourtLeaves.Dress(content, site);
        var (bays, bars, walls) = (new List<SitePoint>(), new List<Bar>(), new List<(SitePoint, SitePoint, SitePoint, double)>());
        if (laid(key) is { } tile)
        {
            foreach (var b in tile.Parking)
            {
                // it keeps its place, and one of a lot its aisle, which it stands with its nose to
                bool kerb = (b.Flags & ParkingBayFlags.Kerbside) != 0;
                var nose = new Vector3(-MathF.Sin(b.Heading), 0, -MathF.Cos(b.Heading));
                var (at, half) = (new Vector3(b.X, b.Y, b.Z), b.Width / 2);
                var (tail, front) = (at - nose * (b.Depth / 2 - half), at + nose * (b.Depth / 2 - half + (kerb ? 0 : Aisle)));
                bars.Add(new(P(tail.X, tail.Y, tail.Z).At, P(front.X, front.Y, front.Z).At, half, P(b.X, b.Y, b.Z).Up, false));
                if (!kerb) bays.Add(P(b.X, b.Y, b.Z).At);
            }
            foreach (var s in tile.Segments)
            {
                if ((s.Flags & RoadFlags.Tunnel) != 0) continue;
                bool street = s.Class <= RoadClass.Square && s.Class is not (RoadClass.Railway or RoadClass.Path or RoadClass.Track) && (s.Flags & RoadFlags.Bridge) == 0;
                for (int i = 0; i + 1 < s.PointCount; i++)
                {
                    var (a, b) = (P(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]), P(s.Points[i * 3 + 3], s.Points[i * 3 + 4], s.Points[i * 3 + 5]));
                    bars.Add(new(a.At, b.At, s.Width / 2 + Kerb, Math.Min(a.Up, b.Up), street));
                }
            }
            foreach (var l in tile.LinearProps)
                for (int i = 0; i + 7 < l.Points.Length; i += 4)
                {
                    var (a, b) = (P(l.Points[i], l.Points[i + 1], l.Points[i + 2]), P(l.Points[i + 4], l.Points[i + 5], l.Points[i + 6]));
                    bars.Add(new(a.At, b.At, Post, Math.Min(a.Up, b.Up), false));
                }
            foreach (var p in tile.PointProps) if (P(p.X, p.Y, p.Z) is var q) bars.Add(new(q.At, q.At, Post, q.Up, false));
        }
        foreach (var t in leaves.Sections(key, LeafKind.Trees)?.Trees ?? []) if (P(t.X, t.Y, t.Z) is var q) bars.Add(new(q.At, q.At, Trunk, q.Up, false));
        foreach (var b in leaves.StreetOf(key).Buildings?.Buildings ?? [])
        {
            if (b.TriangleCount == 0) continue;
            var t = Enumerable.Range(0, b.Triangles.Length / 3).Select(k => P(b.Triangles[k * 3], b.Triangles[k * 3 + 1], b.Triangles[k * 3 + 2])).ToList();
            // (a deck's solid gave way to its shape; many have no number)
            var middle = new SitePoint((t.Min(q => q.At.X) + t.Max(q => q.At.X)) / 2, (t.Min(q => q.At.Y) + t.Max(q => q.At.Y)) / 2);
            if (site.Landside.Forecourts.Any(c => !c.Open && c.Egid == b.Egid && c.At.DistanceTo(middle) < 1)) continue;
            double low = t.Min(q => q.Up);
            for (int k = 0; k + 2 < t.Count; k += 3) walls.Add((t[k].At, t[k + 1].At, t[k + 2].At, low));
        }
        return new(content.Heights is { } h ? Surface(h) : null, bays, bars, walls);
    }

    /// <summary>One car park's ground and what stands on it.</summary>
    private sealed class Place : IParkingGround
    {
        private const double Reach = 40;
        private readonly AirportSite _site;
        private readonly Dictionary<CubeKey, Leaf> _held;
        private readonly List<Bar> _bars;
        private readonly List<(SitePoint A, SitePoint B, SitePoint C, double Low)> _walls;
        private readonly List<ForecourtShape> _decks;

        /// <summary>Somebody painted its bays already, most of them.</summary>
        public bool Marked { get; }

        public Place(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid, Dictionary<CubeKey, Leaf> held, SiteArea area)
        {
            (_site, _held) = (site, held);
            var (x0, x1, y0, y1) = Box(area.Outer, Reach);
            var keys = new HashSet<CubeKey>();
            for (double x = x0; x < x1 + Reach; x += Reach)
                for (double y = y0; y < y1 + Reach; y += Reach) keys.Add(KeyAt(new(Math.Min(x, x1), Math.Min(y, y1))));
            foreach (var key in keys) if (!held.ContainsKey(key)) held[key] = Read(site, leaves, laid, key);
            bool In(params SitePoint[] p) => p.Max(q => q.X) > x0 && p.Min(q => q.X) < x1 && p.Max(q => q.Y) > y0 && p.Min(q => q.Y) < y1;
            Marked = keys.Sum(k => held[k].Bays.Count(b => SiteGeometry.Contains(area, b))) > SiteGeometry.AreaOf(area) / Each * Enough;
            _bars = [.. keys.SelectMany(k => held[k].Bars).Where(b => In(b.A, b.B))];
            _walls = [.. keys.SelectMany(k => held[k].Walls).Where(w => In(w.A, w.B, w.C))];
            _decks = [.. site.Landside.Forecourts.Select(c => ForecourtLeaves.ShapeOf(site, c))];
        }

        private CubeKey KeyAt(SitePoint p) { var g = _site.ToGeo(p); return LeafFrames.LeafAt(g.Lat, g.Lon); }

        /// <summary>The ground over the airport's plane.</summary>
        public double Ground(double e, double n)
        {
            var key = KeyAt(new(e, n));
            if (!_held.TryGetValue(key, out var leaf) || leaf.Ground == null) return double.NaN;
            var (anchor, plane) = (key.Anchor, _site.Frame());
            var (x, _, z) = anchor.ToLocal(plane.ToEcef(e, 0, -n));
            float up = At(leaf.Ground, x, z);
            return float.IsNaN(up) ? double.NaN : plane.ToLocal(anchor.ToEcef(x, up, z)).Item2;
        }

        public bool Occupied(double e, double n)
        {
            var p = new SitePoint(e, n);
            double free = Ground(e, n) + Head;
            return _bars.Any(b => b.Low < free && SiteGeometry.Project(p, b.A, b.B).At.DistanceTo(p) < b.Half)
                || _walls.Any(w => w.Low < free && Touches(w.A, w.B, w.C, p))
                || _decks.Any(d => d.OnDeck(p, 1))
                || _site.Terminals.Any(t => t.Outline.Outer.Count >= 3 && SiteGeometry.InRing(t.Outline.Outer, p));
        }

        private static bool Touches(SitePoint a, SitePoint b, SitePoint c, SitePoint p)
        {
            if (p.X < Math.Min(a.X, Math.Min(b.X, c.X)) - Wall || p.X > Math.Max(a.X, Math.Max(b.X, c.X)) + Wall
                || p.Y < Math.Min(a.Y, Math.Min(b.Y, c.Y)) - Wall || p.Y > Math.Max(a.Y, Math.Max(b.Y, c.Y)) + Wall) return false;
            double i = SiteGeometry.Cross(b - a, p - a), j = SiteGeometry.Cross(c - b, p - b), k = SiteGeometry.Cross(a - c, p - c);
            if (Math.Abs(SiteGeometry.Cross(b - a, c - a)) > 0.01 && (i >= 0 && j >= 0 && k >= 0 || i <= 0 && j <= 0 && k <= 0)) return true;
            return new[] { (a, b), (b, c), (c, a) }.Any(s => SiteGeometry.Project(p, s.Item1, s.Item2).At.DistanceTo(p) < Wall);
        }

        /// <summary>The streets past it, each stretch by its point nearest to the middle: its rows run along the nearest.</summary>
        public List<ParkingPlanner.Border> Borders(SitePoint middle) =>
        [
            .. _bars.Where(b => b.Street && b.A.DistanceTo(b.B) > 1).Select(b => (Bar: b, SiteGeometry.Project(middle, b.A, b.B).At))
                .Where(b => b.At.DistanceTo(middle) < Reach).OrderBy(b => b.At.DistanceTo(middle)).Take(12)
                .Select(b => new ParkingPlanner.Border(b.At.X, b.At.Y, Math.Atan2(b.Bar.B.Y - b.Bar.A.Y, b.Bar.B.X - b.Bar.A.X), 0, b.Bar.Half, false)),
        ];
    }

    private static (double X0, double X1, double Y0, double Y1) Box(List<SitePoint> ring, double more) =>
        (ring.Min(p => p.X) - more, ring.Max(p => p.X) + more, ring.Min(p => p.Y) - more, ring.Max(p => p.Y) + more);
}
