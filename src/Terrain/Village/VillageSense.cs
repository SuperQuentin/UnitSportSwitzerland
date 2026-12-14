using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Village;

/// <summary>What kind of place a point of a tile is in, for the village dressing (#2267).</summary>
public enum Settlement : byte
{
    /// <summary>Open country: a lone farm or a hamlet of a few buildings.</summary>
    Open,
    /// <summary>A village: houses and farms, a church, few blocks of flats.</summary>
    Village,
    /// <summary>A town or a city's quarter: no garden fences and woodpiles laid by this dressing.</summary>
    Town,
}

/// <summary>
/// Where in Switzerland, as far as the dressing's look goes. <see cref="Mountain"/> (#2283, S11): a mountain village, the
/// places <see cref="RegionalLooks.MountainVillage"/> dresses as chalets or Ticino stone houses (the valley floor below
/// keeps its canton's region).
/// </summary>
public enum DressRegion : byte { Plateau, Jura, Valais, Mountain }

/// <summary>
/// The village dressing's view of a tile (#2267, Street life S10): settlement from S1's settlement class (#2252,
/// <see cref="SettlementMap"/>, #2285), region by its canton (<c>VillageBuilder.CantonOf</c>, the embedded country map).
/// Pure and thread-safe: the chunk build's workers call it.
/// </summary>
public static class VillageSense
{
    /// <summary>The vote's window: this many 25 m cells either way (7 x 7 cells, 175 m).</summary>
    public const int Reach = 3;

    /// <summary>A place is a town from this many town cells in the window, and only when they are more than half its built cells.</summary>
    public const int TownCells = 4;

    /// <summary>A place is a village from this many village or town cells in the window; else open country.</summary>
    public const int VillageCells = 3;

    /// <summary>
    /// The settlement at tile-local (x, z), by a vote of S1's classes over the 175 m round it, so that a house at a village's
    /// edge or in a hole of the map does not flip from its neighbours (25 m cells are far finer than a village):
    /// <list type="bullet">
    /// <item>town cells are city residential and up: a town when they are at least <see cref="TownCells"/> and more than
    /// half the window's built cells (open country left out);</item>
    /// <item>village cells are villages, mountain villages and suburbs (a suburb's villas have the gardens, hedges and fences
    /// this dressing lays); hamlets count as built but neither;</item>
    /// <item>else a village from <see cref="VillageCells"/> village or town cells, else open country.</item>
    /// </list>
    /// </summary>
    public static Settlement Of(SettlementMap map, Vector2 at)
    {
        int r0 = (int)MathF.Floor(at.Y / SettlementMap.CellM), c0 = (int)MathF.Floor(at.X / SettlementMap.CellM);
        int town = 0, village = 0, built = 0;
        for (int r = Math.Max(0, r0 - Reach); r <= Math.Min(SettlementMap.Side - 1, r0 + Reach); r++)
            for (int c = Math.Max(0, c0 - Reach); c <= Math.Min(SettlementMap.Side - 1, c0 + Reach); c++)
            {
                var k = map.Cell(r, c);
                if (k == SettlementClass.OpenCountry) continue;
                built++;
                if (k >= SettlementClass.CityResidential) town++;
                else if (k >= SettlementClass.Village) village++;
            }
        if (town >= TownCells && 2 * town > built) return Settlement.Town;
        return village >= VillageCells || town >= VillageCells ? Settlement.Village : Settlement.Open;
    }

    /// <summary>
    /// The dressing's region: Valais by its canton; the Jura by JU and NE, and by the Jura's own side of VD, BE, SO, BL and AG
    /// (north-west of a line from Vallorbe to Aarau, above 650 m: the Plateau's towns at its foot stay Plateau); else the Plateau.
    /// Outside the Jura, a mountain village where the buildings are chalets or Ticino stone houses (#2283), asked of the
    /// buildings' own rule at the tile's ground with a village's settlement class (the tile is one region; in the chalet
    /// cantons that means from 1000 m, S1's mountain line).
    /// </summary>
    public static DressRegion RegionOf(string? canton, TileId id, float groundM)
    {
        var region = canton switch
        {
            "VS" => DressRegion.Valais,
            "JU" or "NE" => DressRegion.Jura,
            "VD" or "BE" or "SO" or "BL" or "AG" => JuraSide(id) && groundM > 650 ? DressRegion.Jura : DressRegion.Plateau,
            _ => DressRegion.Plateau,
        };
        // a mountain village (#2283): the buildings' chalet stand-in, so the two agree; the Jura's high valleys stay Jura
        return region != DressRegion.Jura && !RegionalLooks.MountainOff && canton != null && RegionalLooks.MountainVillage(canton, groundM, SettlementClass.Village) != RegionalLook.None
            ? DressRegion.Mountain : region;
    }

    // north-west of a line from Vallorbe to Aarau
    private static bool JuraSide(TileId id)
    {
        var (ce, cn) = id.Centre;
        double e = ce / 1000.0, n = cn / 1000.0;
        return n - 1150 > (e - 2500) * 0.75;
    }
}
