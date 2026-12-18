using Microsoft.Data.Sqlite;

namespace UnitSport.Tools.Preprocessor;

/// <summary>A building of the GWR register that exists (GSTAT 1004) with its LV95 position; period codes are the GBAUP codes 8011 (before 1919) .. 8023 (after 2015).</summary>
public readonly record struct NpcBuilding(int Egid, int Bfs, int Klas, int Bauj, int Baup, int Dwellings, double E, double N)
{
    public bool Residential => Klas is 1110 or 1121 or 1122 or 1130;
    public bool SingleFamily => Klas == 1110;
    public bool PeriodKnown => Bauj > 0 || Baup is >= 8011 and <= 8023;
    public bool Before1919 => Bauj > 0 ? Bauj < 1919 : Baup == 8011;
    /// <summary>The year when given, else the period (2001-2005 and later count: the earlier 1996-2000 band straddles the line).</summary>
    public bool Since2000 => Bauj > 0 ? Bauj >= 2000 : Baup >= 8020;
}

/// <summary>What <c>--npc-areas</c> reads of the GWR <c>data.sqlite</c> (read only): the buildings and each one's first entrance's locality.</summary>
public sealed class NpcGwr
{
    public NpcBuilding[] Buildings = Array.Empty<NpcBuilding>();
    public readonly Dictionary<int, (string Name, string Canton)> Municipalities = new();
    /// <summary>The postal locality (DPLZNAME) of the building's lowest entrance number; absent when it has none.</summary>
    public readonly Dictionary<int, string> Locality = new();
    public readonly HashSet<int> Region = new();
    public int Year;

    /// <summary>Every building of the country sorted by EGID (the assignment never depends on the box); <see cref="Region"/> is the municipalities with a building in the box (<c>E0,N0,E1,N1</c>), all of them without one.</summary>
    public static NpcGwr Read(string path, (double E0, double N0, double E1, double N1)? box)
    {
        var all = new List<NpcBuilding>();
        var names = new Dictionary<int, (string, string)>();
        var gwr = new NpcGwr();
        using var conn = GeoPackageReader.Open(path);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                select EGID, GGDENR, GGDENAME, GDEKT, GKODE, GKODN, GKLAS, GBAUJ, GBAUP, GANZWHG, GEXPDAT from building
                where GSTAT = 1004 and GKODE is not null and GKODN is not null and GGDENR is not null and EGID is not null
                """;
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                int bfs = r.GetInt32(1);
                double e = r.GetDouble(4), n = r.GetDouble(5);
                all.Add(new NpcBuilding(r.GetInt32(0), bfs, Int(r, 6), Int(r, 7), Int(r, 8), Int(r, 9), e, n));
                if (!names.ContainsKey(bfs)) names[bfs] = (r.IsDBNull(2) ? "" : r.GetString(2), r.IsDBNull(3) ? "" : r.GetString(3));
                if (box is { } b && e >= b.E0 && e <= b.E1 && n >= b.N0 && n <= b.N1) gwr.Region.Add(bfs);
                if (!r.IsDBNull(10) && r.GetString(10) is { Length: >= 4 } d && int.TryParse(d.AsSpan(0, 4), out int year)) gwr.Year = Math.Max(gwr.Year, year);
            }
        }
        gwr.Buildings = all.OrderBy(b => b.Egid).ToArray();
        if (box == null) gwr.Region.UnionWith(names.Keys);
        foreach (int bfs in gwr.Buildings.Select(b => b.Bfs).Distinct()) gwr.Municipalities[bfs] = names[bfs];
        var pool = new Dictionary<string, string>(StringComparer.Ordinal);
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "select EGID, DPLZNAME from entrance order by EGID, EDID, STRSP";
            using var r = cmd.ExecuteReader();
            int last = -1;
            while (r.Read())
            {
                int egid = r.GetInt32(0);
                if (egid == last) continue;
                last = egid;
                if (r.IsDBNull(1)) continue;
                string place = r.GetString(1);
                if (!pool.TryGetValue(place, out var shared)) pool[place] = shared = place;
                gwr.Locality[egid] = shared;
            }
        }
        return gwr;
    }

    private static int Int(SqliteDataReader r, int i) => r.IsDBNull(i) ? 0 : r.GetInt32(i);
}
