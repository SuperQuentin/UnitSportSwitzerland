using System;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// A wood's edge in the realistic styles (#2732): the cover changes from one lattice cell to the next, so its colour ran from
/// wood to meadow across one cell and the edge was a zigzag of triangles. Here it runs over some ten metres, and
/// <c>shaders/body/terrain_real</c> cuts its own uneven edge through that.
/// </summary>
internal static class WoodEdge
{
    /// <summary>Lattice cells (~1.2 m) each way that a cell's share of wood is counted over.</summary>
    internal const int Reach = 4;

    private static bool Wood(CoverClass c) => c is CoverClass.Forest or CoverClass.OpenForest or CoverClass.Woodland;

    /// <summary>Ground a wood gives way to by degrees; a road, a wall of rock or water keeps its own edge.</summary>
    private static bool Meadow(CoverClass c) => c is CoverClass.Open or CoverClass.Park or CoverClass.Cemetery or CoverClass.SportsField or CoverClass.Golf
        or CoverClass.GrassStrip or CoverClass.Campsite or CoverClass.Leisure or CoverClass.Orchard;

    /// <summary>
    /// The share of wood among the wood and meadow round each cell, 0..1; null with no wood or no meadow in the leaf. The
    /// window narrows to nothing towards the leaf's border, so two neighbours work out the same share on the line they have in common.
    /// </summary>
    internal static float[]? Shares(byte[]? cover, int n)
    {
        if (cover == null) return null;
        bool wood = false, meadow = false;
        for (int k = 0; k < n * n && !(wood && meadow); k++)
        {
            wood |= Wood((CoverClass)cover[k]);
            meadow |= Meadow((CoverClass)cover[k]);
        }
        if (!wood || !meadow) return null;

        float[] woods = new float[n * n], all = new float[n * n];
        var sum = new (float Wood, float All)[n + 1];
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                var c = (CoverClass)cover[j * n + i];
                bool w = Wood(c);
                sum[i + 1] = (sum[i].Wood + (w ? 1 : 0), sum[i].All + (w || Meadow(c) ? 1 : 0));
            }
            Window(j * n, 1);
        }
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j < n; j++) sum[j + 1] = (sum[j].Wood + woods[j * n + i], sum[j].All + all[j * n + i]);
            Window(i, n);
        }
        for (int k = 0; k < woods.Length; k++) woods[k] = all[k] > 0 ? woods[k] / all[k] : 0;
        return woods;

        void Window(int from, int step)
        {
            for (int i = 0; i < n; i++)
            {
                int r = Math.Min(Reach, Math.Min(i, n - 1 - i));
                float size = 2 * r + 1;
                woods[from + i * step] = (sum[i + r + 1].Wood - sum[i - r].Wood) / size;
                all[from + i * step] = (sum[i + r + 1].All - sum[i - r].All) / size;
            }
        }
    }

    /// <summary>A cell's colour with its share of the other side of the edge in it; its pattern code stays its own.</summary>
    internal static Color Blend(Color own, CoverClass cover, float wood, float altitude)
    {
        if (Wood(cover)) return wood >= 1f ? own : own.Lerp(CoverPalette.ColorFor(CoverClass.Open, altitude, 0.5f), 1f - wood) with { A = own.A };
        return wood <= 0f || !Meadow(cover) ? own : own.Lerp(CoverPalette.ColorFor(CoverClass.Forest, altitude, 0.5f), wood) with { A = own.A };
    }
}
