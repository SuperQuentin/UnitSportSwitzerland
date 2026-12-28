using UnitSport.Adventure.Together;
using UnitSport.Core;
using UnitSport.Player;

namespace UnitSport.Items;

/// <summary>What a scanned patch of ground is like to cross (#3292), in the order of the marks' shapes (the shader's).</summary>
public enum ScanClass { Easy = 0, Steep = 1, TooSteep = 2, DeepWater = 3, Crevasse = 4 }

/// <summary>One place a pulse looks at: metres east and north of the scanner; a crevasse strip's point also carries the strip's heading.</summary>
public readonly record struct ScanPoint(float East, float North, float Distance, bool Strip, float Angle);

/// <summary>
/// The smart binoculars' terrain scan (#3292), the part with no Godot in it: how a patch of ground is classed, from the
/// walk's own limits (<see cref="WalkRules"/>, <see cref="Wading.SwimEnter"/>, <see cref="Crevasses"/>), and which places a
/// pulse looks at. Tier 0 (<c>TerrainScanTests</c>). Docs: <c>docs/notes/items/terrain-scan.md</c>.
/// </summary>
public static class TerrainScan
{
    /// <summary>How far a pulse reaches (m).</summary>
    public const double Radius = 80;
    /// <summary>Marks every <see cref="NearStep"/> m out to here, every <see cref="FarStep"/> m beyond (m).</summary>
    public const double NearRadius = 30;
    public const double NearStep = 2, FarStep = 4;
    /// <summary>Nothing under the scanner's own feet (m).</summary>
    public const double Inner = 1.5;
    /// <summary>A crevasse strip's marks along its line (m).</summary>
    public const double StripStep = 1.2;
    /// <summary>The ring's speed (m/s).</summary>
    public const double RingSpeed = 50;
    /// <summary>How long a pulse's marks stay, the fade included, and the fade (s).</summary>
    public const double MarkSeconds = 8, FadeSeconds = 1.5;
    /// <summary>Between two pulses of one scanner (s).</summary>
    public const double Recharge = 6;

    /// <summary>The up component of the ground's normal from the heights <paramref name="reach"/> m each side.</summary>
    public static double NormalY(double west, double east, double south, double north, double reach)
    {
        double gx = (east - west) / (2 * reach), gz = (north - south) / (2 * reach);
        return 1.0 / Math.Sqrt(1 + gx * gx + gz * gz);
    }

    /// <summary>
    /// How a patch is to cross. <paramref name="facetUp"/> is the up component of the ground's own facet normal,
    /// <paramref name="averageUp"/> that of its slope over ±<see cref="WalkRules.SteepReachM"/>, <paramref name="waterDepth"/>
    /// the water over it (m, 0 or less when dry). As the walker judges it: past <see cref="Wading.SwimEnter"/> one swims;
    /// too steep where the facet and the average are both past <see cref="WalkRules.StandMaxDeg"/>, or the facet is a wall
    /// (<see cref="WalkRules.FacetFloorDeg"/>); steep from where climbing is at its slowest, or on a facet that alone is past
    /// standing.
    /// </summary>
    public static ScanClass Classify(double facetUp, double averageUp, double waterDepth)
    {
        if (waterDepth > Wading.SwimEnter) return ScanClass.DeepWater;
        bool facetSteep = facetUp < Cos(WalkRules.StandMaxDeg);
        if (facetUp < Cos(WalkRules.FacetFloorDeg) || facetSteep && averageUp < Cos(WalkRules.StandMaxDeg))
            return ScanClass.TooSteep;
        return facetSteep || averageUp < Cos(WalkRules.SlowestClimbDeg) ? ScanClass.Steep : ScanClass.Easy;
    }

    private static double Cos(double degrees) => Math.Cos(degrees * Math.PI / 180);

    /// <summary>
    /// The places a pulse from LV95 (<paramref name="e"/>, <paramref name="n"/>) looks at, nearest first (the order the ring
    /// reaches them): a lattice fixed to the ground (the same spots at the next pulse), and every hidden crevasse strip's
    /// line in reach. Whether a strip can really open there is the caller's question.
    /// </summary>
    public static List<ScanPoint> Points(double e, double n)
    {
        var points = new List<ScanPoint>(2400);
        long reach = (long)Math.Ceiling(Radius / NearStep);
        long i0 = (long)Math.Round(e / NearStep), j0 = (long)Math.Round(n / NearStep);
        int every = (int)Math.Round(FarStep / NearStep);
        for (long i = i0 - reach; i <= i0 + reach; i++)
        for (long j = j0 - reach; j <= j0 + reach; j++)
        {
            double pe = i * NearStep, pn = j * NearStep, d = GlobalPos.HorizontalDistance(pe, pn, e, n);
            if (d < Inner || d > Radius || d > NearRadius && (i % every != 0 || j % every != 0)) continue;
            points.Add(new((float)(pe - e), (float)(pn - n), (float)d, false, 0));
        }

        const double half = 9;   // past a 12 m cell's diagonal from its crevasse's centre
        for (double ce = Math.Floor((e - Radius) / Crevasses.Cell); ce <= Math.Floor((e + Radius) / Crevasses.Cell); ce++)
        for (double cn = Math.Floor((n - Radius) / Crevasses.Cell); cn <= Math.Floor((n + Radius) / Crevasses.Cell); cn++)
        {
            double me = (ce + 0.5) * Crevasses.Cell, mn = (cn + 0.5) * Crevasses.Cell;
            if (Crevasses.InCell(me, mn) is not { } c) continue;
            var (lineE, lineN, angle) = c;
            var (he, hn) = Crevasses.Heading(angle);
            long cell = Crevasses.CellKey(me, mn);
            for (double t = -half; t <= half; t += StripStep)
            {
                double pe = lineE + he * t, pn = lineN + hn * t, d = GlobalPos.HorizontalDistance(pe, pn, e, n);
                // the strip is clipped to its cell, as At is
                if (d > Radius || Crevasses.CellKey(pe, pn) != cell) continue;
                points.Add(new((float)(pe - e), (float)(pn - n), (float)d, true, (float)angle));
            }
        }
        points.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));
        return points;
    }
}
