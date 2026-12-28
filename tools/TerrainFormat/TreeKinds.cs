namespace UnitSport.Terrain.Format;

/// <summary>What a tree is drawn as by the styles that tell species apart (#2734), in the order of
/// <c>shaders/body/tree_species.gdshaderinc</c> (written by <c>tools/trees/trees.py</c>).</summary>
public enum TreeSpecies
{
    Spruce, Larch, Arolla, Beech, Maple, Lime, Fruit, Shrub,
}

/// <summary>
/// Which species a tile's tree is drawn as (#2734): only a look. A tile knows a tree's place, height and
/// <see cref="TreeInstance.Kind"/>, and calls every forest tree a conifer; its species comes from there and from its altitude, the
/// same on every peer, each rebuild, and on a leaf drawn near or far (<c>LeafStandIn.Offset</c> apart).
/// Godot-free.
/// </summary>
public static class TreeKinds
{
    /// <summary>Shapes a species has.</summary>
    public const int Shapes = 2;

    /// <summary>Trees in all: <c>species * Shapes + shape</c>, the whole part of <see cref="Code"/>.</summary>
    public const int Count = 8 * Shapes;

    /// <summary>
    /// The tree as one number, an instance's colour alpha: <c>species * 2 + shape + turn</c>, the turn about its trunk a fraction of a
    /// full one in 64ths (exact in a float, and in a half).
    /// </summary>
    public static float Code(in TreeInstance t)
    {
        uint h = Hash(Place(t.X), Place(t.Z));
        int tree = (int)Of(t) * Shapes + (int)(h >> 30 & 1);
        uint turn = h >> 24 & 63;
        if (turn == DyingTurn && (t.Kind != 0 || t.Y < DyingFrom)) turn++;   // no dying tree in a street, nor in a lowland town's park
        return tree + turn / 64f;
    }

    /// <summary>
    /// The turn (in 64ths) that <c>shaders/body/tree_real.gdshaderinc</c> draws as a dying tree where the tree is a conifer of the
    /// second shape: one in 128, in the forests from <see cref="DyingFrom"/> metres up.
    /// </summary>
    public const uint DyingTurn = 37;

    private const float DyingFrom = 900f;

    /// <summary>The tree of a <see cref="Code"/>: which of the <see cref="Count"/> meshes.</summary>
    public static int Tree(float code) => Math.Clamp((int)code, 0, Count - 1);

    /// <summary>A tree's name, as its model's file has it: <c>spruce_1</c>.</summary>
    public static string Name(int tree) => $"{((TreeSpecies)(tree / Shapes)).ToString().ToLowerInvariant()}_{tree % Shapes + 1}";

    public static TreeSpecies Of(in TreeInstance t)
    {
        float roll = (Hash(Place(t.Z), Place(t.X) + 7919) >> 8) / 16777216f;
        return t.Kind switch
        {
            0 => Forest(t.Y + Patch(t.X, t.Z), roll),
            1 => TreeSpecies.Shrub,
            2 or StreetTreeLayout.KindSmall => TreeSpecies.Fruit,
            3 => Alone(t.Y, roll),
            StreetTreeLayout.KindPlane or StreetTreeLayout.KindMaple => TreeSpecies.Maple,
            StreetTreeLayout.KindLime or StreetTreeLayout.KindChestnut => TreeSpecies.Lime,
            StreetTreeLayout.KindStreetConifer => TreeSpecies.Spruce,
            _ => roll < 0.6f ? TreeSpecies.Lime : TreeSpecies.Maple,
        };
    }

    /// <summary>
    /// A forest tree at an altitude (m), as the Swiss forest inventory has them: beech with maple and lime and a third of spruce
    /// on the plateau, spruce from the montane belt up, larch among it from about 1400 m, arolla pine near the tree line.
    /// </summary>
    private static TreeSpecies Forest(float y, float roll)
    {
        float leafy = 0.68f * (1f - Ramp(y, 650f, 1250f));
        if (roll < leafy) return roll < leafy * 0.7f ? TreeSpecies.Beech : roll < leafy * 0.9f ? TreeSpecies.Maple : TreeSpecies.Lime;
        roll = (roll - leafy) / (1f - leafy);
        float larch = 0.03f + 0.45f * Ramp(y, 1250f, 1800f), arolla = 0.32f * Ramp(y, 1550f, 2100f);
        return roll < larch ? TreeSpecies.Larch : roll < larch + arolla ? TreeSpecies.Arolla : TreeSpecies.Spruce;
    }

    /// <summary>A surveyed tree in the open: sycamores and limes by the farms, a beech or two; on the alps spruces, with larch and arolla pine.</summary>
    private static TreeSpecies Alone(float y, float roll)
    {
        float conifers = Ramp(y, 900f, 1600f);
        if (roll < conifers)
        {
            roll /= conifers;
            return roll < 0.72f ? TreeSpecies.Spruce : roll < 0.90f ? TreeSpecies.Larch : TreeSpecies.Arolla;
        }
        roll = (roll - conifers) / (1f - conifers);
        return roll < 0.45f ? TreeSpecies.Maple : roll < 0.8f ? TreeSpecies.Lime : TreeSpecies.Beech;
    }

    private static float Ramp(float x, float from, float to)
    {
        float t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>Stands, not a sprinkle: the altitude a place counts as, up to 170 m up or down, smooth over 60 m or so.</summary>
    private static float Patch(float x, float z)
    {
        const float cell = 62.5f;   // 8 in the 500 m a leaf's near and far copies are apart
        float u = x / cell, v = z / cell;
        int i = (int)MathF.Floor(u), j = (int)MathF.Floor(v);
        u = Ramp(u - i, 0f, 1f);
        v = Ramp(v - j, 0f, 1f);
        float At(int a, int b) => (Hash(a & 7, (b & 7) + 100) >> 8) / 16777216f;
        float mean = (At(i, j) * (1 - u) + At(i + 1, j) * u) * (1 - v) + (At(i, j + 1) * (1 - u) + At(i + 1, j + 1) * u) * v;
        return (mean - 0.5f) * 340f;
    }

    /// <summary>A coordinate in quarter metres within 500 m.</summary>
    private static int Place(float x) => (((int)MathF.Round(x * 4f) % 2000) + 2000) % 2000;

    private static uint Hash(int a, int b)
    {
        uint h = (uint)a * 374761393u + (uint)b * 668265263u + 1274126177u;
        h = (h ^ h >> 13) * 1274126177u;
        h = (h ^ h >> 16) * 2246822519u;
        return h ^ h >> 13;
    }
}
