using System.Collections.Concurrent;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// The Engadin house (#2533, Street life S29 of #2250): Graubünden's Upper and Lower Engadin and Val Müstair build in
/// thick lime-rendered masonry, white or ochre, with sgraffito round the windows, at the corners and in a frieze; small
/// windows set deep in splayed openings; the house and its barn under one shallow roof, the big round-arched gate into the
/// barn's hall (the sulèr) beside the house door. Not log chalets: <see cref="RegionalLooks.MountainVillage"/> gave every
/// Graubünden village the chalet, so Guarda read as a ski resort's chalet hotels.
/// <list type="bullet">
/// <item><see cref="At"/>: the region, by the municipality nearest the tile (the country data's places: Scuol stands for
/// Guarda, Ardez and Ftan, Zernez for Susch and Lavin);</item>
/// <item><see cref="Of"/>: which buildings there wear <see cref="RegionalLook.Engadin"/> or, house and barn under one roof,
/// <see cref="RegionalLook.EngadinFarm"/> (S25's split: <see cref="VillageHouses.Split"/>).</item>
/// </list>
/// docs/notes/terrain/engadin-houses.md.
/// </summary>
public static class EngadinHouses
{
    /// <summary><c>--no-engadin</c>: S29 off, the Engadin as S3 and S25 left it (chalets, plastered blocks), for before/after shots.</summary>
    public static bool Off { get; set; } = System.Environment.GetCommandLineArgs().Contains("--no-engadin");

    /// <summary>
    /// The municipalities that build the Engadin house, as the country data names them: the Upper Engadin, the Lower
    /// Engadin and Val Müstair. Not Samnaun (Tyrolean timber), Bregaglia, Poschiavo or Brusio (Italian-speaking stone
    /// villages), nor the Albula's (Bergün builds in part this way, Davos not at all).
    /// </summary>
    public static readonly HashSet<string> Municipalities = new(StringComparer.OrdinalIgnoreCase)
    {
        "Sils im Engadin/Segl", "Sils/Segl", "Silvaplana", "St. Moritz", "Celerina/Schlarigna", "Pontresina", "Samedan", "Bever",
        "La Punt Chamues-ch", "Madulain", "Zuoz", "S-chanf", "Zernez", "Scuol", "Valsot", "Val Müstair",
    };

    /// <summary>A tile further than this from every place (in 1 km tile rings) is in no municipality's region.</summary>
    public const int Reach = 15;

    private static readonly ConcurrentDictionary<TileId, bool> Tiles = new();

    /// <summary>
    /// Whether a Graubünden tile is in the Engadin: the place nearest it (by tile rings, within <see cref="Reach"/>) is one of
    /// <see cref="Municipalities"/>. Cached per tile; false off the country data or outside Graubünden.
    /// </summary>
    public static bool At(TileId tile) => !Off && Tiles.GetOrAdd(tile, static t => Compute(Country.Value, t));

    /// <summary><see cref="At"/> against given country data (tests).</summary>
    public static bool Compute(Map.CountryData? country, TileId tile)
    {
        if (country?.CantonAt(tile)?.Code is not "GR") return false;
        int best = int.MaxValue;
        string? name = null;
        foreach (var t in country.Towns)
        {
            if (t.Kind != PlaceKind.Town || t.Canton != "GR") continue;
            int d = t.Tile.RingDistance(tile);
            if (d < best) (best, name) = (d, t.Name);
        }
        return name != null && best <= Reach && Municipalities.Contains(name);
    }

    private static readonly Lazy<Map.CountryData?> Country = new(() =>
    {
        try { return Map.CountryData.LoadEmbedded(); } catch { return null; }
    });

    /// <summary>Built before this year (or of no year): an Engadin house whatever its size, its barn too if it has one.</summary>
    public const int OldBefore = 1950;

    /// <summary>A newer house this low or lower (storeys) still follows the village's rules (Guarda's, Zuoz's): half of them do.</summary>
    public const int NewStoreys = 3;

    /// <summary>A house and barn under one roof covers at least this much in plan, square metres.</summary>
    public const float FarmArea = 140f;

    /// <summary>A house and barn under one roof is at least this long along its roof, metres.</summary>
    public const float FarmLength = 15f;

    /// <summary>
    /// A solid longer than this (metres) is a row of houses the survey merged (Guarda's terraces), not one house and barn:
    /// it takes the house look, with no barn split.
    /// </summary>
    public const float RowFrom = 32f;

    /// <summary>An old farm building this tall or taller (metres, ground to ridge) is a house and barn, not a shed.</summary>
    public const float FarmTallFrom = 10f;

    /// <summary>
    /// A building's look in the Engadin (<paramref name="place"/>: S1's class at it): a house and barn
    /// (<see cref="RegionalLook.EngadinFarm"/>), a house (<see cref="RegionalLook.Engadin"/>), or none (a big block, a hotel
    /// over five storeys, a flat roof, a farm building on its own: S11's barn). A city centre (St. Moritz's) has none.
    /// </summary>
    public static RegionalLook Of(SettlementClass place, Building b, bool pitched, float length, float width, uint seed)
    {
        if (!pitched || place == SettlementClass.CityCentre) return RegionalLook.None;
        int storeys = b.Floors;
        float tall = b.MaxY - b.MinY;
        bool old = b.YearBuilt == 0 || b.YearBuilt < OldBefore;
        // GWR files most of Guarda's and Ardez' old houses as farm buildings: house and barn are one building. An old one as
        // tall as a house is that; a low shed keeps S11's barn
        if (b.Kind == BuildingKind.Agricultural)
            return old && tall >= FarmTallFrom
                ? length >= 12f && length <= RowFrom ? RegionalLook.EngadinFarm : RegionalLook.Engadin : RegionalLook.None;
        if (b.Kind is not (BuildingKind.House or BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Other or BuildingKind.Civic))
            return RegionalLook.None;
        if (old)
        {
            // an old Engadin house has up to four storeys and its attic (GWR counts the attic: five), never a block; a row of
            // them is one solid in the survey (Guarda's terraces, 40 m and more), the house look without one barn's split
            if (storeys > 5 || storeys == 0 && tall >= 20f) return RegionalLook.None;
            bool farm = length <= RowFrom && length >= FarmLength && length * width >= FarmArea && length >= 1.15f * width;
            return farm ? RegionalLook.EngadinFarm : RegionalLook.Engadin;
        }
        // a newer house built to the village's rules, about half; blocks and hotels keep their render
        if (storeys > NewStoreys || storeys == 0 && tall >= 13f || length > 25f) return RegionalLook.None;
        return ((seed * 2246822519u) >> 8) / 16777216f < 0.5f ? RegionalLook.Engadin : RegionalLook.None;
    }

    /// <summary>The share of old Engadin houses with an oriel over the door (#2544; Guarda: about half its old houses).</summary>
    public const float OrielShare = 0.5f;

    /// <summary>
    /// Whether an Engadin house has an oriel (Erker) over its door (#2544): an old one (before <see cref="OldBefore"/>, or
    /// undated), by its seed, <see cref="OrielShare"/> of them. A newer house hangs its balconies there instead.
    /// </summary>
    public static bool HasOriel(RegionalLook look, int year, uint seed) =>
        look is RegionalLook.Engadin or RegionalLook.EngadinFarm && year < OldBefore
        && ((seed * 3266489917u) >> 8) / 16777216f < OrielShare;
}
