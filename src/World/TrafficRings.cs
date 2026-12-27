using System;
using Godot;

namespace UnitSport.World;

/// <summary>
/// Where the server's traffic lives round several foci (#2062 P2, <c>docs/plans/server-traffic.md</c>): pure, tier-0 tested
/// (<c>TrafficRingsTests</c>). A client's traffic lives round one focus, its camera; a server region's round every player and
/// bot in it. Positions are the region frame's flat x, z (metres).
/// <list type="bullet">
/// <item><b>Budget</b>: a region wants a kind's per-focus count times the area its foci's live discs cover together, in discs
/// (<see cref="Shares"/>): two players at one junction want one player's traffic, two players 3 km apart want two.</item>
/// <item><b>The server's cap</b> splits in proportion when the regions want more than it allows (<see cref="Split"/>).</item>
/// <item><b>Spawns</b> go round a focus drawn by the share of the union it alone is nearest (<see cref="PickFocus"/>), so a
/// crowd at one spot does not pile cars on it.</item>
/// <item><b>Culls</b>: past the live radius of every focus (<see cref="Outside"/>).</item>
/// </list>
/// The car ranges are the client's and the server's alike (#2717): cars are drawn to 600 m, so they live to just past it
/// (<see cref="CarLive"/>), not to 950 m, where 60 % of the disc held cars nobody saw.
/// </summary>
public static class TrafficRings
{
    /// <summary>Cars: spawned between these (m from every focus), kept to <see cref="CarLive"/> (#2717: drawn to 600 m).</summary>
    public const float CarSpawnMin = 180f, CarSpawnMax = 640f, CarLive = 680f;

    /// <summary>A car spawns within arm's reach only while the roads fill (a first fill).</summary>
    public const float CarNear = 70f;

    /// <summary>
    /// Weighted road (km, each car lane's length times <c>Traffic.CarWeight</c>) a disc that keeps <c>GameSettings.TrafficCars</c>
    /// cars as set (#2717): a village core's, Hermance's 1.2 km. The cars follow the square root of the road, so a Geneva or
    /// Lausanne street (12-13 km weighted) would take about three times them, a lone mountain road about half, within
    /// <see cref="PlaceMin"/>-<see cref="PlaceMax"/> (a city at the cap); straight in proportion, the city came out ten times
    /// the village.
    /// </summary>
    public const float PlaceRefKm = 1.2f;

    /// <summary>The fewest and most cars a disc takes, as a share of the setting (#2717).</summary>
    public const float PlaceMin = 0.5f, PlaceMax = 2.5f;

    /// <summary>The share of the setting a disc of <paramref name="roadKm"/> weighted road carries, for <paramref name="discs"/> discs.</summary>
    public static float PlaceShare(float roadKm, float discs)
    {
        if (discs <= 0f) return 1f;
        return Math.Clamp(MathF.Sqrt(roadKm / (PlaceRefKm * discs)), PlaceMin, PlaceMax);
    }

    /// <summary>Riders, walkers, trams, trains: each kind's drawn range plus a margin (the client's despawn ranges trimmed).</summary>
    public const float RiderLive = 450f, WalkerLive = 280f, TramLive = 1300f, TrainLive = 3200f;

    /// <summary>The sampling grid's cells a radius (the union's area to about 1 %).</summary>
    private const int CellsPerRadius = 12;

