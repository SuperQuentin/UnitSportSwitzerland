using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World.Ropeways;

/// <summary>
/// What a leaf loses to the lifts' open stations (#3383, R3) as it is read: the data's own solid of a station the game builds
/// itself. A function of the lifts built into the game alone, so every peer has the same. Any thread.
/// </summary>
public static class LiftLeaves
{
    /// <summary>
    /// A solid longer than this is more than a station (a restaurant, a depot it is built onto) and stays, m; but what the map has as an open
    /// building over the station goes whatever its size (Betten Talstation's roof is 74 m long).
    /// </summary>
    private const float Longest = 34f;
    /// <summary>A leaf's points are within this of its anchor, m.</summary>
    private const double LeafReach = 600;

    private static readonly Lazy<(double E, double N, bool Roof)[]> Open = new(() =>
        [.. KnownLifts.All.Where(l => l.Closed0 != true).Select(l => (l.E0, l.N0, l.Roof0 == true)), .. KnownLifts.All.Where(l => l.Closed1 != true).Select(l => (l.E1, l.N1, l.Roof1 == true)),
            // and the sheds its carriers would turn through
            .. KnownLifts.All.SelectMany(l => new[] { l.Down0, l.Down1 }).SelectMany(d => Enumerable.Range(0, (d?.Length ?? 0) / 2).Select(i => (d![2 * i], d[2 * i + 1], false)))]);

    /// <summary>What stands there of a closed station (R6), the hall first and then its passages: outer faces and the roof's top, in the station's axes.</summary>
    public readonly record struct Built(LiftRect Area, float Top);

    /// <summary>A closed station with a hall: its axes on the Earth, x to the right of the way up, z down the line.</summary>
    public readonly record struct Place(EnuFrame Frame, float Right, float Up, Built[] All, LiftDoor[] Doors, Built[] Ahead)
    {
        public LiftRect Hall => All[0].Area;

        /// <summary>A lattice point's or a corner's place in the station: right, up the line, and height over its ground.</summary>
        public (float Right, float Up, float Y) In(EnuFrame anchor, float x, float y, float z)
        {
            var (e, h, s) = Frame.ToLocal(anchor.ToEcef(x, y, z));
            // (the way up in the frame's own east and south)
            return ((float)(-e * Up + s * Right), (float)(e * Right + s * Up), (float)h);
        }

        /// <summary>From an anchor's frame into the station's, (right, height, up the line).</summary>
        public Transform3D From(EnuFrame anchor)
        {
            var self = this;
            Vector3 At(float x, float y, float z) { var q = self.In(anchor, x, y, z); return new Vector3(q.Right, q.Y, q.Up); }
            var o = At(0, 0, 0);
            return new Transform3D(new Basis((At(100, 0, 0) - o) / 100, (At(0, 100, 0) - o) / 100, (At(0, 0, 100) - o) / 100), o);
        }
    }

    private static readonly Lazy<Place[]> Halls = new(() => [.. KnownLifts.All.SelectMany(Of)]);

    /// <summary>
    /// A lift's line from the data alone, as the tiles' own line has it at its ends: where they are, the way at each, its two cables. Its heights
    /// only say which end is the lower. Null where the data does not know the ground.
    /// </summary>
    public static RopewayLine? Line(RopewayInfo l)
    {
        if (l.Ground0 is not { } g0 || l.Ground1 is not { } g1) return null;
        var (e, n) = (new List<double> { l.E0 }, new List<double> { l.N0 });
        void Add(double east, double north)
        {
            e.Add(east);
            n.Add(north);
        }
        if (l.Next is { } next)
        {
            Add(next[0], next[1]);
            if (next[2] != next[0] || next[3] != next[1]) Add(next[2], next[3]);
        }
        Add(l.E1, l.N1);
        var line = new RopewayLine(l.Type == "chair_lift" ? RopewayKind.Chair : RopewayKind.Gondola, [.. e], [.. n],
            [.. e.Select((_, i) => g0 + 4 + (g1 - g0) * i / (e.Count - 1))]) { TwinGap = l.Gap ?? 0 };
        line.Apply(l);
        return line;
    }

