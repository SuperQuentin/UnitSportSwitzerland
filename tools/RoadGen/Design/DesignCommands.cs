namespace UnitSport.Tools.RoadGen.Design;

using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Tools.RoadGen.TestRegion;

/// <summary>
/// The design commands (#2069): <c>--design FILE --out DIR</c> builds a design's chunk directory (the file build, as the test region
/// is built), <c>--design-check</c> checks the in-memory build against it and partial rebuilds against full ones, with timings,
/// <c>--design-dump FILE</c> writes the test region's design (the example). docs/notes/tools/roadgen-design-model.md.
/// </summary>
public static class DesignCommands
{
    /// <summary>Written into a <c>--design</c> output; a directory holding anything without it is never wiped.</summary>
    public const string MarkerFile = "roadgen_design.txt";

    /// <summary>The example design, the test region's: written by <c>--design-dump</c>, checked equal to it by the unit tests.</summary>
    public const string ExamplePath = "tools/RoadGen/Design/examples/signal-test-region.json";

    /// <summary>A design from a file, or the test region's for <c>test-region</c>.</summary>
    public static RoadDesign Load(string file) => file == "test-region" ? SignalTestRegion.Design() : DesignJson.ReadFile(file);

    /// <summary><c>--design FILE --out DIR [--temp DIR] [--block-size N]</c>: the design's chunk directory, built from files as the game's are.</summary>
    public static int Build(string file, string outDir, string? tempDir, int blockSize, bool newJunctions, bool writeJunctions, Action<string> log)
    {
        var clock = Stopwatch.StartNew();
        CompiledDesign compiled;
        try { compiled = DesignCompiler.Compile(Load(file)); }
        catch (DesignException e) { foreach (var error in e.Errors) log(error.ToString()); log($"[design] RESULT: FAILED {e.Errors.Count} errors"); return 2; }
        foreach (var w in compiled.Warnings) log(w.ToString());
        tempDir ??= RawRoads.DefaultTempDir(outDir);
        if (!WriteFiles(compiled, outDir, tempDir, log)) return 1;
        var stats = TileRewriter.Run(outDir, compiled.Region.RoadTiles, compiled.FileOptions(tempDir, newJunctions, writeJunctions, blockSize), log);
        log(stats.Network.Format(stats.TilesWritten));
        log(string.Create(CultureInfo.InvariantCulture,
            $"[design] {compiled.Design.Name}: {compiled.Design.Roads.Count} roads, {stats.TilesWritten} road tiles in {clock.Elapsed.TotalSeconds:F1} s; chunks {outDir}, raw input {tempDir}"));
        log("[design] RESULT: ok");
        return 0;
    }

    /// <summary>The design's inputs into a chunk directory and its temp (cleared first, only if a design command wrote them).</summary>
    private static bool WriteFiles(CompiledDesign compiled, string outDir, string tempDir, Action<string> log)
    {
        foreach (string dir in new[] { outDir, tempDir })
            if (!SignalTestRegion.Clear(dir, log, MarkerFile)) return false;
        compiled.WriteChunks(outDir);
        compiled.WriteSources(tempDir);
        foreach (string dir in new[] { outDir, tempDir })
        {
            File.WriteAllText(Path.Combine(dir, MarkerFile), $"RoadGen --design {compiled.Design.Name}: rebuilt from scratch on every run (#2069)\n");
            File.WriteAllText(Path.Combine(dir, ".gdignore"), "");
        }
        return true;
    }

    /// <summary><c>--design-dump FILE</c>: the test region's design as JSON.</summary>
    public static int Dump(string path, Action<string> log)
    {
        var design = SignalTestRegion.Design();
        File.WriteAllText(path, DesignJson.Write(design) + "\n");
        log($"[design] the test region's design: {design.Roads.Count} roads, {design.Signals.Count} signals, {design.Crossings.Count} crossings, "
            + $"{design.Buildings.Count} buildings -> {path}");
        return 0;
    }

