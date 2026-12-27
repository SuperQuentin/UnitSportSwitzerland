namespace UnitSport.Terrain.Format.Airports;

/// <summary>
/// How high the ground is where a terminal meets it (#2653): along its kerb and round its walls. Written with the network when a
/// region is built, and filled in from the region's own ground for a network that was written before.
/// </summary>
public static class SiteLevels
{
    /// <summary>The ground round a terminal is taken this far from its wall, one point every so many metres of it.</summary>
    public const double Off = 4.5, Step = 5;

    /// <summary>Whether a terminal that has a floor lacks the ground round it, or its kerb a height.</summary>
    public static bool Missing(AirportSite site) =>
        site.Terminals.Any(t => double.IsFinite(t.Base) && t.Round.Count == 0 && t.Outline.Outer.Count >= 3)
        || site.Landside.Kerbs.Any(k => !double.IsFinite(k.Ground) && k.Line.Count > 1 && site.Terminals.Any(t => t.Id == k.Terminal && double.IsFinite(t.Base)));

    /// <summary>Fills what is missing; what is there stays.</summary>
    /// <param name="ground">Metres above the origin's height at a place of the plan, NaN off the build.</param>
    public static void Fill(AirportSite site, Func<SitePoint, double> ground)
    {
        foreach (var k in site.Landside.Kerbs)
            if (!double.IsFinite(k.Ground) && k.Line.Count > 1)
                k.Ground = Math.Round(Median(LandsideRules.Every(k.Line, Step).Select(ground)), 2);
        foreach (var t in site.Terminals)
        {
            if (!double.IsFinite(t.Base) || t.Round.Count > 0 || t.Outline.Outer.Count < 3) continue;
            var round = Points(t.Outline.Outer).Select(p => ground(p.Off)).ToList();
            double usual = Median(round);
            if (double.IsFinite(usual)) t.Round = round.Select(h => Math.Round(double.IsFinite(h) ? h : usual, 2)).ToList();
        }
    }

    /// <summary>The points <see cref="SiteTerminal.Round"/> was taken at: on the wall, and off it where the ground was read.</summary>
    public static IEnumerable<(SitePoint Wall, SitePoint Off)> Points(IReadOnlyList<SitePoint> ring)
    {
        double side = SiteGeometry.SignedArea(ring) > 0 ? 90 : -90;
        for (int i = 0; i < ring.Count; i++)
        {
            var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
            double len = a.DistanceTo(b);
            if (len < 0.01) continue;
            var off = SitePoint.Dir(a.HeadingTo(b) + side) * Off;
            int n = Math.Max(1, (int)Math.Round(len / Step));
            for (int k = 0; k < n; k++)
            {
                var p = a + (b - a) * ((k + 0.5) / n);
                yield return (p, p + off);
            }
        }
    }

    /// <summary>The middle one of the known heights, NaN when none is.</summary>
    public static double Median(IEnumerable<double> heights)
    {
        var h = heights.Where(double.IsFinite).Order().ToList();
        return h.Count == 0 ? double.NaN : h[h.Count / 2];
    }

    /// <summary>A leaf's height at a place on it, between its four points.</summary>
    public static double HeightOn(CubeTile tile, double u, double v)
    {
        int n = tile.Side - 1;
        double x = Math.Clamp((u - tile.Key.U0) / tile.Key.Size, 0, 1) * n, y = Math.Clamp((v - tile.Key.V0) / tile.Key.Size, 0, 1) * n;
        int i = Math.Min((int)x, n - 1), j = Math.Min((int)y, n - 1);
        (x, y) = (x - i, y - j);
        return (tile.HeightAt(i, j) * (1 - x) + tile.HeightAt(i + 1, j) * x) * (1 - y) + (tile.HeightAt(i, j + 1) * (1 - x) + tile.HeightAt(i + 1, j + 1) * x) * y;
    }
}
