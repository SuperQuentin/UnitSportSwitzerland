namespace UnitSport.Tools.RoadGen.TestRegion;

using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Export;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// The test region's build timed the same way natively and in WebAssembly (#2061): the whole region (<see cref="SignalTestRegion.Run"/>),
/// its JSON export (<see cref="JsonWriter"/>), then one block rebuilt alone, as live editing would: the tile of a junction with its
/// one-tile halo read for context (<see cref="TileRewriter.Options.BlockSize"/> 1), a few times. <c>RoadGen --region-bench DIR</c>
/// natively; <c>tools/RoadGenWasm</c> in a browser's Web Worker.
/// </summary>
public static class RegionBench
{
    /// <summary>J1's tile (the block rebuilt alone).</summary>
    public static readonly TileId BlockTile = new(2910, 1322);

    public sealed record Result(int Code, double RegionS, double ExportS, double[] BlockS, byte[] Json, byte[] States)
    {
        public string Sha256 => JsonWriter.Sha256(Json);

        public string Summary()
        {
            string blocks = string.Join(" / ", BlockS.Select(b => b.ToString("F2", CultureInfo.InvariantCulture)));
            string result = Code == 0 ? "ok" : "FAILED " + Code;
            return FormattableString.Invariant(
                $"[bench] RESULT: {result}; region {RegionS:F2} s, export {ExportS:F2} s, one block {blocks} s; json {Json.Length / 1024.0:F0} KB sha256 {Sha256}");
        }
    }

    /// <param name="root">Where the region (<c>root/region</c>) and its raw input (<c>root/region_temp</c>) go.</param>
    /// <param name="blocks">How many times the one block is rebuilt.</param>
    /// <param name="verbose">The region's own log too (else only its RESULT line and the bench's).</param>
    public static Result Run(string root, Action<string> log, int blocks = 3, bool verbose = false)
    {
        string chunkDir = Path.Combine(root, "region"), tempDir = Path.Combine(root, "region_temp");
        Action<string> quiet = s => { if (verbose || s.Contains("RESULT", StringComparison.Ordinal)) log(s); };

        var clock = Stopwatch.StartNew();
        int code = SignalTestRegion.Run(chunkDir, tempDir, quiet);
        double region = clock.Elapsed.TotalSeconds;
        log(string.Create(CultureInfo.InvariantCulture, $"[bench] region built in {region:F2} s"));

        clock.Restart();
        var r = JsonWriter.Region.Read(chunkDir);
        byte[] json = JsonWriter.Write(r);
        byte[] states = JsonWriter.SignalStates(r);
        double export = clock.Elapsed.TotalSeconds;
        log(string.Create(CultureInfo.InvariantCulture, $"[bench] JSON exported in {export:F2} s ({json.Length / 1024.0:F0} KB)"));

        var times = new double[blocks];
        for (int i = 0; i < blocks; i++)
        {
            clock.Restart();
            TileRewriter.Run(chunkDir, [BlockTile], SignalTestRegion.RewriteOptions(tempDir, blockSize: 1), verbose ? log : _ => { });
            times[i] = clock.Elapsed.TotalSeconds;
            log(string.Create(CultureInfo.InvariantCulture, $"[bench] one block ({BlockTile.E}_{BlockTile.N} + halo) rebuilt in {times[i]:F2} s"));
        }
        var result = new Result(code, region, export, times, json, states);
        log(result.Summary());
        return result;
    }
}