    /// <summary>The halls of a lift, at the ends the data closes and gives a size, as its stations' plans have them.</summary>
    public static IEnumerable<Place> Of(RopewayInfo l)
    {
        if (l is not ({ Closed0: true, Hall0: not null } or { Closed1: true, Hall1: not null }) || Line(l) is not { } line) yield break;
        foreach (bool top in new[] { false, true })
        {
            if (line.Hall(top) == null || new LiftStationPlan(line, top) is not { Hall: { } hall } plan) continue;
            var (frame, right, up) = Axes(plan);
            yield return new Place(frame, right, up,
                [new Built(hall.Area, hall.RoofTop), .. hall.Doors.Where(o => o.Passage > 0).Select(o => new Built(LiftHall.Way(o), hall.Floor + LiftHall.PassageTop))], [.. hall.Doors],
                [.. hall.Ahead.Select(b => new Built(b.Area, b.High + LiftHall.BayRoof))]);
        }
    }

    /// <summary>A station's frame on the Earth: at its end, and the flat way up the line in the frame's own east and south.</summary>
    private static (EnuFrame Frame, float Right, float Up) Axes(LiftStationPlan plan)
    {
        var (e, n, alt, _, _) = plan.InWorld(new LiftSpot(0, 0, 0, 0, 1));
        var (farE, farN, _, _, _) = plan.InWorld(new LiftSpot(0, 100, 0, 0, 1));
        var frame = new EnuFrame(SwissGeodesy.ToWgs84(e, n, alt));
        // the map's north is not quite the Earth's: the way up is where a point up the line is
        var up = frame.ToLocal(GlobalPos.FromLv95(farE, farN, alt).ToEcef());
        double d = Math.Sqrt(up.X * up.X + up.Z * up.Z);
        return (frame, (float)(up.X / d), (float)(up.Z / d));
    }

    /// <summary>
    /// Where no tree may stand at a lift's end (R6): the carriers' room over the first or last <see cref="Cleared"/> m of the line, and the ways from
    /// its doors (or its queue) to where people arrive.
    /// </summary>
    public readonly record struct Clearing(Place At, LiftRect Room, (LiftSpot From, LiftSpot To)[] Ways)
    {
        /// <summary>Whether a tree so high, whose crown is about a fifth of that to each side, reaches into it.</summary>
        public bool Reaches(float right, float up, float height)
        {
            float crown = Math.Min(height * 0.2f, 3.5f);
            if (Room.Contains(right, up, crown)) return true;
            foreach (var (a, b) in Ways)
            {
                float dr = b.Right - a.Right, du = b.Up - a.Up, t = Math.Clamp(((right - a.Right) * dr + (up - a.Up) * du) / Math.Max(1e-3f, dr * dr + du * du), 0, 1);
                float r = right - a.Right - dr * t, u = up - a.Up - du * t;
                if (r * r + u * u < (crown + BesideWay) * (crown + BesideWay)) return true;
            }
            return false;
        }
    }

    private const float Cleared = 30;

    private static readonly Lazy<Clearing[]> Clearings = new(() => [.. KnownLifts.All.SelectMany(Clear)]);

    /// <summary>What is kept clear of trees at both ends of a lift.</summary>
    public static IEnumerable<Clearing> Clear(RopewayInfo l)
    {
        if (Line(l) is not { } line) yield break;
        foreach (bool top in new[] { false, true })
        {
            var plan = new LiftStationPlan(line, top);
            var (frame, right, up) = Axes(plan);
            float half = plan.HalfWidth + 0.5f;
            var room = new LiftRect(-line.Side - half, top ? -Cleared : -2, half, top ? 2 : Cleared);
            var ways = new List<(LiftSpot, LiftSpot)>();
            if (plan.Hall is { } hall) foreach (var door in hall.Doors) ways.Add((door.Sill, door.Sill.Moved(door.Sill.FaceRight * 8, door.Sill.FaceUp * 8)));
            if (l.Type is "gondola" or "cable_car" or "mixed_lift" && LiftLanding.WayIn(plan) is { } way && LiftLanding.Places(plan) is { Count: > 0 } places)
                ways.Add((way, places[Math.Min((top ? l.Land1 : l.Land0) ?? 0, places.Count - 1)]));
            yield return new Clearing(new Place(frame, right, up, [], [], []), room, [.. ways]);
        }
    }

