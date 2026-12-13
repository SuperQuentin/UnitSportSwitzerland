using UnitSport.Terrain.Format;

namespace UnitSport.Interiors;

/// <summary>
/// The shops a region's map names (#2229, Ontario P7a): <c>shops.tsv.gz</c> beside its leaves (<see cref="ShopPointFormat"/>,
/// written by <c>TerrainPreprocessor --cube-living</c>), each OSM <c>shop=*</c> point by latitude and longitude. A
/// building holding one sells what it names (<see cref="Loot.ShopTables.TypeOfOsm"/>) instead of what the key's hash
/// drew; a building with none, and every Swiss tile, keeps the hash. Like <see cref="Venues"/>, a pure function of the
/// tile and a list every peer loads alike, so no byte is sent.
/// </summary>
public static class ShopPoints
{
    private static List<ShopPoint> _rows = new();
    private static Dictionary<CubeKey, int[]> _byLeaf = new();

    /// <summary>The region's shops (null or empty: none). Set before its tiles are read: <see cref="BuildingTypes.For"/> caches per tile.</summary>
    public static IReadOnlyList<ShopPoint>? Region
    {
        set
        {
            _rows = value?.ToList() ?? new();
            _byLeaf = Enumerable.Range(0, _rows.Count)
                .GroupBy(i => CubeKey.FromLatLon(_rows[i].Geo.Lat, _rows[i].Geo.Lon, Core.CelestialBody.EarthLeafLevel))
                .ToDictionary(g => g.Key, g => g.ToArray());
        }
    }

    public static IReadOnlyList<ShopPoint> List => _rows;

    /// <summary>
    /// For each building of the tile, the shop the map names in it, or <see cref="Loot.ShopType.None"/>; null when the tile
    /// is no leaf or holds none. A building holding several takes the first a type is known for, in list order.
    /// </summary>
    public static Loot.ShopType[]? Match(BuildingTile tile)
    {
        if (_rows.Count == 0 || !Terrain.Leaves.LeafStandIn.TryLeaf(tile.Id, out var leaf)) return null;
        var near = new List<(int Venue, float X, float Z)>();
        foreach (var key in leaf.Neighbours().Prepend(leaf))
        {
            if (!_byLeaf.TryGetValue(key, out var cell)) continue;
            foreach (int i in cell)
            {
                if (Loot.ShopTables.TypeOfOsm(_rows[i].Tag) == Loot.ShopType.None) continue;
                var (x, _, z) = Core.GlobalPos.FromEcef(_rows[i].Geo.ToEcef()).InTile(tile.Id);
                if (x < -Venues.Reach || x > ChunkFormat.TileSizeM + Venues.Reach || z < -Venues.Reach || z > ChunkFormat.TileSizeM + Venues.Reach) continue;
                near.Add((i, (float)x, (float)z));
            }
        }
        Loot.ShopType[]? shops = null;
        foreach (var (i, b) in Venues.Within(tile, near, new List<(int, int)>()))
        {
            shops ??= new Loot.ShopType[tile.Buildings.Count];
            if (shops[b] == Loot.ShopType.None) shops[b] = Loot.ShopTables.TypeOfOsm(_rows[i].Tag);
        }
        return shops;
    }
}
