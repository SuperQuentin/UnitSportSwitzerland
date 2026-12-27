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

    /// <summary>
    /// Whether a solid's base is dressed: outside a town, the ground <see cref="DressFrom"/> or more under its floor. Never a
    /// solid with its own semi-basement windows (#2423): they stay exactly as they are, and the stone plinth under them.
    /// </summary>
    public static bool Dressed(bool town, float deepest, bool semiBasements = false) => !town && !semiBasements && deepest >= DressFrom;
}