    /// <summary>
    /// <c>--design-check [FILE|test-region] --out DIR [--block-sizes 6,2,1]</c>: (1) the JSON round trip builds the same bytes;
    /// (2) the in-memory build equals the file build tile for tile; (3) per block size, each of a few edits rebuilt partially equals a
    /// full build of the edited design; with the timings and how many blocks each rebuild ran.
    /// </summary>
    public static int Check(string file, string outDir, IReadOnlyList<int> blockSizes, Action<string> log)
    {
        var inv = CultureInfo.InvariantCulture;
        int bad = 0;
        void Quiet(string _) { }
        var design = Load(file);

        // (1) JSON round trip: the design read back from its JSON compiles to the same sources
        var again = DesignJson.Read(DesignJson.Write(design));
        var (c0, c1) = (DesignCompiler.Compile(design), DesignCompiler.Compile(again));
        int sourceDiff = DesignBuild.ChangedTiles(c0, c1).Count + (c0.Region.OsmOverlay == c1.Region.OsmOverlay ? 0 : 1)
            + (c0.Region.OsmNodes == c1.Region.OsmNodes ? 0 : 1) + (c0.Region.TramStops == c1.Region.TramStops ? 0 : 1);
        log(sourceDiff == 0 ? "[design-check] JSON round trip: the same sources" : $"[design-check] JSON round trip: FAILED, {sourceDiff} sources differ");
        if (sourceDiff != 0) bad++;

        // (2) the file build against the in-memory one
        string chunks = Path.Combine(outDir, "chunks"), temp = Path.Combine(outDir, "temp");
        if (!WriteFiles(c0, chunks, temp, log)) return 1;
        var clock = Stopwatch.StartNew();
        var fileStats = TileRewriter.Run(chunks, c0.Region.RoadTiles, c0.FileOptions(temp), Quiet);
        double fileSeconds = clock.Elapsed.TotalSeconds;
        var memory = DesignBuild.Run(c0, new DesignBuildOptions());
        int differ = 0, missing = 0;
        foreach (var id in c0.Region.RoadTiles)
        {
            string path = Path.Combine(chunks, RoadFormat.FileName(id));
            bool onDisk = File.Exists(path);
            if (!memory.Tiles.TryGetValue(id, out var built)) { if (onDisk) missing++; continue; }
            if (!onDisk) { missing++; continue; }
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(built.Bytes)) differ++;
        }
        string same = differ + missing == 0 ? "byte-identical" : $"FAILED, {differ} tiles differ, {missing} in one only";
        log(string.Create(inv, $"[design-check] file build {fileStats.TilesWritten} tiles in {fileSeconds:F2} s, in memory {memory.Tiles.Count} in {memory.Elapsed.TotalSeconds:F2} s: {same}"));
        if (differ + missing != 0) bad++;

