using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A leaf's addresses in the frame of its stand-in tile (#2707, <see cref="LeafStandIn"/>): its own section's
/// (<see cref="LeafAddresses"/>), or, for a leaf built before that section, the region's LV95 address files'
/// (<c>addr_E_N.adr</c>, <see cref="AddressFormat"/>), so no leaf needs a rebuild for them. Entrances are matched to buildings by EGID, which a leaf's buildings carry; those up to <see cref="MarginM"/>
/// past the leaf are kept too, since a street that leaves the leaf is named by the houses along it and a building stands
/// whole in the leaf its middle is in. Pure, any thread.
/// </summary>
public static class AddressesOnLeaf
{
    /// <summary>How far past the leaf entrances are read, as the leaf's own section holds them.</summary>
    public const double MarginM = LeafAddresses.MarginM;

    // no register entrance lies outside this box: another country's leaf asks for no file
    private const double MinE = 2_480_000, MaxE = 2_840_000, MinN = 1_070_000, MaxN = 1_300_000;

    /// <summary>A leaf's own addresses (anchor frame) as its stand-in tile's (a copy).</summary>
    public static AddressTile OfSection(CubeKey leaf, AddressTile section) => new()
    {
        Id = LeafStandIn.Id(leaf), Streets = section.Streets,
        Entrances = section.Entrances.Select(e => e with { X = e.X + (float)LeafStandIn.Offset, Z = e.Z + (float)LeafStandIn.Offset }).ToArray(),
    };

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
