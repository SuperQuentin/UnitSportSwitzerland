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
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.World;

namespace UnitSport.Airports.Landside;

/// <summary>
/// The covered forecourts (<see cref="Forecourts"/>, #3192) as leaves are read: the survey's closed solid gives way to a
/// <see cref="ForecourtShape"/>, the upper streets lie on its deck without a bridge of their own, and the ground below it comes down to
/// the lower streets. The shape is a building of the leaf, so it is drawn, solid and in the far view alike, on the server and on every
/// client. Any thread.
/// </summary>
public static class ForecourtLeaves
{
    /// <summary>What lies this near a street's height is that street's, metres.</summary>
    private const double Same = 1.2, LeafReach = 600, Same0 = 1;
    /// <summary>An upper street's stretch on or off a deck is this long at least.</summary>
    private const float Stretch = 4, Edge = 0.3f, Bank = 6, Level = 0.6f, Thin = 4, Spike = 0.3f;

    private sealed record Built(ForecourtShape Shape, SitePoint Middle, double Radius);
    private static readonly ConditionalWeakTable<SiteForecourt, Built> Shapes = new();

    private static Built Of(AirportSite site, SiteForecourt court) => Shapes.GetValue(court, c =>
    {
        var shape = new ForecourtShape(c, [.. site.Terminals.Select(t => t.Outline)]);
        var all = c.Decks.SelectMany(d => d.Outer).Append(c.At).ToList();
        var mid = new SitePoint((all.Min(p => p.X) + all.Max(p => p.X)) / 2, (all.Min(p => p.Y) + all.Max(p => p.Y)) / 2);
        return new(shape, mid, all.Max(p => p.DistanceTo(mid)) + 100);
    });

    public static ForecourtShape ShapeOf(AirportSite site, SiteForecourt court) => Of(site, court).Shape;

    /// <summary>The forecourts near a leaf, of the airports whose terminals stand.</summary>
    private static IEnumerable<(AirportSite Site, SiteForecourt Court, ForecourtShape Shape)> Near(CubeKey leaf) => Near(leaf, TerminalGround.Places.Select(p => p.Site).Distinct());

    private static IEnumerable<(AirportSite Site, SiteForecourt Court, ForecourtShape Shape)> Near(CubeKey leaf, IEnumerable<AirportSite> sites)
    {
        foreach (var site in sites)
        {
            if (site.Landside.Forecourts.Count == 0) continue;
            var (x, _, z) = site.Frame().ToLocal(leaf.Anchor.ToEcef(0, 0, 0));
            foreach (var c in site.Landside.Forecourts)
                if (Of(site, c) is var b && b.Middle.DistanceTo(new(x, -z)) < b.Radius + LeafReach) yield return (site, c, b.Shape);
        }
    }

    // ---- the solid and the ground ----------------------------------------------------------------

    public static void Dress(CubeLeafContent leaf)
    {
        foreach (var site in TerminalGround.Places.Select(p => p.Site).Distinct()) Dress(leaf, site);
    }

    /// <param name="where">The part of the ground that is asked for; null: all.</param>
    public static void Dress(CubeLeafContent leaf, AirportSite of, Func<SitePoint, bool>? where = null)
    {
        foreach (var (site, court, shape) in Near(leaf.Key, [of]))
        {
            Replace(leaf, site, court, shape);
            Lower(leaf, site, court, shape, where);
        }
    }

