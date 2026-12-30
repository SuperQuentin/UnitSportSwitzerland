using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>A building of the GWR register: its point, what the game reads of it, and whether it stands (GSTAT 1004, or no status).</summary>
public sealed record GwrPoint(uint Egid, double E, double N, int? Gklas, int? Year, int? Floors, int? Dwellings, int? Area = null, bool Standing = true);

/// <summary>
/// Which register building tells what a solid is (#3104). The record nearest the middle of the solid's box names it, and stays
/// its name; but swisstopo merges neighbours into one solid, and a box is not a footprint: Carouge's office block of nine
/// storeys carried the record of the depot beside it, and was drawn as a works without a window. So the kind, storeys, year
/// and period are the largest building's under the solid's own roof, where that is clearly another one.
/// </summary>
public static class SolidRecord
{
    /// <summary>How many times larger (footprint area x the roof's height over its point) than the naming one another record is to speak for the solid.</summary>
    public const double Larger = 1.5;

    /// <summary>The share of the solid's plan it covers at least: a wing of a long row does not speak for the row.</summary>
    public const double Share = 0.25;

    /// <summary>A register storey fits the wall between these, m, its roof's share included.</summary>
    public const double StoreyMin = 2.2, StoreyMax = 5.0;

    /// <summary>
    /// And over a solid taller than a hall, m, no storey is higher than this: a tower, or a slope under a whole merged street,
    /// makes the solid higher than the house (Saillon's old town: three storeys in 57 m), and the game then counts them itself.
    /// </summary>
    public const double HallHeight = 12, TallStorey = 6.5;

    /// <summary>What a record without windows covers of the plan at least to take a solid's windows when the naming one is not under it.</summary>
    public const double BlankShare = 0.6;

    /// <summary>
    /// The record that speaks for the solid of <paramref name="rings"/> (closed, x y z), of <paramref name="near"/> (every record
    /// in its box); <paramref name="named"/> itself where no other clearly does.
    /// </summary>
    public static GwrPoint? Of(IReadOnlyList<double[]> rings, GwrPoint? named, IReadOnlyList<GwrPoint> near, string? objektart = null)
    {
        // what the source itself names (a church, a tank, a glasshouse) is no matter of the register's
        if (named == null || near.Count == 0 || near.Count == 1 && near[0] == named || objektart is "Kapelle" or "Sakrales Gebaeude" or "Lagertank" or "Treibhaus" or "Im Bau") return named;
        double low = double.MaxValue, high = double.MinValue, plan = 0;
        foreach (var r in rings)
        {
            double twice = 0;
            for (int i = 0; i + 5 < r.Length; i += 3)
            {
                (low, high) = (Math.Min(low, r[i + 2]), Math.Max(high, r[i + 2]));
                twice += (r[i] - r[0]) * (r[i + 4] - r[1]) - (r[i + 3] - r[0]) * (r[i + 1] - r[1]);
            }
            plan += Math.Abs(twice) / 4;   // half its area: a solid has its roof and its floor
        }

        double ownSize = -1;   // the naming record's, where it stands under this roof
        (GwrPoint P, double H, double Size)? best = null, minor = null;
        foreach (var p in near)
        {
            if (!p.Standing || RoofOver(rings, p.E, p.N) is not { } roof) continue;
            double h = roof - low, size = (p.Area ?? 0) * h;
            if (p == named) { ownSize = size; continue; }
            // a garage under the block, a shed on its yard, a barn: large on paper, and never what the block looks like
            if (Kind(p) is BuildingKind.Garage or BuildingKind.Annex or BuildingKind.Agricultural)
            {
                if (Before(minor)) minor = (p, h, size);
            }
            else if (Before(best)) best = (p, h, size);

            // the larger; of two as large, the lower number, so the order they were read in never matters
            bool Before((GwrPoint P, double H, double Size)? than) => than is not { } t || size > t.Size || size == t.Size && p.Egid < t.P.Egid;
        }
        if (ownSize < 0) best ??= minor;
        if (best is not { } b) return named;
        // the naming record is a neighbour's, or of a building that is gone: whoever is under the roof knows better; but a depot
        // in a corner of it does not take a block's windows, nor the garage built since where the solid still is the house
        if (ownSize < 0)
            return Blank(b.P) && !Blank(named) && (Kind(b.P) is not (BuildingKind.Industrial or BuildingKind.Agricultural) || (b.P.Area ?? 0) < BlankShare * plan)
                ? named : Fitting(b.P);
        if (ownSize == 0 && (named.Area ?? 0) == 0 || b.Size < Larger * ownSize || b.P.Area < Share * plan) return named;
        // windows never give way to a blank works wall
        if (Blank(b.P) && !Blank(named)) return named;
        return b.P.Floors is > 0 and var f && b.H / f is < StoreyMin or > StoreyMax ? named : Fitting(b.P);

        // the storeys stand over the whole solid's height in the game, whose roof band is 22 % of it
        GwrPoint Fitting(GwrPoint p)
        {
            if (p.Floors is not > 0 || high - low <= HallHeight || (high - low) * 0.78 / p.Floors <= TallStorey) return p;
            return Kind(p) == Kind(named) ? named : p with { Floors = null };
        }
    }

