using System.Runtime.CompilerServices;
using Godot;
using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// How busy the sidewalks are by place (#2253, street life S2): 0 in open country, a little in villages and suburbs, 1 in a city
/// centre or an old town, read off S1's settlement class (#2252, #2285) as the walk graph is built (on the traffic's worker
/// thread) and kept with it.
/// <para>
/// Each 100 m cell with a walkway takes the mean of <see cref="BusyOf"/> over the 16 S1 cells (25 m) in it. Where no map was
/// read (the earth frame's leaves, a tile with no buildings file) the cell falls back on the old stand-in: the sidewalk metres
/// along town streets, the crossings and the paths summed over the 3 x 3 cells round it (9 ha).
/// </para>
/// </summary>
public sealed class WalkerPlaces
{
    /// <summary>A cell's side (m).</summary>
    public const float Cell = 100f;

    /// <summary>The 3 x 3 cells' score below which no walker is wanted, and the one a city centre reaches (sidewalk-metre equivalents).</summary>
    public const float Quiet = 500f, Centre = 4500f;

    private readonly Dictionary<(int, int), float> _score = new();
    private readonly Dictionary<(int, int), float> _busy = new();

    // the cells are in the frame the graph was built in; the graph's edges move in place with the origin (a shift, a turn on the
    // earth's leaves): two of their points, kept by reference, give the way back (a 2D rigid move), so no shift needs telling
    private Vector3[]? _refA, _refB;
    private Vector3 _builtA, _builtB;

    /// <summary>How busy each settlement class's sidewalks are, 0..1 (the S2 note's table, #2253).</summary>
    public static float BusyOf(SettlementClass c) => c switch
    {
        SettlementClass.OldTown or SettlementClass.CityCentre => 1f,
        SettlementClass.CityResidential => 0.45f,
        SettlementClass.Suburb => 0.2f,
        // a village's few walkways carry a little more (S32, #2571: 0.12 put nobody in view at five villages)
        SettlementClass.Village => 0.2f,
        SettlementClass.MountainVillage => 0.14f,
        SettlementClass.Hamlet => 0.05f,
        _ => 0f,
    };

    /// <summary>S1's cells per side of one of ours (4 x 4 of 25 m in 100 m).</summary>
    private const int Sub = 4;

    /// <summary>
    /// The places of a walk graph's edges (the graph's own frame): by S1's class at the cell's points (<paramref name="placeAt"/>,
    /// in the same frame), or by the walkways' own metres where it has none.
    /// </summary>
    public static WalkerPlaces Of(LaneGraph walks, Func<Vector3, SettlementClass?>? placeAt = null)
    {
        var p = new WalkerPlaces();
        float far = -1f;
        foreach (var e in walks.Edges)
        {
            if (p._refA is null) (p._refA, p._builtA) = (e.Points, e.Points[0]);
            else if (MathX.FlatDistance(e.Points[0], p._builtA) is var d && d > far) (far, p._refB, p._builtB) = (d, e.Points, e.Points[0]);
            float score;
            if (e.Connector) score = LaneGraph.CrossingOf(e) is { } c ? (c.Lit ? 30f : c.Zebra ? 20f : 8f) : 0f;
            else score = e.Class switch
            {
                RoadClass.Track => 0f,
                // a footpath: a town's alleys and parks count a little, the countryside's paths hardly (they come alone)
                RoadClass.Path => e.Length * 0.25f,
                // a sidewalk (or a separated path beside a road): its own metres
                _ => e.Length,
            };
            if (score <= 0f) continue;
            var mid = e.Points[e.Points.Length / 2];
            var key = Key(mid);
            p._score[key] = p._score.GetValueOrDefault(key) + score;
        }
        foreach (var key in p._score.Keys)
        {
            if (placeAt != null && FromPlaces(key, placeAt) is { } busy)
            {
                p._busy[key] = busy;
                p.FromS1++;
                continue;
            }
            float sum = 0f;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                    sum += p._score.GetValueOrDefault((key.Item1 + dx, key.Item2 + dz));
            p._busy[key] = Mathf.Pow(Mathf.Clamp((sum - Quiet) / (Centre - Quiet), 0f, 1f), 0.8f);
        }
        return p;
    }

