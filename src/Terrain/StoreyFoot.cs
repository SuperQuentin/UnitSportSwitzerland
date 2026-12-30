using System;
using Godot;

namespace UnitSport.Terrain;

/// <summary>
/// A slope solid's storeys and its base (#2777). A solid's walls all run down to its base, and on a slope the
/// preprocessor's base can be the low side's ground, far under the storeys the register gives it. <see cref="Line"/> is the
/// bare-wall audit's measure of where those storeys end: the larger of the register's floors (<see cref="Storey"/> each
/// and <see cref="Attic"/> over them) and the solid's median eave over the ground under it, under the median eave.
/// The facade does not move its storeys up to that line: on a slope real houses have floors open on the low side, and a
/// first version that did (#2841) turned believable street fronts into tall stone walls. Outside a town a base the ground
/// falls <see cref="DressFrom"/> under is dressed (<see cref="Dressed"/>) instead of left a blank band.
/// </summary>
public static class StoreyFoot
{
    /// <summary>Metres: a register floor's height, and the attic band over the top one (the issue's survey measure).</summary>
    public const float Storey = 3.3f, Attic = 1f;

    /// <summary>Metres the ground falls under a solid's floor somewhere before its base is dressed (material, ledge, openings).</summary>
    public const float DressFrom = 3f;

    /// <summary>
    /// Where the register's storeys end, the audit's line: the median eave less the storeys' height; NaN with no roof face.
    /// <paramref name="eaves"/> and <paramref name="grounds"/> pair each roof face's lowest point with the ground under it.
    /// Sorts both spans in place.
    /// </summary>
    public static float Line(int floors, Span<float> eaves, Span<float> grounds)
    {
        int n = Math.Min(eaves.Length, grounds.Length);
        if (n == 0) return float.NaN;
        eaves = eaves[..n];
        grounds = grounds[..n];
        // the median eave over the ground, then the median eave: the over is taken before the sort breaks the pairs
        for (int i = 0; i < n; i++) grounds[i] = eaves[i] - grounds[i];
        grounds.Sort();
        eaves.Sort();
        float over = grounds[n / 2], eave = eaves[n / 2];
        return eave - Math.Max(floors > 0 ? floors * Storey + Attic : 0f, over);
    }

    /// <summary>
    /// Whether a solid's base is dressed: outside a town, the ground <see cref="DressFrom"/> or more under its floor. Never a
    /// solid with its own semi-basement windows (#2423): they stay exactly as they are, and the stone plinth under them.
    /// </summary>
    public static bool Dressed(bool town, float deepest, bool semiBasements = false) => !town && !semiBasements && deepest >= DressFrom;

    /// <summary>
    /// Metres of base a dressed base keeps at the least under the storeys it carries down (#2777): the shader carries whole
    /// storeys down through a base while this much is left under them, so a base stays 1.5 m to a storey and 1.5 tall and
    /// no window's foot comes within a metre of the ground. building.gdshaderinc has the same number.
    /// </summary>
    public const float BaseMin = 1.5f;

    /// <summary>Metres the ground falls under the floor that a wall's UV2.x carries to the shader at the most.</summary>
    public const float CarryMax = 89.9f;

    /// <summary>Metres the ground rises over the floor that a wall's UV2.x carries at the most (an uphill side, Saillon).</summary>
    public const float CarryMin = -9f;

    /// <summary>The offset that keeps a <see cref="Carry"/> fraction over 0 for every depth it carries.</summary>
    private const float CarryOffset = 10f;

    /// <summary>
    /// The whole storeys a base carries down where the ground lies <paramref name="drop"/> under the floor: a dressed base's
    /// from the floor while <see cref="BaseMin"/> is left under them. A semi-basement wall's (<paramref name="semi"/>) count
    /// under its row of semi-basement windows; where any follow, the row is one of them, an ordinary storey (#3191, bb1), and
    /// without them it stays the row of windows (0).
    /// </summary>
    public static int Carried(float drop, float storey, bool semi = false)
    {
        if (storey <= 0f) return 0;
        int n = Math.Max(0, (int)MathF.Floor(((semi ? drop - storey : drop) - BaseMin) / storey));
        return semi && n > 0 ? n + 1 : n;
    }

    /// <summary>
    /// A plain wall's UV2.x at one vertex (a dressed base's, a semi-basement wall's too): its wall's storey count, whole, and
    /// how far the ground lies under the floor there in its fraction, (10 + metres) / 100, from <see cref="CarryMin"/> (over
    /// the floor) to <see cref="CarryMax"/>, so a fraction of 0 says "not known" (#2777). The shader splits them (floor and
    /// fract); interpolated along the wall the fraction is the ground's line, and the count stays whole.
    /// </summary>
    public static float Carry(int count, float drop) => count + (CarryOffset + Math.Clamp(drop, CarryMin, CarryMax)) / 100f;

    /// <summary>The ground's depth under the floor a <see cref="Carry"/> value says (under 0: over it), NaN where it says none.</summary>
    public static float DropOf(float carry)
    {
        float f = carry - MathF.Floor(carry);
        return f < 0.005f ? float.NaN : f * 100f - CarryOffset;
    }

