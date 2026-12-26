using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The region's official street names (#2771) into <c>&lt;temp&gt;/street_names.tsv</c>, a row <c>uuid name</c> per named line of
/// swissTLM3D's <c>tlm_strassen_strasse</c> (its <c>strassenname</c>, the national street register's) whose class can carry a
/// name plate (<see cref="RoadFormat.CanCarryName"/>). RoadGen joins it to the written roads by the line's uuid. A town with two
/// official languages has both in one name, <c>Salzhausstrasse / Rue de la Gabelle</c> (Biel/Bienne). Run by
/// <c>--cube-sources</c>; seconds. The file is written even with no name in it: it says the names were looked up.
/// </summary>
public static class StreetNameStage
{
    public static int Run(HashSet<TileId> tiles, string tlmPath, string temp)
    {
        if (!File.Exists(tlmPath)) { Console.Error.WriteLine($"swissTLM3D GeoPackage not found: {tlmPath}"); return 1; }
        if (tiles.Count == 0) return 0;
        double minE = tiles.Min(t => t.MinE), maxE = tiles.Max(t => t.MinE) + ChunkFormat.TileSizeM;
        double minN = tiles.Min(t => t.MaxN) - ChunkFormat.TileSizeM, maxN = tiles.Max(t => t.MaxN);
        using var conn = GeoPackageReader.Open(tlmPath);
        var names = new SortedDictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_strassen_strasse", ["uuid", "objektart", "strassenname"], minE, minN, maxE, maxN))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.IsDBNull(1) || r.IsDBNull(2) || !RoadFormat.CanCarryName(RoadFormat.ParseClass(r.GetString(1)))) continue;
                string name = r.GetString(2).Replace('\t', ' ').Trim();
                if (name.Length > 0) names[r.GetString(0)] = name;
            }
        Directory.CreateDirectory(temp);
        var sb = new StringBuilder("# (c) swisstopo, swissTLM3D\nuuid\tname\n");
        foreach (var (uuid, name) in names) sb.Append(uuid).Append('\t').Append(name).Append('\n');
        string path = Path.Combine(temp, StreetNameFile.FileName);
        File.WriteAllText(path, sb.ToString());
        Console.WriteLine($"[street-names] {names.Count:N0} named streets, {names.Values.Distinct().Count():N0} names -> {path}");
        return 0;
    }
}
