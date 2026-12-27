using System;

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

    /// <summary>Whether a solid's base is dressed: the ground <see cref="DressFrom"/> or more under its floor along some run.</summary>
    public static bool Dressed(float deepest) => deepest >= DressFrom;

    /// <summary>
    /// Whether one run of a dressed solid is dressed: every run outside a town; in a town only a run the ground falls
    /// <see cref="DressFrom"/> under, the others keeping #2423's plinth and semi-basements.
    /// </summary>
    public static bool DressedRun(bool town, float runDrop) => !town || runDrop >= DressFrom;

    /// <summary>
    /// Metres of base a dressed base keeps at the least under the storeys it carries down (#2777): the shader carries whole
    /// storeys down through a base while this much is left under them, so a base stays 1.5 m to a storey and 1.5 tall and
    /// no window's foot comes within a metre of the ground. building.gdshaderinc has the same number.
    /// </summary>
    public const float BaseMin = 1.5f;

    /// <summary>Metres the ground falls under the floor that a wall's UV2.x carries to the shader at the most.</summary>
    public const float CarryMax = 99.9f;

    /// <summary>The whole storeys a dressed base carries down where the ground lies <paramref name="drop"/> under the floor.</summary>
    public static int Carried(float drop, float storey) =>
        storey <= 0f ? 0 : Math.Max(0, (int)MathF.Floor((drop - BaseMin) / storey));

    /// <summary>
    /// A dressed base's UV2.x at one vertex: its wall's storey count, whole, and how far the ground lies under the floor
    /// there in its fraction (metres / 100). The shader splits them (floor and fract); interpolated along the wall the
    /// fraction is the ground's line, and the count stays whole.
    /// </summary>
    public static float Carry(int count, float drop) => count + Math.Clamp(drop, 0f, CarryMax) / 100f;
}