    /// <summary>
    /// Whether an opening stays (#2777, Saillon and Lutry): its lower edge <paramref name="bottom"/> metres under the floor
    /// (under 0: over it), the ground <paramref name="dropA"/> and <paramref name="dropB"/> under the floor at its two corners.
    /// A window keeps <see cref="WindowClear"/> over the ground at both, a cellar opening (a semi-basement's window, a vent)
    /// any. The shader tests the window grid and the plinth's openings so.
    /// </summary>
    public static bool OpeningStays(float bottom, float dropA, float dropB, bool window) =>
        MathF.Min(dropA, dropB) - bottom >= (window ? WindowClear : 0f);

    /// <summary>Metres a window's lower edge keeps over the ground at both its corners at the least (#2777).</summary>
    public const float WindowClear = 0.8f;

    /// <summary>
    /// A faced footing piece's colour (#2777, #3091): its wall triangle's own in the main mesh (<paramref name="colours"/>, the
    /// triangle's first vertex <paramref name="at"/>, -1 not drawn there), taken as it is, never worked out again or shaded:
    /// the house's number rides in its bytes (<see cref="FacadeColours.Own"/>), and the storeys the footing carries down get
    /// the wall's shutters and lights. Null where there is none.
    /// </summary>
    public static Color? WallColour(Color[] colours, int at) => at < 0 || at >= colours.Length ? null : colours[at];

    /// <summary>
    /// The share of its drawn height a semi-basement window must show to be drawn (#3238): a sliver of glass over the pavement
    /// reads as a slot, not a window (#2777 kept 0.35 m: 1,322 solids showed one under a third).
    /// </summary>
    public const float SemiWindowShare = 1f / 3f;

    /// <summary>A semi-basement window's deepest lower edge under the floor, m (#2423).</summary>
    public const float SemiWindowDeepest = 1.75f;

    /// <summary>What a semi-basement window's sill and surround keep over the ground, m (#2777).</summary>
    public const float SemiWindowSill = 0.15f;

    /// <summary>
    /// The ground line between a wall's two ends raised over the ground between them (#3238): the drops under the floor
    /// <paramref name="d0"/> and <paramref name="d1"/> at its ends, and the drops <paramref name="drop"/> at shares
    /// <paramref name="at"/> (0-1, exclusive) of the way. The line drawn straight between the ends must lie nowhere deeper
    /// than the ground: the result is the line clearing every sample that keeps the most of the two ends' depth, one end
    /// kept and the other lowered, or both lowered alike. A line already clear comes back as it was.
    /// </summary>
    public static (float D0, float D1) RaiseLine(float d0, float d1, ReadOnlySpan<float> at, ReadOnlySpan<float> drop)
    {
        float worst = 0f, b0 = d0, b1 = d1;
        for (int i = 0; i < at.Length; i++)
        {
            float f = at[i];
            worst = MathF.Max(worst, d0 + (d1 - d0) * f - drop[i]);
            // past an end (a share under 0 or over 1, #3238: a window across the seam with the next triangle) lowering the
            // other end lifts the line there: those samples only check the candidate below
            if (f > 1e-4f) b1 = MathF.Min(b1, (drop[i] - d0 * (1f - f)) / f);
            if (f < 1f - 1e-4f) b0 = MathF.Min(b0, (drop[i] - d1 * f) / (1f - f));
        }
        if (worst <= 0f) return (d0, d1);
        static bool Clear(float e0, float e1, ReadOnlySpan<float> at, ReadOnlySpan<float> drop)
        {
            for (int i = 0; i < at.Length; i++)
                if (e0 + (e1 - e0) * at[i] > drop[i] + 1e-4f) return false;
            return true;
        }
        float both = d0 + d1 - 2f * worst;
        float keep0 = Clear(d0, b1, at, drop) ? d0 + b1 : float.NegativeInfinity, keep1 = Clear(b0, d1, at, drop) ? b0 + d1 : float.NegativeInfinity;
        // on a tie both lowered alike: a bump in the middle keeps the line's slope
        if (both >= MathF.Max(keep0, keep1) - 1e-4f) return (d0 - worst, d1 - worst);
        return keep0 >= keep1 ? (d0, b1) : (b0, d1);
    }

    /// <summary>
    /// A semi-basement window's lower edge, metres under the floor (#2423, #2777), where the ground lies
    /// <paramref name="groundDepth"/> under the floor at the lower of its corners: #2423's 1.75 m (or 0.6 m under the storey's
    /// height), raised to keep its sill and stone surround 0.15 m over the ground, so a street that meets the wall less deep
    /// shows a shorter window, none of it under the pavement (a Geneva street front, Lutry). The ground is the walked
    /// surface where a road or pavement is blended over the terrain (#3238). NaN, left out, where under
    /// <see cref="SemiWindowShare"/> of its full height would show between its head (0.25 m under the floor) and that sill.
    /// building.gdshaderinc's plinth_facade has the same numbers.
    /// </summary>
    public static float SemiWindowFoot(float storey, float groundDepth)
    {
        float full = MathF.Min(storey - 0.6f, SemiWindowDeepest);
        float foot = MathF.Min(full, groundDepth - SemiWindowSill);
        return foot - 0.25f >= SemiWindowShare * (full - 0.25f) ? foot : float.NaN;
    }
}
