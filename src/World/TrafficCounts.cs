using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// A region's measured traffic (#2229, Ontario P7a): <c>traffic_counts.tsv</c> beside its leaves (<see cref="TrafficCountFormat"/>,
/// the City of London's counts and MTO's for the 401), each stretch's AADT given to the car lanes under it when a graph
/// is built, so the cars a client or the server spreads over the roads follow the counts (<see cref="Weight"/>). A lane
/// under no count, and every Swiss road, keeps its class's share. Plain C#: unit-tested.
/// </summary>
public static class TrafficCounts
{
    /// <summary>How far a lane's samples may lie from a counted stretch to be on it (m): a carriageway's half width and the map's slack.</summary>
    public const float MatchM = 18f;

    /// <summary>A lane runs along a stretch when their directions are within this (cosine, either way round).</summary>
    public const float AlongCos = 0.85f;

    /// <summary>
    /// The AADT whose lanes take a motorway's share (1): Highway 401 past London carries 60–90k, an arterial 15–35k, a
    /// collector a few thousand. A lane's weight is its AADT over this.
    /// </summary>
    public const float FullAadt = 60_000f;

    /// <summary>The least share a counted lane keeps: a quiet counted street still sees a car now and then.</summary>
    public const float MinWeight = 0.05f;

    private static List<TrafficCount> _rows = new();

    /// <summary>The region's counts (null: none). Set when the earth world starts, before its traffic builds.</summary>
    public static IReadOnlyList<TrafficCount>? Region { set => _rows = value?.Where(r => r.Line.Length > 0 && r.Aadt > 0).ToList() ?? new(); }

    public static int Count => _rows.Count;

    /// <summary>Whether a region's counts are loaded.</summary>
    public static bool Any => _rows.Count > 0;

    /// <summary>A counted lane's share of the cars (its class's share where <paramref name="aadt"/> is 0).</summary>
    public static float Weight(int aadt, float classWeight) => aadt > 0 ? Math.Clamp(aadt / FullAadt, MinWeight, 1f) : classWeight;

    /// <summary>The counted stretches in a world frame: each one's points there, its AADT.</summary>
    public static List<(Vector3[] Line, int Aadt)> InFrame(OriginFrame origin) =>
        _rows.Select(r => (r.Line.Select(p => origin.ToWorld(GlobalPos.FromEcef(p.ToEcef()))).ToArray(), r.Aadt)).ToList();

    /// <summary>
    /// For each lane (its centreline in the world frame), the AADT of the counted stretch it runs along, or 0: every third
    /// of its length within <see cref="MatchM"/> of the stretch and parallel to it. Several: the nearest. Pure.
    /// </summary>
    public static int[] Match(IReadOnlyList<Vector3[]> lanes, List<(Vector3[] Line, int Aadt)> counts)
    {
        var result = new int[lanes.Count];
        if (counts.Count == 0) return result;
        // the stretches' segments in 100 m cells
        const float cell = 100f;
        var grid = new Dictionary<(int, int), List<(int Count, Vector2 A, Vector2 B)>>();
        for (int c = 0; c < counts.Count; c++)
        {
            var l = counts[c].Line;
            for (int k = 0; k + 1 < l.Length; k++)
            {
                Vector2 a = new(l[k].X, l[k].Z), b = new(l[k + 1].X, l[k + 1].Z);
                int x0 = (int)MathF.Floor((MathF.Min(a.X, b.X) - MatchM) / cell), x1 = (int)MathF.Floor((MathF.Max(a.X, b.X) + MatchM) / cell);
                int z0 = (int)MathF.Floor((MathF.Min(a.Y, b.Y) - MatchM) / cell), z1 = (int)MathF.Floor((MathF.Max(a.Y, b.Y) + MatchM) / cell);
                if ((x1 - x0) * (z1 - z0) > 400) continue;   // a stretch kilometres long in one segment: not a road's
                for (int x = x0; x <= x1; x++)
                    for (int z = z0; z <= z1; z++)
                        (grid.TryGetValue((x, z), out var list) ? list : grid[(x, z)] = new()).Add((c, a, b));
            }
        }
        for (int i = 0; i < lanes.Count; i++)
        {
            var p = lanes[i];
            if (p.Length < 2) continue;
            int best = -1;
            float bestSum = float.MaxValue;
            // a lane is on a stretch when its quarter, half and three-quarter points all are
            var dists = new Dictionary<int, float>();
            var hits = new Dictionary<int, int>();
            foreach (float f in new[] { 0.25f, 0.5f, 0.75f })
            {
                var (at, dir) = Along(p, f);
                if (dir == Vector2.Zero) continue;
                var near = new Dictionary<int, float>();
                if (!grid.TryGetValue(((int)MathF.Floor(at.X / cell), (int)MathF.Floor(at.Y / cell)), out var segs)) continue;
                foreach (var (c, a, b) in segs)
                {
                    var ab = b - a;
                    if (ab.LengthSquared() < 1e-6f || MathF.Abs(ab.Normalized().Dot(dir)) < AlongCos) continue;
                    float d = Distance(at, a, b);
                    if (d <= MatchM && (!near.TryGetValue(c, out var o) || d < o)) near[c] = d;
                }
                foreach (var (c, d) in near) { hits[c] = hits.GetValueOrDefault(c) + 1; dists[c] = dists.GetValueOrDefault(c) + d; }
            }
            foreach (var (c, n) in hits)
                if (n == 3 && dists[c] < bestSum) { bestSum = dists[c]; best = c; }
            if (best >= 0) result[i] = counts[best].Aadt;
        }
        return result;
    }

    /// <summary>The point a fraction of the way along a polyline, in plan, and the direction there.</summary>
    private static (Vector2 At, Vector2 Dir) Along(Vector3[] p, float f)
    {
        float total = 0;
        for (int k = 0; k + 1 < p.Length; k++) total += new Vector2(p[k + 1].X - p[k].X, p[k + 1].Z - p[k].Z).Length();
        float want = total * f, run = 0;
        for (int k = 0; k + 1 < p.Length; k++)
        {
            Vector2 a = new(p[k].X, p[k].Z), b = new(p[k + 1].X, p[k + 1].Z);
            float len = (b - a).Length();
            if (run + len >= want && len > 1e-4f) return (a + (b - a) * ((want - run) / len), (b - a) / len);
            run += len;
        }
        return (Vector2.Zero, Vector2.Zero);
    }

    private static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = Math.Clamp((p - a).Dot(ab) / ab.LengthSquared(), 0f, 1f);
        return (a + ab * t - p).Length();
    }
}
