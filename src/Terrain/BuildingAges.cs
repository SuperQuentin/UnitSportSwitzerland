using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// When a building the register gives only a period (GBAUP, <see cref="BuildingTile.Periods"/>) counts as built then, for its
/// regional look (#2775). An exact year always wins, and a building of neither counts as old, as before. Most periods are
/// right (Gy's estate of the 1970s to 1990s stands on open field on the maps of 1938 and 1965), but some old houses carry the
/// years of a renovation (Saillon's core), so a late period makes a building newer only where nothing says otherwise: see
/// <see cref="YearOf"/>. A tile without periods answers 0 for every building. docs/notes/terrain/village-houses.md.
/// </summary>
public static class BuildingAges
{
    /// <summary>One dwelling from before 1919 this near keeps its neighbours' old looks (m): an old core, whatever its periods.</summary>
    public const float NeighbourM = 60f;

    /// <summary>
    /// The register's period of 1919-1945 (GBAUP 8012). Outside a town it keeps an old look (#3184): villages went on building
    /// in stone, timber and lime render until the war, so a house the register gives only this period is no newer one there.
    /// </summary>
    public const ushort Interwar = 8012;

    /// <summary>Whether a place is outside the town classes: a village's, a mountain village's, a hamlet's or open country.</summary>
    public static bool Rural(SettlementClass place) =>
        place is SettlementClass.Village or SettlementClass.MountainVillage or SettlementClass.Hamlet or SettlementClass.OpenCountry;

    /// <summary>A neighbour from this year on is modern.</summary>
    public const int ModernFrom = 1961;

    private const int OldBefore = VillageHouses.OldBefore;

    /// <summary>The middle year of each period, codes 8011 to 8023.</summary>
    private static readonly ushort[] Middle = [1900, 1932, 1953, 1966, 1976, 1983, 1988, 1993, 1998, 2003, 2008, 2013, 2020];

    /// <summary>The middle year of a GBAUP code, 0 for one that is none.</summary>
    public static ushort MiddleOf(int period) => period is >= 8011 and <= 8023 ? Middle[period - 8011] : (ushort)0;

    /// <summary>
    /// The communes where one period from 1961 on is half or more of what the register gives only a period (GWR of October
    /// 2026, 20 such buildings or more): the period and the box round the buildings that carry it (LV95). There it makes
    /// nothing newer.
    /// </summary>
    private static readonly (ushort Period, int E0, int N0, int E1, int N1)[] Filled =
    [
        (8019, 2712581, 1269959, 2713635, 1271163),   // Felben-Wellhausen (TG), 100 of 160
        (8019, 2704860, 1266284, 2707696, 1269447),   // Gachnang (TG), 114 of 195
        (8019, 2713658, 1264589, 2714432, 1265385),   // Stettfurt (TG), 49 of 89
        (8019, 2707079, 1271200, 2709236, 1272209),   // Warth-Weiningen (TG), 44 of 85
        (8019, 2732758, 1277255, 2733766, 1278418),   // Bottighofen (TG), 73 of 130
        (8023, 2537821, 1183451, 2540369, 1186283),   // Grandson (VD), 18 of 36
        (8023, 2571147, 1100051, 2574014, 1104243),   // Bovernier (VS), 275 of 539
        (8014, 2798325, 1169989, 2805837, 1184579),   // Zernez (GR), 210 of 223
        (8020, 2691459, 1248407, 2692188, 1249436),   // Schwerzenbach (ZH), 72 of 74
    ];

    /// <summary>Whether a period at a place is a commune's fill (<see cref="Filled"/>).</summary>
    public static bool IsFill(int period, double e, double n)
    {
        foreach (var f in Filled)
            if (f.Period == period && e >= f.E0 && e <= f.E1 && n >= f.N0 && n <= f.N1) return true;
        return false;
    }

    private readonly record struct Home(float X, float Z, int Year);

    /// <summary>A tile's buildings by index (tile frame, metres), and the footprint points (tile frame) of the cores joined in one solid.</summary>
    private sealed record Homes(Home[] All, (float X, float Z)[] Cores);

    private static readonly ConditionalWeakTable<BuildingTile, Homes> Cache = new();