    private static void Replace(CubeLeafContent leaf, AirportSite site, SiteForecourt court, ForecourtShape shape)
    {
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        if (court.Open)
        {
            // no solid whose leaf it is: each leaf has what lies in it
            var mine = new List<Vector3>();
            for (int k = 0; k + 2 < shape.Faces.Count; k += 3)
                if ((shape.Faces[k] + shape.Faces[k + 1] + shape.Faces[k + 2]) / 3 is var mid && CubeKey.FromEcef(plane.ToEcef(mid.X, 0, mid.Z), leaf.Key.Level) == leaf.Key)
                    mine.AddRange([shape.Faces[k], shape.Faces[k + 1], shape.Faces[k + 2]]);
            if (Local(mine) is { Length: > 0 } part)
            {
                var own = leaf.Buildings ?? new BuildingTile { Id = default, Buildings = [], Profile = leaf.Profile };
                leaf.Buildings = own.With([.. own.Buildings, new Building { Kind = BuildingKind.Garage, MinY = Tall(part).Min, MaxY = Tall(part).Max, Triangles = part, Lining = part.Length / 9 }]);
            }
            return;
        }
        if (leaf.Buildings is not { } tile) return;
        int i = tile.Buildings.FindIndex(b => b.Egid == court.Egid && b.TriangleCount > 0 && Middle(b, anchor, plane).DistanceTo(court.At) < Same0);
        if (i < 0) return;
        float[] Local(List<Vector3> faces)
        {
            var t = new float[faces.Count * 3];
            for (int k = 0; k < faces.Count; k++)
            {
                var (x, y, z) = anchor.ToLocal(plane.ToEcef(faces[k].X, faces[k].Y, faces[k].Z));
                (t[k * 3], t[k * 3 + 1], t[k * 3 + 2]) = ((float)x, (float)y, (float)z);
            }
            return t;
        }
        static (float Min, float Max) Tall(float[] t) => (Enumerable.Range(0, t.Length / 3).Min(k => t[k * 3 + 1]), Enumerable.Range(0, t.Length / 3).Max(k => t[k * 3 + 1]));
        var (old, list) = (tile.Buildings[i], new List<Building>(tile.Buildings));
        list.RemoveAt(i);
        if (Local(shape.Faces) is { Length: > 0 } open)
            // all of it a lining: masonry without windows, a door or rooms (#3056)
            list.Add(new Building { Kind = BuildingKind.Garage, YearBuilt = old.YearBuilt, MinY = Tall(open).Min, MaxY = Tall(open).Max, Triangles = open, Lining = open.Length / 9 });
        foreach (var house in shape.Houses)
            if (Local(house) is { Length: > 0 } t)
                list.Add(new Building { Kind = BuildingKind.Commercial, Egid = old.Egid, YearBuilt = old.YearBuilt, MinY = Tall(t).Min, MaxY = Tall(t).Max, Triangles = t });
        leaf.Buildings = tile.With(list);
    }

    internal static SitePoint Middle(Building b, EnuFrame anchor, EnuFrame plane)
    {
        var (min, max) = StreetPassages.Box(b);
        var (x, _, z) = plane.ToLocal(anchor.ToEcef((min.X + max.X) / 2, b.MinY, (min.Y + max.Y) / 2));
        return new(x, -z);
    }

    private static float Lowest(ReadOnlySpan<float> of)
    {
        float low = of[0];
        foreach (float h in of) if (h < low) low = h;
        return low;
    }

