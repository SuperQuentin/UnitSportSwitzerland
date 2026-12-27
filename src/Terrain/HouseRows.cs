using UnitSport.Core;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// A tile's rows of houses drawn as one solid (#2711, S40; <c>docs/notes/terrain/house-rows.md</c>), for the building mesh:
/// <see cref="HouseRowRule.Rows"/> on the tile's register entrances. Cosmetic: only the facade's dress follows it, so it takes
/// the plain address load the street signs take, and a tile whose addresses are missing draws its solids whole.
/// <c>--no-houserows</c> turns it off (the "before" of #2711's shots).
/// </summary>
public static class HouseRows
{
    /// <summary><c>--no-houserows</c>; read on first use (the unit tests have no Godot arguments, and set it).</summary>
#if GODOT
    public static bool Off { get => _off ??= CmdArgs.Has("--no-houserows"); set => _off = value; }
#else
    public static bool Off { get => _off ?? false; set => _off = value; }
#endif
    private static bool? _off;

    /// <summary>Reads a probe's tile as <c>CachingChunkSource</c> gives it to every peer: its rows of houses kept on it (<see cref="BuildingTile.Houses"/>, #2715).</summary>
    public static void Read(BuildingTile tile, AddressTile? addresses) => tile.Houses = For(tile, addresses);

    /// <summary>Each solid's houses, in EGID order, or null; null for the whole tile when off or without addresses.</summary>
    public static HouseRowRule.House[]?[]? For(BuildingTile tile, AddressTile? addresses)
    {
        if (Off || addresses?.Entrances is not { Length: > 0 } entrances) return null;
        var rows = HouseRowRule.Rows(tile, entrances, estates: !TownBlocks.EstatesOff);
        foreach (var r in rows)
            if (r != null) return rows;
        return null;
    }
}
