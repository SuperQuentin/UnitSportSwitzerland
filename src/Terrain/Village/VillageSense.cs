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
/// The village dressing's view of a tile (#2267, Street life S10): settlement by the tile's own buildings, region by its canton
/// (<c>VillageBuilder.CantonOf</c>, the embedded country map). A stand-in for S1's settlement class (#2252, PR #2260, not merged): <see cref="Of"/> is the one call
/// to swap for <c>SettlementMap.For(tile).At(x, z)</c> when it lands. Pure and thread-safe: the chunk build's workers call it.
/// </summary>
public static class VillageSense
{
    /// <summary>Buildings are counted in cells this wide (m), and summed over a window this many cells out each way.</summary>
    public const float CellM = 50f;
    public const int Reach = 6;   // ±300 m

    /// <summary>
    /// A place is a town from this many buildings within ±300 m, or from <see cref="TownBlocks"/> of them that are blocks of
    /// flats, shops, offices or works; a village from <see cref="VillageAt"/>; else open country.
    /// </summary>
    public const int TownAt = 420, TownBlocks = 70, VillageAt = 10;

    /// <summary>A tile's buildings counted on a 50 m lattice (all, and the town kinds), for <see cref="Of"/>.</summary>
    public sealed class Counts
    {
        private const int N = (int)(ChunkFormat.TileSizeM / CellM);   // 20
        private readonly int[] _all = new int[(N + 1) * (N + 1)], _town = new int[(N + 1) * (N + 1)];

        public Counts(BuildingTile tile, IReadOnlyList<Vector2> centres)
        {
            var all = new int[N * N];
            var town = new int[N * N];
            for (int i = 0; i < tile.Buildings.Count; i++)
            {
                var b = tile.Buildings[i];
                if (b.Kind is BuildingKind.Annex or BuildingKind.Garage) continue;   // a shed is no house
                int cx = Math.Clamp((int)(centres[i].X / CellM), 0, N - 1), cz = Math.Clamp((int)(centres[i].Y / CellM), 0, N - 1);
                all[cz * N + cx]++;
                if (b.Kind is BuildingKind.Apartment or BuildingKind.Commercial or BuildingKind.Industrial) town[cz * N + cx]++;
            }
            // summed-area tables
            for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int k = (z + 1) * (N + 1) + x + 1;
                    _all[k] = all[z * N + x] + _all[k - 1] + _all[k - (N + 1)] - _all[k - N - 2];
                    _town[k] = town[z * N + x] + _town[k - 1] + _town[k - (N + 1)] - _town[k - N - 2];
                }
        }

        /// <summary>Buildings (all, town kinds) within ±<see cref="Reach"/> cells of the cell holding tile-local (x, z).</summary>
        public (int All, int Town) Around(Vector2 at)
        {
            int cx = Math.Clamp((int)(at.X / CellM), 0, N - 1), cz = Math.Clamp((int)(at.Y / CellM), 0, N - 1);
            int x0 = Math.Max(0, cx - Reach), x1 = Math.Min(N - 1, cx + Reach), z0 = Math.Max(0, cz - Reach), z1 = Math.Min(N - 1, cz + Reach);
            int Sum(int[] s) => s[(z1 + 1) * (N + 1) + x1 + 1] - s[z0 * (N + 1) + x1 + 1] - s[(z1 + 1) * (N + 1) + x0] + s[z0 * (N + 1) + x0];
            // a window cut by the tile's edge counts what it holds, scaled to a whole one: the edge is no field
            float share = (float)((x1 - x0 + 1) * (z1 - z0 + 1)) / ((2 * Reach + 1) * (2 * Reach + 1));
            return ((int)(Sum(_all) / share), (int)(Sum(_town) / share));
        }
    }

    /// <summary>The settlement at tile-local (x, z): the stand-in for S1's class (see the type's summary).</summary>
    public static Settlement Of(Counts counts, Vector2 at)
    {
        var (all, town) = counts.Around(at);
        if (all >= TownAt || town >= TownBlocks) return Settlement.Town;
        return all >= VillageAt ? Settlement.Village : Settlement.Open;
    }

    /// <summary>
    /// The dressing's region: Valais by its canton; the Jura by JU and NE, and by the Jura's own side of VD, BE, SO, BL and AG
    /// (north-west of a line from Vallorbe to Aarau, above 650 m: the Plateau's towns at its foot stay Plateau); else the Plateau.
    /// Outside the Jura, a mountain village where the buildings are chalets or Ticino stone houses (#2283).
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
        return region != DressRegion.Jura && !RegionalLooks.MountainOff && canton != null && RegionalLooks.MountainVillage(canton, groundM) != RegionalLook.None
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
