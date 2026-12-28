using System.Collections.Concurrent;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The flat world's settlement maps (#2697 part 2), read from a built LV95 chunk directory (<c>--settlement-tiles</c>) as the
/// flat game reads them: a tile's buildings, the town-block rule over them with the tile's entrances
/// (<see cref="TownBlockRule.Apply"/>, barns on, the game's default), then <see cref="SettlementMap.For"/>. The leaf build
/// samples a leaf's <see cref="LeafSettlement"/> section from them, so a building on earth reads the class it has on flat.
/// One map per tile, computed once and shared by the frames' threads; no tile there: open country. With the register's
/// dwellings (<see cref="PlaceSize"/>, #3141) the maps are given the size of the place: a small place's city cells are a
/// village's (<see cref="SettlementMap.OfPlaceSize"/>), on the leaves only; the flat game computes its own map.
/// </summary>
public sealed class FlatSettlement
{
    private readonly string _dir;
    private readonly PlaceSize? _size;
    private readonly int _townFrom;
    private readonly ConcurrentDictionary<TileId, Lazy<SettlementMap?>> _maps = new();
    private long _cityCells, _villageCells;

    public FlatSettlement(string dir, PlaceSize? size = null, int townFrom = Settlement.TownFromDwellings)
    {
        _dir = dir;
        _size = size;
        _townFrom = townFrom;
    }

    /// <summary>The city cells of the maps read so far, and those of them a small place made a village's (#3141).</summary>
    public (long City, long Village) PlaceSizeCells => (Interlocked.Read(ref _cityCells), Interlocked.Read(ref _villageCells));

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
        var map = SettlementMap.For(tile, id);
        if (_size == null) return map;
        var h = map.Histogram();
        Interlocked.Add(ref _cityCells, h[(int)SettlementClass.CityCentre] + h[(int)SettlementClass.CityResidential]);
        map = map.OfPlaceSize(tile, (r, c) => _size.AtCell(id, r, c), out int changed, _townFrom);
        Interlocked.Add(ref _villageCells, changed);
        return map;
    }
}
