using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen;
using UnitSport.Tools.RoadGen.Diagnostics;
using UnitSport.Tools.RoadGen.Export;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Tools.RoadGen.Synthesis;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;

if (args.Length == 0 || args.Contains("--help") || args.Contains("-h"))
{
    Console.WriteLine("""
        RoadGen — fluid procedural road geometry with real junctions.

          --demo [scene]         hand-built test scenes: crossroads, exit, hairpin, village
                                 (omit the name to run all of them)
          --synth               synthesise a network with a tensor field
              --seed N           default 1
              --size M           square side in metres, default 1600
              --flat             drop the terrain basis field
          --tiles E,N[;E,N...]  load real .road tiles and rebuild them
                                 ranges allowed: "2578-2588,1108-1118"
              --chunks DIR       where the .road files are, default terrain_chunks
              --divided-scale F  width multiplier for direction-separated lines (default 1.0)

          --rewrite             the road network stage: raw extractor output -> .road v3 tiles
                                [--block-size N] tiles per side planned together (default 6; #2510: the same tiles cut into other blocks)
          --diff-builds A B --box minE,minN,maxE,maxN [--verbose]
                                (#1660) two LV95 builds' .road tiles compared record by record (as --tiling-check compares tilings)
          --tiling-check --box minE,minN,maxE,maxN [--tilings "x,y,angle,cell;..."] [--block-m 4000] [--halo-m 1000] [--verbose]
                                (#1660) the network stage on --chunks' raw lines under several tilings (the first the reference),
                                every record, the paint and the centrelines compared in the box; nothing written
                                 (TerrainPreprocessor runs it itself after the road stage)
              --chunks DIR       default terrain_chunks;  --tiles limits which
              --temp DIR         where roads_raw/ and osm_overlay.tsv live, default <chunks>_temp
              --tiles-file FILE  same, one "E-N" per line (for lists too long for a command line)
              --skip-rewritten   leave rewritten tiles with no raw input alone instead of refusing
              --no-smooth        junctions only, leave centrelines alone
              --dry-run          measure without writing
              --force            rewrite even rewritten tiles with no raw input (trims twice)
              --measure          also compute the overlap comparison (slow)
              --no-audit         skip the height audit against the terrain
              --no-shift         keep motorway carriageways on TLM's lines (median "before")

          --street-svg E,N      plan view of built street tiles around an LV95 point (#119):
                                 walls, carriageways, sidewalks by width, retaining walls
              --chunks DIR       default terrain_chunks;  --size M (default 400);  --svg FILE

          --format-check        .road v1/v2/v3 codec self-check (round trips, unknown sections)
          --rail-check          drawn heavy-rail tracks on top of each other (#2063; --chunks, --tiles, --max-overlap points over TLM's rows)
          --switch-check        the tiles' switches (RNOD) against OSM's (#2063; --chunks, --tiles, --osm-nodes, --min %)
          --platform-check      the tiles' stations and platforms (RSTN, RPLT): an edge at every station, OSM edges on their outline (#2063; --chunks, --tiles, --min %)
          --plan-check          width/lanes/one-way/motorway-offset self-check (synthetic lines)
          --priority-check      junction priority self-check: main road, Wartelinie, signs (#121)
          --ramp-check          motorway entrances and exits self-check: added lanes, gores, weaving (#2192, synthetic lines)
          --street-check        urban streets self-check: sidewalk widths against synthetic houses (#119)
          --dump-street E,N     corner patches and segment ends near a point, with heights (--chunks DIR)
          --cap-check           no ground junction cap swallows a street: a car road's or track's point over 8 m inside one
                                (--chunks DIR [--at E,N] [--list], #1821)
          --kerb-check          every zebra and bike crossing meets only sloped kerbs (--chunks DIR [--at E,N] [--list], #711)
          --signal-check        validate every traffic-light plan of a region (--chunks DIR; --at E,N dumps the nearest)
          --export-json DIR     (#2061) a built region (--chunks DIR) as region.json + signal_states.json in DIR: lanes per
                                 mover kind, junction paths, signal plans, plan-view geometry (docs/notes/tools/roadgen-json-export.md)
          --region-bench DIR    (#2061) the test region built in DIR, exported, and one block rebuilt, each timed (as tools/RoadGenWasm);
                                 --bench-design FILE [--edits N]: a design (#2069) built in memory instead, its first N edits rebuilt
          --test-region DIR     the traffic-lights test region (#386): flat tiles, designed junctions, OSM signal
                                 nodes, then the network stage; prints the junction table (--temp DIR: raw input,
                                 default DIR_temp). Clears DIR first, only if this command wrote it
                                 --rules ontario: every tile under that rules profile (#2223: far-side heads, Ontario's paint)
          --design FILE --out DIR  (#2069) a drawn design (JSON, docs/notes/tools/roadgen-design-model.md) built into a chunk
                                 directory as the test region is (--temp DIR: raw input, default DIR_temp; --block-size N, default 6);
                                 FILE "test-region" is the test region's design. Clears DIR first, only if a design command wrote it
          --design-check [FILE] --out DIR [--block-sizes 6,2,1]
                                (#2069) the JSON round trip, the in-memory build against the file build (byte-identical), and
                                 partial rebuilds of a few edits against full ones, with timings; FILE default the test region's
          --design-dump FILE    (#2069) the test region's design as JSON (the example, tools/RoadGen/Design/examples/)
          --design-from-osm FILE --out design.json
                                (#2090) an OpenStreetMap area (Overpass JSON or .osm) as a design: --bbox S,W,N,E (default the
                                 data's bounds), --osm-paths, --no-buildings, --no-tracks, --name N; prints what it mapped, skipped, guessed
          --design-osm-check [DIR] [--out DIR]
                                (#2090) every OSM fixture (default tools/RoadGen/Design/Osm/fixtures) imported, validated and built
          --design-osm-cantons FILE  (#2090) the import's cantons table (tools/RoadGen/Design/Osm/cantons.bin) from switzerland.bin
          --junctions old       (--rewrite, --test-region) the old junction layout only (#818: the planner writes the junctions by
                                 default, the old layout the ones it cannot); --junctions new plans them without writing;
                                 --debug-junction E,N prints the plan of the junction there (--junction-svg FILE draws it); --junction-failures FILE
                                 describes every core failing a check
          --compare-v2 V2DIR --chunks V3DIR
                                 v3 tiles against a v2 build of the same region: same geometry,
                                 one-way agreement with the runtime inference, bytes per tile

          --out DIR             output directory, default roadgen_out
          --no-baseline         skip the untrimmed/unsmoothed comparison pass
          --obj                 also write OBJ meshes
          --simplify M          Douglas-Peucker tolerance in metres, default 0.6
          --chord M             tessellation chord tolerance in metres, default 0.05

        Writes an SVG plan view per case, plus a quality report on stdout. Nothing here
        needs Godot, terrain, or GDAL.
        """);
    return 0;
}

