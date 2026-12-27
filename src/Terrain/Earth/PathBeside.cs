using System;
using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Earth;

/// <summary>
/// What an unpaved road runs through, in the alpha of its mesh's colours (#2732): the realistic styles paint its overgrown
/// edge as the ground beside it (<c>shaders/body/path_real</c>). No other style reads that alpha. 1, as built, is unknown.
/// </summary>
internal static class PathBeside
{
    /// <summary>The values, in an order that may be blended: between bare stones and a meadow lies thin, dry growth.</summary>
    internal const float Stones = 0f, Woods = 0.3f, Turf = 0.55f, Meadow = 0.8f;

    /// <summary>The value of a cover at a height: unmapped ground by its height, as <see cref="CoverPalette"/> colours it.</summary>
    internal static float Of(CoverClass cover, float altitude) => cover switch
    {
        CoverClass.Forest or CoverClass.OpenForest or CoverClass.Woodland => Woods,
        CoverClass.Shrub or CoverClass.Wetland or CoverClass.Tundra or CoverClass.DryGrass or CoverClass.Clearcut or CoverClass.Military => Turf,
        CoverClass.Open => altitude < 1700f ? Meadow : altitude < 2600f ? Turf : Stones,
        CoverClass.Vineyard or CoverClass.Orchard or CoverClass.Nursery or CoverClass.Allotment or CoverClass.Park or CoverClass.Cemetery
            or CoverClass.SportsField or CoverClass.Golf or CoverClass.GrassStrip or CoverClass.Campsite or CoverClass.Leisure
            or CoverClass.Institution or CoverClass.Pool or CoverClass.LushGround => Meadow,
        _ => Stones,
    };

    /// <summary>Is this vertex an unpaved road's: warm earth, the test of the realistic road shader.</summary>
    internal static bool IsPath(Color linear) => linear.R > 1.35f * linear.B;

    /// <summary>Writes the values into a stand-in tile's road mesh, its vertices in the tile's frame; <paramref name="cells"/> the leaf's lattice.</summary>
    internal static void Bake(Vector3[] vertices, Color[] colours, byte[] cells, int n, LeafTransform lattice, Vector3 tileInAnchor)
    {
        for (int v = 0; v < colours.Length; v++)
        {
            var c = colours[v];
            if (!IsPath(c)) continue;
            var at = vertices[v] + tileInAnchor;
            var (i, j, height) = lattice.LocalToLattice(at.X, at.Y, at.Z);
            // a road may run past the leaf's edge: the last cell's cover there
            int ci = Math.Clamp((int)Math.Round(i), 0, n - 1), cj = Math.Clamp((int)Math.Round(j), 0, n - 1);
            colours[v] = c with { A = Of((CoverClass)cells[cj * n + ci], (float)(height - lattice.UndulationAt(i, j))) };
        }
    }
}