    /// <summary>
    /// Under a hall's floor the ground is so much lower than the station's, that far round its walls too; from there it may rise so steeply to
    /// its own height, m. It is only ever cut: where it lies lower, the walls go down to it.
    /// </summary>
    public const float Under = 0.15f, Flat = 3f, Bank = 0.7f;
    private const float BankReach = 12;
    /// <summary>
    /// Before a door the ground may only rise so gently, metres a metre, over the door's width and so much to each side: where a hall is sunk into
    /// a slope this cuts a way in, at most so long, m.
    /// </summary>
    public const float Rise = 0.3f, BesideWay = 1.2f;
    private const float WayReach = 45;

    /// <summary>The most the ground may be over the station's at a place, for the hall, its passages and the ways to its doors; null: whatever it is.</summary>
    public static float? Most(in Place hall, float right, float up)
    {
        float away = float.MaxValue, most = float.MaxValue;
        foreach (var (area, _) in hall.All)
        {
            float dr = Math.Max(0, Math.Max(area.Right0 - right, right - area.Right1)), du = Math.Max(0, Math.Max(area.Up0 - up, up - area.Up1));
            away = Math.Min(away, MathF.Sqrt(dr * dr + du * du));
        }
        if (away < Flat + BankReach) most = -Under + Math.Max(0, away - Flat) * Bank;
        foreach (var door in hall.Doors)
        {
            var s = door.Sill;
            float along = (right - s.Right) * s.FaceRight + (up - s.Up) * s.FaceUp, across = Math.Abs((right - s.Right) * s.FaceUp - (up - s.Up) * s.FaceRight) - door.Width / 2 - BesideWay;
            if (along < 0 || along > WayReach || across > BankReach) continue;
            most = Math.Min(most, -Under + Math.Max(0, along - Flat) * Rise + Math.Max(0, across) * Bank);
        }
        return most < float.MaxValue ? most : null;
    }
    /// <summary>A solid with this much of its faces in halls, all lifts' together, is their own station and goes whole.</summary>
    private const float Same = 0.55f;

    /// <summary>How much of a covered path is left at each of its mouths, m.</summary>
    private const float Stub = 0.5f;

    /// <summary>
    /// A path the map leads under cover through a station's building ends at the building's two sides (Bettmeralp): the hall stands there now, and its
    /// tube would cross the room and lie bare on the slope behind it. Roads and railways deep under a hall, and tunnels for cars, stay.
    /// </summary>
    public static RoadTile Roads(CubeKey key, RoadTile tile)
    {
        if (!tile.Segments.Exists(Covered)) return tile;
        var anchor = key.Anchor;
        List<RoadSegment>? left = null;
        foreach (var hall in Halls.Value)
        {
            var (ox, _, oz) = hall.Frame.ToLocal(anchor.Origin);
            if (ox * ox + oz * oz > (LeafReach + 100) * (LeafReach + 100)) continue;
            for (int i = 0, n = tile.Segments.Count; i < n; i++)
            {
                var s = (left ?? tile.Segments)[i];
                if (!Covered(s) || !Through(s, anchor, hall)) continue;
                left ??= [.. tile.Segments];
                left[i] = End(s, 0, 1);
                left.Add(End(s, s.PointCount - 1, -1));
            }
        }
        return left == null ? tile : tile.With(left);

        static RoadSegment End(RoadSegment s, int at, int way)
        {
            var a = new Vector3(s.Points[at * 3], s.Points[at * 3 + 1], s.Points[at * 3 + 2]);
            var b = a;
            for (int i = at + way; i >= 0 && i < s.PointCount && a.DistanceTo(b) < 0.01f; i += way) b = new Vector3(s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);
            b = a + (b - a).Normalized() * Stub;
            return new RoadSegment { Class = s.Class, Surface = s.Surface, Flags = s.Flags & ~RoadFlags.Tunnel, Width = s.Width, Attributes = s.Attributes, Points = [a.X, a.Y, a.Z, b.X, b.Y, b.Z] };
        }
    }

    private static bool Covered(RoadSegment s) => RoadTunnels.IsBore(s) && s.Width <= 4.1f && s.Class != RoadClass.Railway;

