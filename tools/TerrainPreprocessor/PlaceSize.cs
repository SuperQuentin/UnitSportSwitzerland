using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// How big the place round a point is (#3141): the register's dwellings (GANZWHG of its existing buildings, GSTAT 1004 or
/// none) within a radius, from the GWR the leaf build already reads (<c>--gwr</c>). <see cref="FlatSettlement"/> gives the
/// leaves' classes the size of the place with it (<see cref="SettlementMap.OfPlaceSize"/>), so a village's dense core is no
/// city's. Loaded once, about 3 million points on a 250 m grid of dwelling counts.
/// </summary>
public sealed class PlaceSize
{
    private const double CellM = 250;

    private readonly Dictionary<(int, int), List<(double E, double N, int Dwellings)>> _grid = new();

    /// <summary>The buildings read and the dwellings among them (the log).</summary>
    public int Buildings { get; private set; }
    public long Dwellings { get; private set; }

    public static PlaceSize Load(string gwrPath)
    {
        var size = new PlaceSize();
        using var conn = GeoPackageReader.Open(gwrPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select GKODE, GKODN, GANZWHG from building
            where GKODE is not null and GKODN is not null and GANZWHG > 0 and (GSTAT is null or GSTAT = 1004)
            """;
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            double e = r.GetDouble(0), n = r.GetDouble(1);
            int d = r.GetInt32(2);
            var key = ((int)Math.Floor(e / CellM), (int)Math.Floor(n / CellM));
            if (!size._grid.TryGetValue(key, out var list)) size._grid[key] = list = new();
            list.Add((e, n, d));
            size.Buildings++;
            size.Dwellings += d;
        }
        return size;
    }

    /// <summary>The register's dwellings within <paramref name="radius"/> m of LV95 (<paramref name="e"/>, <paramref name="n"/>).</summary>
    public int Within(double e, double n, double radius = Settlement.PlaceRadiusM)
    {
        int k = (int)Math.Ceiling(radius / CellM), ge = (int)Math.Floor(e / CellM), gn = (int)Math.Floor(n / CellM);
        double r2 = radius * radius;
        int sum = 0;
        for (int de = -k; de <= k; de++)
            for (int dn = -k; dn <= k; dn++)
                if (_grid.TryGetValue((ge + de, gn + dn), out var list))
                    foreach (var (pe, pn, d) in list)
                        if ((pe - e) * (pe - e) + (pn - n) * (pn - n) <= r2) sum += d;
        return sum;
    }

    /// <summary>The dwellings round the middle of cell (<paramref name="row"/>, <paramref name="col"/>) of tile <paramref name="id"/>'s settlement map.</summary>
    public int AtCell(TileId id, int row, int col) =>
        Within(id.MinE + (col + 0.5) * SettlementMap.CellM, id.MaxN - (row + 0.5) * SettlementMap.CellM);
}
