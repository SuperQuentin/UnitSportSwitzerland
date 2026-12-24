using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;

namespace UnitSport.World;

/// <summary>
/// Whether a plan point lies in one of a tile's building footprints (tile-local X east, Z south), for the village lane walkways
/// (#2620): each building's box in 10 m cells, then <see cref="Building.Covers"/> for the ones whose box holds the point. Built once
/// per decoded tile (kept as long as the tile is).
/// </summary>
public sealed class BuildingFootprints
{
    private const float Cell = 10f;
    private static readonly ConditionalWeakTable<BuildingTile, BuildingFootprints> Cache = new();
    private readonly Dictionary<long, List<(Building B, float X0, float Z0, float X1, float Z1)>> _cells = new();

    public static BuildingFootprints Of(BuildingTile tile) => Cache.GetValue(tile, t => new BuildingFootprints(t));

    private BuildingFootprints(BuildingTile tile)
    {
        foreach (var b in tile.Buildings)
        {
            var t = b.Triangles;
            if (t.Length < 9) continue;
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (int i = 0; i + 2 < t.Length; i += 3)
            {
                x0 = MathF.Min(x0, t[i]); x1 = MathF.Max(x1, t[i]);
                z0 = MathF.Min(z0, t[i + 2]); z1 = MathF.Max(z1, t[i + 2]);
            }
            var entry = (b, x0, z0, x1, z1);
            for (int cx = (int)MathF.Floor(x0 / Cell); cx <= (int)MathF.Floor(x1 / Cell); cx++)
                for (int cz = (int)MathF.Floor(z0 / Cell); cz <= (int)MathF.Floor(z1 / Cell); cz++)
                {
                    long key = ((long)cx << 32) ^ (uint)cz;
                    if (!_cells.TryGetValue(key, out var list)) _cells[key] = list = new();
                    list.Add(entry);
                }
        }
    }

    /// <summary>Whether (<paramref name="x"/>, <paramref name="z"/>) lies on a building's footprint.</summary>
    public bool Covers(float x, float z)
    {
        long key = ((long)(int)MathF.Floor(x / Cell) << 32) ^ (uint)(int)MathF.Floor(z / Cell);
        if (!_cells.TryGetValue(key, out var list)) return false;
        foreach (var (b, x0, z0, x1, z1) in list)
            if (x >= x0 && x <= x1 && z >= z0 && z <= z1 && b.Covers(x, z)) return true;
        return false;
    }
}
