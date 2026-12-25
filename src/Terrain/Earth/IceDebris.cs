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

    /// <summary>The way from each cell to the leaf's ice (<see cref="CoverDistance"/>); null with no ice.</summary>
    internal static ushort[]? Distances(byte[]? cover, int n) => CoverDistance.To(CoverClass.Glacier, cover, n, Reach);

    /// <summary>How much of a cell is debris: rock, loose stones and what the map leaves open, by the way to the ice (a steep wall is drawn as rock whatever its colour).</summary>
    internal static float Of(CoverClass cover, ushort distance) => cover is CoverClass.Open or CoverClass.Rock or CoverClass.LooseRock or CoverClass.Scree
        or CoverClass.LooseScree or CoverClass.Boulders or CoverClass.Shrub
        ? Math.Clamp((Reach - distance / 3f) / (Reach - Bare), 0f, 1f) : 0f;
}