    /// <summary>
    /// The year a building of no exact year, dressed in an old <paramref name="look"/>, counts as built in for its look, 0 to leave it old: its period's middle, unless
    /// <list type="bullet">
    /// <item>it has none, or one before 1919, or its commune's fill (<see cref="IsFill"/>);</item>
    /// <item>its period is 1919-1945 (<see cref="Interwar"/>) and it stands outside a town (<see cref="Rural"/>);</item>
    /// <item>it is a whole core joined in one solid (<see cref="VillageHouses.JoinedCorePlanes"/>): the period is one house's. In
    /// the Valais a house near one stays too: its old houses are that one solid here, with one house's age (Saillon's street);</item>
    /// <item>a dwelling from before 1919 stands within <see cref="NeighbourM"/>;</item>
    /// <item>its look is a farmhouse's or a chalet's, known by its form: unless the period is from
    /// <see cref="ModernFrom"/> on and most of its neighbours of known age are too (one alone stays).</item>
    /// </list>
    /// </summary>
    public static ushort YearOf(BuildingTile tile, int index, RegionalLook look, SettlementClass place)
    {
        bool valais = look is RegionalLook.ValaisStone or RegionalLook.ValaisTimber;
        bool byShape = look is RegionalLook.VaudFarm or RegionalLook.BerneseFarm or RegionalLook.EngadinFarm
            or RegionalLook.Chalet or RegionalLook.DarkChalet;
        var b = tile.Buildings[index];
        if (tile.Periods == null || b.YearBuilt != 0 || b.Egid == 0 || !tile.Periods.TryGetValue(b.Egid, out ushort period)) return 0;
        ushort year = MiddleOf(period);
        if (year < OldBefore || byShape && year < ModernFrom || period == Interwar && Rural(place)) return 0;
        var (e, n, _, _, _) = BuildingPlace.Of(tile, index);
        if (IsFill(period, e, n) || valais && Joined(b, period)) return 0;
        int known = 0, modern = 0;
        var (homes, cores) = Cache.GetValue(tile, Compute);
        var (x, z, _) = SettlementMap.Footprint(b);
        if (valais)
            foreach (var c in cores)
                if (Near(c.X - x, c.Z - z)) return 0;
        for (int i = 0; i < homes.Length; i++)
        {
            var h = homes[i];
            if (i == index || h.Year == 0 || !Near(h.X - x, h.Z - z)) continue;
            if (h.Year < OldBefore) return 0;
            known++;
            if (h.Year >= ModernFrom) modern++;
        }
        return byShape && (known == 0 || modern * 2 <= known) ? (ushort)0 : year;
    }

    private static bool Near(float dx, float dz) => dx * dx + dz * dz <= NeighbourM * NeighbourM;

    /// <summary>
    /// Whether a solid is a core of old houses joined in one (<see cref="VillageHouses.Valais"/>'s rule), its period not
    /// <see cref="ModernFrom"/> or later: a row of new houses can have as many roof planes.
    /// </summary>
    private static bool Joined(Building b, int period) => b.YearBuilt == 0 && b.Floors <= 4 && MiddleOf(period) < ModernFrom
        && b.Triangles.Length >= 9 * VillageHouses.JoinedCorePlanes && VillageHouses.RoofPlanes(b) >= VillageHouses.JoinedCorePlanes;

    /// <summary>Each building's place and age, by index: 0 for one of no known age, a French one (year 1) or no dwelling.</summary>
    private static Homes Compute(BuildingTile tile)
    {
        var all = new Home[tile.Buildings.Count];
        var cores = new List<(float X, float Z)>();
        for (int i = 0; i < all.Length; i++)
        {
            var b = tile.Buildings[i];
            if (b.Kind is BuildingKind.Annex or BuildingKind.Garage or BuildingKind.Agricultural or BuildingKind.Industrial) continue;
            ushort period = b.Egid != 0 && tile.Periods?.TryGetValue(b.Egid, out ushort p) == true ? p : (ushort)0;
            int year = b.YearBuilt > 1 ? b.YearBuilt : b.YearBuilt == 0 ? MiddleOf(period) : 0;
            if (Joined(b, period))
                for (int k = 0; k + 2 < b.Triangles.Length; k += 3) cores.Add((b.Triangles[k], b.Triangles[k + 2]));
            if (year == 0) continue;
            var (x, z, _) = SettlementMap.Footprint(b);
            all[i] = new(x, z, year);
        }
        return new(all, cores.ToArray());
    }

    /// <summary>The same building, built in <paramref name="year"/>.</summary>
    public static Building Built(Building b, ushort year) => new()
    {
        Kind = b.Kind, Egid = b.Egid, YearBuilt = year, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles,
        FloorLift = b.FloorLift, Shaft = b.Shaft, Dwellings = b.Dwellings,
    };
}
