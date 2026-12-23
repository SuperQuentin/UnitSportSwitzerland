using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// The ground at a terminal's walls (#2653), in the plan's frame and over its ground floor: the ground's own height, level with
/// the floor where they are less than half a metre apart and before the doors one walks out of. Where it lies above the floor, a
/// slab from the wall outward carries it, for the ground itself has to stay under the floor as far as its own points are apart.
/// </summary>
public sealed class TerminalApron
{
    /// <summary>Level this far from a wall or a door, then led back to the ground's own height until <see cref="Blend"/>; the slab's flange beyond.</summary>
    public const float Flat = 3.5f, Blend = 14, Flange = 1.2f;
    /// <summary>The ground is under the floor this far from the wall: more than its points are apart (1.2 m, on the diagonal).</summary>
    public const float Low = 1.75f;
    /// <summary>The ground lies this far under what it is laid for.</summary>
    public const float Under = 0.05f;
    /// <summary>A step the ground takes up by itself.</summary>
    private const float Level = 0.5f;
    /// <summary>A gate this far over or under the ground outside is a bridge's.</summary>
    private const float OnFoot = 2.5f;

    /// <summary>A stretch of slab, or of wall going down to lower ground: the wall's two ends, outward, and the heights there.</summary>
    public readonly record struct Strip(Vector2 A, Vector2 B, Vector2 OutA, Vector2 OutB);

    private readonly TerminalPlan _plan;
    private readonly List<(Vector2 A, Vector2 B, Vector2 Out, float Y)> _doors = [];

    public TerminalApron(TerminalPlan plan)
    {
        _plan = plan;
        foreach (var d in plan.Doors)
        {
            if (d.To != TerminalDoor.Outside || plan.Outline.EdgeDistance(d.At) > 0.3f) continue;
            float y = plan.Levels[d.Level].Y;
            if (d.Kind != DoorKind.Entrance && Math.Abs(Own(d.At) - y) > OnFoot) continue;
            var side = new Vector2(-d.Out.Y, d.Out.X) * (d.Width / 2 + 0.5f);
            _doors.Add((d.At - side, d.At + side, d.Out, y));
        }
    }

    /// <summary>The ground outside, by the nearest stretch of wall; 0 in a courtyard and where nobody knows it.</summary>
    private float Own(Vector2 p)
    {
        var rim = _plan.Rim;
        if (rim.Count < 3) return 0;
        var (wall, _) = Nearest(_plan.Outline.Edges(), p);
        float best = float.MaxValue, y = 0;
        for (int i = 0; i < rim.Count; i++)
        {
            var (a, b) = (rim[i], rim[(i + 1) % rim.Count]);
            float u = Along(a.At, b.At, wall), d = a.At.Lerp(b.At, u).DistanceTo(wall);
            if (d < best) (best, y) = (d, Mathf.Lerp(a.Y, b.Y, u));
        }
        return best < 5 ? y : 0;
    }

    private static float Along(Vector2 a, Vector2 b, Vector2 p) => Math.Clamp((p - a).Dot(b - a) / Math.Max(1e-6f, (b - a).LengthSquared()), 0, 1);

    private static (Vector2 At, float Distance) Nearest(IEnumerable<(Vector2 A, Vector2 B)> edges, Vector2 p)
    {
        float best = float.MaxValue;
        var at = p;
        foreach (var (a, b) in edges)
        {
            var q = a.Lerp(b, Along(a, b, p));
            if (q.DistanceSquaredTo(p) < best) (best, at) = (q.DistanceSquaredTo(p), q);
        }
        return (at, MathF.Sqrt(best));
    }

