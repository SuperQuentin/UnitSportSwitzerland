namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The network stage's tile loop (#1507, G2 B3 4a): the blocks it runs one after another, the tiles it
/// finishes, what it reads (<see cref="TileRewriter.Inputs"/>, with the units and the ground), and where a
/// finished tile goes. <see cref="Lv95TileLoop"/> is the LV95 build's (files in a chunk directory); a work
/// frame's (4b) runs a frame's tiles and writes leaves.
/// </summary>
public interface ITileLoop
{
    /// <summary>The blocks, each run as one (its halo read for context).</summary>
    IReadOnlyList<HashSet<TileId>> Blocks { get; }

    /// <summary>The tiles finished; any other tile a block holds is context.</summary>
    HashSet<TileId> Wanted { get; }

    TileRewriter.Inputs Inputs { get; }

    /// <summary>A finished tile and its encoded bytes; from several threads at once under <see cref="TileRewriter.RunSideBySide"/>.</summary>
    void Write(RoadTile tile, byte[] bytes);

    /// <summary>After the last block: what the run writes besides its tiles.</summary>
    void Finish();

    /// <summary>
    /// Before block <paramref name="index"/> of <see cref="Blocks"/> runs (#2069): a loop that records what each block reads (the
    /// partial rebuild's dependencies, <see cref="MemoryTileLoop"/>) starts its block's record here.
    /// </summary>
    void BeginBlock(int index) { }
}

/// <summary>
/// The LV95 build's loop: the raw extractor output (or a fresh tile) of each tile asked for, in
/// <see cref="TileRewriter.Options.BlockSize"/> km blocks, with the region's OSM, canton, signal and gantry
/// inputs, and the finished <c>.road</c> files written into the chunk directory.
/// </summary>
public sealed class Lv95TileLoop : ITileLoop
{
    private readonly string _chunkDir;
    private readonly TileRewriter.Options _options;
    private readonly GantryContext? _gantries;

    public IReadOnlyList<HashSet<TileId>> Blocks { get; }
    public HashSet<TileId> Wanted { get; }
    public TileRewriter.Inputs Inputs { get; }

    public Lv95TileLoop(string chunkDir, IReadOnlyList<TileId> tiles, TileRewriter.Options options, Action<string> log)
    {
        _chunkDir = chunkDir;
        _options = options;
        string rawDir = options.RawDir ?? RawRoads.DirFor(RawRoads.DefaultTempDir(chunkDir));
        // the car park rings are written to their own directory beside the raw roads, not into it
        // (#499, ParkingAreaExtractor -> RawParking.DirFor), so they are found from the temp dir
        string parkDir = RawParking.DirFor(Directory.GetParent(rawDir)?.FullName ?? RawRoads.DefaultTempDir(chunkDir));

        // Input per tile: the raw extractor output if kept, else a fresh (never rewritten) tile
        // in the chunk dir. A rewritten tile with no raw input would be trimmed a second time.
        var targets = new List<TileId>();
        var rewritten = new List<TileId>();
        foreach (var id in tiles)
        {
            if (File.Exists(RawRoads.RoadPath(rawDir, id))) targets.Add(id);
            else if (!File.Exists(Path.Combine(chunkDir, RoadFormat.FileName(id)))) continue;
            else if (!options.Force && RawRoads.IsRewritten(Path.Combine(chunkDir, RoadFormat.FileName(id)))) rewritten.Add(id);
            else targets.Add(id);
        }
        if (rewritten.Count > 0 && !options.SkipRewritten)
            throw new TileRewriter.AlreadyRewrittenException(
                $"{rewritten.Count} of {tiles.Count} tiles were already rewritten (v2, or v3 from the network\n"
                + $"stage) and have no raw input in {rawDir}.\n"
                + "Rewriting is not idempotent on its own output — a second pass trims roads that are\n"
                + "already trimmed and leaves a hole at every junction. Re-run the roads preprocessing\n"
                + "(it keeps the raw input), --skip-rewritten to leave them, or --force if you know better.");
        if (rewritten.Count > 0) log($"  skipping {rewritten.Count} rewritten tiles with no raw input");

        var data = RegionData.Load(options, log);
        var osmNodes = data.Nodes;
        // walkers' crossings over a tram track left without lights (#1176: OSM railway=tram_crossing, crossing=uncontrolled)
        TileRewriter.UncontrolledTramCrossings = TileRewriter.UncontrolledCrossings(osmNodes);

        Wanted = new HashSet<TileId>(targets);
        Blocks = GroupIntoBlocks(targets, options.BlockSize);
        // gantries of lane signs (#1110): SITG's in canton Geneva, the rule elsewhere
        _gantries = data.LoadGantries(options, log);

        var wanted = Wanted;
        Inputs = new TileRewriter.Inputs
        {
            Units = Geometry.Lv95Units.Instance,
            Roads = id => TileRewriter.LoadInput(chunkDir, rawDir, id, stash: wanted.Contains(id) && !options.DryRun),
            Grid = id => TileRewriter.LoadGrid(chunkDir, id),
            Buildings = id => Facades.Read(chunkDir, id),
            Parking = id => RawParking.Read(parkDir, id),
            Overlay = data.Overlay, OsmRail = data.Rail, Cantons = data.Cantons,
            RailNodes = data.RailNodes?.SwitchNodes((e, n) => (e, n)) ?? [],
            RailSignals = data.RailNodes?.Signals((e, n) => (e, n)) ?? [],
            RailPlatforms = data.RailNodes?.Platforms((e, n) => (e, n)) ?? [], RailStations = data.RailStations?.On((e, n) => (e, n)) ?? [],
            SignalSites = TileRewriter.SignalSites.From(osmNodes),
            Restrictions = TileRewriter.Restrictions.From(osmNodes),   // turns forbidden at an approach (#353)
            Crossings = TileRewriter.CrossingNodes.From(osmNodes),   // pedestrian crossings (#700)
            Stops = TileRewriter.StopSites.From(osmNodes),   // stop and give-way nodes (#2231)
            Gantries = _gantries, TramStops = data.TramStops, BusStops = data.BusStops, Streets = data.Streets, StreetNames = data.StreetNames, MotorwaySites = data.MotorwaySites,
        };
    }

    public void Write(RoadTile tile, byte[] bytes)
    {
        string path = Path.Combine(_chunkDir, RoadFormat.FileName(tile.Id));
        string temp = path + ".part";

        // write via a temp file: a half-written .road looks exactly like a valid short
        // one, and the region being rewritten is the region being played
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    public void Finish()
    {
        if (_gantries is not null && _options.GantryFacts is { } factsPath && !_options.DryRun) _gantries.WriteFacts(factsPath);
    }

    /// <summary>The tiles in <paramref name="size"/> km blocks of the LV95 grid.</summary>
    internal static List<HashSet<TileId>> GroupIntoBlocks(IReadOnlyList<TileId> tiles, int size)
    {
        var blocks = new Dictionary<(int, int), HashSet<TileId>>();
        foreach (var id in tiles)
        {
            var key = ((int)Math.Floor(id.E / (double)size), (int)Math.Floor(id.N / (double)size));
            if (!blocks.TryGetValue(key, out var set)) blocks[key] = set = new HashSet<TileId>();
            set.Add(id);
        }
        return blocks.Values.ToList();
    }
}
