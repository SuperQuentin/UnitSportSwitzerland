using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// Switzerland's bathing grounds in the realistic styles (#2732): swissTLM3D maps the whole site (Schwimmbadareal), never its
/// basins, so painted as a pool a lido's lawn is a blue sheet on the shore. Here it is lawn, and gravel along the water. The same
/// class from OSM elsewhere (<c>GeoCover</c>) is a real basin and stays one.
/// </summary>
internal static class BathingGround
{
    /// <summary>The gravel's breadth at the water, in lattice cells (~1.2 m).</summary>
    internal const int Beach = 5;

    /// <summary>The cover to paint: <paramref name="cover"/> itself where it has no such ground, else a copy.</summary>
    internal static byte[]? Dress(byte[]? cover, int n, RulesProfileId profile)
    {
        const byte pool = (byte)CoverClass.Pool;
        if (cover == null || profile != RulesProfileId.Switzerland || Array.IndexOf(cover, pool, 0, n * n) < 0) return cover;
        var water = CoverDistance.To(CoverClass.Water, cover, n, Beach + 1);
        var dressed = (byte[])cover.Clone();
        for (int k = 0; k < n * n; k++)
            if (cover[k] == pool) dressed[k] = (byte)(water != null && water[k] <= Beach * 3 ? CoverClass.Gravel : CoverClass.Park);
        return dressed;
    }
}
