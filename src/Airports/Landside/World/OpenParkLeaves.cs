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
/// The bays of an airport's open car parks (<see cref="OpenParks"/>, #3266) and their even ground (<see cref="ParkGround"/>, #3363): planned as a
/// region is read, between the streets, houses, trees and posts it has there, and laid as a leaf is read, on the server and on every client alike. Any thread.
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
    /// <summary>What is this near the ground's height lies or stands on it and moves with it, metres.</summary>
    private const double Same = 1;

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

    /// <summary>The car parks are even and paved, whatever the survey has there.</summary>
    public static void Dress(CubeLeafContent leaf)
    {
        if (leaf.Heights == null) return;
        foreach (var (site, park, lot) in Near(leaf.Key)) if (lot.Ground is { } even) Even(leaf, site.Frame(), park.Area, even);
        Pave(leaf);
    }

    private static void Even(CubeLeafContent leaf, EnuFrame plane, SiteArea area, ParkGround even)
    {
        var ground = leaf.Heights!;
        var anchor = leaf.Key.Anchor;
        var (x0, x1, y0, y1) = Box(area.Outer, ParkGround.Fade);
        // how much higher a place is laid
        double Higher(float x, float y, float z)
        {
            var (e, up, s) = plane.ToLocal(anchor.ToEcef(x, y, z));
            return e < x0 || e > x1 || -s < y0 || -s > y1 ? 0 : even.Settled(area, new(e, -s), up) - up;
        }
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        float[]? heights = null;
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k]) || Higher(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]) is var by && by == 0) continue;
            (heights ??= [.. ground.Heights])[k] += (float)by;
        }
        if (heights == null) return;
        leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
        if (leaf.Trees is not { Count: > 0 } trees) return;
        List<TreeInstance>? moved = null;
        for (int i = 0; i < trees.Count; i++)
            if (trees[i] is var t && Higher(t.X, t.Y, t.Z) is var by && by != 0 && Math.Abs(by) < Same) (moved ??= [.. trees])[i] = t with { Y = t.Y + (float)by };
        if (moved != null) leaf.Trees = moved;
    }

    private static void Pave(CubeLeafContent leaf)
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
        foreach (var (site, park, lot) in Near(leaf))
        {
            var plane = site.Frame();
            if (lot.Ground is { } even) copy = OnEven(copy ?? roads, roads, new(anchor, plane, park.Area, even)) ?? copy;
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

    /// <summary>
    /// A leaf's records with what the road build laid in a car park on its even ground; null where nothing does. Its pads go: each is one
    /// flat plane as long as a row, and the ground, held under them, stood in walls between two (Zurich's P1 on its slope, up to 2.7 m). The
    /// streets stay as they are.
    /// </summary>
    private static RoadTile? OnEven(RoadTile tile, RoadTile raw, Lay lay)
    {
        lay.Pads = [.. raw.AreaProps.Where(a => a.Type == AreaPropType.ParkingPad && a.Vertices.Length >= 9 && lay.Within(a))];
        if (!lay.Reaches(raw)) return null;
        lay.Streets = [.. raw.Segments.Where(s => (s.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0)];
        var moved = LeafRoads.Copy(tile);
        // (their points alone: a lane's transition knows its street by the object)
        var (streets, meetings) = (moved.Segments.Select(s => (float[])s.Points.Clone()).ToList(), moved.Junctions.Select(j => (float[])j.Vertices.Clone()).ToList());
        LeafRecords.Map(moved, lay);
        for (int i = 0; i < streets.Count; i++) streets[i].CopyTo(moved.Segments[i].Points, 0);
        for (int i = 0; i < meetings.Count; i++) meetings[i].CopyTo(moved.Junctions[i].Vertices, 0);
        moved.AreaProps.RemoveAll(a => a.Type == AreaPropType.ParkingPad && lay.Within(a));
        return moved;
    }

    private sealed class Lay(EnuFrame leaf, EnuFrame plane, SiteArea area, ParkGround even) : LeafRecords.IMap
    {
        private readonly (double X0, double X1, double Y0, double Y1) _box = Box(area.Outer, ParkGround.Fade);
        public List<RoadAreaProp> Pads = [];
        public List<RoadSegment> Streets = [];

        private (SitePoint At, double Up) P(float x, float y, float z) { var (e, up, s) = plane.ToLocal(leaf.ToEcef(x, y, z)); return (new(e, -s), up); }

        private bool Near(SitePoint p) => p.X > _box.X0 && p.X < _box.X1 && p.Y > _box.Y0 && p.Y < _box.Y1;

        public bool Within(RoadAreaProp a)
        {
            int n = a.Vertices.Length / 3;
            float Mean(int c) => Enumerable.Range(0, n).Average(i => a.Vertices[i * 3 + c]);
            return SiteGeometry.InRing(area.Outer, P(Mean(0), Mean(1), Mean(2)).At);
        }

        public bool Reaches(RoadTile t) => Pads.Count > 0 || t.Parking.Any(b => Near(P(b.X, b.Y, b.Z).At)) || t.PointProps.Any(b => Near(P(b.X, b.Y, b.Z).At))
            || t.AreaProps.Any(a => a.Vertices.Length > 2 && Near(P(a.Vertices[0], a.Vertices[1], a.Vertices[2]).At))
            || t.LinearProps.Any(l => Enumerable.Range(0, l.Points.Length / 4).Any(i => Near(P(l.Points[i * 4], l.Points[i * 4 + 1], l.Points[i * 4 + 2]).At)));

        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (at, up) = P(x, y, z);
            if (!Near(at) || even.At(at) is var to && double.IsNaN(to)) return (x, y, z);
            // on a pad: as far over the ground as it was over that
            foreach (var pad in Pads) if (HeightOn(pad, x, z) is { } flat && System.Math.Abs(y - flat) < Same) return (x, (float)(y + to - up + (y - flat)), z);
            if (System.Math.Abs(to - up) > Same || ParkGround.Part(area, at) is var part && part <= 0) return (x, y, z);
            foreach (var s in Streets)
                for (int i = 0; i + 1 < s.PointCount; i++)
                    if (SiteGeometry.Project(new(x, z), new(s.Points[i * 3], s.Points[i * 3 + 2]), new(s.Points[i * 3 + 3], s.Points[i * 3 + 5])).At.DistanceTo(new(x, z)) < s.Width / 2 + 0.1) return (x, y, z);
            return (x, (float)(y + (to - up) * part), z);
        }

        /// <summary>A pad's height over a place, 0.1 m past its edge too (a line lies on it); null elsewhere.</summary>
        private static double? HeightOn(RoadAreaProp pad, float x, float z)
        {
            var (v, ix) = (pad.Vertices, pad.Indices);
            for (int t = 0; t + 2 < ix.Length; t += 3)
            {
                int a = ix[t] * 3, b = ix[t + 1] * 3, c = ix[t + 2] * 3;
                double det = (double)(v[b + 2] - v[c + 2]) * (v[a] - v[c]) + (double)(v[c] - v[b]) * (v[a + 2] - v[c + 2]);
                if (System.Math.Abs(det) < 1e-9) continue;
                double i = ((double)(v[b + 2] - v[c + 2]) * (x - v[c]) + (double)(v[c] - v[b]) * (z - v[c + 2])) / det;
                double j = ((double)(v[c + 2] - v[a + 2]) * (x - v[c]) + (double)(v[a] - v[c]) * (z - v[c + 2])) / det;
                const double slack = 0.02;
                if (i >= -slack && j >= -slack && i + j <= 1 + slack) return i * v[a + 1] + j * v[b + 1] + (1 - i - j) * v[c + 1];
            }
            return null;
        }

        public float Godot(float heading, float x, float y, float z) => heading;
        public float Math(float angle, float x, float y, float z) => angle;
    }

    private static LeafSurface Surface(CubeTile tile) => new(CubeGeometry.Vertices(tile.Key, tile.Bits, tile.Heights), tile.Side);
    private static float At(LeafSurface ground, double x, double z) => ground.At((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));

    // ---- found as a region is read ---------------------------------------------------------------

    /// <summary>
    /// The open car parks of a region folder's airport: the even ground of each, and the rows of those nobody marked, or only a corner of.
    /// </summary>
    /// <param name="laid">A leaf's streets as the lanes to the kerbs leave them.</param>
    public static List<SiteParkLot> Find(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid)
    {
        var lots = new List<SiteParkLot>();
        var held = new System.Collections.Concurrent.ConcurrentDictionary<CubeKey, Leaf>();
        var decks = site.Landside.Forecourts.Select(c => ForecourtLeaves.ShapeOf(site, c)).ToList();
        // (a car park may be mapped twice, one in the other)
        var taken = site.Landside.Forecourts.SelectMany(c => c.Parks).Select(p => p.Area).ToList();
        var parks = site.Landside.CarParks.Where(OpenParks.Open).OrderByDescending(p => SiteGeometry.AreaOf(p.Area)).ToList();
        var near = parks.Select(p => Box(p.Area.Outer, Place.Reach)).ToList();
        var keys = parks.SelectMany(p => Place.Keys(site, p.Area)).ToHashSet();
        System.Threading.Tasks.Parallel.ForEach(keys, key => held[key] = Read(site, leaves, laid, near, key));
        // each by itself, all at once: the grounds, then the bays between the streets as they lie on all of them; then in order, the largest first
        var (places, made) = (new Place?[parks.Count], new SiteParkLot?[parks.Count]);
        System.Threading.Tasks.Parallel.For(0, parks.Count, i =>
        {
            if (taken.Any(t => Same(t, parks[i].Area, SiteGeometry.Centroid(parks[i].Area.Outer)))) return;
            places[i] = new Place(site, held, decks, parks[i].Area);
        });
        // (as they are before any street banks them: each is banked beside the others below, and what one sees of its neighbours is not to hang on who came first)
        var evens = Array.ConvertAll(places, p => p?.Even);
        var streets = keys.ToDictionary(k => k, k => new Lazy<RoadTile?>(() => Evened(k)));
        foreach (var key in keys) held[key].Blend = new(() => LeafRoadBlend.For(key, streets[key].Value, k => streets.GetValueOrDefault(k)?.Value));
        System.Threading.Tasks.Parallel.For(0, parks.Count, i =>
        {
            if (places[i] is not { } ground) return;
            ground.Bank();
            var middle = SiteGeometry.Centroid(parks[i].Area.Outer);
            var plan = (ground.Marked ? new() { Park = parks[i].Id } : OpenParks.Plan(parks[i], ground.Borders(middle), ground));
            if (plan is not { } lot) return;
            lot.Ground = ground.Even;
            made[i] = lot;
        });
        var laidOut = new List<SiteArea>();
        for (int i = 0; i < parks.Count; i++)
        {
            if (made[i] is not { } lot || SiteGeometry.Centroid(parks[i].Area.Outer) is var middle && laidOut.Any(t => Same(t, parks[i].Area, middle))) continue;
            lots.Add(lot);
            laidOut.Add(parks[i].Area);
        }
        // a leaf's streets as the game has them on the even grounds
        RoadTile? Evened(CubeKey key)
        {
            if (laid(key) is not { } all) return null;
            var roads = Beside(all, key.Anchor, site.Frame(), near);
            var (x, _, z) = site.Frame().ToLocal(key.Anchor.ToEcef(0, 0, 0));
            RoadTile? copy = null;
            for (int i = 0; i < parks.Count; i++)
                if (evens[i] is { } even && Reaches(parks[i].Area, new(x, -z), LeafReach)) copy = OnEven(copy ?? roads, roads, new(key.Anchor, site.Frame(), parks[i].Area, even)) ?? copy;
            return copy ?? roads;
        }
        static bool Same(SiteArea t, SiteArea park, SitePoint middle) => t.Outer.SequenceEqual(park.Outer) || SiteGeometry.Contains(t, middle);
        return lots;
    }

    /// <summary>What of a leaf's streets shapes the ground in some boxes (a bank ends within some metres); the records are the tile's own.</summary>
    private static RoadTile Beside(RoadTile t, EnuFrame anchor, EnuFrame plane, List<(double X0, double X1, double Y0, double Y1)> near)
    {
        bool In(float[] v, int of = 3)
        {
            var (x0, x1, y0, y1) = (double.MaxValue, double.MinValue, double.MaxValue, double.MinValue);
            for (int i = 0; i + 2 < v.Length; i += of)
            {
                var (e, _, s) = plane.ToLocal(anchor.ToEcef(v[i], v[i + 1], v[i + 2]));
                (x0, x1, y0, y1) = (Math.Min(x0, e), Math.Max(x1, e), Math.Min(y0, -s), Math.Max(y1, -s));
            }
            return near.Exists(n => x1 > n.X0 && x0 < n.X1 && y1 > n.Y0 && y0 < n.Y1);
        }
        var segments = t.Segments.Where(s => In(s.Points)).ToList();
        var kept = segments.ToHashSet<RoadSegment>(ReferenceEqualityComparer.Instance);
        return new RoadTile
        {
            Id = t.Id, Version = t.Version, Flags = t.Flags, Profile = t.Profile, Segments = segments, Transitions = [.. t.Transitions.Where(c => kept.Contains(c.Segment))],
            Junctions = [.. t.Junctions.Where(j => In(j.Vertices))], AreaProps = [.. t.AreaProps.Where(a => In(a.Vertices))], LinearProps = [.. t.LinearProps.Where(l => In(l.Points, 4))],
        };
    }

    /// <summary>A leaf on the airport's plane: its ground, its bays and what stands on it.</summary>
    private sealed record Leaf(LeafSurface? Ground, List<SitePoint> Bays, List<Bar> Bars, List<(SitePoint A, SitePoint B, SitePoint C, double Low)> Walls)
    {
        /// <summary>What its streets make of the ground beside them; null: nothing.</summary>
        public Lazy<LeafRoadBlend.Bands?> Blend { get; set; } = new((LeafRoadBlend.Bands?)null);
    }

    /// <summary>A stretch of a street, a fence, a post or a trunk.</summary>
    /// <param name="Way">Of any street or path, on the ground or up to it.</param>
    private readonly record struct Bar(SitePoint A, SitePoint B, double Half, double Low, bool Street, bool Way = false);

    /// <param name="near">The boxes round the car parks: a house in none of them stands in nobody's way.</param>
    private static Leaf Read(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid, List<(double X0, double X1, double Y0, double Y1)> near, CubeKey key)
    {
        var (anchor, plane) = (key.Anchor, site.Frame());
        (SitePoint At, double Up) P(double x, double y, double z) { var (e, up, s) = plane.ToLocal(anchor.ToEcef(x, y, z)); return (new(e, -s), up); }
        var stands = leaves.Sections(key, LeafKind.Heights, LeafKind.Trees, LeafKind.Buildings);
        // (the leaf itself may be another's)
        var content = new CubeLeafContent { Key = key, Heights = stands?.Heights };
        LaneGround.Dress(content, site, Asked);
        ForecourtLeaves.Dress(content, site, Asked);
        bool Asked(SitePoint p) => near.Exists(n => p.X > n.X0 && p.X < n.X1 && p.Y > n.Y0 && p.Y < n.Y1);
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
                    bars.Add(new(a.At, b.At, s.Width / 2 + Kerb, Math.Min(a.Up, b.Up), street, (s.Flags & RoadFlags.Bridge) == 0));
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
        foreach (var t in stands?.Trees ?? []) if (P(t.X, t.Y, t.Z) is var q) bars.Add(new(q.At, q.At, Trunk, q.Up, false));
        foreach (var b in stands?.Buildings?.Buildings ?? [])
        {
            if (b.TriangleCount == 0) continue;
            var (min, max) = StreetPassages.Box(b);
            var (mid, half) = (P((min.X + max.X) / 2, b.MinY, (min.Y + max.Y) / 2).At, (max - min).Length() / 2);
            if (!near.Any(n => mid.X > n.X0 - half && mid.X < n.X1 + half && mid.Y > n.Y0 - half && mid.Y < n.Y1 + half)) continue;
            var t = Enumerable.Range(0, b.Triangles.Length / 3).Select(k => P(b.Triangles[k * 3], b.Triangles[k * 3 + 1], b.Triangles[k * 3 + 2])).ToList();
            // (a deck's solid gave way to its shape; many have no number)
            if (site.Landside.Forecourts.Any(c => !c.Open && c.Egid == b.Egid && c.At.DistanceTo(ForecourtLeaves.Middle(b, anchor, plane)) < 1)) continue;
            double low = t.Min(q => q.Up);
            for (int k = 0; k + 2 < t.Count; k += 3) walls.Add((t[k].At, t[k + 1].At, t[k + 2].At, low));
        }
        return new(content.Heights is { } h ? Surface(h) : null, bays, bars, walls);
    }

    /// <summary>One car park's ground and what stands on it.</summary>
    private sealed class Place : IParkingGround
    {
        public const double Reach = 40;
        /// <summary>Where a street takes the even ground this much further up or down with it lies no bay, metres.</summary>
        private const double Banked = 0.1;
        private readonly AirportSite _site;
        private readonly IReadOnlyDictionary<CubeKey, Leaf> _held;
        private readonly List<Bar> _bars;
        // what stands near a place, by its cell: a car park asks some 100,000 times
        private readonly Dictionary<(int, int), (List<Bar> Bars, List<(SitePoint A, SitePoint B, SitePoint C, double Low)> Walls)> _cells = new();
        private readonly List<ForecourtShape> _decks;
        private readonly List<List<SitePoint>> _terminals;

        /// <summary>What it is laid on; null: the survey's.</summary>
        public ParkGround? Even { get; private set; }

        /// <summary>Its even ground as the streets on it leave it (<see cref="ParkGround.Banked"/>); asked before the first bay.</summary>
        public void Bank() => Even = Even?.Banked((p, up) => Blended(p, up) ?? up);

        /// <summary>Somebody painted its bays already, most of them.</summary>
        public bool Marked { get; }

        /// <summary>The leaves a car park and what is round it lie in.</summary>
        public static HashSet<CubeKey> Keys(AirportSite site, SiteArea area)
        {
            var (x0, x1, y0, y1) = Box(area.Outer, Reach);
            var keys = new HashSet<CubeKey>();
            for (double x = x0; x < x1 + Reach; x += Reach)
                for (double y = y0; y < y1 + Reach; y += Reach) keys.Add(KeyAt(site, new(Math.Min(x, x1), Math.Min(y, y1))));
            return keys;
        }

        /// <param name="held">What was read of its <see cref="Keys"/>.</param>
        public Place(AirportSite site, IReadOnlyDictionary<CubeKey, Leaf> held, List<ForecourtShape> decks, SiteArea area)
        {
            (_site, _held) = (site, held);
            var (x0, x1, y0, y1) = Box(area.Outer, Reach);
            var keys = Keys(site, area);
            bool In(params SitePoint[] p) => p.Max(q => q.X) > x0 && p.Min(q => q.X) < x1 && p.Max(q => q.Y) > y0 && p.Min(q => q.Y) < y1;
            Marked = keys.Sum(k => held[k].Bays.Count(b => SiteGeometry.Contains(area, b))) > SiteGeometry.AreaOf(area) / Each * Enough;
            _bars = [.. keys.SelectMany(k => held[k].Bars).Where(b => In(b.A, b.B))];
            foreach (var b in _bars) foreach (var c in Cells(b.Half + Square, b.A, b.B)) c.Bars.Add(b);
            foreach (var w in keys.SelectMany(k => held[k].Walls).Where(w => In(w.A, w.B, w.C))) foreach (var c in Cells(Wall + Square, w.A, w.B, w.C)) c.Walls.Add(w);
            _decks = decks;
            _terminals = [.. site.Terminals.Select(t => t.Outline.Outer).Where(r => r.Count >= 3 && Box(r, 0) is var b && b.X1 > x0 && b.X0 < x1 && b.Y1 > y0 && b.Y0 < y1)];
            Even = ParkGround.Of(area, Survey, Other);

            IEnumerable<(List<Bar> Bars, List<(SitePoint A, SitePoint B, SitePoint C, double Low)> Walls)> Cells(double round, params SitePoint[] p)
            {
                var (a0, b0) = Cell(new(Math.Max(x0, p.Min(q => q.X) - round), Math.Max(y0, p.Min(q => q.Y) - round)));
                var (a1, b1) = Cell(new(Math.Min(x1, p.Max(q => q.X) + round), Math.Min(y1, p.Max(q => q.Y) + round)));
                for (int b = b0; b <= b1; b++)
                    for (int a = a0; a <= a1; a++)
                    {
                        if (!_cells.TryGetValue((a, b), out var c)) _cells[(a, b)] = c = ([], []);
                        yield return c;
                    }
            }
        }

        private static (int, int) Cell(SitePoint p) => ((int)Math.Floor(p.X / 5), (int)Math.Floor(p.Y / 5));

        /// <summary>A ground of its own: a deck's, a terminal's, a street's that goes up or down from here.</summary>
        private bool Other(SitePoint p)
        {
            if (_decks.Any(d => d.OnDeck(p, 3))) return true;
            if (_terminals.Any(t => SiteGeometry.InRing(t, p) || SiteGeometry.NearestOnRing(t, p).Distance < TerminalGround.Blend)) return true;
            if (!_cells.TryGetValue(Cell(p), out var c)) return false;
            double up = Survey(p);
            return c.Bars.Any(b => b.Way && b.Low < up + Head && Math.Abs(b.Low - up) > Same && SiteGeometry.Project(p, b.A, b.B).At.DistanceTo(p) < b.Half);
        }

        private static CubeKey KeyAt(AirportSite site, SitePoint p) { var g = site.ToGeo(p); return LeafFrames.LeafAt(g.Lat, g.Lon); }

        /// <summary>The ground over the airport's plane.</summary>
        public double Ground(double e, double n) => Even is { } even ? even.At(new(e, n)) : Survey(new(e, n));

        private double Survey(SitePoint p)
        {
            var (key, e, n) = (KeyAt(_site, p), p.X, p.Y);
            if (!_held.TryGetValue(key, out var leaf) || leaf.Ground == null) return double.NaN;
            var (anchor, plane) = (key.Anchor, _site.Frame());
            var (x, _, z) = anchor.ToLocal(plane.ToEcef(e, 0, -n));
            float up = At(leaf.Ground, x, z);
            return float.IsNaN(up) ? double.NaN : plane.ToLocal(anchor.ToEcef(x, up, z)).Item2;
        }

        // squares of the ground with nothing near them (1) or something (2): most of the asking ends there
        private readonly Dictionary<(int, int), byte> _squares = new();
        /// <summary>Half a square's diagonal, and how far apart the ground's points are, metres.</summary>
        private const double Square = 1.42, Point = 1.2;

        public bool Occupied(double e, double n)
        {
            var at = ((int)Math.Floor(e / 2), (int)Math.Floor(n / 2));
            if (!_squares.TryGetValue(at, out byte was))
                _squares[at] = was = new SitePoint(at.Item1 * 2 + 1, at.Item2 * 2 + 1) is var middle && OnBank(middle) ? (byte)3 : Near(middle, Square) ? (byte)2 : (byte)1;
            return was == 3 || was == 2 && Near(new(e, n), 0);
        }

        /// <summary>Whether a street at another height takes the ground of a square with it, as <see cref="LeafRoadBlend"/> does before anyone stands on it.</summary>
        private bool OnBank(SitePoint middle)
        {
            const double reach = 1 + Point;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    var p = new SitePoint(middle.X + i * reach, middle.Y + j * reach);
                    double up = Ground(p.X, p.Y);
                    if (!double.IsNaN(up) && Blended(p, up) is { } to && Math.Abs(to - up) > Banked) return true;
                }
            return false;
        }

        /// <summary>The height the streets give a place at this one; null where no leaf is held.</summary>
        private double? Blended(SitePoint p, double up)
        {
            var key = KeyAt(_site, p);
            if (!_held.TryGetValue(key, out var leaf) || leaf.Blend.Value is not { } bands) return null;
            var (x, y, z) = key.Anchor.ToLocal(_site.Frame().ToEcef(p.X, up, -p.Y));
            float[] at = [(float)x, (float)y, (float)z];
            LeafRoadBlend.Apply(at, bands, 0);
            return up + at[1] - y;
        }

        /// <summary>Whether something stands within so much of a place; with <paramref name="round"/> 0, in its way.</summary>
        private bool Near(SitePoint p, double round)
        {
            double up = Ground(p.X, p.Y);
            if (double.IsNaN(up)) return true;
            if (_cells.TryGetValue(Cell(p), out var c))
            {
                foreach (var b in c.Bars)
                {
                    if (round == 0 && !b.Way && b.Low >= up + Head) continue;
                    if (SiteGeometry.Project(p, b.A, b.B).At.DistanceTo(p) < b.Half + round) return true;
                }
                foreach (var w in c.Walls) if ((round > 0 || w.Low < up + Head) && Touches(w.A, w.B, w.C, p, Wall + round)) return true;
            }
            foreach (var d in _decks) if (d.OnDeck(p, 1 + (float)round)) return true;
            foreach (var t in _terminals) if (SiteGeometry.InRing(t, p) || round > 0 && SiteGeometry.NearestOnRing(t, p).Distance < round) return true;
            return false;
        }

        private static bool Touches(SitePoint a, SitePoint b, SitePoint c, SitePoint p, double wall)
        {
            if (p.X < Math.Min(a.X, Math.Min(b.X, c.X)) - wall || p.X > Math.Max(a.X, Math.Max(b.X, c.X)) + wall
                || p.Y < Math.Min(a.Y, Math.Min(b.Y, c.Y)) - wall || p.Y > Math.Max(a.Y, Math.Max(b.Y, c.Y)) + wall) return false;
            double i = SiteGeometry.Cross(b - a, p - a), j = SiteGeometry.Cross(c - b, p - b), k = SiteGeometry.Cross(a - c, p - c);
            if (Math.Abs(SiteGeometry.Cross(b - a, c - a)) > 0.01 && (i >= 0 && j >= 0 && k >= 0 || i <= 0 && j <= 0 && k <= 0)) return true;
            return new[] { (a, b), (b, c), (c, a) }.Any(s => SiteGeometry.Project(p, s.Item1, s.Item2).At.DistanceTo(p) < wall);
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
