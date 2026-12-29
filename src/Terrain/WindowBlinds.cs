using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Which buildings' windows have external blinds (#3253, street life S45): stores à lamelles and roller shutters, on nearly
/// every Swiss block and house built since 1930. The building shader draws them window by window, from the house's own
/// number: one colour and kind a house, each blind at its own height, most up by day, more down at night and on a wall in
/// strong sun. This decides only whether a building has them and from which storey; the choice rides on the wall's dress
/// channel (<see cref="TownBlocks.DressFrame"/>). A house the shader gives shutters has none (its own per-house choice).
/// </summary>
public static class WindowBlinds
{
    /// <summary>The first year built with blinds: the interwar blocks onward.</summary>
    public const int SinceYear = 1930;

    /// <summary>From which storey a building's windows have blinds.</summary>
    public enum From : byte
    {
        None = 0,
        /// <summary>Every storey's windows.</summary>
        Ground = 1,
        /// <summary>From the first storey up: a town centre's ground floor is its shops.</summary>
        FirstStorey = 2,
    }

    /// <summary><c>--no-blinds</c>: no blinds and no awnings, for before/after shots and the frame-time measure; read on first
    /// use (the unit tests have no Godot arguments, and set it).</summary>
#if GODOT
    public static bool Off { get => _off ??= Core.CmdArgs.Has("--no-blinds"); set => _off = value; }
#else
    public static bool Off { get => _off ?? false; set => _off = value; }
#endif
    private static bool? _off;

    /// <summary>
    /// A building's blinds from its GWR year and kind, where it stands and whether it is a housing-estate block. Houses, flats
    /// and buildings of unknown use since <see cref="SinceYear"/>, and every estate block (from its first storey: its ground
    /// floor is entrances and pilotis); none on commercial buildings (shops, offices with ribbon windows, hotels), public
    /// buildings, works, farms, garages, or a building of no known year (an old town's, mostly shuttered). In a town centre
    /// or an old town a block's ground floor has none: its shops.
    /// </summary>
    public static From Of(int year, BuildingKind kind, SettlementClass place, bool estate)
    {
        if (Off) return From.None;
        if (estate) return From.FirstStorey;
        if (year < SinceYear) return From.None;   // 0: unknown
        if (kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Other)) return From.None;
        return kind != BuildingKind.House && place is SettlementClass.CityCentre or SettlementClass.OldTown ? From.FirstStorey : From.Ground;
    }
}
