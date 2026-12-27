namespace UnitSport.Tools.RangeSight;

/// <summary>The pass's two decisions about where things stand, as pure geometry (unit-tested): the pad in front of the real house, and the bank out of another range's line of fire.</summary>
public static class LanePlanner
{
    /// <summary>The step setbacks are tried in, m: what the table carries.</summary>
    public const double Step = 0.1;

    /// <summary>
    /// How far in front of the nominal firing line a lane's shooter lies: the nearest place, from <paramref name="min"/> to <paramref name="max"/> m, where the pad (from
    /// <paramref name="behind"/> m behind the shooter to <paramref name="ahead"/> m before him, <paramref name="x0"/> to <paramref name="x1"/> across) overlaps no house, and from where
    /// <paramref name="clear"/> says nothing stands in front; the nearest free place when none is clear; null when the pad fits nowhere.
    /// </summary>
    /// <param name="houses">Footprints in the range's frame: X along the line, S metres in front of the nominal firing line (toward the targets).</param>
    public static double? Setback(double x0, double x1, IReadOnlyList<(double X, double S)[]> houses, double min, double max, double behind, double ahead, Func<double, bool>? clear = null)
    {
        double? free = null;
        for (int i = (int)Math.Round(min / Step); i <= (int)Math.Round(max / Step); i++)
        {
            double s = Math.Round(i * Step, 1);
            if (houses.Any(h => Overlaps(h, x0, s - behind, x1, s + ahead))) continue;
            if (clear == null || clear(s)) return s;
            free ??= s;
        }
        return free;
    }

    /// <summary>Whether a polygon (any winding, not repeated last corner) and a box share ground.</summary>
    public static bool Overlaps((double X, double S)[] poly, double x0, double s0, double x1, double s1)
    {
        if (poly.All(p => p.X <= x0) || poly.All(p => p.X >= x1) || poly.All(p => p.S <= s0) || poly.All(p => p.S >= s1)) return false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if (Crosses(poly[j], poly[i], x0, s0, x1, s1)) return true;
        // no edge enters the box: the box lies inside the polygon, or the two are apart
        double cx = (x0 + x1) / 2, cs = (s0 + s1) / 2;
        bool inside = false;
        for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            if ((poly[i].S > cs) != (poly[j].S > cs) && cx < (poly[j].X - poly[i].X) * (cs - poly[i].S) / (poly[j].S - poly[i].S) + poly[i].X) inside = !inside;
        return inside;
    }

    private static bool Crosses((double X, double S) a, (double X, double S) b, double x0, double s0, double x1, double s1) =>
        Span(a, b, x0, s0, x1, s1) is var (t0, t1) && t1 > t0;

    /// <summary>The part of a-b inside a box, as fractions; T1 is not over T0 when it misses.</summary>
    public static (double T0, double T1) Span((double X, double S) a, (double X, double S) b, double x0, double s0, double x1, double s1)
    {
        double t0 = 0, t1 = 1;
        foreach (var (from, to, lo, hi) in new[] { (a.X, b.X, x0, x1), (a.S, b.S, s0, s1) })
        {
            double d = to - from;
            if (Math.Abs(d) < 1e-12) { if (from <= lo || from >= hi) return (1, 0); continue; }
            double ta = (lo - from) / d, tb = (hi - from) / d;
            t0 = Math.Max(t0, Math.Min(ta, tb)); t1 = Math.Min(t1, Math.Max(ta, tb));
        }
        return (t0, t1);
    }

    /// <summary>A line of sight in a range's frame: from the eye to a face, Y over the same zero as the ground given with it.</summary>
    public readonly record struct Sight(double X0, double Y0, double Z0, double X1, double Y1, double Z1);

    /// <summary>How far a line of sight stays over a bank and beside its ends, m.</summary>
    public const double OverBank = 0.3;

    /// <summary>
    /// The limits of a bank (the table's <c>bank</c> list: the left end's slope, one a section, the right end's slope) so that no line of sight of another range meets it: a section
    /// under one is kept <see cref="OverBank"/> under the lowest, or left out (0) when that is less than <paramref name="least"/>; neighbouring limited sections (gaps of up to three
    /// between them) share the lowest limit, so the bank steps down once and not at every lane; an end whose slope a line meets is upright (0). Empty when no line meets the bank.
    /// </summary>
    /// <param name="borders">The sections' borders along X.</param>
    /// <param name="ground">The ground at the frames at each border.</param>
    /// <param name="crown">The unlimited crown over that ground.</param>
    /// <param name="depth">How far behind the frames the bank reaches.</param>
    public static List<double?> Bank(IReadOnlyList<double> borders, IReadOnlyList<double> ground, double crown, double depth, double hip, double least, IEnumerable<Sight> sights)
    {
        int n = borders.Count - 1;
        var limit = new double?[n + 2];
        foreach (var s in sights)
            for (int i = 0; i < n + 2; i++)
            {
                double x0 = i == 0 ? borders[0] - hip : borders[i - 1], x1 = i == n + 1 ? borders[n] + hip : borders[i == 0 ? 0 : i];
                var (t0, t1) = Span((s.X0, s.Z0), (s.X1, s.Z1), x0 - OverBank, -depth, x1 + OverBank, -0.4);
                if (t1 <= t0) continue;
                double g = i == 0 ? ground[0] : i == n + 1 ? ground[n] : Math.Max(ground[i - 1], ground[i]);
                double low = Math.Min(s.Y0 + (s.Y1 - s.Y0) * t0, s.Y0 + (s.Y1 - s.Y0) * t1) - g - OverBank;
                if (low < crown) limit[i] = Math.Min(limit[i] ?? crown, low);
            }
        if (limit.All(x => x == null)) return [];
        int last = -1;
        for (int i = 1; i <= n; i++)
        {
            if (limit[i] == null) continue;
            if (last >= 0 && i - last <= 4)
            {
                // one level from the last limited section to this one, and back over the run it belongs to
                double level = Math.Min(limit[last]!.Value, limit[i]!.Value);
                for (int k = i; k >= 1 && (k >= last || limit[k] != null); k--) limit[k] = level;
            }
            last = i;
        }
        for (int i = 1; i <= n; i++)
            if (limit[i] is { } v) limit[i] = v < least ? 0 : Math.Floor(v * 10 + 1e-9) / 10;
        if (limit[0] != null) limit[0] = 0;
        if (limit[n + 1] != null) limit[n + 1] = 0;
        return limit.ToList();
    }
}
