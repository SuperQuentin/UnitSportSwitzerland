using System.Collections.Concurrent;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The flat world's settlement maps (#2697 part 2), read from a built LV95 chunk directory (<c>--settlement-tiles</c>) as the
/// flat game reads them: a tile's buildings, the town-block rule over them with the tile's entrances
/// (<see cref="TownBlockRule.Apply"/>, barns on, the game's default), then <see cref="SettlementMap.For"/>. The leaf build
/// samples a leaf's <see cref="LeafSettlement"/> section from them, so a building on earth reads the class it has on flat.
/// One map per tile, computed once and shared by the frames' threads; no tile there: open country.
/// </summary>
public sealed class FlatSettlement
{
    private readonly string _dir;
    private readonly ConcurrentDictionary<TileId, Lazy<SettlementMap?>> _maps = new();

    public FlatSettlement(string dir) => _dir = dir;

    public SettlementMap? Map(TileId id) =>
        _maps.GetOrAdd(id, i => new Lazy<SettlementMap?>(() => Load(i), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private SettlementMap? Load(TileId id)
    {
        var path = Path.Combine(_dir, $"buildings_{id.E}_{id.N}.bldg");
        if (!File.Exists(path)) return null;
        BuildingTile tile;
        using (var s = File.OpenRead(path)) tile = BuildingCodec.Decode(s);
        var addr = Path.Combine(_dir, AddressFormat.FileName(id));
        var entrances = File.Exists(addr) ? AddressFormat.Read(addr).Entrances : null;
        TownBlockRule.Apply(tile, entrances, barns: true);
        return SettlementMap.For(tile, id);
    }
}
