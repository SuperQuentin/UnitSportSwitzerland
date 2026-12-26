using System;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>How far each cell of a leaf's cover lies from a class (#2732), within the leaf.</summary>
internal static class CoverDistance
{
    /// <summary>Steps to the nearest cell of the class, three a cell (four across a corner), at most <paramref name="reach"/> cells; null with none.</summary>
    internal static ushort[]? To(CoverClass of, byte[]? cover, int n, int reach)
    {
        if (cover == null || Array.IndexOf(cover, (byte)of, 0, n * n) < 0) return null;
        var d = new ushort[n * n];
        for (int k = 0; k < d.Length; k++) d[k] = cover[k] == (byte)of ? (ushort)0 : (ushort)(reach * 3);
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
}
