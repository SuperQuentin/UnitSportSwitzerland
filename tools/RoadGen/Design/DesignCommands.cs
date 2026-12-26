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

    /// <summary>
    /// <c>--design-progress FILE</c> (#2760): the design built in memory and exported as the web page does it, watched: when each stage
    /// starts and the share told then, beside the share of the time it really took. Fails when the share goes back, a stage is
    /// missing or the watched build's export differs from an unwatched one's.
    /// </summary>
    public static int Progress(string file, Action<string> log)
    {
        var design = Load(file);
        var told = new List<(double Ms, BuildProgress.Stage Stage, double Share)>();
        var clock = Stopwatch.StartNew();
        byte[] watched;
        double end;
        using (BuildProgress.Watch((stage, share) => told.Add((clock.Elapsed.TotalMilliseconds, stage, share))))
        {
            watched = Export.JsonWriter.Write(Export.JsonWriter.Region.FromBuild(DesignBuild.Run(design)));
            end = clock.Elapsed.TotalMilliseconds;
        }
        double furthest = 0, off = 0;
        int back = 0;
        BuildProgress.Stage? at = null;
        foreach (var (ms, stage, share) in told)
        {
            if (share < furthest) back++;
            furthest = share;
            off = Math.Max(off, Math.Abs(share - ms / end));
            if (stage != at) log(string.Create(CultureInfo.InvariantCulture, $"  {ms,8:F0} ms  {ms / end,6:P0} of the time, told {share,6:P0}  {stage}"));
            at = stage;
        }
        double gap = told.Select(t => t.Ms).Append(end).Zip(told.Select(t => t.Ms).Prepend(0), (b, a) => b - a).Max();
        var missing = Enum.GetValues<BuildProgress.Stage>().Except(told.Select(t => t.Stage)).ToList();
        bool same = Export.JsonWriter.Write(Export.JsonWriter.Region.FromBuild(DesignBuild.Run(design))).AsSpan().SequenceEqual(watched);
        log(string.Create(CultureInfo.InvariantCulture,
            $"[progress] {design.Name}: {told.Count} marks in {end / 1000:F1} s, most {off:P0} off the time, longest silence {gap / end:P0}; {back} went back, missing {(missing.Count == 0 ? "none" : string.Join(", ", missing))}, export {(same ? "the same" : "DIFFERENT")} unwatched"));
        bool ok = back == 0 && same && !missing.Except([BuildProgress.Stage.Merge]).Any();
        log(ok ? "[progress] RESULT: ok" : "[progress] RESULT: FAILED");
        return ok ? 0 : 2;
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
    public static int Check(string file, string outDir, IReadOnlyList<int> blockSizes, Action<string> log, int sweep = 0, IReadOnlyList<DesignEdit.Scope>? scopes = null, bool rebuildsOnly = false,
        string? only = null, double? cellM = null)
    {
        var inv = CultureInfo.InvariantCulture;
        int bad = 0;
        void Quiet(string _) { }
        var design = Load(file);

        // (1) JSON round trip: the design read back from its JSON compiles to the same sources (and (2) skipped with --rebuilds-only)
        var again = DesignJson.Read(DesignJson.Write(design));
        var (c0, c1) = (DesignCompiler.Compile(design), DesignCompiler.Compile(again));
        int sourceDiff = DesignBuild.ChangedTiles(c0, c1).Count + (c0.Region.OsmOverlay == c1.Region.OsmOverlay ? 0 : 1)
            + (c0.Region.OsmNodes == c1.Region.OsmNodes ? 0 : 1) + (c0.Region.TramStops == c1.Region.TramStops ? 0 : 1);
        log(sourceDiff == 0 ? "[design-check] JSON round trip: the same sources" : $"[design-check] JSON round trip: FAILED, {sourceDiff} sources differ");
        if (sourceDiff != 0) bad++;

        // (2) the file build against the in-memory one
        DesignBuild? memory = null;
        if (!rebuildsOnly && (cellM ?? design.Area.CellM ?? 1000) >= 1000)   // (a design on cells has no file build to match)
        {
            string chunks = Path.Combine(outDir, "chunks"), temp = Path.Combine(outDir, "temp");
            if (!WriteFiles(c0, chunks, temp, log)) return 1;
            var clock = Stopwatch.StartNew();
            var fileStats = TileRewriter.Run(chunks, c0.Region.RoadTiles, c0.FileOptions(temp), Quiet);
            double fileSeconds = clock.Elapsed.TotalSeconds;
            memory = DesignBuild.Run(c0, new DesignBuildOptions());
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
        }

        // (3) rebuilds of an edit (#2077): each equal to a full build of the edited design, byte for byte, with the timings
        var edits = Edits(design);
        if (sweep > 0) edits.AddRange(Sweep(design, sweep));
        if (only is not null) edits = edits.Where(e => e.Name.Contains(only, StringComparison.Ordinal)).ToList();
        foreach (int size in blockSizes)
        {
            var options = new DesignBuildOptions(BlockSize: size, CellM: cellM);
            var full = DesignBuild.Run(c0, options);
            int againstSix = size == 6 || memory is null ? 0 : DesignBuild.Differences(full.Tiles, memory.Tiles).Count;
            string vsSix = size == 6 ? "" : $"; {againstSix} tiles differ from the 6 km build";
            log(string.Create(inv, $"[design-check] block size {size} km: full build {full.Blocks.Count} blocks, {full.Tiles.Count} tiles, {c0.Design.Roads.Count} roads in {full.Elapsed.TotalSeconds:F2} s{vsSix}"));
            // the full builds of the edited designs once, each scope's rebuilds against them
            var wholes = edits.Select(e => DesignBuild.Run(e.Design, options)).ToList();
            foreach (var sc in scopes ?? [DesignEdit.Scope.Default])
            {
                if (scopes is not null) log($"[design-check] scope {sc}");
                var partials = new List<double>();
                var previews = new List<double>();
                for (int k = 0; k < edits.Count; k++)
                {
                    var (name, edited) = edits[k];
                    var whole = wholes[k];
                    var preview = full.Preview(edited);
                    var partial = full.Rebuild(edited, scope: sc);
                    var diffs = DesignBuild.Differences(partial.Tiles, whole.Tiles);
                    string verdict = diffs.Count == 0 ? "equal" : $"FAILED, {diffs.Count} tiles differ ({string.Join(", ", diffs.Take(6).Select(d => $"{d.E}-{d.N}"))})";
                    string unit = partial.Grid is null ? "tiles" : "cells";
                    string what = partial.Part is null ? "built whole" : $"{partial.Edit!.Reach.Count,3} roads reached, {partial.Edit.Tiles.Count,2} {unit}, context {partial.Edit.Context.Count,3} roads";
                    string phases = string.Join(" ", partial.Phases.Select(p => string.Create(inv, $"{p.Name} {p.Ms:F0}")));
                    string pre = preview is null ? "no preview" : string.Create(inv, $"preview {preview.Elapsed.TotalMilliseconds,5:F0} ms ({preview.Roads} roads)");
                    log(string.Create(inv, $"  {name,-40} {what}: {pre}, rebuild {partial.Elapsed.TotalMilliseconds,6:F0} ms ({phases}), full {whole.Elapsed.TotalSeconds,6:F2} s: {verdict}"));
                    if (preview is not null) previews.Add(preview.Elapsed.TotalMilliseconds);
                    if (diffs.Count > 0) bad++;
                    foreach (var id in diffs.Take(2))
                        if (whole.Tiles.TryGetValue(id, out var w) && partial.Tiles.TryGetValue(id, out var p))
                        {
                            log($"    {id.E}-{id.N} full vs rebuild: {TileDiff.Describe(w.Tile, p.Tile)}");
                            if (partial.Grid is { } g && partial.Edit is { } e)
                                log("      cells replaced there: " + string.Join(" ", e.Tiles.Where(c => g.KmOf(c) == id).OrderBy(c => c.E).ThenBy(c => c.N).Select(c => $"{c.E},{c.N}"))
                                    + "; reached: " + string.Join(" ", e.Reach.Order(StringComparer.Ordinal).Take(200)));
                        }
                    partials.Add(partial.Elapsed.TotalMilliseconds);
                }
                if (partials.Count > 0)
                {
                    partials.Sort();
                    previews.Sort();
                    string pm = previews.Count == 0 ? "" : string.Create(inv, $"preview median {previews[previews.Count / 2]:F0} ms (max {previews[^1]:F0}), ");
                    log(string.Create(inv, $"[design-check] {partials.Count} edits: {pm}rebuild median {partials[partials.Count / 2]:F0} ms (max {partials[^1]:F0}), full median {wholes.Select(w => w.Elapsed.TotalMilliseconds).OrderBy(x => x).ElementAt(wholes.Count / 2):F0} ms"));
                }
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
        // a junction moved: the node where most roads meet among those no signal is on, every road end there 2 m north-east
        if (Junctions(design).Where(n => !IsNode(n.At)).OrderByDescending(n => n.Roads).ThenBy(n => n.At.E).ThenBy(n => n.At.N).FirstOrDefault() is { Roads: >= 3 } node)
            edits.Add(($"move the junction at {node.At.E:F0},{node.At.N:F0} 2 m", MoveNode(Copy(), node.At, 1.5, 1.5)));
        // a signal added on the first unlit junction
        if (Junctions(design).Where(n => !IsNode(n.At) && n.Roads >= 3).OrderBy(n => n.At.E).ThenBy(n => n.At.N).FirstOrDefault() is { Roads: >= 3 } unlit)
        {
            var d = Copy();
            d.Signals.Add(new DesignSignal { Id = "added-signal", At = unlit.At });
            edits.Add(($"add a signal at {unlit.At.E:F0},{unlit.At.N:F0}", d));
        }
        // explicit cross sections (#2113): a strip resized, a profile taken back to the rules', one given to a road of the rules
        if (design.Roads.FirstOrDefault(r => r.Profile is { Count: > 0 }) is { } shaped)
        {
            var d = Copy();
            var lane = d.Roads.Single(x => x.Id == shaped.Id).Profile!.First(s => s.Kind == "lane");
            lane.Width = Math.Min(lane.Width + 0.25, 4.5);
            edits.Add(($"{shaped.Id}'s first lane 0.25 m wider", d));
            d = Copy();
            d.Roads.Single(x => x.Id == shaped.Id).Profile = null;
            edits.Add(($"{shaped.Id} back to the rules' profile", d));
            if (mid.Profile is null && mid.Stretches is not { Count: > 0 } && mid.OneWay is null && !mid.Divided && !mid.Ring)
            {
                d = Copy();
                d.Roads.Single(x => x.Id == mid.Id).Profile =
                [
                    new() { Kind = "sidewalk", Width = 2 }, new() { Kind = "lane", Width = 3.5, Travel = "backward" },
                    new() { Kind = "median", Width = 2 }, new() { Kind = "lane", Width = 3.5, Travel = "forward" }, new() { Kind = "sidewalk", Width = 2 },
                ];
                d.Roads.Single(x => x.Id == mid.Id).Sidewalk = null;
                edits.Add(($"{mid.Id} given a profile with a median", d));
            }
        }
        return edits;
    }

    /// <summary>The design's nodes: every point where road ends meet, with how many roads end there.</summary>
    public static List<(DesignPoint At, int Roads)> Junctions(RoadDesign design)
    {
        var nodes = new List<(DesignPoint At, int Roads)>();
        foreach (var p in design.Roads.Where(r => r.Kind == DesignRoadKind.Road).SelectMany(r => new[] { r.Points[0], r.Points[^1] }))
        {
            int i = nodes.FindIndex(n => DesignValidator.Dist(n.At, p) < DesignValidator.NodeSnap);
            if (i < 0) nodes.Add((p, 1)); else nodes[i] = (nodes[i].At, nodes[i].Roads + 1);
        }
        return nodes;
    }

    /// <summary>Every road point, signal and node at <paramref name="at"/> moved by (de, dn); the stretches clipped to the new lengths.</summary>
    private static RoadDesign MoveNode(RoadDesign d, DesignPoint at, double de, double dn)
    {
        DesignPoint Moved(DesignPoint p) => DesignValidator.Dist(p, at) < DesignValidator.NodeSnap ? new DesignPoint(p.E + de, p.N + dn) : p;
        foreach (var r in d.Roads)
        {
            bool moved = false;
            for (int i = 0; i < r.Points.Count; i++)
            {
                var p = Moved(r.Points[i]);
                moved |= p != r.Points[i];
                r.Points[i] = p;
            }
            // only the roads it moved (#2150: clipping every road's stretches to its length changed many by a float, as no editor does)
            if (moved && r.Stretches is { } s) foreach (var row in s) row.To = Math.Min(row.To, DesignValidator.Length(r.Points));
        }
        foreach (var s in d.Signals)
        {
            s.At = Moved(s.At);
            if (s.Nodes is { } n) for (int i = 0; i < n.Count; i++) n[i] = Moved(n[i]);
        }
        return d;
    }

    /// <summary>
    /// <paramref name="count"/> more edits spread over the design (#2077), deterministic: every k-th road in id order in turn gets
    /// its lanes changed, its sidewalks toggled, removed (with its crossings and the signals it held), or its first node moved.
    /// </summary>
    public static List<(string Name, RoadDesign Design)> Sweep(RoadDesign design, int count)
    {
        var edits = new List<(string, RoadDesign)>();
        var roads = design.Roads.Where(r => r.Kind == DesignRoadKind.Road).OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        if (roads.Count == 0 || count <= 0) return edits;
        int step = Math.Max(1, roads.Count / count);
        for (int k = 0, i = 0; k < count && i < roads.Count; k++, i += step)
        {
            var road = roads[i];
            var d = DesignJson.Read(DesignJson.Write(design));
            var r = d.Roads.Single(x => x.Id == road.Id);
            switch (k % 4)
            {
                case 0:
                    r.Stretches = [new DesignStretch { From = 0, To = DesignValidator.Length(r.Points), Lanes = 3 }];
                    edits.Add(($"sweep: {r.Id} 3 lanes", d));
                    break;
                case 1:
                    r.Sidewalk = r.Sidewalk is null ? "both" : null;
                    if (r.Stretches is { } s) foreach (var row in s) row.Sidewalk = null;
                    edits.Add(($"sweep: {r.Id} sidewalks toggled", d));
                    break;
                case 2:
                    d.Roads.Remove(r);
                    d.Crossings.RemoveAll(c => c.Road == r.Id);
                    var ends = d.Roads.Where(x => x.Kind == DesignRoadKind.Road).SelectMany(x => new[] { x.Points[0], x.Points[^1] }).ToList();
                    d.Signals.RemoveAll(sg => (sg.Nodes ?? [sg.At]).Any(p => !ends.Any(e => DesignValidator.Dist(e, p) < DesignValidator.NodeSnap)));
                    edits.Add(($"sweep: remove {r.Id}", d));
                    break;
                default:
                    edits.Add(($"sweep: move {r.Id}'s first node 2 m", MoveNode(d, r.Points[0], 1.5, -1.5)));
                    break;
            }
        }
        return edits;
    }
}
