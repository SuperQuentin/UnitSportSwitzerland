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
    public const float Flat = 3.5f, Blend = 14, Flange = 0.5f;
    /// <summary>The flange goes down this far: steep, so that it meets the ground, which is no smoother than its points, in a straight line; not too steep to walk.</summary>
    public const float Dip = 0.3f;
    /// <summary>The ground is under the floor this far from the wall: more than its points are apart (1.2 m, on the diagonal).</summary>
    public const float Low = 1.75f;
    /// <summary>The ground lies this far under what it is laid for, all the way under a slab: further down there, it came up through the slab's flange in teeth.</summary>
    public const float Under = 0.05f;
    /// <summary>A wall goes down this far under its floor or the lower ground laid at it, a storey: a building beside it with a lower floor, or a street, takes the ground there down further (#3365).</summary>
    public const float Footing = 4;
    /// <summary>A step the ground takes up by itself.</summary>
    private const float Level = 0.5f;
    /// <summary>A gate this far over or under the ground outside is a bridge's; before one nearer to it the ground is laid level with its floor.</summary>
    internal const float OnFoot = 2.5f;

    /// <summary>A stretch of slab, or of wall going down to lower ground: the wall's two ends, outward, and the heights there.</summary>
    public readonly record struct Strip(Vector2 A, Vector2 B, Vector2 OutA, Vector2 OutB);

    private readonly TerminalPlan _plan;
    private readonly float _highest;
    private readonly List<(Vector2 A, Vector2 B, Vector2 Out, float Y)> _doors = [];

    public TerminalApron(TerminalPlan plan)
    {
        _plan = plan;
        foreach (var d in plan.Doors)
        {
            if (d.To != TerminalDoor.Outside || plan.Outline.EdgeDistance(d.At) > 0.3f) continue;
            float y = plan.Levels[d.Level].Y;
            if (d.Upper || d.Kind != DoorKind.Entrance && Math.Abs(Own(d.At) - y) > OnFoot) continue;
            var side = new Vector2(-d.Out.Y, d.Out.X) * (d.Width / 2 + 0.5f);
            _doors.Add((d.At - side, d.At + side, d.Out, y));
        }
        foreach (var r in plan.Rim) _highest = Math.Max(_highest, r.Y);
        foreach (var d in _doors) _highest = Math.Max(_highest, d.Y);
    }

    /// <summary>Whether a door leads out onto the apron itself: a gate of the floor that is on its ground, or so near that the ground comes up to it.</summary>
    public static bool WalksOut(TerminalPlan plan, int door)
    {
        var d = plan.Doors[door];
        return d.To == TerminalDoor.Outside && d.Kind is (DoorKind.Gate or DoorKind.Apron) && MathF.Abs(plan.Levels[d.Level].Y - Before(plan, door)) < OnFoot;
    }

    /// <summary>The apron before a door, over the ground floor, m.</summary>
    public static float Before(TerminalPlan plan, int door)
    {
        float ground = plan.Levels[plan.ApronLevel].Y, best = 20;
        foreach (var r in plan.Rim) if (r.At.DistanceTo(plan.Doors[door].At) is var off && off < best) (best, ground) = (off, r.Y);
        return ground;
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
        float y = HeightAt(p);
        return Mathf.Lerp(own, y - Under, w);
    }

    /// <summary>The highest that ground or slab may stand at a point outside, where the apron farther out has the height <paramref name="own"/>: for what is to stand clear of it.</summary>
    public float Top(Vector2 p, float own)
    {
        float y = HeightAt(p);
        return _plan.Outline.EdgeDistance(p) <= Flat + Flange ? y : Math.Max(y, Ground(p, own) ?? own);
    }

    /// <summary>Nothing outside is laid higher than this, where the apron farther out has the height <paramref name="own"/>.</summary>
    public float Highest(float own) => Math.Max(_highest, own);

    /// <summary>Whether the ground has to be under this floor at a point: inside, and so near the wall that what it does there shows inside.</summary>
    public bool Covers(Vector2 p) => _plan.Outline.Contains(p) || _plan.Outline.EdgeDistance(p) < Low;

    /// <summary>
    /// Whether the ground at a point is paved as the slab is: under one and a cell of the ground past its edge, so that the slab
    /// goes over into ground of its own colour whatever the data has there.
    /// </summary>
    public bool Paved(Vector2 p) => !_plan.Outline.Contains(p) && _plan.Outline.EdgeDistance(p) < Flat + Flange + Low && !Built(p) && HeightAt(p) > 0.02f;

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

    /// <summary>
    /// What stands outside at the walls: the slab that carries the ground's height to the wall where the floor is below it, and
    /// everywhere else the wall's foot, mostly hidden in the ground. Four corners each, over the ground floor: x, up, z; clockwise as seen from above or
    /// from outside, for a material that draws one side.
    /// </summary>
    public IEnumerable<(Vector3 A, Vector3 B, Vector3 C, Vector3 D, bool Foot)> Faces()
    {
        foreach (var strip in Strips())
        {
            var (a, b, oa, ob) = strip;
            var (ra, rb) = Reach(strip);
            if (Math.Max(ra, rb) <= 0) continue;
            float ya = HeightAt(a + oa * 0.05f), yb = HeightAt(b + ob * 0.05f);
            // (its middle by itself: beside a door the ground can be up at both ends and down between them)
            if (a != b && Math.Min(Math.Min(ya, yb), HeightAt((a + b) / 2 + oa * 0.05f)) < 0.02f)
                yield return Seen(At(a, Math.Min(ya, 0) - Footing), At(b, Math.Min(yb, 0) - Footing), At(b, 0), At(a, 0), new Vector3(oa.X, 0, oa.Y), true);
            if (Math.Max(ya, yb) < 0.02f) continue;
            // out in steps: the middle is not on the line between the ends beside a door
            float from = 0;
            foreach (float to in new[] { Flat / 2, Flat, Flat + Flange })
            {
                if (from >= Math.Max(ra, rb)) break;
                yield return Seen(Out(a, oa, Math.Min(from, ra)), Out(b, ob, Math.Min(from, rb)), Edge(b, ob, Math.Min(to, rb)), Edge(a, oa, Math.Min(to, ra)), Vector3.Up, false);
                from = to;
            }
        }
        static Vector3 At(Vector2 p, float y) => new(p.X, y, p.Y);
        // (which way round the walls run differs between a building's outside and a courtyard)
        static (Vector3, Vector3, Vector3, Vector3, bool) Seen(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 from, bool foot) =>
            ((b - a).Cross(c - a) + (c - a).Cross(d - a)).Dot(from) > 0 ? (d, c, b, a, foot) : (a, b, c, d, foot);
        Vector3 Out(Vector2 at, Vector2 o, float d) => At(at + o * d, HeightAt(at + o * Math.Max(0.05f, d)));
        // (its outer edge dips into the ground, one that ends at a wall does not)
        Vector3 Edge(Vector2 at, Vector2 o, float d) { var p = Out(at, o, d); return d < Flat + Flange ? p : p with { Y = p.Y - Dip }; }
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