    /// <summary>The register's period of the houses built before 1919 (GBAUP 8011).</summary>
    public const ushort OldPeriod = 8011;

    /// <summary>A house built before this year is old (the register's first period ends with 1918).</summary>
    public const int OldBefore = 1919;

    /// <summary>
    /// The share of the register's footprint under a roof that old dwellings must cover at least for the solid to be old
    /// (#3151): a 1980 block with a small old house built onto it stays a 1980 block.
    /// </summary>
    public const double OldShare = 0.5;

    /// <summary>
    /// And in a small place (fewer dwellings within <see cref="Settlement.PlaceRadiusM"/> than <see cref="Settlement.TownFromDwellings"/>,
    /// #3142), where a village's merged rows hold an old house in a third of them: Saillon's old town (0.36), Riddes (0.38), and no
    /// more town blocks than at a half over the r7 boxes.
    /// </summary>
    public const double OldShareSmallPlace = 0.35;

    /// <summary>
    /// The oldest standing dwelling from before 1919 under the solid's roof (#3151), of <paramref name="near"/>; null where none
    /// is. <paramref name="share"/> is what such dwellings cover of the footprint area of every standing record under the roof
    /// (by count where no record has an area). swisstopo merges a row into one solid and one record speaks for it
    /// (<see cref="Of"/>): an old house under a newer one's roof then left no trace on the leaf, and the game's old-core guard
    /// (<c>BuildingAges</c>: a dwelling from before 1919 within 60 m keeps its neighbours' old looks) never saw it, so the
    /// register's periods dated Saillon's, Riddes' and Hermance's old houses newer. A dwelling is what the game counts as a
    /// home there: no garage, annex, barn or works.
    /// </summary>
    public static GwrPoint? OldestUnder(IReadOnlyList<double[]> rings, IReadOnlyList<GwrPoint> near, Func<uint, ushort> periodOf, out double share)
    {
        GwrPoint? oldest = null;
        double oldArea = 0, allArea = 0;
        int oldCount = 0, allCount = 0;
        foreach (var p in near)
        {
            if (!p.Standing || RoofOver(rings, p.E, p.N) == null) continue;
            allCount++;
            allArea += p.Area ?? 0;
            bool old = p.Year is > 1 and < OldBefore || p.Year is null or 0 && periodOf(p.Egid) == OldPeriod;
            if (!old || Kind(p) is BuildingKind.Garage or BuildingKind.Annex or BuildingKind.Agricultural or BuildingKind.Industrial) continue;
            oldCount++;
            oldArea += p.Area ?? 0;
            // the oldest dated one, else one of no year (the lower number, so the order read never matters)
            if (oldest is not { } o || Year(p) < Year(o) || Year(p) == Year(o) && p.Egid < o.Egid) oldest = p;
        }
        share = allArea > 0 ? oldArea / allArea : allCount > 0 ? (double)oldCount / allCount : 0;
        return oldest;

        static int Year(GwrPoint p) => p.Year is > 1 ? p.Year.Value : OldBefore;
    }

    /// <summary>
    /// The dwellings under the solid's roof (#3305, <see cref="Building.Dwellings"/>): of every standing record of
    /// <paramref name="near"/> there, whichever names the solid or speaks for it. A record beside the roof is a neighbour's.
    /// </summary>
    public static int DwellingsUnder(IReadOnlyList<double[]> rings, IReadOnlyList<GwrPoint> near)
    {
        int sum = 0;
        foreach (var p in near)
            if (p.Standing && p.Dwellings is > 0 and var d && RoofOver(rings, p.E, p.N) != null) sum += d;
        return sum;
    }

    private static BuildingKind Kind(GwrPoint p) => BuildingFormat.Classify(null, p.Gklas, p.Dwellings);

    /// <summary>A kind drawn without windows, or as a hall when it is large (no use named).</summary>
    private static bool Blank(GwrPoint p) => Kind(p) is BuildingKind.Industrial or BuildingKind.Garage or BuildingKind.Annex or BuildingKind.Agricultural or BuildingKind.Other;

    /// <summary>The highest face of the solid over a point, or null where none is.</summary>
    private static double? RoofOver(IReadOnlyList<double[]> rings, double x, double y)
    {
        double? top = null;
        foreach (var r in rings)
            for (int i = 3; i + 8 < r.Length; i += 3)   // a closed ring's fan
            {
                double ax = r[0] - x, ay = r[1] - y, bx = r[i] - x, by = r[i + 1] - y, cx = r[i + 3] - x, cy = r[i + 4] - y;
                double wa = bx * cy - by * cx, wb = cx * ay - cy * ax, wc = ax * by - ay * bx, sum = wa + wb + wc;
                if (Math.Abs(sum) < 1e-6 || (wa < 0 || wb < 0 || wc < 0) && (wa > 0 || wb > 0 || wc > 0)) continue;
                double z = (wa * r[2] + wb * r[i + 2] + wc * r[i + 5]) / sum;
                if (top == null || z > top) top = z;
            }
        return top;
    }
}