    /// <summary>
    /// Per focus, the area of the union of every focus's disc of <paramref name="radius"/> that lies nearest it, in discs
    /// (a lone focus: 1; two on one spot: 0.5 each; two far apart: 1 each). Their sum is the union's area in discs.
    /// </summary>
    public static float[] Shares(ReadOnlySpan<Vector2> foci, float radius)
    {
        var shares = new float[foci.Length];
        if (foci.Length == 0 || radius <= 0f) return shares;
        if (foci.Length == 1) { shares[0] = 1f; return shares; }
        var min = foci[0];
        var max = foci[0];
        foreach (var f in foci) { min = min.Min(f); max = max.Max(f); }
        float cell = radius / CellsPerRadius, r2 = radius * radius;
        int nx = (int)Math.Ceiling((max.X - min.X + 2 * radius) / cell), ny = (int)Math.Ceiling((max.Y - min.Y + 2 * radius) / cell);
        // a disc as the same grid samples it (not pi r²: the sampling's own bias cancels, a lone focus is one disc)
        double cellArea = cell * (double)cell, disc = 0;
        for (int j = 0; j < 2 * CellsPerRadius; j++)
            for (int i = 0; i < 2 * CellsPerRadius; i++)
            {
                float x = (i + 0.5f) * cell - radius, y = (j + 0.5f) * cell - radius;
                if (x * x + y * y <= r2) disc += cellArea;
            }
        var counts = new double[foci.Length];
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                var p = new Vector2(min.X - radius + (i + 0.5f) * cell, min.Y - radius + (j + 0.5f) * cell);
                int best = -1;
                float bestD = r2;
                for (int k = 0; k < foci.Length; k++)
                {
                    float d = p.DistanceSquaredTo(foci[k]);
                    // ties (foci on one spot) to the first: its twins share nothing, the pair one disc
                    if (d <= bestD && (best < 0 || d < bestD)) (best, bestD) = (k, d);
                }
                if (best >= 0) counts[best] += cellArea;
            }
        // twins on one spot share their disc evenly
        for (int k = 0; k < foci.Length; k++)
        {
            int twins = 0, first = -1;
            for (int m = 0; m < foci.Length; m++)
                if (foci[m].DistanceSquaredTo(foci[k]) < 1e-6f) { twins++; if (first < 0) first = m; }
            shares[k] = (float)(counts[first] / disc / twins);
        }
        return shares;
    }

    /// <summary>How many of a kind a region wants: <paramref name="perFocus"/> times the union of its foci's discs, in discs.</summary>
    public static int Wanted(int perFocus, ReadOnlySpan<Vector2> foci, float radius)
    {
        if (perFocus <= 0 || foci.Length == 0) return 0;
        float sum = 0f;
        foreach (float s in Shares(foci, radius)) sum += s;
        return (int)Math.Round(perFocus * sum);
    }

    /// <summary>The regions' wants scaled down together to the server's cap (largest remainders first); unchanged under it.</summary>
    public static int[] Split(int cap, ReadOnlySpan<int> wanted)
    {
        var got = wanted.ToArray();
        long total = 0;
        foreach (int w in wanted) total += w;
        if (total <= cap) return got;
        var rest = new (double Frac, int Index)[wanted.Length];
        int given = 0;
        for (int i = 0; i < wanted.Length; i++)
        {
            double exact = (double)wanted[i] * cap / total;
            got[i] = (int)Math.Floor(exact);
            given += got[i];
            rest[i] = (exact - got[i], i);
        }
        Array.Sort(rest, (a, b) => b.Frac.CompareTo(a.Frac));
        for (int k = 0; given < cap && k < rest.Length; k++, given++) got[rest[k].Index]++;
        return got;
    }

    /// <summary>Past the live radius of every focus: culled.</summary>
    public static bool Outside(Vector2 at, ReadOnlySpan<Vector2> foci, float radius)
    {
        float r2 = radius * radius;
        foreach (var f in foci) if (at.DistanceSquaredTo(f) <= r2) return false;
        return true;
    }

    /// <summary>The focus the next spawn goes round, drawn by <see cref="Shares"/>; -1 with none.</summary>
    public static int PickFocus(Random rng, ReadOnlySpan<float> shares)
    {
        float sum = 0f;
        foreach (float s in shares) sum += s;
        if (sum <= 0f) return -1;
        float pick = (float)rng.NextDouble() * sum;
        for (int k = 0; k < shares.Length; k++)
        {
            pick -= shares[k];
            if (pick <= 0f) return k;
        }
        return shares.Length - 1;
    }
}
