using Godot;

namespace UnitSport.World.Rail;

/// <summary>
/// The drivable-train checks' course (#71), built in code: a standard-gauge oval of two 1,500 m straights and two 400 m curves,
/// a passing loop on the left of the first straight (two turnouts, the loop's track 4.5 m off the main, both tracks between the
/// same two switches), a 60 km/h zone on the main beside the loop, and the second straight over a 15 m hump (2%). Laid out from
/// <paramref name="origin"/>, the first straight running -Z.
/// </summary>
public sealed class FixtureTracks : GraphTracks
{
    private readonly Core.OriginFrame _frame;
    public override Core.OriginFrame Frame => _frame;

    /// <summary>Where the loop leaves and rejoins the main (m along the first straight from its start).</summary>
    public const float LoopFrom = 300f, LoopTo = 900f, LoopOffset = 4.5f, Ease = 60f;
    public const float Straight = 1500f, Radius = 400f, Hump = 15f, ZoneKmh = 60f;

    /// <summary>The pieces by name, for the checks: "a1" to the first switch, "a2" the main beside the loop, "loop", "a3", "c1", "b1", "b2", "c2".</summary>
    public readonly Dictionary<string, PolylinePiece> Named = new();

    /// <param name="zoneKmh">The limit beside the loop (#2135: the walk-aboard checks run at 80 km/h along the main, 160).</param>
    public FixtureTracks(Vector3 origin, Core.OriginFrame frame, float zoneKmh = ZoneKmh)
    {
        _frame = frame;
        // node keys: 1 the oval's start, 2 and 3 the loop's switches, 4 the first straight's end, 5 the second straight's start
        // (after the far curve), 6 the hump's top
        var o = origin;
        Add("a1", 1, 2, Line(o, o + new Vector3(0, 0, -LoopFrom)), 160f);
        Add("a2", 2, 3, Line(o + new Vector3(0, 0, -LoopFrom), o + new Vector3(0, 0, -LoopTo)), zoneKmh);
        Add("loop", 2, 3, LoopLine(o), 0f);
        Add("a3", 3, 4, Line(o + new Vector3(0, 0, -LoopTo), o + new Vector3(0, 0, -Straight)), 160f);
        Add("c1", 4, 5, Arc(o + new Vector3(Radius, 0, -Straight), Mathf.Pi, Mathf.Tau), 0f);
        var top = o + new Vector3(2f * Radius, Hump, -Straight * 0.5f);
        Add("b1", 5, 6, Line(o + new Vector3(2f * Radius, 0, -Straight), top), 160f);
        Add("b2", 6, 7, Line(top, o + new Vector3(2f * Radius, 0, 0)), 160f);
        Add("c2", 7, 1, Arc(o + new Vector3(Radius, 0, 0), 0f, Mathf.Pi), 0f);
    }

    private void Add(string name, long from, long to, Vector3[] pts, float limit)
    {
        var cum = PolylinePiece.Lengths(pts);
        var lim = limit > 0f ? Enumerable.Repeat(limit, pts.Length).ToArray() : PolylinePiece.CurveLimits(pts, cum, 160f);
        var p = new PolylinePiece
        {
            Points = pts, Cumulative = cum, Limits = lim, StartKey = from, EndKey = to,
            Id = TrackIds.Piece(from, to, Stable(name)), Kind = TrackKind.Standard,
        };
        Named[name] = p;
        AddPiece(p);
    }

    /// <summary>A name's hash, the same in every process (string.GetHashCode is not).</summary>
    private static long Stable(string name)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in name) h = (h ^ c) * 1099511628211UL;
        return (long)h;
    }

    /// <summary>A straight every 5 m.</summary>
    private static Vector3[] Line(Vector3 a, Vector3 b)
    {
        int n = Math.Max(1, (int)(a.DistanceTo(b) / 5f));
        return Enumerable.Range(0, n + 1).Select(i => a.Lerp(b, i / (float)n)).ToArray();
    }

    /// <summary>A half circle round <paramref name="centre"/> from angle <paramref name="from"/> to <paramref name="to"/> (0: +X), every ~5 m.</summary>
    private static Vector3[] Arc(Vector3 centre, float from, float to)
    {
        int n = (int)(Mathf.Abs(to - from) * Radius / 5f);
        return Enumerable.Range(0, n + 1).Select(i =>
        {
            float a = Mathf.Lerp(from, to, i / (float)n);
            return centre + new Vector3(Mathf.Cos(a) * Radius, 0, Mathf.Sin(a) * Radius);
        }).ToArray();
    }

    /// <summary>The loop: off the main to its left (-X, running -Z) along a reverse curve over <see cref="Ease"/> m, along, and back.</summary>
    private static Vector3[] LoopLine(Vector3 o)
    {
        var pts = new List<Vector3>();
        for (float z = LoopFrom; z <= LoopTo + 0.01f; z += 5f)
        {
            float off = z < LoopFrom + Ease ? Smooth((z - LoopFrom) / Ease)
                : z > LoopTo - Ease ? Smooth((LoopTo - z) / Ease) : 1f;
            pts.Add(o + new Vector3(-LoopOffset * off, 0, -z));
        }
        return pts.ToArray();
        static float Smooth(float t) => t * t * (3f - 2f * t);
    }

    /// <summary>Moves the course with the world origin.</summary>
    public void Shift(Func<Vector3, Vector3> move)
    {
        foreach (var p in Pieces) p.Shift(move);
        Raise();
    }
}
