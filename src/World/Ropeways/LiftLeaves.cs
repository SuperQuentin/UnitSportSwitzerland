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

    /// <summary>A closed station with a hall (R6): its axes on the Earth, x to the right of the way up, z down the line, and its walls' outer faces.</summary>
    public readonly record struct Place(EnuFrame Frame, float Right, float Up, LiftRect Hall)
    {
        /// <summary>A lattice point's or a corner's place in the station: right, up the line, and height over its ground.</summary>
        public (float Right, float Up, float Y) In(EnuFrame anchor, float x, float y, float z)
        {
            var (e, h, s) = Frame.ToLocal(anchor.ToEcef(x, y, z));
            // (the way up in the frame's own east and south)
            return ((float)(-e * Up + s * Right), (float)(e * Right + s * Up), (float)h);
        }
    }

    private static readonly Lazy<Place[]> Halls = new(() => [.. KnownLifts.All.SelectMany(Of)]);

    /// <summary>The halls of a lift, at the ends the data closes and gives a size.</summary>
    public static IEnumerable<Place> Of(RopewayInfo l)
    {
        double de = l.E1 - l.E0, dn = l.N1 - l.N0, d = Math.Sqrt(de * de + dn * dn);
        // up the line is from the lower end, as RopewayLine has it
        if (d < 1 || l.Ground0 is not { } g0 || l.Ground1 is not { } g1) yield break;
        double way = g0 <= g1 ? 1 / d : -1 / d;
        (float e, float n) = ((float)(de * way), (float)(dn * way));
        if (l is { Closed0: true, Hall0: { Length: 4 } a }) yield return At(l.E0, l.N0, g0, a);
        if (l is { Closed1: true, Hall1: { Length: 4 } b }) yield return At(l.E1, l.N1, g1, b);

        Place At(double x, double y, float ground, float[] h)
        {
            var frame = new EnuFrame(SwissGeodesy.ToWgs84(x, y, ground));
            // the map's north is not quite the Earth's: the way up is where a point up the line is
            var up = frame.ToLocal(GlobalPos.FromLv95(x + 100 * e, y + 100 * n, ground).ToEcef());
            double far = Math.Sqrt(up.X * up.X + up.Z * up.Z);
            return new Place(frame, (float)(up.X / far), (float)(up.Z / far), new LiftRect(h[0], h[1], h[2], h[3]));
        }
    }

    /// <summary>
    /// Under a hall's floor the ground is so much lower than the station's, that far round its walls too; from there it may rise so steeply to
    /// its own height, m. It is only ever cut: where it lies lower, the walls go down to it.
    /// </summary>
    public const float Under = 0.15f, Flat = 3f, Bank = 0.7f;
    private const float BankReach = 12;
    /// <summary>A solid with this much of its faces in a hall is that station's own and goes whole.</summary>
    private const float Same = 0.55f;

    /// <summary>What a leaf loses to a hall: the ground over its floor, the building it stands for, the trees in it.</summary>
    public static void Dress(CubeLeafContent leaf, in Place hall)
    {
        var anchor = leaf.Key.Anchor;
        var (ox, _, oz) = hall.Frame.ToLocal(anchor.Origin);   // (an anchor is on the ellipsoid, far below)
        if (ox * ox + oz * oz > (LeafReach + 100) * (LeafReach + 100)) return;
        var area = hall.Hall;
        var near = area.Grown(Flat + BankReach);
        if (leaf.Heights is { } ground)
        {
            var v = CubeGeometry.Vertices(ground.Key, ground.Bits, ground.Heights);
            float[]? heights = null;
            for (int k = 0; k < ground.Heights.Length; k++)
            {
                if (float.IsNaN(ground.Heights[k])) continue;
                var q = hall.In(anchor, v[k * 3], v[k * 3 + 1], v[k * 3 + 2]);
                if (!near.Contains(q.Right, q.Up)) continue;
                float dr = Math.Max(0, Math.Max(area.Right0 - q.Right, q.Right - area.Right1)), du = Math.Max(0, Math.Max(area.Up0 - q.Up, q.Up - area.Up1)), away = MathF.Sqrt(dr * dr + du * du);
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

    /// <summary>A building without what stands in a hall, null when nothing does; what is left of a larger one has no door of its own (its rooms would lead into the hall).</summary>
    private static Building? Without(Building b, EnuFrame anchor, in Place hall)
    {
        var t = b.Triangles;
        var kept = new List<float>();
        float all = 0, inside = 0;
        for (int k = 0; k + 8 < t.Length; k += 9)
        {
            Vector3 p = new(t[k], t[k + 1], t[k + 2]), q = new(t[k + 3], t[k + 4], t[k + 5]), r = new(t[k + 6], t[k + 7], t[k + 8]), m = (p + q + r) / 3;
            float size = (q - p).Cross(r - p).Length();
            all += size;
            var at = hall.In(anchor, m.X, m.Y, m.Z);
            // (its own walls may stand a little outside the hall's)
            if (hall.Hall.Contains(at.Right, at.Up, 1f)) inside += size;
            else kept.AddRange(t.AsSpan(k, 9));
        }
        if (inside <= 0) return null;
        if (inside >= Same * all) kept.Clear();
        return new Building
        {
            Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [.. kept], Shaft = b.Shaft || kept.Count > 0,
        };
    }

    public static void Dress(CubeLeafContent leaf)
    {
        foreach (var hall in Halls.Value) Dress(leaf, hall);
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
                (left ??= [.. tile.Buildings])[i] = new Building
                {
                    Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [], Shaft = b.Shaft, Lining = b.Lining,
                };
            }
        }
        if (left != null) leaf.Buildings = tile.With(left);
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
