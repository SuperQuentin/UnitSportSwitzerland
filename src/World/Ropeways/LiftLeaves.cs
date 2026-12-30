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

    public static void Dress(CubeLeafContent leaf)
    {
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
                    Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, FloorLift = b.FloorLift, Triangles = [], Shaft = b.Shaft, Dwellings = b.Dwellings, Lining = b.Lining,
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
