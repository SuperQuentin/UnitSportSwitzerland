using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The tiles' addresses (#2462, <c>docs/notes/terrain/street-signs.md</c>): every entrance of the federal register of buildings
/// (GWR <c>entrance</c>: house number <c>DEINR</c>, street <c>STRNAME</c>, the entrance's point <c>DKODE</c>/<c>DKODN</c>) that
/// falls on a tile this run writes, as <see cref="AddressFormat"/> files keyed by the building's EGID. Generic over the
/// build's space (<see cref="IFeatureSpace{TTile}"/>): the register is an LV95 source, placed by the space like the
/// buildings are. Run on built tiles with <c>--addresses --gwr &lt;data.sqlite&gt; --out &lt;chunks&gt;</c>; seconds a
/// region. Reruns give the same bytes. Entrances without a number or a street (a barn, a garage block) are left out. Each
/// carries its building's year and class (#2724, the <c>building</c> table on EGID).
/// </summary>
public static class AddressStage
{
    /// <summary>One entrance, its building's year (<see cref="EntranceYear"/>) and class (GKLAS) from the <c>building</c> table.</summary>
    public sealed record Row(uint Egid, string Number, string Street, double E, double N,
        ushort Year = EntranceYear.Unknown, ushort Class = EntranceClass.Unknown);

    /// <summary>The LV95 build: the manifest's tiles under <paramref name="chunkDir"/>.</summary>
    public static int Run(string chunkDir, string gwrPath)
    {
        var manifestPath = Path.Combine(chunkDir, "manifest.json");
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"--addresses: no manifest.json in {chunkDir}"); return 2; }
        if (!File.Exists(gwrPath)) { Console.Error.WriteLine($"--addresses: {gwrPath} not found"); return 2; }
        var tiles = TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToList();
        var space = new Lv95FeatureSpace(tiles, new NoGround());
        return Write(space, gwrPath, t => Path.Combine(chunkDir, AddressFormat.FileName(t)), t => t);
    }

    /// <summary>Reads the register's entrances in the space's box and writes each owning tile's file.</summary>
    public static int Write<TTile>(IFeatureSpace<TTile> space, string gwrPath, Func<TTile, string> pathOf, Func<TTile, TileId> idOf)
        where TTile : notnull
    {
        var clock = Stopwatch.StartNew();
        var (minE, minN, maxE, maxN) = space.SourceBox(Lv95Source.Instance);
        var rows = Read(gwrPath, minE, minN, maxE, maxN);
        var byTile = new Dictionary<TTile, List<(Row Row, float X, float Z)>>();
        foreach (var r in rows)
        {
            var (x, y, _) = space.FromSource(Lv95Source.Instance, r.E, r.N, 0);
            if (!space.TryOwner(x, y, out var tile)) continue;
            var (lx, _, lz) = space.ToLocal(tile, x, y, 0);
            if (!byTile.TryGetValue(tile, out var list)) byTile[tile] = list = new();
            list.Add((r, lx, lz));
        }
        int files = 0, entrances = 0;
        foreach (var (tile, list) in byTile)
        {
            var built = Build(idOf(tile), list.Select(l => (l.Row.Egid, l.Row.Number, l.Row.Street, l.X, l.Z, l.Row.Year, l.Row.Class)));
            AddressFormat.Write(pathOf(tile), built);
            files++;
            entrances += built.Entrances.Length;
        }
        Console.WriteLine($"[addresses] {rows.Count:N0} entrances read, {entrances:N0} written to {files:N0} tiles ({clock.Elapsed.TotalSeconds:F0} s)");
        return 0;
    }

    /// <summary>One tile's file: street names once each (ordinal order), entrances by EGID then number.</summary>
    public static AddressTile Build(TileId id, IEnumerable<(uint Egid, string Number, string Street, float X, float Z)> entrances) =>
        Build(id, entrances.Select(e => (e.Egid, e.Number, e.Street, e.X, e.Z, EntranceYear.Unknown, EntranceClass.Unknown)));

    /// <summary>One tile's file with each entrance's building year and class (#2724).</summary>
    public static AddressTile Build(TileId id,
        IEnumerable<(uint Egid, string Number, string Street, float X, float Z, ushort Year, ushort Class)> entrances)
    {
        var list = entrances.ToList();
        var streets = list.Select(e => e.Street).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var index = streets.Select((s, i) => (s, i)).ToDictionary(p => p.s, p => (ushort)p.i, StringComparer.Ordinal);
        var rows = list
            .OrderBy(e => e.Egid).ThenBy(e => e.Number, StringComparer.Ordinal).ThenBy(e => e.Street, StringComparer.Ordinal)
            .Select(e => new Entrance(e.Egid, index[e.Street], e.Number, e.X, e.Z, e.Year, e.Class)).ToArray();
        return new AddressTile { Id = id, Streets = streets, Entrances = rows };
    }

    internal static List<Row> Read(string gwrPath, double minE, double minN, double maxE, double maxN)
    {
        using var conn = GeoPackageReader.Open(gwrPath);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            select e.EGID, e.DEINR, e.STRNAME, e.DKODE, e.DKODN, b.GBAUJ, b.GBAUP, b.GKLAS
            from entrance e left join building b on b.EGID = e.EGID
            where e.DKODE between $e0 and $e1 and e.DKODN between $n0 and $n1
              and e.DEINR is not null and e.DEINR <> '' and e.STRNAME is not null and e.STRNAME <> ''
            """;
        cmd.Parameters.AddWithValue("$e0", minE);
        cmd.Parameters.AddWithValue("$e1", maxE);
        cmd.Parameters.AddWithValue("$n0", minN);
        cmd.Parameters.AddWithValue("$n1", maxN);
        var rows = new List<Row>();
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var street = r.GetString(2).Trim();
            if (!names.TryGetValue(street, out var shared)) names[street] = shared = street;
            int? Int(int i) => r.IsDBNull(i) ? null : Convert.ToInt32(r.GetValue(i), CultureInfo.InvariantCulture);
            var gklas = Int(7);
            rows.Add(new Row((uint)r.GetInt64(0), Convert.ToString(r.GetValue(1), CultureInfo.InvariantCulture)!.Trim(), shared,
                r.GetDouble(3), r.GetDouble(4), EntranceYear.Of(Int(5), Int(6)),
                gklas is > 0 and < 65536 ? (ushort)gklas.Value : EntranceClass.Unknown));
        }
        return rows;
    }

    private sealed class NoGround : IGround
    {
        public double? Sample(double x, double y) => null;
    }
}