int failures = 0;
string outDir = ArgValue("--out") ?? "roadgen_out";
// (--design-from-osm's --out is the design's file, not a directory: made one, it could never be written)
if (ArgValue("--design-from-osm") is null) Directory.CreateDirectory(outDir);
bool baseline = !args.Contains("--no-baseline");
bool writeObj = args.Contains("--obj");

var options = new PipelineOptions(
    SimplifyTolerance: double.Parse(ArgValue("--simplify") ?? "0.6", CultureInfo.InvariantCulture),
    ChordTolerance: double.Parse(ArgValue("--chord") ?? "0.05", CultureInfo.InvariantCulture));

if (args.Contains("--demo"))
{
    string? only = ArgValue("--demo");
    var scenes = only is null ? DemoScenes.All : new[] { only };
    foreach (string scene in scenes)
        RunCase(scene, () => DemoScenes.Build(scene), null);
}
else if (args.Contains("--synth"))
{
    int seed = int.Parse(ArgValue("--seed") ?? "1", CultureInfo.InvariantCulture);
    double size = double.Parse(ArgValue("--size") ?? "1600", CultureInfo.InvariantCulture);
    bool flat = args.Contains("--flat");

    var bounds = new Bounds(0, 0, size, size);
    var terrain = flat ? null : TownGenerator.DemoTerrain(bounds);

    RunCase($"synth_seed{seed}{(flat ? "_flat" : "")}",
        () => TownGenerator.Generate(bounds, new TownGenerator.TownOptions(Seed: seed, Height: terrain)).Network,
        terrain);
}
else if (ArgValue("--street-svg") is { } at)
{
    var en = at.Split(',');
    return StreetView.Run(ArgValue("--chunks") ?? "terrain_chunks",
        double.Parse(en[0], CultureInfo.InvariantCulture), double.Parse(en[1], CultureInfo.InvariantCulture),
        double.Parse(ArgValue("--size") ?? "400", CultureInfo.InvariantCulture),
        ArgValue("--svg") ?? "street.svg", Console.WriteLine);
}
else if (ArgValue("--dump-street") is { } dumpAt)
{
    var en = dumpAt.Split(',');
    return StreetView.Dump(ArgValue("--chunks") ?? "terrain_chunks",
        double.Parse(en[0], CultureInfo.InvariantCulture), double.Parse(en[1], CultureInfo.InvariantCulture), Console.WriteLine);
}
else if (ArgValue("--tile-diff") is { } tileDiffA)
{
    // #2515: what two chunk directories' road tiles disagree on (a branch's region build against main's), tile by tile
    string tileDiffB = ArgValue("--against") ?? throw new ArgumentException("--tile-diff A --against B");
    int differ = 0;
    foreach (string pa in Directory.EnumerateFiles(tileDiffA, "roads_*.road").Order(StringComparer.Ordinal))
    {
        string pb = Path.Combine(tileDiffB, Path.GetFileName(pa));
        if (!File.Exists(pb)) { Console.WriteLine($"{Path.GetFileName(pa)}: only in {tileDiffA}"); differ++; continue; }
        if (File.ReadAllBytes(pa).AsSpan().SequenceEqual(File.ReadAllBytes(pb))) continue;
        differ++;
        RoadTile ta, tb;
        using (var fa = File.OpenRead(pa)) ta = RoadCodec.Decode(fa);
        using (var fb = File.OpenRead(pb)) tb = RoadCodec.Decode(fb);
        Console.WriteLine($"{Path.GetFileName(pa)}: {UnitSport.Tools.RoadGen.Design.TileDiff.Describe(ta, tb)}");
    }
    foreach (string pb in Directory.EnumerateFiles(tileDiffB, "roads_*.road").Order(StringComparer.Ordinal))
        if (!File.Exists(Path.Combine(tileDiffA, Path.GetFileName(pb)))) { Console.WriteLine($"{Path.GetFileName(pb)}: only in {tileDiffB}"); differ++; }
    Console.WriteLine($"[tile-diff] {differ} road tiles differ");
    return 0;
}
else if (args.Contains("--format-check"))
{
    return FormatCheck.Run(Console.WriteLine) ? 0 : 2;
}
else if (args.Contains("--street-check"))
{
    return UnitSport.Tools.RoadGen.Network.StreetPlanner.SelfCheck(Console.WriteLine) ? 0 : 2;
}
else if (args.Contains("--plan-check"))
{
    return UnitSport.Tools.RoadGen.Network.CrossSectionPlanner.SelfCheck(Console.WriteLine) ? 0 : 2;
}
else if (ArgValue("--seam-check") is { } seamAt)
{
    var sp = seamAt.Split(',');
    return KerbCheck.Seams(ArgValue("--chunks") ?? "terrain_chunks", double.Parse(sp[0], System.Globalization.CultureInfo.InvariantCulture),
        double.Parse(sp[1], System.Globalization.CultureInfo.InvariantCulture), double.Parse(ArgValue("--size") ?? "20", System.Globalization.CultureInfo.InvariantCulture), Console.WriteLine);
}
else if (args.Contains("--kerb-check"))
{
    return KerbCheck.Run(ArgValue("--chunks") ?? "terrain_chunks", ArgValue("--at"), args.Contains("--list"), Console.WriteLine);
}
else if (args.Contains("--switch-check"))
{
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    var ids = ArgValue("--tiles") is { } spec ? ParseTiles(spec) : DiscoverTiles(chunks);
    return SwitchCheck.Run(chunks, ids, ArgValue("--osm-nodes") ?? Path.Combine(RawRoads.DefaultTempDir(chunks), "osm_rail_nodes.tsv"),
        double.Parse(ArgValue("--min") ?? "85", CultureInfo.InvariantCulture), Console.WriteLine);
}
else if (args.Contains("--platform-check"))
{
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    var ids = ArgValue("--tiles") is { } spec ? ParseTiles(spec) : DiscoverTiles(chunks);
    return PlatformCheck.Run(chunks, ids, double.Parse(ArgValue("--min") ?? "95", CultureInfo.InvariantCulture), Console.WriteLine, args.Contains("--list"));
}
else if (args.Contains("--rail-check"))
{
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    var ids = ArgValue("--tiles") is { } spec ? ParseTiles(spec) : DiscoverTiles(chunks);
    return RailCheck.Run(chunks, ids, double.Parse(ArgValue("--max-overlap") ?? "0.5", CultureInfo.InvariantCulture), Console.WriteLine);
}
else if (args.Contains("--ramp-check"))
{
    return RampCheck.Run(Console.WriteLine);
}
else if (args.Contains("--cap-check"))
{
    return CapCheck.Run(ArgValue("--chunks") ?? "terrain_chunks", ArgValue("--at"), args.Contains("--list"), Console.WriteLine);
}
else if (args.Contains("--signal-check"))
{
    return SignalCheck.Run(ArgValue("--chunks") ?? "terrain_chunks", ArgValue("--at"), Console.WriteLine, args.Contains("--list"));
}
else if (args.Contains("--design-check"))
{
    var sizes = (ArgValue("--block-sizes") ?? "6").Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
    return UnitSport.Tools.RoadGen.Design.DesignCommands.Check(ArgValue("--design-check") ?? "test-region",
        ArgValue("--out") ?? throw new ArgumentException("--design-check needs --out DIR (a scratch directory)"), sizes, Console.WriteLine,
        sweep: int.Parse(ArgValue("--sweep") ?? "0", CultureInfo.InvariantCulture),
        scopes: ArgValue("--rebuild-scopes") is { } rs ? rs.Split(';').Select(UnitSport.Tools.RoadGen.Design.DesignEdit.Scope.Parse).ToList() : null,
        rebuildsOnly: args.Contains("--rebuilds-only"), only: ArgValue("--only"),
        cellM: ArgValue("--cell") is { } cell ? double.Parse(cell, CultureInfo.InvariantCulture) : null);
}
else if (ArgValue("--design-from-osm") is { } osmFile)
{
    return UnitSport.Tools.RoadGen.Design.Osm.OsmCommands.FromOsm(osmFile,
        ArgValue("--out") ?? throw new ArgumentException("--design-from-osm needs --out design.json"),
        UnitSport.Tools.RoadGen.Design.Osm.OsmCommands.Options(ArgValue, args.Contains), Console.WriteLine);
}
else if (ArgValue("--design-osm-cantons") is { } cantonsFile)
{
    return UnitSport.Tools.RoadGen.Design.Osm.OsmCantons.Make(cantonsFile, Console.WriteLine);
}
else if (args.Contains("--design-osm-check"))
{
    string fixtures = ArgValue("--design-osm-check") is { } d && !d.StartsWith("--", StringComparison.Ordinal) ? d : UnitSport.Tools.RoadGen.Design.Osm.OsmCommands.FixturesDir;
    return UnitSport.Tools.RoadGen.Design.Osm.OsmCommands.Check(fixtures, ArgValue("--out"), Console.WriteLine);
}
else if (ArgValue("--design-dump") is { } dumpPath)
{
    return UnitSport.Tools.RoadGen.Design.DesignCommands.Dump(dumpPath, Console.WriteLine);
}
else if (ArgValue("--design-progress") is { } progressFile)
{
    return UnitSport.Tools.RoadGen.Design.DesignCommands.Progress(progressFile, Console.WriteLine);
}
else if (ArgValue("--design") is { } designFile)
{
    DebugJunctionArg();
    return UnitSport.Tools.RoadGen.Design.DesignCommands.Build(designFile,
        ArgValue("--out") ?? throw new ArgumentException("--design needs --out DIR"), ArgValue("--temp"),
        int.Parse(ArgValue("--block-size") ?? "6", CultureInfo.InvariantCulture),
        newJunctions: ArgValue("--junctions") != "old", writeJunctions: ArgValue("--junctions") is null or "write", Console.WriteLine);
}
else if (ArgValue("--extract-place") is { } placeName)
{
    // #2324: a real place's fixture for a test region (PlaceFixture)
    var range = (ArgValue("--tiles") ?? "").Split(',');
    var (pe0, pe1) = Range(range[0]);
    var (pn0, pn1) = Range(range[1]);
    return UnitSport.Tools.RoadGen.TestRegion.PlaceFixture.Extract(placeName, ArgValue("--chunks") ?? "terrain_chunks", ArgValue("--temp") ?? "terrain_chunks_temp",
        pe0, pe1, pn0, pn1, int.Parse(ArgValue("--stride") ?? "5", CultureInfo.InvariantCulture), ArgValue("--place-out") ?? placeName + ".place", Console.WriteLine);

    static (int, int) Range(string s) => s.Split('-') is [var a, var b]
        ? (int.Parse(a, CultureInfo.InvariantCulture), int.Parse(b, CultureInfo.InvariantCulture))
        : (int.Parse(s, CultureInfo.InvariantCulture), int.Parse(s, CultureInfo.InvariantCulture));
}
else if (ArgValue("--test-region") is { } regionDir)
{
    DebugJunctionArg();
    if (ArgValue("--debug-street") is { } dbgStreet)
    {
        var en = dbgStreet.Split(',');
        UnitSport.Tools.RoadGen.Network.StreetPlanner.Debug = UnitSport.Tools.RoadGen.Network.CornerPlanner.Debug =
            (double.Parse(en[0], CultureInfo.InvariantCulture), double.Parse(en[1], CultureInfo.InvariantCulture));
    }
    return UnitSport.Tools.RoadGen.TestRegion.SignalTestRegion.Run(regionDir, ArgValue("--temp"), Console.WriteLine,
        newJunctions: ArgValue("--junctions") != "old", writeJunctions: ArgValue("--junctions") is null or "write", rules: ArgValue("--rules"));
}
else if (ArgValue("--export-json") is { } jsonDir)
{
    // #2061: a built region as one JSON document (lanes per mover kind, junction paths, signal plans, plan-view geometry)
    return JsonWriter.Run(ArgValue("--chunks") ?? "terrain_chunks", jsonDir, Console.WriteLine);
}
else if (ArgValue("--region-bench") is { } benchDir)
{
    // #2061: the test region, its JSON export and one block rebuilt, timed as tools/RoadGenWasm times them in a browser
    Directory.CreateDirectory(benchDir);
    var bench = ArgValue("--bench-design") is { } benchDesign
        ? UnitSport.Tools.RoadGen.TestRegion.RegionBench.RunDesign(File.ReadAllText(benchDesign), Console.WriteLine,
            edits: int.Parse(ArgValue("--edits") ?? "2", CultureInfo.InvariantCulture), verbose: args.Contains("--verbose"))
        : UnitSport.Tools.RoadGen.TestRegion.RegionBench.Run(benchDir, Console.WriteLine, verbose: args.Contains("--verbose"));
    File.WriteAllBytes(Path.Combine(benchDir, JsonWriter.FileName), bench.Json);
    File.WriteAllBytes(Path.Combine(benchDir, JsonWriter.StatesFileName), bench.States);
    return bench.Code;
}
else if (args.Contains("--priority-check"))
{
    return UnitSport.Tools.RoadGen.Junctions.PriorityPlanner.SelfCheck(Console.WriteLine) ? 0 : 2;
}
else if (ArgValue("--compare-v2") is { } v2Dir)
{
    return V2Compare.Run(v2Dir, ArgValue("--chunks") ?? "terrain_chunks", Console.WriteLine);
}
else if (ArgValue("--gantry-benchmark") is { } benchTemp)
{
    // #1110: the gantry inference rule against SITG's real gantries, from a rewrite's gantry_facts.tsv
    return UnitSport.Tools.RoadGen.Diagnostics.GantryBenchmark.Run(benchTemp, Console.WriteLine);
}
else if (ArgValue("--diff-builds") is { } diffA)
{
    // #1660: two LV95 builds compared record by record, each difference with its distance to the nearest km line
    var b = (ArgValue("--box") ?? throw new ArgumentException("--diff-builds needs --box minE,minN,maxE,maxN"))
        .Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
    string diffB = args[Array.IndexOf(args, "--diff-builds") + 2];
    return UnitSport.Tools.RoadGen.Diagnostics.TilingCheck.Diff(diffA, diffB, (b[0], b[1], b[2], b[3]), args.Contains("--verbose"), Console.WriteLine);
}
else if (args.Contains("--tiling-check"))
{
    // #1660: the network stage under several tilings of the same raw lines, every record compared (the bar)
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    DebugJunctionArg();   // the plans there under each tiling
    var b = (ArgValue("--box") ?? throw new ArgumentException("--tiling-check needs --box minE,minN,maxE,maxN"))
        .Split(',').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
    var tilings = (ArgValue("--tilings") ?? UnitSport.Tools.RoadGen.Diagnostics.TilingCheck.DefaultTilings)
        .Split(';', StringSplitOptions.RemoveEmptyEntries).Select(UnitSport.Tools.RoadGen.Geometry.GridUnits.Parse).ToList();
    return UnitSport.Tools.RoadGen.Diagnostics.TilingCheck.Run(new UnitSport.Tools.RoadGen.Diagnostics.TilingCheck.Settings(
        chunks, ArgValue("--temp") ?? RawRoads.DefaultTempDir(chunks), (b[0], b[1], b[2], b[3]), tilings,
        BlockM: double.Parse(ArgValue("--block-m") ?? "4000", CultureInfo.InvariantCulture),
        HaloM: double.Parse(ArgValue("--halo-m") ?? "1000", CultureInfo.InvariantCulture),
        Verbose: args.Contains("--verbose"), Smooth: !args.Contains("--no-smooth"),
        DumpNear: ArgValue("--dump-near") is { } dn ? (double.Parse(dn.Split(',')[0], CultureInfo.InvariantCulture), double.Parse(dn.Split(',')[1], CultureInfo.InvariantCulture), double.Parse(dn.Split(',')[2], CultureInfo.InvariantCulture)) : null), Console.WriteLine);
}
else if (args.Contains("--rewrite"))
{
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    string temp = ArgValue("--temp") ?? RawRoads.DefaultTempDir(chunks);
    double dividedScale = double.Parse(ArgValue("--divided-scale") ?? "1.0", CultureInfo.InvariantCulture);
    bool dryRun = args.Contains("--dry-run");
    UnitSport.Tools.RoadGen.Network.CrossSectionPlanner.ShiftCarriageways = !args.Contains("--no-shift");
    DebugJunctionArg();
    if (ArgValue("--debug-street") is { } dbg)
    {
        var en = dbg.Split(',');
        UnitSport.Tools.RoadGen.Network.StreetPlanner.Debug = UnitSport.Tools.RoadGen.Network.CornerPlanner.Debug =
            (double.Parse(en[0], CultureInfo.InvariantCulture), double.Parse(en[1], CultureInfo.InvariantCulture));
    }

    var ids = ArgValue("--tiles-file") is { } file ? TileId.ReadList(file)
        : ArgValue("--tiles") is { } spec ? ParseTiles(spec) : DiscoverTiles(chunks, RawRoads.DirFor(temp));
    if (ids.Count == 0)
    {
        Console.Error.WriteLine($"no .road files found in '{chunks}'");
        return 1;
    }

    Console.WriteLine($"rewriting {ids.Count} tiles in {chunks}{(dryRun ? " (dry run)" : "")}");
    var stopwatch = System.Diagnostics.Stopwatch.StartNew();

    TileRewriter.Stats stats;
    try
    {
        stats = TileRewriter.Run(chunks, ids, new TileRewriter.Options(
        Smooth: !args.Contains("--no-smooth"),
        SimplifyTolerance: options.SimplifyTolerance,
        ChordTolerance: options.ChordTolerance,
        DividedScale: dividedScale,
        DryRun: dryRun,
        Force: args.Contains("--force"),
        Measure: args.Contains("--measure"),
        AuditHeights: !args.Contains("--no-audit"),
        RawDir: RawRoads.DirFor(temp),
        OsmOverlay: Path.Combine(temp, "osm_overlay.tsv"), TramStops: Path.Combine(temp, "tram_stops.tsv"),
        TransitLines: Path.Combine(chunks, TransitLineFile.FileName),
        SkipRewritten: args.Contains("--skip-rewritten"),
        SitgSigns: args.Contains("--no-sitg") ? null : Path.Combine(temp, "sitg_signs.tsv"), Places: Path.Combine(chunks, "places.json"),
        GantryFacts: Path.Combine(temp, "gantry_facts.tsv"), Gantries: !args.Contains("--no-gantries"),
        NewJunctions: ArgValue("--junctions") != "old", WriteJunctions: ArgValue("--junctions") is null or "write",
        KeepPlans: !args.Contains("--drop-plans"),
        BlockSize: int.Parse(ArgValue("--block-size") ?? "6", CultureInfo.InvariantCulture),   // #2510: the same tiles cut into other blocks
        MotorwaySigns: args.Contains("--no-motorway-signs") ? null : Path.Combine(temp, UnitSport.Tools.RoadGen.Import.MotorwaySitesReader.FileName)), Console.WriteLine);   // #1425: --drop-plans = the nationwide memory bound
    }
    catch (TileRewriter.AlreadyRewrittenException e)
    {
        Console.Error.WriteLine(e.Message);
        return 3;
    }

    Console.WriteLine();
    Console.WriteLine($"{stats.TilesWritten} tiles, {stats.SegmentsWritten:N0} segments, "
                      + $"{stats.Junctions:N0} junctions, carriageway {stats.CarriagewayArea:N0} m²");

    if (args.Contains("--measure"))
    {
        double removed = stats.OverlapBefore < 1e-6
            ? 0 : 100.0 * (1 - stats.OverlapAfter / stats.OverlapBefore);
        Console.WriteLine($"overlap {stats.OverlapBefore:N0} m² -> {stats.OverlapAfter:N0} m² "
                          + $"({removed:F1}% removed)");
        foreach (var (pair, area) in stats.Network.OverlapPairs.OrderByDescending(kv => kv.Value).Take(8))
            Console.WriteLine($"  overlap {pair,-22} {area,10:N0} m²");
    }

    Console.WriteLine(stats.Network.Format(stats.TilesWritten));
    Console.WriteLine(stats.Heights.Format());
    if (stats.Network.Shifted is { Samples: > 0 } sh)
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  shifted carriageways: terrain under the shifted line vs under TLM's ({sh.Samples:N0} samples): mean {sh.MeanDelta:F2} m, p99 {sh.P99Delta:F2} m, worst {sh.WorstDelta:F2} m at {sh.WorstWhere}"));
    if (stats.VerticesReverted > 0)
        Console.WriteLine($"    {stats.VerticesReverted:N0} vertices put back on the surveyed line (cliff guard)");
    Console.WriteLine($"{stopwatch.Elapsed.TotalSeconds:F1} s");
}
else if (ArgValue("--tiles") is { } tileList)
{
    string chunks = ArgValue("--chunks") ?? "terrain_chunks";
    double dividedScale = double.Parse(ArgValue("--divided-scale") ?? "1.0", CultureInfo.InvariantCulture);
    var ids = ParseTiles(tileList);

    RunCase($"tiles_{ids.Count}", () =>
    {
        var (net, stats) = RoadTileImporter.Load(chunks, ids, dividedScale);
        Console.WriteLine($"  loaded {stats.Tiles} tiles, {stats.Segments} segments"
                          + (stats.Skipped > 0 ? $", skipped {stats.Skipped} degenerate" : ""));
        if (stats.Tiles == 0)
            Console.WriteLine($"  (nothing found in '{chunks}' — is the region built?)");
        return net;
    }, null);
}
else
{
    Console.Error.WriteLine("nothing to do; try --demo, --synth, --tiles or --rewrite. --help for details.");
    return 1;
}

