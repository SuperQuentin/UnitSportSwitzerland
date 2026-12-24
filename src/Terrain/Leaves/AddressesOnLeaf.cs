using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A leaf's addresses from the region's LV95 address files (#2707, <c>addr_E_N.adr</c>, <see cref="AddressFormat"/>), in the
/// frame of its stand-in tile (<see cref="LeafStandIn"/>): the leaves carry no addresses of their own, and need no rebuild
/// for these. Entrances are matched to buildings by EGID, which a leaf's buildings carry; those up to <see cref="MarginM"/>
/// past the leaf are kept too, since a street that leaves the leaf is named by the houses along it and a building stands
/// whole in the leaf its middle is in. Pure, any thread.
/// </summary>
public static class AddressesOnLeaf
{
    /// <summary>How far past the leaf entrances are read: a street sign reads 60 m along a street and 28 m aside (<c>StreetSignPlan</c>).</summary>
    public const double MarginM = 100;

    // no register entrance lies outside this box: another country's leaf asks for no file
    private const double MinE = 2_480_000, MaxE = 2_840_000, MinN = 1_070_000, MaxN = 1_300_000;

    /// <summary>The LV95 tiles whose files hold a leaf's entrances (its box and the margin), west to east, south to north; none off Switzerland.</summary>
    public static List<TileId> Tiles(SourceOnLeaf on)
    {
        var (minE, minN, maxE, maxN) = Reach(on);
        var tiles = new List<TileId>();
        if (!(maxE > MinE && minE < MaxE && maxN > MinN && minN < MaxN)) return tiles;
        var (first, last) = (TileId.FromLv95(minE, minN), TileId.FromLv95(maxE, maxN));
        for (int n = first.N; n <= last.N; n++)
            for (int e = first.E; e <= last.E; e++) tiles.Add(new TileId(e, n));
        return tiles;
    }

    /// <summary>The entrances of <paramref name="tiles"/> on the leaf or within the margin, as the stand-in tile's; null when there are none.</summary>
    public static AddressTile? Of(SourceOnLeaf on, IEnumerable<AddressTile> tiles)
    {
        var (minE, minN, maxE, maxN) = Reach(on);
        var streets = new List<string>();
        var index = new Dictionary<string, ushort>(StringComparer.Ordinal);
        var entrances = new List<Entrance>();
        foreach (var tile in tiles)
            foreach (var x in tile.Entrances)
            {
                double e = tile.Id.MinE + x.X, n = tile.Id.MaxN - x.Z;
                if (e < minE || e > maxE || n < minN || n > maxN) continue;
                string street = tile.StreetOf(x);
                if (!index.TryGetValue(street, out ushort s))
                {
                    index[street] = s = (ushort)streets.Count;
                    streets.Add(street);
                }
                var (lx, _, lz) = on.Local(e, n, 0);
                entrances.Add(x with { Street = s, X = (float)(lx + LeafStandIn.Offset), Z = (float)(lz + LeafStandIn.Offset) });
            }
        return entrances.Count == 0 ? null
            : new AddressTile { Id = LeafStandIn.Id(on.Leaf), Streets = streets.ToArray(), Entrances = entrances.ToArray() };
    }

    private static (double MinE, double MinN, double MaxE, double MaxN) Reach(SourceOnLeaf on)
    {
        var (minE, minN, maxE, maxN) = on.Box();
        return (minE - MarginM, minN - MarginM, maxE + MarginM, maxN + MarginM);
    }
}