    /// <summary>The height wanted at a wall or a few metres off it, over the ground floor.</summary>
    public float HeightAt(Vector2 p)
    {
        float own = Own(p), off = Math.Abs(own);
        float y = off <= Level ? 0 : off >= 2 * Level ? own : Math.Sign(own) * 2 * (off - Level);
        float most = 0, sum = 0, weights = 0;
        foreach (var d in _doors)
        {
            if ((p - d.A).Dot(d.Out) < -Flat) continue;
            float w = 1 - Mathf.SmoothStep(Flat, Blend, d.A.Lerp(d.B, Along(d.A, d.B, p)).DistanceTo(p));
            if (w <= 0) continue;
            most = Math.Max(most, w);
            sum += w * w * d.Y;
            weights += w * w;
        }
        return weights > 0 ? Mathf.Lerp(y, sum / weights, most) : y;
    }

    /// <summary>What the ground is laid to at a point whose own height over the floor is <paramref name="own"/>; null: left as it is.</summary>
    public float? Ground(Vector2 p, float own)
    {
        if (_plan.Outline.Contains(p)) return -Under;
        if (Built(p)) return null;
        float near = _plan.Outline.EdgeDistance(p), w = 1 - Mathf.SmoothStep(Flat, Blend, near);
        if (w <= 0) return null;
        return Mathf.Lerp(own, HeightAt(p) - Under, w);
    }

    /// <summary>Whether the ground has to be under this floor at a point: inside, and so near the wall that what it does there shows inside.</summary>
    public bool Covers(Vector2 p) => _plan.Outline.Contains(p) || _plan.Outline.EdgeDistance(p) < Low;

    private bool Built(Vector2 p)
    {
        foreach (var o in _plan.Beside) if (o.Contains(p)) return true;
        return false;
    }

    /// <summary>
    /// How far either end of a strip goes out before it meets a building, this one's other wing or the next one. Each end by
    /// itself, looked at a little inside the strip: in an inner corner an end runs along the other wall, and is not stopped by it.
    /// </summary>
    public (float A, float B) Reach(in Strip s)
    {
        var along = s.A == s.B ? Vector2.Zero : (s.B - s.A).Normalized() * 0.05f;
        return (Free(s.A + along, s.OutA), Free(s.B - along, s.OutB));
        float Free(Vector2 from, Vector2 o)
        {
            for (float d = 0.1f; d <= Flat + Flange; d += 0.1f)
                if (from + o * d is var p && (Built(p) || _plan.Outline.Contains(p))) return d - 0.1f;
            return Flat + Flange;
        }
    }

    /// <summary>The walls all round in stretches of 2 m, with the way out at each end: two stretches meet in one line at a corner.</summary>
    public IEnumerable<Strip> Strips()
    {
        foreach (var ring in _plan.Outline.Rings)
        {
            var outs = new List<(Vector2 A, Vector2 B, Vector2 Out)>();
            foreach (var (a, b) in RingEdges(ring))
            {
                if (a.DistanceTo(b) < 0.02f) continue;
                var d = (b - a).Normalized();
                var o = new Vector2(d.Y, -d.X);
                if (_plan.Outline.Contains((a + b) / 2 + o * 0.02f)) o = -o;
                outs.Add((a, b, o));
            }
            for (int i = 0; i < outs.Count; i++)
            {
                var (a, b, o) = outs[i];
                var next = outs[(i + 1) % outs.Count].Out;
                int n = Math.Max(1, (int)MathF.Ceiling(a.DistanceTo(b) / 2));
                for (int k = 0; k < n; k++) yield return new Strip(a.Lerp(b, (float)k / n), a.Lerp(b, (float)(k + 1) / n), o, o);
                // round an outer corner, a fan
                if (next.Dot((b - a).Normalized()) <= 0.01f) continue;
                int turns = Math.Max(1, (int)MathF.Ceiling(o.DistanceTo(next) / 0.4f));
                for (int k = 0; k < turns; k++) yield return new Strip(b, b, Fan(k), Fan(k + 1));
                Vector2 Fan(int k) => k == 0 ? o : k == turns ? next : o.Lerp(next, (float)k / turns).Normalized();
            }
        }
    }

    private static IEnumerable<(Vector2 A, Vector2 B)> RingEdges(Vector2[] ring)
    {
        for (int i = 0; i < ring.Length; i++) yield return (ring[i], ring[(i + 1) % ring.Length]);
    }
}
