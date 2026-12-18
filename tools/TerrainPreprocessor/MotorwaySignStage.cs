using System.Diagnostics;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The motorway signs' sites (#2196, <c>docs/notes/tools/motorway-signs.md</c>): OpenStreetMap's motorways and their links as a
/// directed graph (Switzerland's, a few thousand ways), every <c>highway=motorway_junction</c> node where a link leaves the
/// carriageway an exit (its <c>ref</c> the exit number, its <c>name</c> the junction's), and before it, walked back along the
/// carriageway, the advance signs, the countdown boards and the gantry where the exit lane opens; the exit sign in the gore; the
/// motorway sign at each entrance ramp's start and the end sign at each exit ramp's end. Written as LV95 sites with what each sign
/// says into <c>&lt;temp&gt;/motorway_signs.tsv</c>, where RoadGen's rewrite stands them on the real carriageway's verge. Run
/// after the OSM overlay (its PBF), or alone with <c>--motorway-signs &lt;pbf&gt; --out &lt;chunks&gt;</c>. Seconds.
/// </summary>
public static class MotorwaySignStage
{
    public const string FileName = MotorwaySitesReader.FileName;

    private static readonly HashSet<string> WayTags =
    [
        "highway", "oneway", "ref", "motorroad", "lanes", "destination", "destination:ref", "destination:ref:to", "exit_to", "junction:ref",
    ];

    private static readonly HashSet<string> NodeTags = ["highway", "ref", "name", "noref", "exit_to"];

    public static int Run(string pbfPath, string tempDir, IReadOnlyCollection<TileId> tiles, int jobs, GeoInput geo, string? chunkDir)
    {
        if (!File.Exists(pbfPath)) { Console.Error.WriteLine($"--motorway-signs: {pbfPath} not found"); return 2; }
        if (tiles.Count == 0) { Console.Error.WriteLine("--motorway-signs: no tiles"); return 2; }
        var clock = Stopwatch.StartNew();
        // 1. the ways (every motorway, expressway and link in the file: a small graph), then their nodes' positions
        var ways = PbfReader.Read(pbfPath, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = IsRoad, WayTags = WayTags,
        }).Ways;
        var refs = ways.SelectMany(w => w.Refs).ToHashSet();
        var nodes = PbfReader.Read(pbfPath, jobs, new PbfReader.Filter
        {
            KeepNode = (_, _) => false, KeepWay = _ => false, WayTags = new HashSet<string>(), KeepNodeId = refs.Contains,
            KeepTaggedNode = t => t.GetValueOrDefault("highway") == "motorway_junction", TaggedNodesAnywhere = true, NodeTags = NodeTags,
        });
        var positions = new Dictionary<long, (double E, double N)>(nodes.Nodes.Count);
        foreach (var (id, (lat, lon)) in nodes.Nodes) positions[id] = geo.ToLv95(lat, lon);
        var junctions = nodes.TaggedNodes.ToDictionary(n => n.Id, n => n.Tags);
        Console.WriteLine($"[motorway-signs] {ways.Count:N0} motorway, expressway and link ways, {junctions.Count:N0} junction nodes ({clock.Elapsed.TotalSeconds:F0} s)");

        var places = chunkDir is not null && File.Exists(Path.Combine(chunkDir, PlaceIndex.FileName))
            ? PlaceIndex.FromJson(File.ReadAllText(Path.Combine(chunkDir, PlaceIndex.FileName))).Places.Where(p => p.Kind == PlaceKind.Town).ToList()
            : [];
        var graph = new MotorwayGraph(ways.Select(w => new MotorwayGraph.Way(w.Id, w.Refs, w.Tags)).ToList(), positions, junctions,
            places.Select(p => new MotorwayGraph.Town(p.Name, p.E, p.N, p.Buildings)).ToList());
        var region = new TileRegion(tiles, TileRegion.RingM);
        var sites = graph.Sites(out var stats).Where(s => region.Touches(s.E, s.N)).ToList();

        Directory.CreateDirectory(tempDir);
        string outPath = Path.Combine(tempDir, FileName);
        File.WriteAllText(outPath, MotorwaySitesReader.Format(sites, Path.GetFileName(pbfPath)));
        Console.WriteLine($"[motorway-signs] {stats}");
        Console.WriteLine($"[motorway-signs] {sites.Count:N0} sites in the region -> {outPath} ({clock.Elapsed.TotalSeconds:F0} s)");
        return 0;
    }

    private static bool IsRoad(Dictionary<string, string> t) =>
        t.GetValueOrDefault("highway") is "motorway" or "motorway_link" or "trunk" or "trunk_link";
}
