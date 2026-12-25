using System.Diagnostics;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// <c>--building-years --gwr data.sqlite --out CHUNKS [--tiles-file F]</c> (#2775): every built <c>.bldg</c> of the
/// manifest gets the register's years again (<see cref="BuildingYears"/>), the rest of each tile unchanged. For a rebuild
/// that needs only the years: re-extracting the buildings would drop the French ones merged into the border tiles.
/// Each tile is written to a temporary file and moved over the old one, so a stopped run leaves whole tiles, and a
/// rerun changes nothing more.
/// </summary>
public static class BuildingYearsStage
{
    public static int Run(string chunkDir, string gwrPath, string? tilesFile)
    {
        var manifestPath = Path.Combine(chunkDir, "manifest.json");
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"--building-years: no manifest.json in {chunkDir}"); return 2; }
        if (!File.Exists(gwrPath)) { Console.Error.WriteLine($"--building-years: no GWR at {gwrPath}"); return 2; }
        var sw = Stopwatch.StartNew();
        var tiles = TerrainManifest.FromJson(File.ReadAllText(manifestPath)).Tiles.Select(t => t.Id).ToList();
        if (tilesFile != null)
        {
            var wanted = TileId.ReadList(tilesFile).ToHashSet();
            tiles = tiles.Where(wanted.Contains).ToList();
        }

        // the register's years by EGID, read as the extractor reads them (only records with coordinates, as it joins)
        var years = new Dictionary<uint, ushort>();
        using (var conn = GeoPackageReader.Open(gwrPath))
        using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "select EGID, GBAUJ, GBAUP from building where GKODE is not null and GKODN is not null";
            using var r = cmd.ExecuteReader();
            while (r.Read())
                years[(uint)r.GetInt64(0)] = BuildingYears.Stored(r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2));
        }
        Console.WriteLine($"--building-years: {years.Count:N0} register records, {tiles.Count} tiles");

        int files = 0, buildings = 0, changed = 0, knownBefore = 0, knownAfter = 0, notInRegister = 0;
        foreach (var id in tiles)
        {
            string path = Path.Combine(chunkDir, BuildingFormat.FileName(id));
            if (!File.Exists(path)) continue;
            BuildingTile tile;
            using (var fs = File.OpenRead(path)) tile = BuildingCodec.Decode(fs);
            foreach (var b in tile.Buildings)
            {
                buildings++;
                if (b.Egid != 0 && b.YearBuilt != 0) knownBefore++;
                if (b.Egid != 0 && !years.ContainsKey(b.Egid)) notInRegister++;
            }
            bool marked = tile.RegisterYears;
            int n = BuildingYears.Apply(tile, egid => years.TryGetValue(egid, out var y) ? y : null);
            knownAfter += tile.Buildings.Count(b => b.Egid != 0 && b.YearBuilt != 0);
            files++;
            if (n == 0 && marked) continue;   // already the register's years, and marked so
            changed += n;
            string tmp = path + ".years";
            using (var fs = File.Create(tmp)) BuildingCodec.Encode(tile, fs);
            File.Move(tmp, path, overwrite: true);
        }
        Console.WriteLine($"--building-years: {files} tiles, {buildings:N0} buildings, {changed:N0} years changed; " +
            $"year known (Swiss) {knownBefore:N0} -> {knownAfter:N0}; EGIDs not in the register (kept) {notInRegister:N0}; {sw.Elapsed.TotalSeconds:F0} s");
        return 0;
    }
}
