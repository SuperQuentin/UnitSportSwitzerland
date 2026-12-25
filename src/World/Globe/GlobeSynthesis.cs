using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Which tiles the pyramid lacks the globe builds from their ancestors (#1800, #2878): those whose parent must split,
/// because it holds a leaf the earth world draws or because the far band splits it down to a region's real leaves.
/// Asked only about a tile the pyramid does not hold, so where the pyramid has every level (Switzerland) it changes
/// nothing. Pure, so the split rule is tested without the engine (<c>GlobeSynthesisTests</c>).
/// </summary>
public static class GlobeSynthesis
{
    /// <param name="parentHoldsDrawn">The parent holds a near leaf the earth world draws.</param>
    /// <param name="parentFarSplit">The parent is split for the far band in this plan.</param>
    public static bool Builds(CubeKey key, bool parentHoldsDrawn, bool parentFarSplit) =>
        key.Level > 0 && (parentHoldsDrawn || parentFarSplit);
}
