using System;

namespace UnitSport.Terrain;

/// <summary>
/// Where a solid's storeys stand (#2777). A solid's walls all run down to its base, and on a slope the preprocessor's base
/// can be the low side's ground: a facade counted from it filled 10 to 80 m of wall under the real storeys with false ones
/// (557 solids over 6 m on the issue's survey; 4,649 on D:'s 626 tiles, 76 % of that wall the window grid). The storeys'
/// height is the larger of the register's floors (<see cref="Storey"/> each and <see cref="Attic"/> over them) and the
/// solid's median eave over the ground under it; the storeys stand that far under the median eave. A foot less than
/// <see cref="MinRaise"/> over the floor is the floor: the register's storeys fill the height down to the low side, or the
/// slope is a street's (#2271's lift and #2423's semi-basement have it). Under the foot the wall is a footing
/// (BuildingMeshBuilder.FootingFlags): one storey of windows on a run whose ground falls <see cref="SemiDrop"/> or more
/// under the foot, as a slope house's lower floor open downhill, and below that its plinth.
/// </summary>
public static class StoreyFoot
{
    /// <summary>Metres: a register floor's height, and the attic band over the top one (the issue's survey measure).</summary>
    public const float Storey = 3.3f, Attic = 1f;

    /// <summary>Metres the storeys' foot must stand over the floor before the facade moves up to it.</summary>
    public const float MinRaise = 2f;

    /// <summary>
    /// Metres a wall run's ground falls under the foot between which its first storey down has windows: a garden floor open
    /// downhill. The ground must fall <see cref="SemiDrop"/> somewhere along the run, and stay within <see cref="SemiMax"/>
    /// somewhere: one storey and at most 2 m of footing under its sill line. Deeper all along, the base is a base: footing alone.
    /// </summary>
    public const float SemiDrop = 2f, SemiMax = Storey + 2f;

    /// <summary>Metres the ground falls under a solid's floor somewhere before its footing is dressed (material, ledge, openings).</summary>
    public const float DressFrom = 3f;

    /// <summary>Metres of wall the storeys keep over their foot at the least: under it the solid is too small to move.</summary>
    public const float MinWall = 3f;

    /// <summary>
    /// The height the storeys' foot stands at, or <paramref name="floorY"/> when they stand on the floor.
    /// <paramref name="eaves"/> and <paramref name="grounds"/> pair each roof face's lowest point with the ground under it.
    /// Sorts both spans in place.
    /// </summary>
    public static float Of(int floors, float floorY, float maxY, Span<float> eaves, Span<float> grounds)
    {
        float foot = Line(floors, eaves, grounds);
        return float.IsNaN(foot) || foot - floorY < MinRaise || maxY - foot < MinWall ? floorY : foot;
    }

    /// <summary>
    /// Whether <see cref="Of"/> must give the floor whatever the ground: a wall too short to hold a raise and its top
    /// <see cref="MinWall"/>, or the register's floors filling the height down to within <see cref="MinRaise"/> of the floor
    /// (the foot is never higher than the top less them). Spares most houses the walk of their roofs' ground.
    /// </summary>
    public static bool OnTheFloor(int floors, float floorY, float maxY) =>
        maxY - floorY < MinRaise + MinWall || floors > 0 && maxY - floorY - (floors * Storey + Attic) < MinRaise;

    /// <summary>
    /// The storeys' foot as measured, before <see cref="Of"/>'s limits: the median eave less the storeys' height; NaN with
    /// no roof face. The bare-wall audit's line (#2777). Sorts both spans in place.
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

    /// <summary>Whether a wall run whose ground falls <paramref name="drop"/> under the foot at most shows a garden floor of windows.</summary>
    public static bool Garden(float shallowest, float deepest) => deepest >= SemiDrop && shallowest <= SemiMax;

    /// <summary>Whether a solid's footing is dressed: its foot raised, or outside a town the ground <see cref="DressFrom"/> under it.</summary>
    public static bool Dressed(bool raised, bool town, float deepest) => raised || !town && deepest >= DressFrom;
}