// non-zero exit on a failed invariant, so this can sit in a build script
if (failures > 0) Console.Error.WriteLine($"\n{failures} case(s) failed verification");
return failures > 0 ? 2 : 0;

void RunCase(string name, Func<RoadNetwork> build, Func<Vec2, double>? height)
{
    Console.WriteLine();
    Console.WriteLine($"=== {name} ===");

    var generated = Pipeline.Run(build(), options);
    Console.WriteLine(generated.Report.Format("generated"));

    var checks = Verifier.Run(generated.Network, generated.Ribbons, generated.Junctions, options.ChordTolerance);
    Console.WriteLine(checks.Format());
    if (!checks.Passed) failures++;

    string svg = Path.Combine(outDir, $"{name}.svg");
    SvgWriter.Write(svg, generated.Network, generated.Ribbons, generated.Junctions,
        generated.Markings, $"{name} — RoadGen");
    Console.WriteLine($"  -> {svg}");

    if (writeObj)
    {
        string obj = Path.Combine(outDir, $"{name}.obj");
        ObjWriter.Write(obj, generated.Ribbons, generated.Junctions, generated.Markings,
            height is null ? null : p => height(p));
        Console.WriteLine($"  -> {obj}");
    }

    if (!baseline) return;

    // The comparison has to rebuild the network from scratch: Pipeline.Run mutates the graph
    // it is given (nodes, alignments, trims), so handing it the same instance twice would
    // measure the second pass against an already-trimmed network and report no difference.
    var before = Pipeline.Run(build(), options with { Smooth = false, BuildJunctions = false });
    Console.WriteLine(before.Report.Format("baseline (current renderer: raw polylines, no junctions)"));

    string baselineSvg = Path.Combine(outDir, $"{name}_baseline.svg");
    SvgWriter.Write(baselineSvg, before.Network, before.Ribbons, before.Junctions,
        before.Markings, $"{name} — baseline", showCentrelines: false);
    Console.WriteLine($"  -> {baselineSvg}");

    double was = before.Report.OverlapArea;
    double now = generated.Report.OverlapArea;
    string verdict = was < 1e-6
        ? "no overlap either way"
        : now < 1e-6
            ? $"overlap {was:N1} m² -> 0"
            : $"overlap {was:N1} m² -> {now:N1} m² ({100 * (1 - now / was):F1}% removed)";
    Console.WriteLine($"  VERDICT: {verdict}; "
                      + $"worst turn {before.Report.WorstTurn:F1}° -> {generated.Report.WorstTurn:F1}°");
}

