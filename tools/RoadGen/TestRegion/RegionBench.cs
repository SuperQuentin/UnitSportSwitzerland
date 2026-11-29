namespace UnitSport.Tools.RoadGen.TestRegion;

using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Export;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>
/// RoadGen's builds timed the same way natively and in WebAssembly (#2061), two ways:
/// <list type="bullet">
/// <item><see cref="Run"/>: the test region through files (<see cref="SignalTestRegion.Run"/>), its JSON export
/// (<see cref="JsonWriter"/>), then one block rebuilt alone from the files: J1's tile with its one-tile halo
/// (<see cref="TileRewriter.Options.BlockSize"/> 1), a few times.</item>
/// <item><see cref="RunDesign"/>: a design document (#2069, e.g. <c>Design/examples/signal-test-region.json</c>) built in memory
/// (<see cref="DesignBuild.Run(RoadDesign, DesignBuildOptions?, Action{string}?)"/>), exported, then the design-api's own edits
/// (<see cref="DesignCommands.Edits"/>) each rebuilt from the build (<see cref="DesignBuild.Rebuild"/>), as the editor will.</item>
/// </list>
/// <c>RoadGen --region-bench DIR [--design FILE]</c> natively; <c>tools/RoadGenWasm</c> in a browser's Web Worker.
/// </summary>
public static class RegionBench
{
    /// <summary>J1's tile (the block rebuilt alone).</summary>
    public static readonly TileId BlockTile = new(2910, 1322);

    /// <param name="BuildS">The whole build (region or design).</param>
    /// <param name="BlockS">Each rebuild: one block from the files, or one edit of the design.</param>
    /// <param name="Edits">What each rebuild was ("block", or the edit's name and the blocks it ran).</param>
    public sealed record Result(int Code, double BuildS, double ExportS, double[] BlockS, string[] Edits, byte[] Json, byte[] States)
    {
        public string Sha256 => JsonWriter.Sha256(Json);

        public string Summary()
        {
            string blocks = string.Join(" / ", BlockS.Select(b => b.ToString("F2", CultureInfo.InvariantCulture)));
            string result = Code == 0 ? "ok" : "FAILED " + Code;
            return FormattableString.Invariant(
                $"[bench] RESULT: {result}; build {BuildS:F2} s, export {ExportS:F2} s, rebuilds {blocks} s; json {Json.Length / 1024.0:F0} KB sha256 {Sha256}");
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
        log(Inv($"[bench] region built through files in {region:F2} s"));

        clock.Restart();
        var r = JsonWriter.Region.Read(chunkDir);
        byte[] json = JsonWriter.Write(r);
        byte[] states = JsonWriter.SignalStates(r);
        double export = clock.Elapsed.TotalSeconds;
        log(Inv($"[bench] JSON exported in {export:F2} s ({json.Length / 1024.0:F0} KB)"));

        var options = SignalTestRegion.Compiled().FileOptions(tempDir, blockSize: 1);
        var times = new double[blocks];
        for (int i = 0; i < blocks; i++)
        {
            clock.Restart();
            TileRewriter.Run(chunkDir, [BlockTile], options, verbose ? log : _ => { });
            times[i] = clock.Elapsed.TotalSeconds;
            log(Inv($"[bench] one block ({BlockTile.E}_{BlockTile.N} + halo) rebuilt from the files in {times[i]:F2} s"));
        }
        var result = new Result(code, region, export, times, Enumerable.Repeat("block", blocks).ToArray(), json, states);
        log(result.Summary());
        return result;
    }

    /// <summary>A design document (JSON text) built in memory, exported, and <paramref name="edits"/> of its edits rebuilt.</summary>
    public static Result RunDesign(string designJson, Action<string> log, int edits = 2, int blockSize = 6, bool verbose = false)
    {
        var clock = Stopwatch.StartNew();
        var design = DesignJson.Read(designJson);
        var options = new DesignBuildOptions(BlockSize: blockSize);
        var built = DesignBuild.Run(design, options, verbose ? log : null);
        double build = clock.Elapsed.TotalSeconds;
        log(Inv($"[bench] design '{design.Name}' built in memory in {build:F2} s ({built.Tiles.Count} road tiles, {built.Blocks.Count} blocks of {blockSize} km)"));

        clock.Restart();
        var compiled = built.Compiled;
        // its traffic endpoints as the file build writes them (#2085)
        var r = JsonWriter.Region.FromTiles(built.RoadTiles, compiled.OriginE, compiled.OriginN, compiled.Places.Places,
            SignalTestRegion.Endpoints(built));
        byte[] json = JsonWriter.Write(r);
        byte[] states = JsonWriter.SignalStates(r);
        double export = clock.Elapsed.TotalSeconds;
        log(Inv($"[bench] JSON exported in {export:F2} s ({json.Length / 1024.0:F0} KB)"));

        var all = DesignCommands.Edits(design);
        var times = new List<double>();
        var names = new List<string>();
        foreach (var (name, edited) in all.Take(edits))
        {
            clock.Restart();
            var next = built.Rebuild(edited, verbose ? log : null);
            double s = clock.Elapsed.TotalSeconds;
            times.Add(s);
            names.Add($"{name} ({next.Ran.Count} blocks)");
            log(Inv($"[bench] edit '{name}' rebuilt in {s:F2} s: {next.Ran.Count} of {built.Blocks.Count} blocks ran, {next.Changed.Count} tiles changed"));
        }
        var result = new Result(0, build, export, [.. times], [.. names], json, states);
        log(result.Summary());
        return result;
    }

    private static string Inv(FormattableString s) => FormattableString.Invariant(s);
}