        // (3) partial rebuilds
        var edits = Edits(design);
        foreach (int size in blockSizes)
        {
            var options = new DesignBuildOptions(BlockSize: size);
            var full = DesignBuild.Run(c0, options);
            int againstSix = size == 6 ? 0 : DesignBuild.Differences(full.Tiles, memory.Tiles).Count;
            string vsSix = size == 6 ? "" : $"; {againstSix} tiles differ from the 6 km build";
            log(string.Create(inv, $"[design-check] block size {size} km: full build {full.Blocks.Count} blocks, {full.Tiles.Count} tiles in {full.Elapsed.TotalSeconds:F2} s, reads per block {full.Blocks.Values.Average(b => b.Reads.Count):F1} tiles (max {full.Blocks.Values.Max(b => b.Reads.Count)}){vsSix}"));
            foreach (var (name, edited) in edits)
            {
                var partial = full.Rebuild(edited);
                var whole = DesignBuild.Run(edited, options);
                var diffs = DesignBuild.Differences(partial.Tiles, whole.Tiles);
                string verdict = diffs.Count == 0 ? "equal" : $"FAILED, {diffs.Count} tiles differ ({string.Join(", ", diffs.Take(6).Select(d => $"{d.E}-{d.N}"))})";
                log(string.Create(inv, $"  {name,-34} {partial.Changed.Count,3} tiles changed, {partial.Ran.Count,3}/{whole.Blocks.Count} blocks rebuilt, partial {partial.Elapsed.TotalSeconds,6:F2} s, full {whole.Elapsed.TotalSeconds,6:F2} s: {verdict}"));
                if (diffs.Count > 0) bad++;
            }
        }
        log(bad == 0 ? "[design-check] RESULT: ok" : $"[design-check] RESULT: FAILED {bad}");
        return bad == 0 ? 0 : 2;
    }

    /// <summary>
    /// A few edits of a design, as an editor makes them, picked deterministically among the roads no signal, crossing or stop
    /// depends on: an end moved, a stretch's lanes changed, a road removed, a road added off a dead end, a building added, a signal removed.
    /// </summary>
    public static List<(string Name, RoadDesign Design)> Edits(RoadDesign design)
    {
        var edits = new List<(string, RoadDesign)>();
        RoadDesign Copy() => DesignJson.Read(DesignJson.Write(design));
        var nodes = design.Signals.SelectMany(s => s.Nodes ?? [s.At]).ToList();
        bool IsNode(DesignPoint p) => nodes.Any(n => DesignValidator.Dist(n, p) < 0.5);
        var ends = design.Roads.SelectMany(r => new[] { r.Points[0], r.Points[^1] }).ToList();
        int Degree(DesignPoint p) => ends.Count(e => DesignValidator.Dist(e, p) < 0.01) + design.Roads.Sum(r => r.Points.Skip(1).SkipLast(1).Count(q => DesignValidator.Dist(q, p) < 0.01));
        var free = design.Roads.Where(r => r.Kind == DesignRoadKind.Road && !design.Crossings.Any(c => c.Road == r.Id)
            && !IsNode(r.Points[0]) && !IsNode(r.Points[^1])).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (free.Count == 0) return edits;
        var mid = free[free.Count / 2];
        double width = design.Area.TilesE * 1000.0, height = design.Area.TilesN * 1000.0;

        // a dead end moved 3 m sideways (the road's last point)
        var deadEnd = free.FirstOrDefault(r => Degree(r.Points[^1]) == 1) ?? mid;
        {
            var d = Copy();
            var r = d.Roads.Single(x => x.Id == deadEnd.Id);
            var (a, b) = (r.Points[^2], r.Points[^1]);
            double len = DesignValidator.Dist(a, b);
            r.Points[^1] = new DesignPoint(b.E - (b.N - a.N) / len * 3, b.N + (b.E - a.E) / len * 3);
            if (r.Stretches is { } s) foreach (var row in s) row.To = Math.Min(row.To, DesignValidator.Length(r.Points));
            edits.Add(($"move {deadEnd.Id}'s end 3 m", d));
        }
        // its lanes: one stretch of 4 lanes
        {
            var d = Copy();
            var r = d.Roads.Single(x => x.Id == mid.Id);
            r.Stretches = [new DesignStretch { From = 0, To = DesignValidator.Length(r.Points), Lanes = 4 }];
            edits.Add(($"{mid.Id} 4 lanes", d));
        }
        // a sidewalk toggled
        {
            var d = Copy();
            var r = d.Roads.Single(x => x.Id == mid.Id);
            r.Sidewalk = r.Sidewalk is null ? "yes" : null;
            if (r.Stretches is { } s) foreach (var row in s) row.Sidewalk = null;
            edits.Add(($"{mid.Id} sidewalks toggled", d));
        }
        // removed
        {
            var d = Copy();
            d.Roads.RemoveAll(x => x.Id == mid.Id);
            edits.Add(($"remove {mid.Id}", d));
        }
        // a 120 m road off a dead end, straight on
        if (free.FirstOrDefault(r => Degree(r.Points[^1]) == 1 && r.Id != deadEnd.Id) is { } stub)
        {
            var d = Copy();
            var (a, b) = (stub.Points[^2], stub.Points[^1]);
            double len = DesignValidator.Dist(a, b);
            var to = new DesignPoint(Math.Clamp(b.E + (b.E - a.E) / len * 120, 1, width - 1), Math.Clamp(b.N + (b.N - a.N) / len * 120, 1, height - 1));
            if (DesignValidator.Dist(b, to) > 1)
            {
                d.Roads.Add(new DesignRoad { Id = "added-" + stub.Id, Points = [b, to], Class = "6m Strasse", Importance = "Verbindungsstrasse", Owner = "Gemeinde", Highway = "tertiary" });
                edits.Add(($"add a road off {stub.Id}", d));
            }
        }
        // a building 6 m off the middle of a road
        {
            var d = Copy();
            var (a, b) = (mid.Points[0], mid.Points[1]);
            double len = DesignValidator.Dist(a, b);
            double cx = (a.E + b.E) / 2 - (b.N - a.N) / len * 14, cn = (a.N + b.N) / 2 + (b.E - a.E) / len * 14;
            d.Buildings.Add(new DesignBuilding { Id = "added-house", Min = new(cx - 6, cn - 6), Max = new(cx + 6, cn + 6), Height = 12 });
            edits.Add(("add a building", d));
        }
        // the first signal removed
        if (design.Signals.Count > 0)
        {
            var d = Copy();
            string id = d.Signals[0].Id;
            d.Signals.RemoveAt(0);
            edits.Add(($"remove signal {id}", d));
        }
        return edits;
    }
}