    /// <summary>A survey draws the ground up to the upper street: under the deck it is the lower level's.</summary>
    private static void Lower(CubeLeafContent leaf, AirportSite site, SiteForecourt court, ForecourtShape shape, Func<SitePoint, bool>? where)
    {
        if (leaf.Heights is not { } ground || shape.Deck.Count == 0) return;
        var (anchor, plane) = (leaf.Key.Anchor, site.Frame());
        var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
        float[]? heights = null;
        // nothing grows below: where a survey from above has green there, it is as paved as the streets
        var cover = leaf.Cover is { } c && c.Length >= ground.Side * ground.Side ? c : null;
        byte[]? paved = null;
        var beside = new List<(int K, SitePoint At)>();
        // (most of a leaf is far from the deck)
        var (min, max) = shape.Deck.Aggregate((shape.Deck[0].Min, shape.Deck[0].Max), (b, d) => (b.Min.Min(d.Min), b.Max.Max(d.Max)));
        for (int k = 0; k < ground.Side * ground.Side; k++)
        {
            if (float.IsNaN(ground.Heights[k])) continue;
            var (x, y, z) = plane.ToLocal(anchor.ToEcef(v[k * 3], v[k * 3 + 1], v[k * 3 + 2]));
            var p = new SitePoint(x, -z);
            if (ForecourtShape.Flat(p) is var flat && (flat.X < min.X - Bank || flat.X > max.X + Bank || flat.Y < min.Y - Bank || flat.Y > max.Y + Bank)) continue;
            if (where?.Invoke(p) == false || shape.Past(p, Bank) is not { } past) continue;
            if (past == 0 && cover != null && cover[k] is not ((byte)CoverClass.Water or (byte)CoverClass.PavedArea or (byte)CoverClass.Runway)) (paved ??= [.. cover])[k] = (byte)CoverClass.PavedArea;
            if (past > 0)
            {
                beside.Add((k, p));
                // the strip of green left between the deck and a street below
                if (cover != null && cover[k] == (byte)CoverClass.Open && court.Lower.Any(l => l.Near(p).Far < l.Half + Bank)) (paved ??= [.. cover])[k] = (byte)CoverClass.PavedArea;
            }
            double low = shape.Low(p);
            // no lower street near, or a deck that lies on the ground: the ground stays under its slab
            if (double.IsNaN(low)) { if (past > 0) continue; low = shape.High(p) - ForecourtShape.Slab - 0.1; }
            // beside it a bank, from a step off its edge: the survey has the deck's height there too
            double to = low + Math.Max(0, past - 1);
            if (y > to) (heights ??= [.. ground.Heights])[k] += (float)(to - y);
        }
        // what is left of the survey's height at the deck's edge and too thin for a bank goes too: a spike at its corner
        if (beside.Count > 0)
        {
            var (side, now) = (ground.Side, heights ?? ground.Heights);
            float[]? cut = null;
            int n = (int)Math.Ceiling(Thin / Math.Max(0.5, new Vector2(v[3] - v[0], v[5] - v[2]).Length()));
            foreach (var (k, p) in beside)
            {
                if (k % side < 2 * n || k / side < 2 * n || k % side >= side - 2 * n || k / side >= side - 2 * n) continue; // (its neighbour leaf has the rest)
                // (even ground, most of it: no higher over the lowest near it than may stay)
                float low = now[k];
                for (int b = -2 * n; b <= 2 * n; b++) low = Math.Min(low, Lowest(now.AsSpan(k + b * side - 2 * n, 4 * n + 1)));
                if (now[k] - low <= Spike) continue;
                float to = ForecourtShape.Opened(now, side, n, k);
                // (a street's own dam is no spike)
                if (now[k] - to > Spike && !court.Lower.Any(s => s.Near(p).Far < s.Half + 2)) (cut ??= [.. now])[k] = to;
            }
            heights = cut ?? heights;
        }
        if (paved != null) leaf.Cover = paved;
        bool Covered(TreeInstance t) { var (x, _, z) = plane.ToLocal(anchor.ToEcef(t.X, 0, t.Z)); return shape.OnDeck(new(x, -z), 1); }
        if (leaf.Trees is { } trees && trees.Any(Covered)) leaf.Trees = trees.Where(t => !Covered(t)).ToList();
        if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
    }

    // ---- the upper streets -----------------------------------------------------------------------

    /// <summary>A leaf's roads with the upper streets on the decks, a copy; the same tile where there are none.</summary>
    public static RoadTile Roads(CubeKey leaf, RoadTile roads)
    {
        RoadTile? copy = null;
        foreach (var (site, court, shape) in Near(leaf))
        {
            if (shape.Deck.Count == 0 && shape.Lots.Count == 0) continue;
            copy ??= LeafRoads.Copy(roads);
            Lay(copy, leaf.Anchor, site.Frame(), court, shape);
            Mark(copy, leaf, site.Frame(), shape);
        }
        return copy ?? roads;
    }