void DebugJunctionArg()
{
    TileRewriter.JunctionFailures = ArgValue("--junction-failures");
    TileRewriter.JunctionList = ArgValue("--junction-list");
    if (ArgValue("--debug-junction") is not { } at) return;
    var en = at.Split(',');
    TileRewriter.DebugJunction = (double.Parse(en[0], CultureInfo.InvariantCulture), double.Parse(en[1], CultureInfo.InvariantCulture));
    TileRewriter.JunctionSvg = ArgValue("--junction-svg");
}

string? ArgValue(string flag)
{
    int i = Array.IndexOf(args, flag);
    if (i < 0 || i + 1 >= args.Length) return null;
    return args[i + 1].StartsWith("--") ? null : args[i + 1];
}

// every tile with a .road in the chunk dir or the raw dir, sorted so the order never depends on the file system
static List<TileId> DiscoverTiles(params string[] dirs)
{
    var ids = new SortedSet<(int, int)>();
    foreach (string dir in dirs.Where(Directory.Exists))
        foreach (string path in Directory.EnumerateFiles(dir, "roads_*.road"))
        {
            var bits = Path.GetFileNameWithoutExtension(path).Split('_');
            if (bits.Length == 3 && int.TryParse(bits[1], out int e) && int.TryParse(bits[2], out int n))
                ids.Add((e, n));
        }
    return ids.Select(t => new TileId(t.Item1, t.Item2)).ToList();
}

// "2583,1113" for one tile, "2578-2588,1108-1118" for a block, ";" to join several
static List<TileId> ParseTiles(string spec)
{
    var ids = new List<TileId>();
    foreach (string part in spec.Split(';', StringSplitOptions.RemoveEmptyEntries))
    {
        var bits = part.Split(',');
        if (bits.Length != 2) continue;
        if (!ParseRange(bits[0], out int e0, out int e1)) continue;
        if (!ParseRange(bits[1], out int n0, out int n1)) continue;

        for (int e = e0; e <= e1; e++)
        for (int n = n0; n <= n1; n++)
            ids.Add(new TileId(e, n));
    }
    return ids;
}

static bool ParseRange(string text, out int lo, out int hi)
{
    lo = hi = 0;
    int dash = text.IndexOf('-');
    if (dash <= 0)
        return int.TryParse(text, out lo) && (hi = lo) == lo;

    return int.TryParse(text[..dash], out lo) && int.TryParse(text[(dash + 1)..], out hi);
}