    /// <summary>The mean busy-ness of S1's classes at the 4 x 4 points of a cell, null where none has one.</summary>
    private static float? FromPlaces((int X, int Z) key, Func<Vector3, SettlementClass?> placeAt)
    {
        float sum = 0f;
        int n = 0;
        const float step = Cell / Sub;
        for (int i = 0; i < Sub; i++)
            for (int j = 0; j < Sub; j++)
                if (placeAt(new Vector3(key.X * Cell + (i + 0.5f) * step, 0f, key.Z * Cell + (j + 0.5f) * step)) is { } c)
                {
                    sum += BusyOf(c);
                    n++;
                }
        return n == 0 ? null : sum / n;
    }

    /// <summary>How many cells took their busy-ness from S1's map (the rest: the stand-in), for the log.</summary>
    public int FromS1 { get; private set; }

    private static (int, int) Key(Vector3 at) => (Mathf.FloorToInt(at.X / Cell), Mathf.FloorToInt(at.Z / Cell));

    /// <summary>A point of the current frame in the frame the cells were made in.</summary>
    private Vector3 Built(Vector3 at)
    {
        if (_refA is null) return at;
        var a = _refA[0];
        var v = at - a;
        if (_refB is not null)
        {
            var now = _refB[0] - a;
            var then = _builtB - _builtA;
            float turn = Mathf.Atan2(then.X, then.Z) - Mathf.Atan2(now.X, now.Z);
            if (Mathf.Abs(turn) > 1e-5f) v = v.Rotated(Vector3.Up, turn);
        }
        return _builtA + v;
    }

    /// <summary>
    /// How busy the sidewalks are at <paramref name="at"/> (the traffic's current frame), 0..1.
    /// </summary>
    public float Busy(Vector3 at) => _busy.GetValueOrDefault(Key(Built(at)));

    /// <summary>
    /// The mean of <see cref="Busy(Vector3)"/> over the cells within <paramref name="radius"/> m of <paramref name="at"/>, an empty
    /// cell (no walkway) counted quiet: how many walkers the place round the view wants (a lone sidewalk in fields is not a town).
    /// </summary>
    public float BusyAround(Vector3 at, float radius)
    {
        var (cx, cz) = Key(Built(at));
        int r = Mathf.CeilToInt(radius / Cell);
        float sum = 0f;
        int all = 0;
        for (int dx = -r; dx <= r; dx++)
            for (int dz = -r; dz <= r; dz++)
            {
                if ((dx * dx + dz * dz) * Cell * Cell > radius * radius) continue;
                all++;
                sum += _busy.GetValueOrDefault((cx + dx, cz + dz));
            }
        return all == 0 ? 0f : sum / all;
    }

    /// <summary>A line for the log: how many cells at each level.</summary>
    public string Summary()
    {
        Span<int> bins = stackalloc int[5];
        foreach (float b in _busy.Values) bins[Math.Min(4, (int)(b * 5f))]++;
        return $"{_busy.Count} cells ({FromS1} from S1's map), busy 0-.2 {bins[0]}, .2-.4 {bins[1]}, .4-.6 {bins[2]}, .6-.8 {bins[3]}, .8-1 {bins[4]}";
    }

    /// <summary>
    /// How many of the day's walkers are out at an hour (0..1, local time): next to none at night, the morning and evening
    /// commutes, lunch and the late afternoon the busiest.
    /// </summary>
    public static float AtHour(double hour)
    {
        hour = ((hour % 24) + 24) % 24;
        ReadOnlySpan<float> curve =
        [
            0.06f, 0.04f, 0.03f, 0.03f, 0.03f, 0.08f, 0.3f, 0.75f, 0.85f, 0.7f, 0.75f, 0.9f, 1f, 0.95f, 0.8f, 0.8f, 0.9f, 1f, 0.95f, 0.7f,
            0.5f, 0.35f, 0.2f, 0.1f,
        ];
        int h = (int)hour;
        return Mathf.Lerp(curve[h], curve[(h + 1) % 24], (float)(hour - h));
    }

    private static readonly ConditionalWeakTable<LaneGraph, WalkerPlaces> Kept = new();

    /// <summary>Keeps <paramref name="places"/> with its walk graph.</summary>
    public static void Keep(LaneGraph walks, WalkerPlaces places) => Kept.AddOrUpdate(walks, places);

    /// <summary>The places kept with a walk graph, or null (a graph built without them: the test world's).</summary>
    public static WalkerPlaces? For(LaneGraph? walks) => walks is not null && Kept.TryGetValue(walks, out var p) ? p : null;
}
