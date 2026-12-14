using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--rail-stations</c> (#2063 phase 5): the region's railway stations into <c>&lt;chunks&gt;_temp/rail_stations.tsv</c>, where
/// RoadGen's rewrite reads them (beside <c>osm_rail_nodes.tsv</c>) and plans each one's platforms (<c>Network/RailPlatforms</c>).
/// swissTLM3D's <c>tlm_oev_haltestelle</c> rows of <c>objektart</c> "Haltestelle Bahn", with their name and
/// <c>dienststellen_nummer</c> (the ATLAS/DiDok number). Tram and metro stops are "Haltestelle Bahn" too: only a stop within
/// <see cref="Reach"/> m of a heavy-rail row (<c>tlm_oev_eisenbahn</c> <c>verkehrsmittel</c> Bahn) is kept, the rest left to
/// #1057's tram stops. Columns <c>name number e n</c> (LV95), sorted by e then n, one header line. Re-runnable, seconds.
/// </summary>
public static class RailStationStage
{
    /// <summary>A stop this close to a heavy-rail track is a railway station (m).</summary>
    public const double Reach = 30;

    public const string FileName = "rail_stations.tsv";

    public static int Run(string outDir, string tlmPath)
    {
        if (!File.Exists(tlmPath)) { Console.Error.WriteLine($"swissTLM3D GeoPackage not found: {tlmPath}"); return 1; }
        var manifestPath = Path.Combine(outDir, "manifest.json");
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"--rail-stations needs a built region: no {manifestPath}"); return 2; }
        var tiles = TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToHashSet();
        return Run(tiles, tlmPath, outDir.TrimEnd('/', '\\') + "_temp");
    }

    /// <summary>The stations in the region's LV95 km cells into <paramref name="temp"/> (a cube region's or an LV95 build's).</summary>
    public static int Run(HashSet<TileId> tiles, string tlmPath, string temp)
    {
        if (!File.Exists(tlmPath)) { Console.Error.WriteLine($"swissTLM3D GeoPackage not found: {tlmPath}"); return 1; }
        if (tiles.Count == 0) return 0;
        double minE = tiles.Min(t => t.MinE), maxE = tiles.Max(t => t.MinE) + ChunkFormat.TileSizeM;
        double minN = tiles.Min(t => t.MaxN) - ChunkFormat.TileSizeM, maxN = tiles.Max(t => t.MaxN);
        using var conn = GeoPackageReader.Open(tlmPath);

        // heavy-rail tracks, as segments
        var heavy = new List<(double E0, double N0, double E1, double N1)>();
        using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_oev_eisenbahn", new[] { "verkehrsmittel", "ausser_betrieb" }, minE - Reach, minN - Reach, maxE + Reach, maxN + Reach))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                if (r.IsDBNull(0) || r.GetString(0) != "Bahn") continue;
                if (!r.IsDBNull(1) && r.GetString(1) is "Wahr" or "true" or "1") continue;
                foreach (var line in GeoPackageReader.ParseLines((byte[])r[2]))
                    for (int i = 0; i + 1 < line.Count; i++) heavy.Add((line.E[i], line.N[i], line.E[i + 1], line.N[i + 1]));
            }
        // the region's railway stops
        var stops = new List<Stop>();
        using (var cmd = GeoPackageReader.BboxQuery(conn, "tlm_oev_haltestelle", new[] { "objektart", "name", "dienststellen_nummer" }, minE, minN, maxE, maxN))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
            {
                string kind = r.IsDBNull(0) ? "" : r.GetString(0);
                string name = r.IsDBNull(1) ? "Station" : r.GetString(1);
                long number = r.IsDBNull(2) ? 0 : Convert.ToInt64(r.GetValue(2), CultureInfo.InvariantCulture);
                foreach (var (e, n, _) in GeoPackageReader.ParsePoints((byte[])r[3]))
                    if (tiles.Contains(TileId.FromLv95(e, n))) stops.Add(new Stop(name, kind, number, e, n));
            }
        var (stations, trams) = Keep(stops, heavy);
        int count = heavy.Count;
        var sb = new StringBuilder("name\tnumber\te\tn\n");
        foreach (var (name, _, number, e, n) in stations)
            sb.Append(CultureInfo.InvariantCulture, $"{name.Replace('\t', ' ')}\t{number}\t{e:F2}\t{n:F2}\n");
        Directory.CreateDirectory(temp);
        File.WriteAllText(Path.Combine(temp, FileName), sb.ToString());
        Console.WriteLine($"[rail-stations] {stations.Count} stations by {count:N0} heavy-rail segments ({trams} rail stops farther than {Reach} m left to the trams) -> {Path.Combine(temp, FileName)}");
        return 0;
    }

    /// <summary>A <c>tlm_oev_haltestelle</c> row: its name, <c>objektart</c>, number and point.</summary>
    public readonly record struct Stop(string Name, string Kind, long Number, double E, double N);

    /// <summary>
    /// The railway stations among <paramref name="stops"/>: "Haltestelle Bahn" rows within <see cref="Reach"/> of a heavy-rail
    /// segment, sorted by e then n; and how many rail stops were farther (trams and metros, left to #1057).
    /// </summary>
    public static (List<Stop> Stations, int Trams) Keep(IReadOnlyList<Stop> stops, IReadOnlyList<(double E0, double N0, double E1, double N1)> heavy)
    {
        const double cell = 100;
        var grid = new Dictionary<(long, long), List<int>>();
        for (int i = 0; i < heavy.Count; i++)
        {
            var s = heavy[i];
            for (long gx = (long)Math.Floor((Math.Min(s.E0, s.E1) - Reach) / cell); gx <= (long)Math.Floor((Math.Max(s.E0, s.E1) + Reach) / cell); gx++)
                for (long gy = (long)Math.Floor((Math.Min(s.N0, s.N1) - Reach) / cell); gy <= (long)Math.Floor((Math.Max(s.N0, s.N1) + Reach) / cell); gy++)
                {
                    if (!grid.TryGetValue((gx, gy), out var l)) grid[(gx, gy)] = l = new();
                    l.Add(i);
                }
        }
        var kept = new List<Stop>();
        int trams = 0;
        foreach (var st in stops)
        {
            if (st.Kind != "Haltestelle Bahn") continue;
            bool rail = grid.TryGetValue(((long)Math.Floor(st.E / cell), (long)Math.Floor(st.N / cell)), out var near) && near.Any(i => Distance(st.E, st.N, heavy[i]) < Reach);
            if (rail) kept.Add(st);
            else trams++;
        }
        kept.Sort((a, b) => a.E != b.E ? a.E.CompareTo(b.E) : a.N.CompareTo(b.N));
        return (kept, trams);
    }

    private static double Distance(double e, double n, (double E0, double N0, double E1, double N1) s)
    {
        double dx = s.E1 - s.E0, dy = s.N1 - s.N0, l2 = dx * dx + dy * dy;
        double t = l2 < 1e-12 ? 0 : Math.Clamp(((e - s.E0) * dx + (n - s.N0) * dy) / l2, 0, 1);
        double ex = s.E0 + dx * t - e, ey = s.N0 + dy * t - n;
        return Math.Sqrt(ex * ex + ey * ey);
    }
}
