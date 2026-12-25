using System;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// The stones a glacier carries, and those it has just laid down beside it (#2732): bare ground in the realistic styles, where
/// the map's scree and unmapped ground grow heath and turf. Marked in the vertex colour by a red no cover has, which
/// <c>shaders/body/terrain_real</c> reads. A leaf knows its own glaciers only: one that begins just past its edge bares nothing here.
/// </summary>
internal static class IceDebris
{
    /// <summary>The mark (sRGB): its red less its green is 0.065, a rock's 0.03.</summary>
    internal static readonly Color Mark = new(0.460f, 0.395f, 0.385f);

    /// <summary>Lattice cells (~1.2 m) from the ice: all bare up to the first, as mapped from the second.</summary>
    internal const int Bare = 35, Reach = 100;

    /// <summary>Steps from each cell to the nearest ice, three a cell (four across a corner), at most <see cref="Reach"/> cells; null with no ice.</summary>
    internal static ushort[]? Distances(byte[]? cover, int n)
    {
        if (cover == null || Array.IndexOf(cover, (byte)CoverClass.Glacier, 0, n * n) < 0) return null;
        const int far = Reach * 3;
        var d = new ushort[n * n];
        for (int k = 0; k < d.Length; k++) d[k] = cover[k] == (byte)CoverClass.Glacier ? (ushort)0 : (ushort)far;
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++) Near(d, n, i, j, -1);
        for (int j = n - 1; j >= 0; j--)
            for (int i = n - 1; i >= 0; i--) Near(d, n, i, j, 1);
        return d;
    }

    private static void Near(ushort[] d, int n, int i, int j, int s)
    {
        int k = j * n + i, best = d[k];
        if (best == 0) return;
        bool side = (uint)(i + s) < n, row = (uint)(j + s) < n;
        if (side) best = Math.Min(best, d[k + s] + 3);
        if (row)
        {
            best = Math.Min(best, d[k + s * n] + 3);
            if (side) best = Math.Min(best, d[k + s * n + s] + 4);
            if ((uint)(i - s) < n) best = Math.Min(best, d[k + s * n - s] + 4);
        }
        d[k] = (ushort)best;
    }

    /// <summary>How much of a cell is debris: loose stones and what the map leaves open, by the way to the ice.</summary>
    internal static float Of(CoverClass cover, ushort distance) => cover is CoverClass.Open or CoverClass.LooseRock or CoverClass.Scree
        or CoverClass.LooseScree or CoverClass.Boulders or CoverClass.Shrub
        ? Math.Clamp((Reach - distance / 3f) / (Reach - Bare), 0f, 1f) : 0f;
}
