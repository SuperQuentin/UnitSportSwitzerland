using Godot;
using UnitSport.Interiors;

namespace UnitSport.Airports.Terminal;

/// <summary>
/// A walkway or a gate's own bay that sticks out of a hall (#2965): one storey high, whatever the hall is. <see cref="A"/> to
/// <see cref="B"/> is its mouth, <see cref="Floor"/> on the left of it.
/// </summary>
public sealed record TerminalArm(Region Floor, Vector2 A, Vector2 B)
{
    /// <summary>Headroom in it, and its roof over the floor, metres.</summary>
    public const float Clear = 3.8f, Roof = 4.2f;
    /// <summary>A hall this much higher than an arm lets it be lower.</summary>
    public const float Step = 1.5f;
    /// <summary>The widest arm, and the least it sticks out.</summary>
    public const float Widest = 8.4f, Deep = 5;

    public TerminalArm Map(Func<Vector2, Vector2> f, bool mirrored) => new(Floor.Map(f), f(mirrored ? B : A), f(mirrored ? A : B));

    /// <summary>
    /// The arms of a hall's piece, each as long as it goes, and the piece without them. <paramref name="outside"/>: whether a stretch
    /// of its edge is the building's own wall; an arm with a neighbour is a passage.
    /// </summary>
    public static (Region Body, List<TerminalArm> Arms) Of(Region piece, Func<Vector2, Vector2, bool> outside)
    {
        var ring = piece.Outer;
        int n = ring.Length;
        var mouths = new List<(Vector2 A, Vector2 B)>();
        bool Reflex(int i) => (ring[i] - ring[(i + n - 1) % n]).Cross(ring[(i + 1) % n] - ring[i]) < -1e-4f;
        for (int i = 0; i < n; i++)
        {
            if (!Reflex(i)) continue;
            var p = ring[i];
            // the hall's wall carried on across the mouth, either way
            foreach (var from in new[] { ring[(i + n - 1) % n], ring[(i + 1) % n] })
                if (Hit(p, (p - from).Normalized(), i) is { } q) mouths.Add((p, q));
            // or straight to the other corner
            for (int j = i + 2; j < n; j++)
                if (Reflex(j) && ring[j].DistanceTo(p) <= Widest && Open(i, j)) mouths.Add((p, ring[j]));
        }
        var found = new List<(TerminalArm Arm, List<Vector2> Points)>();
        foreach (var (a, b) in mouths)
        {
            if (a.DistanceTo(b) is < 1 or > Widest || piece.Split(a, b) is not { } parts) continue;
            foreach (var (part, from, to) in new[] { (parts.Left, a, b), (parts.Right, b, a) })
            {
                if (part.Holes.Count > 0 || part.Area > piece.Area / 2 || part.Area < 8) continue;
                var side = (to - from).Normalized();
                if (part.Outer.Max(p => side.Cross(p - from)) < Deep || !part.Edges().All(e => Mouth(e.A, e.B, from, to) || outside(e.A, e.B))) continue;
                var points = new List<Vector2>();
                bool narrow = true;
                for (float x = MathF.Floor(part.Min.X) + 0.5f; narrow && x < part.Max.X; x++)
                    for (float y = MathF.Floor(part.Min.Y) + 0.5f; narrow && y < part.Max.Y; y++)
                        if (new Vector2(x, y) is var p && part.Contains(p)) { points.Add(p); narrow = part.EdgeDistance(p) <= Widest / 2; }
                if (narrow && points.Count > 0) found.Add((new TerminalArm(part, from, to), points));
            }
        }
        var arms = new List<TerminalArm>();
        var taken = new List<List<Vector2>>();
        var body = piece;
        foreach (var (arm, points) in found.OrderByDescending(f => f.Arm.Floor.Area).ThenBy(f => f.Arm.A.X).ThenBy(f => f.Arm.A.Y))
        {
            if (arms.Where((o, i) => points.Any(o.Floor.Contains) || taken[i].Any(arm.Floor.Contains)).Any()) continue;
            if (body.Split(arm.A, arm.B) is not { } parts || parts.Right.Area < piece.Area / 2) continue;
            body = parts.Right;
            arms.Add(arm with { Floor = parts.Left });
            taken.Add(points);
        }
        return (body, arms);

        static bool Mouth(Vector2 a, Vector2 b, Vector2 from, Vector2 to) => RoomShapes.EdgeDistance([from, to], (a + b) / 2) < 0.02f && Math.Abs((b - a).Normalized().Cross((to - from).Normalized())) < 0.02f;

        // the first wall a line from a corner meets
        Vector2? Hit(Vector2 p, Vector2 d, int corner)
        {
            float best = Widest + 0.01f;
            Vector2? at = null;
            for (int k = 0; k < n; k++)
            {
                if (k == corner || (k + 1) % n == corner) continue;
                var (a, e) = (ring[k], ring[(k + 1) % n] - ring[k]);
                float cross = d.Cross(e);
                if (Math.Abs(cross) < 1e-6f) continue;
                float t = (a - p).Cross(e) / cross, u = (a - p).Cross(d) / cross;
                if (t < 0.5f || t >= best || u < 0 || u > 1) continue;
                (best, at) = (t, a + e * u);
            }
            return at is { } q && piece.Contains((p + q) / 2) ? at : null;
        }

        bool Open(int i, int j)
        {
            var (p, q) = (ring[i], ring[j]);
            if (!piece.Contains((p + q) / 2)) return false;
            for (int k = 0; k < n; k++)
            {
                int l = (k + 1) % n;
                if (k == i || l == i || k == j || l == j) continue;
                if ((q - p).Cross(ring[k] - p) * (q - p).Cross(ring[l] - p) < 0 && (ring[l] - ring[k]).Cross(p - ring[k]) * (ring[l] - ring[k]).Cross(q - ring[k]) < 0) return false;
            }
            return true;
        }
    }
}