    private static void Lay(RoadTile roads, EnuFrame anchor, EnuFrame plane, SiteForecourt court, ForecourtShape shape)
    {
        (SitePoint At, double Up) Site(float[] p, int i) { var (x, y, z) = plane.ToLocal(anchor.ToEcef(p[i * 3], p[i * 3 + 1], p[i * 3 + 2])); return (new(x, -z), y); }
        bool On(SitePoint p, double up) => shape.OnDeck(p, Edge) && Math.Abs(shape.High(p) - up) < Same;

        LeafRecords.Map(roads, new Conform(anchor, plane, court, shape));
        var segments = new List<RoadSegment>();
        foreach (var s in roads.Segments)
        {
            if (s.PointCount < 2 || (s.Flags & RoadFlags.Tunnel) != 0) { segments.Add(s); continue; }
            // (one mapped on the ground at the deck's own height lies on it too: the ground would come up through the deck to it)
            bool upper = Upper(s);
            foreach (var part in Cut(s, k => { var (p, up) = Site(k, 0); return On(p, up) && (upper || Math.Abs(shape.High(p) - up) < Level); }))
                // (a ramp up to the deck that the map has on an upper layer: a bridge too, or the ground would come up to it)
                segments.Add(upper && (part.Flags & RoadFlags.Bridge) == 0 && Enumerable.Range(0, part.PointCount).Any(k => shape.OnDeck(Site(part.Points, k).At, 1))
                    ? With(part, part.Points, part.Flags | RoadFlags.Bridge, part.Slab) : part);
        }
        roads.Segments.Clear();
        roads.Segments.AddRange(segments);
        // the deck has its own parapet, where one could fall
        roads.LinearProps.RemoveAll(l => l.Type is LinearPropType.Fence or LinearPropType.Guardrail && l.Points.Length >= 8
            && Enumerable.Range(0, l.Points.Length / 4).All(k => { var (p, up) = Site([l.Points[k * 4], l.Points[k * 4 + 1], l.Points[k * 4 + 2]], 0); return shape.OnDeck(p, 1) && Math.Abs(shape.High(p) - up) < Same; }));
    }

    /// <summary>The bays of the car parks on the deck and below, each in the leaf it lies in.</summary>
    private static void Mark(RoadTile roads, CubeKey leaf, EnuFrame plane, ForecourtShape shape)
    {
        var anchor = leaf.Anchor;
        bool Mine(double e, double n) => CubeKey.FromEcef(plane.ToEcef(e, 0, -n), leaf.Level) == leaf;
        Vector3 At(double e, double n, double up) { var (x, y, z) = anchor.ToLocal(plane.ToEcef(e, up, -n)); return new((float)x, (float)y, (float)z); }
        foreach (var (lot, upper) in shape.Lots)
        {
            foreach (var b in lot.Bays)
                if (b.OnSite is var o && Mine(o.X, o.Y) && At(o.X, o.Y, b.Y) is var p) roads.Parking.Add(new ParkingBay(p.X, p.Y, p.Z, (float)ParkingPlanner.ToGodotHeading(b.HeadingRad), b.Kind, b.Flags));
            foreach (var m in lot.Marks)
            {
                if (m.Line.Length < 4 || !Mine((m.Line[0] + m.Line[^2]) / 2, (m.Line[1] + m.Line[^1]) / 2)) continue;
                roads.Paint.Add(new RoadPaint
                {
                    Shape = PaintShape.Polyline, Type = m.Type, Rgba = UnitSport.Tools.RoadGen.Meshing.PaintEmitter.White, Width = (float)m.Width, Indices = [],
                    Vertices = [.. Enumerable.Range(0, m.Line.Length / 2).Select(i => At(m.Line[i * 2], m.Line[i * 2 + 1], m.Y)).SelectMany(q => new[] { q.X, q.Y, q.Z })],
                });
            }
            // (on the deck its own slab is the surface)
            foreach (var a in upper ? [] : lot.Areas.Where(a => a.Kind == ParkingPlanner.AreaKind.Pad))
            {
                if (a.Ring.Length != 8 || !Mine((a.Ring[0] + a.Ring[4]) / 2, (a.Ring[1] + a.Ring[5]) / 2)) continue;
                roads.AreaProps.Add(new RoadAreaProp
                {
                    Type = AreaPropType.ParkingPad, Indices = [0, 1, 2, 0, 2, 3],
                    Vertices = [.. Enumerable.Range(0, 4).Select(i => At(a.Ring[i * 2], a.Ring[i * 2 + 1], a.Y)).SelectMany(q => new[] { q.X, q.Y, q.Z })],
                });
            }
        }
    }

