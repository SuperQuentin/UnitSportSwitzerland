namespace UnitSport.Tools.Preprocessor;

/// <summary>#2229: <see cref="GeoTransitStage"/>'s shape maths, pure (linked into the tests).</summary>
public static partial class GeoTransitStage
{
    /// <summary>A stop farther than this from its pattern's shape is not on it (m).</summary>
    public const double StopReachM = 60;

    /// <summary>The longest run of trues: its first index and its length (0, 0 for none).</summary>
    public static (int From, int Length) LongestRun(IReadOnlyList<bool> ok)
    {
        int bestFrom = 0, best = 0;
        for (int i = 0; i < ok.Count;)
        {
            if (!ok[i]) { i++; continue; }
            int j = i;
            while (j < ok.Count && ok[j]) j++;
            if (j - i > best) (bestFrom, best) = (i, j - i);
            i = j;
        }
        return (bestFrom, best);
    }

    public readonly record struct Placed(double AlongM, double OffsetM, int Side);

    /// <summary>
    /// Each stop on the shape, in order: the nearest point of the shape at or past the previous stop's (so a loop's two passes
    /// keep their stops apart), its distance along it, how far off and on which side (+1 right of the direction of travel). Pure.
    /// </summary>
    public static List<Placed?> PlaceStops(List<(double Lat, double Lon)> shape, List<(double Lat, double Lon)> stops)
    {
        var cum = new double[shape.Count];
        for (int i = 1; i < shape.Count; i++) cum[i] = cum[i - 1] + Metres(shape[i - 1], shape[i]);
        var result = new List<Placed?>();
        double from = 0;
        foreach (var st in stops)
        {
            Placed? best = null;
            double bestOff = double.MaxValue;
            for (int i = 0; i + 1 < shape.Count; i++)
            {
                if (cum[i + 1] < from) continue;
                var (ax, ay) = Plane(st, shape[i]);
                var (bx, by) = Plane(st, shape[i + 1]);
                double dx = bx - ax, dy = by - ay, len2 = dx * dx + dy * dy;
                double t = len2 > 0 ? Math.Clamp(-(ax * dx + ay * dy) / len2, 0, 1) : 0;
                double px = ax + t * dx, py = ay + t * dy, off = Math.Sqrt(px * px + py * py);
                double along = cum[i] + t * (cum[i + 1] - cum[i]);
                if (along < from || off >= bestOff) continue;
                // the stop is at the origin: right of travel when (dx, dy) x (-px, -py) < 0
                double cross = dx * -py - dy * -px;
                bestOff = off;
                best = new Placed(along, off, cross < 0 ? 1 : -1);
                if (off < 2) break;   // on it: the first pass, not a later one
            }
            if (best is { } b && b.OffsetM <= StopReachM) from = b.AlongM;
            result.Add(best);
        }
        return result;
    }

    /// <summary>The shape from <paramref name="fromM"/> to <paramref name="toM"/> along it, ends interpolated.</summary>
    internal static List<(double Lat, double Lon)> Cut(List<(double Lat, double Lon)> shape, double fromM, double toM)
    {
        var outp = new List<(double Lat, double Lon)>();
        double run = 0;
        for (int i = 0; i + 1 < shape.Count; i++)
        {
            double len = Metres(shape[i], shape[i + 1]), a = run, b = run + len;
            run = b;
            if (b < fromM || a > toM || len <= 0) continue;
            (double, double) At(double m) { double t = Math.Clamp((m - a) / len, 0, 1); return (shape[i].Lat + (shape[i + 1].Lat - shape[i].Lat) * t, shape[i].Lon + (shape[i + 1].Lon - shape[i].Lon) * t); }
            if (outp.Count == 0) outp.Add(At(Math.Max(a, fromM)));
            outp.Add(At(Math.Min(b, toM)));
        }
        return outp;
    }

    /// <summary>A point in metres east and north of <paramref name="origin"/> (an equirectangular plane: a few kilometres at most).</summary>
    private static (double X, double Y) Plane((double Lat, double Lon) origin, (double Lat, double Lon) p) =>
        ((p.Lon - origin.Lon) * 111_320.0 * Math.Cos(origin.Lat * Math.PI / 180), (p.Lat - origin.Lat) * 110_574.0);

    private static double Metres((double Lat, double Lon) a, (double Lat, double Lon) b)
    {
        var (x, y) = Plane(a, b);
        return Math.Sqrt(x * x + y * y);
    }
}
