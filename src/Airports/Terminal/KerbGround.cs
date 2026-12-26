using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// How high the ground may stand on a terminal's street side (#2970), over its ground floor. A survey sees no ground under a deck or
/// a building and draws a slope to whatever stands round it: before Zurich's Terminal 1, under the departures road, it rises 5 m
/// against the glass. So between a street wall and its kerb the ground is at most on a line from the entrances' floor to the kerb's
/// height, level with the kerb for a lane past it, and then goes up to its own height as steeply as a road may, and further out as an
/// embankment. A shallow dip in it is as false, and is filled by the same measure downwards; what lies deeper than <see cref="Fill"/> is a
/// way down under the airport and stays. Before the doors, as far as the lane past the kerb, it is paved.
/// </summary>
public sealed class KerbGround
{
    /// <summary>A kerb farther than this from the wall is no way to a door over open ground, metres.</summary>
    private const float Deep = 45;
    /// <summary>Beside the lines from wall to kerb, and past the kerb, the ground is as high as on them: the lines' spacing and a lane.</summary>
    private const float Lane = 6;
    /// <summary>Then this grade for this far, and <see cref="Bank"/> until <see cref="Reach"/>.</summary>
    private const float Grade = 0.08f, Gentle = 10, Bank = 2f / 3;
    /// <summary>A dip this deep is filled, metres; one twice as deep is left whole, and between them less and less.</summary>
    public const float Fill = 2.5f;
    /// <summary>The room over a kerb that a deck leaves, metres.</summary>
    private const float Clear = 2.8f;
    /// <summary>Ground farther than this from every line is not this street's, metres.</summary>
    public const float Reach = 36;

    private readonly List<(Vector2 Wall, Vector2 Kerb)> _lines = [];
    private readonly float _floor, _kerb;

    /// <summary>The box all it may lower lies in.</summary>
    public Vector2 Min { get; } = new(float.MaxValue, float.MaxValue);
    public Vector2 Max { get; } = new(float.MinValue, float.MinValue);

    private KerbGround(List<(Vector2, Vector2)> lines, float floor, float kerb)
    {
        (_lines, _floor, _kerb) = (lines, floor, Math.Max(floor, kerb));
        foreach (var (a, b) in _lines) (Min, Max) = (Min.Min(a).Min(b), Max.Max(a).Max(b));
        (Min, Max) = (Min - new Vector2(Reach, Reach), Max + new Vector2(Reach, Reach));
    }

    /// <summary>A terminal's, null without a kerb on the ground within reach of its walls.</summary>
    /// <param name="floor">The entrances' floor and the kerb's ground, both over the height the caller counts from.</param>
    /// <param name="at">A point of the airport's plan in the caller's.</param>
    public static KerbGround? Of(SiteTerminal t, SiteKerb? k, double floor, double kerb, Func<SitePoint, Vector2> at)
    {
        if (k is not { Layer: <= 0 } || k.Line.Count < 2 || !double.IsFinite(kerb)) return null;
        var walls = new Region(t.Outline.Outer.Select(at).ToList());
        var line = k.Line.Select(at).ToList();
        var lines = new List<(Vector2, Vector2)>();
        foreach (var p in LandsideRules.Every(k.Line, 3).Select(at))
            if (!walls.Contains(p)) Add(Nearest(walls.Edges(), p), p);
        // a wall that looks at the kerb but is nobody's nearest: the middle of a recess
        foreach (var (wall, off) in SiteLevels.Points(t.Outline.Outer))
        {
            var (w, o) = (at(wall), at(off));
            var p = Nearest(line.Zip(line.Skip(1)), w);
            if ((p - w).Dot(o - w) > 0.7f * p.DistanceTo(w) * o.DistanceTo(w)) Add(w, p);
        }
        return lines.Count == 0 ? null : new KerbGround(lines, (float)floor, (float)kerb);

        void Add(Vector2 wall, Vector2 p)
        {
            if (wall.DistanceTo(p) > Deep) return;
            for (float u = 0.1f; u < 0.95f; u += 0.1f) if (walls.Contains(wall.Lerp(p, u))) return;
            lines.Add((wall, p));
        }
    }

    private static Vector2 Nearest(IEnumerable<(Vector2 A, Vector2 B)> edges, Vector2 p)
    {
        var (best, at) = (float.MaxValue, p);
        foreach (var (a, b) in edges)
        {
            var q = a.Lerp(b, Along(a, b, p));
            if (q.DistanceSquaredTo(p) < best) (best, at) = (q.DistanceSquaredTo(p), q);
        }
        return at;
    }

    private static float Along(Vector2 a, Vector2 b, Vector2 p) => Math.Clamp((p - a).Dot(b - a) / Math.Max(1e-6f, (b - a).LengthSquared()), 0, 1);

    /// <summary>Whether something this wide, metres to each side, passes over the street's kerb at a point, high enough for a bus under it.</summary>
    public bool Over(Vector3 p, float half) =>
        p.Y > _kerb + Clear && _lines.Any(l => l.Kerb.DistanceSquaredTo(new Vector2(p.X, p.Z)) < (half + Lane) * (half + Lane));

    /// <summary>Whether the street has a say at a point.</summary>
    public bool Governs(Vector2 p) => !float.IsPositiveInfinity(Most(p));

    /// <summary>The highest the ground may stand at a point; infinite where the street has no say.</summary>
    public float Most(Vector2 p) => Line(p) is var (y, _, off) ? y + off : float.PositiveInfinity;

    /// <summary>The lowest the ground lies at a point but for a way down; minus infinity where the street has no say.</summary>
    public float Least(Vector2 p) => Line(p) is var (y, _, off) ? y - off : float.NegativeInfinity;

    /// <summary>The height ground of this height gets at a point.</summary>
    public float Settled(Vector2 p, float own)
    {
        if (Line(p) is not var (y, _, off)) return own;
        float dip = y - off - own;
        return own > y + off ? y + off : dip <= 0 || dip >= 2 * Fill ? own : y - off - 2 * Math.Max(0, dip - Fill);
    }

    /// <summary>Whether a point is on the paving before the doors.</summary>
    public bool Paved(Vector2 p) => Line(p) is var (_, d, _) && d <= Lane;

    /// <summary>The height on the nearest line from wall to kerb, how far that is, and how much the ground may be off it there.</summary>
    private (float Y, float Away, float Off)? Line(Vector2 p)
    {
        if (p.X < Min.X || p.Y < Min.Y || p.X > Max.X || p.Y > Max.Y) return null;
        float best = Reach * Reach, y = float.PositiveInfinity;
        foreach (var (wall, kerb) in _lines)
        {
            float u = Along(wall, kerb, p), d = wall.Lerp(kerb, u).DistanceSquaredTo(p);
            if (d < best) (best, y) = (d, Mathf.Lerp(_floor, _kerb, u));
        }
        if (float.IsPositiveInfinity(y)) return null;
        float away = MathF.Sqrt(best), past = Math.Max(0, away - Lane);
        return (y, away, Math.Min(past, Gentle) * Grade + Math.Max(0, past - Gentle) * Bank);
    }
}