    /// <summary>A street of an upper layer: a bridge, or mapped over the ground.</summary>
    public static bool Upper(RoadSegment s) => (s.Flags & RoadFlags.Tunnel) == 0 && ((s.Flags & RoadFlags.Bridge) != 0 || s.Attributes.Layer > 0) && s.PointCount > 1;

    /// <summary>A street in its stretches on the deck and off it.</summary>
    private static IEnumerable<RoadSegment> Cut(RoadSegment s, Func<float[], bool> on)
    {
        var line = Enumerable.Range(0, s.PointCount).Select(i => new Vector3(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2])).ToList();
        var fine = new List<(Vector3 P, bool Own)> { (line[0], true) };
        for (int i = 1; i < line.Count; i++)
        {
            int n = Math.Max(1, (int)MathF.Ceiling(line[i - 1].DistanceTo(line[i])));
            for (int k = 1; k <= n; k++) fine.Add((line[i - 1].Lerp(line[i], (float)k / n), k == n));
        }
        // each step between two points, then the short stretches with what is before them
        var step = Enumerable.Range(0, fine.Count - 1).Select(i => (fine[i].P + fine[i + 1].P) / 2).Select(p => on([p.X, p.Y, p.Z])).ToList();
        var runs = new List<(int From, int To, bool On)>();
        for (int i = 0; i < step.Count; i++)
            if (runs.Count > 0 && runs[^1].On == step[i]) runs[^1] = (runs[^1].From, i + 1, step[i]);
            else runs.Add((i, i + 1, step[i]));
        for (int i = 0; runs.Count > 1 && i < runs.Count;)
        {
            if (fine[runs[i].From].P.DistanceTo(fine[runs[i].To].P) >= Stretch) { i++; continue; }
            int with = i > 0 ? i - 1 : 1;
            var (a, b) = (runs[Math.Min(i, with)], runs[Math.Max(i, with)]);
            runs[Math.Min(i, with)] = (a.From, b.To, runs[with].On);
            runs.RemoveAt(Math.Max(i, with));
            // two alike side by side now
            for (int j = runs.Count - 1; j > 0; j--) if (runs[j].On == runs[j - 1].On) { runs[j - 1] = (runs[j - 1].From, runs[j].To, runs[j].On); runs.RemoveAt(j); }
            i = 0;
        }
        foreach (var (from, to, deck) in runs)
        {
            var points = runs.Count == 1 ? s.Points
                : [.. Enumerable.Range(from, to - from + 1).Where(i => i == from || i == to || fine[i].Own).SelectMany(i => new[] { fine[i].P.X, fine[i].P.Y, fine[i].P.Z })];
            yield return deck ? With(s, points, s.Flags | RoadFlags.Bridge, RoadSegment.OnDeck) : runs.Count == 1 ? s : With(s, points, s.Flags, s.Slab);
        }
    }

    private static RoadSegment With(RoadSegment s, float[] points, RoadFlags flags, float slab) => new()
    {
        Class = s.Class, Surface = s.Surface, Flags = flags, Width = s.Width, Points = points, Attributes = s.Attributes, Rail = s.Rail, Slab = slab,
    };

    /// <summary>What lies on an upper street takes the deck's height.</summary>
    private sealed class Conform(EnuFrame leaf, EnuFrame plane, SiteForecourt court, ForecourtShape shape) : LeafRecords.IMap
    {
        public (float X, float Y, float Z) Point(float x, float y, float z)
        {
            var (px, py, pz) = plane.ToLocal(leaf.ToEcef(x, y, z));
            var p = new SitePoint(px, -pz);
            if (!shape.OnDeck(p, Edge)) return (x, y, z);
            double high = shape.High(p);
            if (System.Math.Abs(high - py) >= Same) return (x, y, z);
            var (far, up, _) = court.Upper.Select(u => u.Near(p)).MinBy(u => u.Far);
            return far < Forecourts.Beside ? (x, (float)(y + high - up), z) : (x, y, z);
        }

        public float Godot(float heading, float x, float y, float z) => heading;
        public float Math(float angle, float x, float y, float z) => angle;
    }

    // ---- found as a region is read ---------------------------------------------------------------

    /// <summary>The covered forecourts of a region folder's airport, from its own solids and its streets as they are laid; its upper kerbs get their streets' height.</summary>
    /// <param name="laid">A leaf's streets as the lanes to the kerbs leave them.</param>
    public static List<SiteForecourt> Find(AirportSite site, LeafStore leaves, Func<CubeKey, RoadTile?> laid)
    {
        var with = site.Terminals.Where(t => t.Outline.Outer.Count >= 3 && site.Landside.Kerbs.Any(k => k.Terminal == t.Id)).ToList();
        if (with.Count == 0) return [];
        var keys = new HashSet<CubeKey>();
        foreach (var p in with.SelectMany(t => LandsideRules.Every([.. t.Outline.Outer, t.Outline.Outer[0]], 60)))
            for (int j = -2; j <= 2; j++)
                for (int i = -2; i <= 2; i++) { var g = site.ToGeo(p + new SitePoint(i, j) * (Forecourts.Mapped / 2)); keys.Add(LeafFrames.LeafAt(g.Lat, g.Lon)); }
        var plane = site.Frame();
        var (streets, solids, bays) = (new List<Forecourts.Street>(), new List<Forecourts.Solid>(), new List<SitePoint>());
        foreach (var key in keys.OrderBy(k => (k.Face, k.X, k.Y)))
        {
            var anchor = key.Anchor;
            var tile = laid(key);
            foreach (var b in tile?.Parking ?? []) { var (x, _, z) = plane.ToLocal(anchor.ToEcef(b.X, b.Y, b.Z)); bays.Add(new(x, -z)); }
            foreach (var s in tile?.Segments ?? [])
            {
                if (s.PointCount < 2 || s.Class > RoadClass.Square || s.Class is RoadClass.Railway or RoadClass.Path or RoadClass.Track || (s.Flags & RoadFlags.Tunnel) != 0) continue;
                var at = Enumerable.Range(0, s.PointCount).Select(i => plane.ToLocal(anchor.ToEcef(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]))).ToList();
                if (!at.Any(q => with.Any(t => SiteGeometry.NearestOnRing(t.Outline.Outer, new(q.X, -q.Z)).Distance < 2 * Forecourts.Mapped))) continue;
                streets.Add(new([.. at.Select(q => new SitePoint(q.X, -q.Z))], [.. at.Select(q => q.Y)], s.Width / 2, Upper(s)));
            }
            foreach (var b in leaves.StreetOf(key).Item2?.Buildings ?? [])
            {
                if (b.TriangleCount == 0) continue;
                var middle = Middle(b, anchor, plane);
                if (!with.Any(t => SiteGeometry.InRing(t.Outline.Outer, middle) || SiteGeometry.NearestOnRing(t.Outline.Outer, middle).Distance < 2 * Forecourts.Mapped)) continue;
                var faces = new List<(SitePoint, double)>();
                var t = Enumerable.Range(0, b.Triangles.Length / 3).Select(k => plane.ToLocal(anchor.ToEcef(b.Triangles[k * 3], b.Triangles[k * 3 + 1], b.Triangles[k * 3 + 2]))).ToList();
                for (int k = 0; k + 2 < t.Count; k += 3)
                {
                    var (p, q, r) = (t[k], t[k + 1], t[k + 2]);
                    // clockwise from its front: from above that has x turn towards z
                    double turn = (q.X - p.X) * (r.Z - p.Z) - (q.Z - p.Z) * (r.X - p.X);
                    if (turn < 0.02) continue;
                    foreach (var e in new[] { p, q, r }) faces.Add((new(e.X, -e.Z), e.Y));
                }
                solids.Add(new(b.Egid, middle, t.Min(q => q.Y), t.Max(q => q.Y), faces, b.Kind is not (BuildingKind.Annex or BuildingKind.Other)));
            }
        }
        Forecourts.Raise(site.Landside.Kerbs, streets);
        return Forecourts.Of(solids, streets, site.Landside.Covers, site.Terminals,
            [.. site.Landside.CarParks.Where(p => !bays.Any(b => SiteGeometry.Contains(p.Area, b)))], site.Landside.Kerbs);
    }
}