    /// <summary>Whether a covered path goes through a hall's room, its tube between the floor and the roof.</summary>
    private static bool Through(RoadSegment s, EnuFrame anchor, in Place hall)
    {
        float high = RoadFormat.TunnelHeight(s.Class);
        for (int i = 0; i + 1 < s.PointCount; i++)
        {
            var a = hall.In(anchor, s.Points[i * 3], s.Points[i * 3 + 1], s.Points[i * 3 + 2]);
            var b = hall.In(anchor, s.Points[i * 3 + 3], s.Points[i * 3 + 4], s.Points[i * 3 + 5]);
            int steps = Math.Max(1, (int)MathF.Ceiling(MathF.Abs(b.Right - a.Right) + MathF.Abs(b.Up - a.Up)));
            for (int k = 0; k <= steps; k++)
            {
                float t = k / (float)steps, y = a.Y + (b.Y - a.Y) * t;
                foreach (var (area, top) in hall.All)
                    if (y + high > 0 && y < top && area.Contains(a.Right + (b.Right - a.Right) * t, a.Up + (b.Up - a.Up) * t, s.Width / 2)) return true;
            }
        }
        return false;
    }

    /// <summary>What a leaf loses to a hall: the ground over its floor, the building it stands for, the trees in it.</summary>
    public static void Dress(CubeLeafContent leaf, in Place hall)
    {
        var anchor = leaf.Key.Anchor;
        var (ox, _, oz) = hall.Frame.ToLocal(anchor.Origin);   // (an anchor is on the ellipsoid, far below)
        if (ox * ox + oz * oz > (LeafReach + 100) * (LeafReach + 100)) return;
        var near = hall.All.Select(b => b.Area).Aggregate((a, b) => a.Over(b)).Grown(WayReach + 2);
        if (leaf.Heights is { } ground)
        {
            var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
            float[]? heights = null;
            for (int k = 0; k < ground.Heights.Length; k++)
            {
                if (float.IsNaN(ground.Heights[k])) continue;
                var q = hall.In(anchor, v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
                if (!near.Contains(q.Right, q.Up)) continue;
                float away = float.MaxValue;
                foreach (var (area, _) in hall.All)
                {
                    float dr = Math.Max(0, Math.Max(area.Right0 - q.Right, q.Right - area.Right1)), du = Math.Max(0, Math.Max(area.Up0 - q.Up, q.Up - area.Up1));
                    away = Math.Min(away, MathF.Sqrt(dr * dr + du * du));
                }
                if (away < Flat) (leaf.Floored ??= new bool[ground.Heights.Length])[k] = true;
                if (Most(hall, q.Right, q.Up) is { } most && q.Y > most) (heights ??= [.. ground.Heights])[k] += most - q.Y;
            }
            if (heights != null) leaf.Heights = new CubeTile { Key = ground.Key, Bits = ground.Bits, Heights = heights, Quantum = ground.Quantum, Roads = ground.Roads, Buildings = ground.Buildings };
        }
        if (leaf.Buildings is { } tile)
        {
            List<Building>? left = null;
            for (int i = 0; i < tile.Buildings.Count; i++)
                if (Without(tile.Buildings[i], anchor, hall) is { } b) (left ??= [.. tile.Buildings])[i] = b;
            if (left != null) leaf.Buildings = tile.With(left);
        }
        if (leaf.Trees is { } trees)
        {
            var at = hall;
            bool Gone(TreeInstance t) => at.In(anchor, t.X, 0, t.Z) is var q && at.Hall.Contains(q.Right, q.Up, 1.5f);
            if (trees.Exists(Gone)) leaf.Trees = trees.FindAll(t => !Gone(t));
        }
    }

    /// <summary>
    /// A building without what stands in a hall or its passages, null when nothing does. One mostly in the hall is that station's own and goes
    /// whole; a larger one is cut along the walls and over the roof, and has no door of its own (its rooms would lead into the hall).
    /// </summary>
    private static Building? Without(Building b, EnuFrame anchor, in Place hall)
    {
        var t = b.Triangles;
        if (t.Length == 0) return null;
        Transform3D into = hall.From(anchor), back = into.AffineInverse();
        var station = hall.Hall.Grown(1);   // (its own walls may stand a little outside the hall's)
        float all = 0, inside = 0;
        var faces = new List<Vector3[]>(t.Length / 9);
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            Vector3[] f = [into * new Vector3(t[k], t[k + 1], t[k + 2]), into * new Vector3(t[k + 3], t[k + 4], t[k + 5]), into * new Vector3(t[k + 6], t[k + 7], t[k + 8])];
            float size = (f[1] - f[0]).Cross(f[2] - f[0]).Length();
            var m = (f[0] + f[1] + f[2]) / 3;
            (all, inside) = (all + size, inside + (station.Contains(m.X, m.Z) ? size : 0));
            faces.Add(f);
        }
        var kept = new List<float>();
        if (inside < Same * all)
        {
            bool cut = false;
            // the building's own wall right before a hall's goes whole, or it would hide the doors and close the carriers' way
            var open = new List<Vector3[]>(faces.Count);
            foreach (var f in faces) cut |= Outside(f, Before(f, hall.All[0]), open);
            faces = open;
            foreach (var built in hall.All.Concat(hall.Ahead))
            {
                var left = new List<Vector3[]>(faces.Count);
                foreach (var f in faces) cut |= Outside(f, built, left);
                faces = left;
            }
            if (!cut) return null;
            foreach (var f in faces)
                for (int i = 1; i + 1 < f.Length; i++)
                    foreach (var p in new[] { f[0], f[i], f[i + 1] })
                    {
                        var q = back * p;
                        kept.AddRange([q.X, q.Y, q.Z]);
                    }
        }
        return new Building
        {
            Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [.. kept], Shaft = b.Shaft || kept.Count > 0,
        };
    }

