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
    public readonly record struct Place(EnuFrame Frame, float Right, float Up, Built[] All)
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
            var (e, n, alt, _, _) = plan.InWorld(new LiftSpot(0, 0, 0, 0, 1));
            var (farE, farN, _, _, _) = plan.InWorld(new LiftSpot(0, 100, 0, 0, 1));
            var frame = new EnuFrame(SwissGeodesy.ToWgs84(e, n, alt));
            // the map's north is not quite the Earth's: the way up is where a point up the line is
            var up = frame.ToLocal(GlobalPos.FromLv95(farE, farN, alt).ToEcef());
            double d = Math.Sqrt(up.X * up.X + up.Z * up.Z);
            yield return new Place(frame, (float)(up.X / d), (float)(up.Z / d),
                [new Built(hall.Area, hall.RoofTop), .. hall.Doors.Where(o => o.Passage > 0).Select(o => new Built(LiftHall.Way(o), hall.Floor + LiftHall.PassageTop))]);
        }
    }

    /// <summary>
    /// Under a hall's floor the ground is so much lower than the station's, that far round its walls too; from there it may rise so steeply to
    /// its own height, m. It is only ever cut: where it lies lower, the walls go down to it.
    /// </summary>
    public const float Under = 0.15f, Flat = 3f, Bank = 0.7f;
    private const float BankReach = 12;
    /// <summary>A solid with this much of its faces in halls, all lifts' together, is their own station and goes whole.</summary>
    private const float Same = 0.55f;

    /// <summary>What a leaf loses to a hall: the ground over its floor, the building it stands for, the trees in it.</summary>
    public static void Dress(CubeLeafContent leaf, in Place hall)
    {
        var anchor = leaf.Key.Anchor;
        var (ox, _, oz) = hall.Frame.ToLocal(anchor.Origin);   // (an anchor is on the ellipsoid, far below)
        if (ox * ox + oz * oz > (LeafReach + 100) * (LeafReach + 100)) return;
        var near = hall.All.Select(b => b.Area).Aggregate((a, b) => a.Over(b)).Grown(Flat + BankReach);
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
                float most = -Under + Math.Max(0, away - Flat) * Bank;
                if (away < Flat + BankReach && q.Y > most) (heights ??= [.. ground.Heights])[k] += most - q.Y;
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
            foreach (var built in hall.All)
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
