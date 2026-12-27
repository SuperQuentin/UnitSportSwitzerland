using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

// Plain C#, Godot's vectors only: linked into the unit tests (docs/notes/general/testing.md).

/// <summary>
/// How high a building's wall really stands behind a door (#3070). A door's headroom was the building's one eave, and
/// <see cref="BuildingFootprint.DoorOnWall"/> asks a single point a metre up: on a joined solid down a slope a low yard wall
/// passed both, and the door or the shop front stood in the air over it. One is made per building, its wall triangles kept.
/// </summary>
public sealed class DoorWall
{
    /// <summary>How far a wall may stand from the door's plane, m, and how square to it (the cosine: a many-sided tank's next side counts).</summary>
    private const float Reach = 0.15f, Square = 0.85f;

    /// <summary>A gap in the triangles this small is still one wall, m.</summary>
    private const float Gap = 0.12f;

    /// <summary>How much of a door or its glass may stand over the wall, m: a frame against a sloping eave.</summary>
    public const float Slack = 0.1f;

    /// <summary>How far apart a glazed front's wall is asked, m.</summary>
    private const float Step = 0.25f;

    private readonly record struct Wall(Vector3 A, Vector3 B, Vector3 C, Vector3 Normal, float X0, float X1, float Z0, float Z1, float Top);

    private readonly List<Wall> _walls = new();
    private readonly float _base;

    public DoorWall(Building b)
    {
        _base = b.MinY;
        for (int t = 0; t < b.TriangleCount; t++)
        {
            var (p, q, r) = b.Tri(t);
            var n = (q - p).Cross(r - p);
            float len = n.Length();
            if (len < 1e-6f || Math.Abs(n.Y) > 0.5f * len) continue;
            _walls.Add(new Wall(p, q, r, n / len,
                Math.Min(p.X, Math.Min(q.X, r.X)) - Reach, Math.Max(p.X, Math.Max(q.X, r.X)) + Reach,
                Math.Min(p.Z, Math.Min(q.Z, r.Z)) - Reach, Math.Max(p.Z, Math.Max(q.Z, r.Z)) + Reach, Math.Max(p.Y, Math.Max(q.Y, r.Y))));
        }
    }

    /// <summary>
    /// The height the wall reaches without a break above <paramref name="at"/> (a point on the wall, at the sill), square to
    /// <paramref name="outward"/>; negative infinity where no wall stands a metre above the sill.
    /// </summary>
    public float Top(Vector3 at, Vector3 outward)
    {
        // under the solid's base is its footing (#2418): the wall asked about is the one above
        float y0 = Math.Max(at.Y + 1f, _base + 0.3f);
        List<(float Lo, float Hi)>? spans = null;
        foreach (var w in _walls)
        {
            if (at.X < w.X0 || at.X > w.X1 || at.Z < w.Z0 || at.Z > w.Z1 || w.Top < y0 - Gap || Math.Abs(w.Normal.Dot(outward)) < Square) continue;
            if (Rise(w.A - at, w.B - at, w.C - at, outward) is { } s) (spans ??= new()).Add((s.Lo + at.Y, s.Hi + at.Y));
        }
        if (spans == null) return float.NegativeInfinity;
        spans.Sort((a, c) => a.Lo.CompareTo(c.Lo));
        float top = float.NegativeInfinity;
        foreach (var (lo, hi) in spans)
        {
            if (hi < y0 - Gap) continue;
            if (lo > (float.IsNegativeInfinity(top) ? y0 : top) + Gap) break;
            top = Math.Max(top, hi);
        }
        return top;
    }

    /// <summary>The lowest wall top behind a door <paramref name="width"/> wide: at its middle and a hand inside each jamb.</summary>
    public float TopBehind(Vector3 at, Vector3 outward, float width)
    {
        var side = Along(outward) * Math.Max(0f, width / 2 - 0.1f);
        float top = Top(at, outward);
        if (side == Vector3.Zero || float.IsNegativeInfinity(top)) return top;
        return Math.Min(top, Math.Min(Top(at - side, outward), Top(at + side, outward)));
    }

    /// <summary>
    /// The height a door standing at <paramref name="at"/> can have: <paramref name="height"/> where the wall behind it is that
    /// high, else what the wall holds, if at least <paramref name="least"/>; 0 where it holds no door.
    /// </summary>
    public float Fits(Vector3 at, Vector3 outward, float width, float height, float least)
    {
        float room = TopBehind(at, outward, width) - at.Y;
        if (height <= room + Slack) return height;
        return room >= least ? room : 0f;
    }

    /// <summary>
    /// How wide a front round <paramref name="at"/> may be, up to <paramref name="span"/>, for the wall to stand
    /// <paramref name="height"/> high behind all of it, the same each side.
    /// </summary>
    public float SpanWithin(Vector3 at, Vector3 outward, float span, float height)
    {
        var along = Along(outward);
        bool Holds(float s) => Top(at + along * s, outward) >= at.Y + height - Slack;
        if (span <= 0 || !Holds(0f)) return 0f;
        // the glass's ends stand a hand inside the span, as a door's jambs do
        float half = Math.Max(0f, span / 2 - 0.1f), good = 0f;
        while (good < half)
        {
            float next = Math.Min(half, good + Step);
            if (!Holds(next) || !Holds(-next)) return 2 * good;
            good = next;
        }
        return span;
    }

    private static Vector3 Along(Vector3 outward) => new(-outward.Z, 0, outward.X);

    /// <summary>Where the upright line through the origin crosses the triangle seen square on, if it lies within reach there.</summary>
    private static (float Lo, float Hi)? Rise(Vector3 p, Vector3 q, Vector3 r, Vector3 outward)
    {
        float lo = float.MaxValue, hi = float.MinValue;
        Cross(p, q); Cross(q, r); Cross(r, p);
        return lo <= hi ? (lo, hi) : null;

        void Cross(Vector3 a, Vector3 c)
        {
            float sa = a.Z * outward.X - a.X * outward.Z, sc = c.Z * outward.X - c.X * outward.Z;
            // a hair past the edge counts: neighbouring triangles agree to the millimetre, not to the bit
            const float hair = 0.005f;
            if (Math.Min(sa, sc) > hair || Math.Max(sa, sc) < -hair) return;
            if (Math.Abs(sa - sc) < 1e-4f) { Take(a); Take(c); return; }
            Take(a.Lerp(c, Math.Clamp(sa / (sa - sc), 0f, 1f)));
        }
        void Take(Vector3 v)
        {
            if (Math.Abs(v.Dot(outward)) > Reach) return;
            lo = Math.Min(lo, v.Y); hi = Math.Max(hi, v.Y);
        }
    }
}
