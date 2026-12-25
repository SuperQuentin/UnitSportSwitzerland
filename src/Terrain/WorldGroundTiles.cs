using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>What systems that read tiles by name (<see cref="IWorldGround.ContentName"/>) ask of the ground, in either world (#2670).</summary>
public static class WorldGroundTiles
{
    /// <summary>The name of the tile under a point: an LV95 tile, or a leaf's stand-in.</summary>
    public static TileId NameAt(this IWorldGround ground, Vector3 at) => ground.ContentName(ground.TileAt(at));

    /// <summary>
    /// The names of the tiles within <paramref name="reach"/> metres of a point, the one under it first. Never by arithmetic
    /// on the name: a leaf's stand-in has no neighbour by kilometre. Sampled at the corners and sides of the square of
    /// that reach, so <paramref name="reach"/> stays under a tile's size (a leaf is ~0.6 km).
    /// </summary>
    public static void NamesAround(this IWorldGround ground, Vector3 at, float reach, List<TileId> into)
    {
        into.Clear();
        into.Add(ground.NameAt(at));
        for (int dx = -1; dx <= 1; dx++)
            for (int dz = -1; dz <= 1; dz++)
            {
                if (dx == 0 && dz == 0) continue;
                var id = ground.NameAt(at + new Vector3(dx * reach, 0, dz * reach));
                if (!into.Contains(id)) into.Add(id);
            }
    }
}