    /// <summary>Adds the parts of a flat polygon (right, height, up the line) outside a hall and over its roof; false where it is outside whole.</summary>
    /// <summary>What a face of a building loses to a hall: one along a wall of the hall also so far before it (<see cref="Skin"/>), any other what is in it.</summary>
    private static Built Before(Vector3[] face, in Built hall)
    {
        var n = (face[1] - face[0]).Cross(face[2] - face[0]).Normalized();
        var a = hall.Area;
        if (Math.Abs(n.X) > 0.85f) a = a with { Right0 = a.Right0 - Skin, Right1 = a.Right1 + Skin };
        else if (Math.Abs(n.Z) > 0.85f) a = a with { Up0 = a.Up0 - Skin, Up1 = a.Up1 + Skin };
        return hall with { Area = a };
    }
    private const float Skin = 1;

    private static bool Outside(Vector3[] face, in Built built, List<Vector3[]> into)
    {
        var a = built.Area;
        var rest = face;
        var parts = new List<Vector3[]>();
        foreach (var (n, d) in new[] { (Vector3.Left, -a.Right0), (Vector3.Right, a.Right1), (Vector3.Forward, -a.Up0), (Vector3.Back, a.Up1), (Vector3.Up, built.Top) })
        {
            // what is past this side is outside, the rest goes on to the next
            var (past, not) = (new List<Vector3>(), new List<Vector3>());
            for (int i = 0; i < rest.Length; i++)
            {
                Vector3 p = rest[i], q = rest[(i + 1) % rest.Length];
                float dp = n.Dot(p) - d, dq = n.Dot(q) - d;
                (dp > 0 ? past : not).Add(p);
                if (dp > 0 != dq > 0)
                {
                    var c = p + (q - p) * (dp / (dp - dq));
                    past.Add(c);
                    not.Add(c);
                }
            }
            if (past.Count >= 3) parts.Add([.. past]);
            if (not.Count < 3) { into.Add(face); return false; }
            rest = [.. not];
        }
        into.AddRange(parts);
        return true;
    }

