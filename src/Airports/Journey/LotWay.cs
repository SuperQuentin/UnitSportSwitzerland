using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Journey;

/// <summary>A way for a car, or for who gets out of it, over open ground, round what stands there (#3025): to a free place of a car park.</summary>
public static class LotWay
{
    private const double Cell = 1;

    /// <summary>
    /// The shortest way that keeps clear of what stands about, a little longer where it is wider; empty when there is none.
    /// </summary>
    /// <param name="open">Whether a car's middle may be at a point.</param>
    /// <param name="round">How far outside the two ends' box it may go, metres.</param>
    /// <param name="tight">So far from its start it may go where it is not open, to get out of where it stands, metres.</param>
    public static List<SitePoint> Find(SitePoint from, SitePoint to, Func<SitePoint, bool> open, double round = 60, double tight = 4)
    {
        double x0 = Math.Min(from.X, to.X) - round, y0 = Math.Min(from.Y, to.Y) - round;
        int w = (int)((Math.Abs(from.X - to.X) + 2 * round) / Cell) + 1, h = (int)((Math.Abs(from.Y - to.Y) + 2 * round) / Cell) + 1;
        SitePoint At(int k) => new(x0 + (k % w + 0.5) * Cell, y0 + (k / w + 0.5) * Cell);
        int Of(SitePoint p) => (int)((p.Y - y0) / Cell) * w + (int)((p.X - x0) / Cell);
        var free = new sbyte[w * h];   // 0 not looked at, 1 free, -1 not
        bool Free(int k) => (free[k] != 0 ? free[k] : free[k] = (sbyte)(open(At(k)) ? 1 : -1)) > 0;
        int start = Of(from), goal = Of(to);
        var cost = new double[w * h];
        Array.Fill(cost, double.PositiveInfinity);
        var back = new int[w * h];
        var queue = new PriorityQueue<int, double>();
        (cost[start], back[start]) = (0, -1);
        queue.Enqueue(start, 0);
        while (queue.TryDequeue(out int k, out double was))
        {
            if (k == goal) break;
            var here = At(k);
            if (was > cost[k] + here.DistanceTo(to) + 1e-6) continue;
            int x = k % w, y = k / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int nx = x + dx, ny = y + dy, n = ny * w + nx;
                    if (dx == 0 && dy == 0 || nx < 1 || ny < 1 || nx >= w - 1 || ny >= h - 1) continue;
                    // (out of a tight start, but never into one)
                    if (!Free(n) && here.DistanceTo(from) > tight) continue;
                    double c = cost[k] + Math.Sqrt(dx * dx + dy * dy) * Cell * (Free(n - 1) && Free(n + 1) && Free(n - w) && Free(n + w) ? 1 : 1.5);
                    if (c >= cost[n] - 1e-9) continue;
                    (cost[n], back[n]) = (c, k);
                    queue.Enqueue(n, c + At(n).DistanceTo(to));
                }
        }
        if (double.IsInfinity(cost[goal])) return [];
        var way = new List<SitePoint>();
        for (int k = goal; k >= 0; k = back[k]) way.Add(At(k));
        way.Reverse();
        (way[0], way[^1]) = (from, to);
        return way;
    }

    /// <summary>The nearest place to a point where a car stands clear and can be driven to, null when there is none near.</summary>
    public static (SitePoint Bay, List<SitePoint> Way)? ToFree(SitePoint from, SitePoint near, Func<SitePoint, bool> open, Func<SitePoint, bool> bay, double within = 40)
    {
        var places = new List<SitePoint>();
        for (double x = -within; x <= within; x += 2)
            for (double y = -within; y <= within; y += 2)
                if (near + new SitePoint(x, y) is var p && p.DistanceTo(near) <= within && open(p) && bay(p)) places.Add(p);
        foreach (var p in places.OrderBy(p => p.DistanceTo(near)).Take(5))
            if (Find(from, p, open) is { Count: > 1 } way) return (p, way);
        return null;
    }
}