    public static void Dress(CubeLeafContent leaf)
    {
        var here = leaf.Key.Anchor;
        var halls = Halls.Value.Where(h => h.Frame.ToLocal(here.Origin) is var (x, _, z) && x * x + z * z <= (LeafReach + 100) * (LeafReach + 100)).ToArray();
        // two lifts that share a station have a hall each in the one building: neither holds most of it alone (Betten Dorf, Bettmeralp)
        if (halls.Length > 1 && leaf.Buildings is { } shared)
        {
            List<Building>? gone = null;
            for (int i = 0; i < shared.Buildings.Count; i++)
                if (Within(shared.Buildings[i].Triangles, here, halls) >= Same) (gone ??= [.. shared.Buildings])[i] = Gone(shared.Buildings[i]);
            if (gone != null) leaf.Buildings = shared.With(gone);
        }
        foreach (var hall in halls) Dress(leaf, hall);
        // the mouths of the covered paths that end at a hall (Roads) are ground again
        if (halls.Length > 0 && leaf is { Holes.Length: > 0, Roads: { } roads, Heights: { } lattice })
        {
            var mouths = roads.Segments.Where(s => s.PointCount == 2 && s.Width <= 4.1f && new Vector3(s.Points[3] - s.Points[0], s.Points[4] - s.Points[1], s.Points[5] - s.Points[2]).Length() is var l && Math.Abs(l - Stub) < 0.01f).ToList();
            if (mouths.Count > 0)
            {
                var v = CubeGeometry.Vertices(lattice.Key, lattice.Bits, lattice.Heights);
                int side = (1 << lattice.Bits) + 1;
                bool Closed(int quad)
                {
                    int k = (quad >> lattice.Bits) * side + (quad & (1 << lattice.Bits) - 1);
                    return mouths.Exists(s => Math.Abs(v[k * 3] - s.Points[0]) < 5 && Math.Abs(v[k * 3 + 2] - s.Points[2]) < 5);
                }
                leaf.Holes = [.. leaf.Holes.Where(q => !Closed(q))];
            }
        }
        if (leaf.Trees is { Count: > 0 } trees)
            foreach (var clearing in Clearings.Value)
            {
                var (x, _, z) = clearing.At.Frame.ToLocal(here.Origin);
                if (x * x + z * z > (LeafReach + 100) * (LeafReach + 100)) continue;
                bool Reaches(TreeInstance t) => clearing.At.In(here, t.X, 0, t.Z) is var q && clearing.Reaches(q.Right, q.Up, t.Height);
                if (trees.Exists(Reaches)) leaf.Trees = trees = trees.FindAll(t => !Reaches(t));
            }
        if (leaf.Buildings is not { Buildings.Count: > 0 } tile) return;
        var anchor = leaf.Key.Anchor;
        var (atE, atN, atAlt) = SwissGeodesy.FromEcef(anchor.Origin);
        List<Building>? left = null;
        foreach (var (e, n, roof) in Open.Value)
        {
            if (Math.Abs(e - atE) > LeafReach || Math.Abs(n - atN) > LeafReach) continue;
            var q = anchor.ToLocal(GlobalPos.FromLv95(e, n, atAlt).ToEcef());
            var at = new Vector2((float)q.X, (float)q.Z);
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var b = tile.Buildings[i];
                if (b.Triangles.Length == 0 || !Is(b.Triangles, at, roof ? float.MaxValue : Longest)) continue;
                (left ??= [.. tile.Buildings])[i] = Gone(b);
            }
        }
        if (left != null) leaf.Buildings = tile.With(left);
    }

    /// <summary>A building the game takes down: its place in the leaf stays, so that the others keep theirs.</summary>
    private static Building Gone(Building b) => new()
    {
        Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [], Shaft = b.Shaft, Lining = b.Lining,
    };

    /// <summary>How much of a solid's faces stands in any of these halls (or right at their walls), 0..1.</summary>
    public static float Within(float[] t, EnuFrame anchor, IReadOnlyList<Place> halls)
    {
        float all = 0, inside = 0;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            Vector3 a = new(t[k], t[k + 1], t[k + 2]), b = new(t[k + 3], t[k + 4], t[k + 5]), c = new(t[k + 6], t[k + 7], t[k + 8]);
            float size = (b - a).Cross(c - a).Length();
            all += size;
            var m = (a + b + c) / 3;
            foreach (var hall in halls)
            {
                var q = hall.In(anchor, m.X, m.Y, m.Z);
                if (!hall.Hall.Contains(q.Right, q.Up, 1)) continue;
                inside += size;
                break;
            }
        }
        return all > 0 ? inside / all : 0;
    }

    /// <summary>Whether a solid stands over a point on the map and is no longer than that.</summary>
    public static bool Is(float[] t, Vector2 at, float longest = Longest)
    {
        Vector2 lo = new(float.MaxValue, float.MaxValue), hi = new(float.MinValue, float.MinValue);
        for (int k = 0; k + 2 < t.Length; k += 3)
        {
            var p = new Vector2(t[k], t[k + 2]);
            (lo, hi) = (lo.Min(p), hi.Max(p));
        }
        if (at.X < lo.X || at.Y < lo.Y || at.X > hi.X || at.Y > hi.Y || lo.DistanceTo(hi) > longest) return false;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            Vector2 a = new(t[k], t[k + 2]), b = new(t[k + 3], t[k + 5]), c = new(t[k + 6], t[k + 8]);
            float ab = (b - a).Cross(at - a), bc = (c - b).Cross(at - b), ca = (a - c).Cross(at - c);
            if (Math.Abs((b - a).Cross(c - a)) > 1e-3f && (ab >= 0 && bc >= 0 && ca >= 0 || ab <= 0 && bc <= 0 && ca <= 0)) return true;
        }
        return false;
    }
}
