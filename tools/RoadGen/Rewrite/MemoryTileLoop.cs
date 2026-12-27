namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;

/// <summary>
/// A region's network-stage input held in memory (#2069): what <see cref="Lv95TileLoop"/> reads from a chunk directory and its
/// temp, as the same bytes and text: per km tile the raw extractor output (<c>.road</c> bytes, <c>.keys</c> text) and the buildings
/// (<c>.bldg</c> bytes), the ground, and the OSM overlay, nodes and tram stops as their files' text. Source-neutral: a drawn design
/// fills it (<see cref="Design.DesignCompiler"/>), an OSM import can too.
/// </summary>
public sealed class MemoryRegion
{
    /// <summary>The tiles with raw roads, in the order the extractor would write them (the stage's targets).</summary>
    public List<TileId> RoadTiles { get; } = [];
    public Dictionary<TileId, (byte[] Road, string? Keys)> RawRoads { get; } = [];
    public Dictionary<TileId, byte[]> Buildings { get; } = [];
    /// <summary>A tile's full-resolution ground, null where there is none.</summary>
    public Func<TileId, ChunkGrid?> Grid { get; set; } = _ => null;
    public string OsmOverlay { get; set; } = "";
    public string OsmNodes { get; set; } = "";
    public string TramStops { get; set; } = "";
    /// <summary>The bus lines' stops (<c>transit_lines.json</c>, #2514); empty = none.</summary>
    public string TransitLines { get; set; } = "";
    /// <summary>The cantons per tile; null = none (the default heads and poles everywhere).</summary>
    public TileRewriter.Cantons? Cantons { get; set; }

    internal static IEnumerable<string> Lines(string text)
    {
        using var reader = new StringReader(text);
        while (reader.ReadLine() is { } line) yield return line;
    }
}

/// <summary>
/// The network stage's loop over a <see cref="MemoryRegion"/> (#2069): no files read or written. Its blocks are the LV95 loop's
/// (<see cref="TileRewriter.Options.BlockSize"/> km, the same order), or those <paramref name="runBlock"/> keeps; every finished tile
/// lands in <see cref="Output"/>. What each block reads (raw roads, buildings, ground, by tile, whether or not the tile had any) is
/// recorded in <see cref="Reads"/>: the tiles whose change can change that block's output, for a partial rebuild.
/// </summary>
public sealed class MemoryTileLoop : ITileLoop
{
    private readonly MemoryRegion _region;
    private readonly TileRewriter.Options _options;
    private readonly GantryContext? _gantries;
    private HashSet<TileId>? _reading;

    public IReadOnlyList<HashSet<TileId>> Blocks { get; }
    public HashSet<TileId> Wanted { get; }
    public TileRewriter.Inputs Inputs { get; }

    /// <summary>Each finished tile and its bytes, in the order written.</summary>
    public Dictionary<TileId, (RoadTile Tile, byte[] Bytes)> Output { get; } = [];

    /// <summary>Per block of <see cref="Blocks"/>, the tiles it read.</summary>
    public List<HashSet<TileId>> Reads { get; } = [];

    /// <param name="shared">Walls, density and footprints kept from earlier runs over the same buildings (#2077); null = the stage's own per block.</param>
    public MemoryTileLoop(MemoryRegion region, TileRewriter.Options options, Action<string> log, Func<HashSet<TileId>, bool>? runBlock = null,
        TileRewriter.BuildingCaches? shared = null, IReadOnlySet<TileId>? wanted = null, TileRewriter.StreetData? streets = null)
    {
        _region = region;
        _options = options;
        var targets = region.RoadTiles.Where(region.RawRoads.ContainsKey).ToList();
        Wanted = new HashSet<TileId>(wanted is null ? targets : targets.Where(wanted.Contains));   // the rest is context, read and not written
        // (a block holding no wanted tile writes nothing: left out, #2123)
        Blocks = Lv95TileLoop.GroupIntoBlocks(targets, options.BlockSize).Where(b => (runBlock?.Invoke(b) ?? true) && b.Overlaps(Wanted)).ToList();

        var overlay = OsmOverlayReader.Parse(MemoryRegion.Lines(region.OsmOverlay));
        var nodes = OsmNodesReader.Parse(MemoryRegion.Lines(region.OsmNodes));
        var data = RegionData.From(overlay, nodes, region.Cantons, TileRewriter.ParseTramStops(MemoryRegion.Lines(region.TramStops)), log,
            TileRewriter.ParseBusStops(region.TransitLines));
        // walkers' crossings over a tram track left without lights (#1176: OSM railway=tram_crossing, crossing=uncontrolled)
        TileRewriter.UncontrolledTramCrossings = TileRewriter.UncontrolledCrossings(nodes);
        _gantries = data.LoadGantries(options, log);

        Inputs = new TileRewriter.Inputs
        {
            Units = Geometry.Lv95Units.Instance,
            Roads = id =>
            {
                _reading?.Add(id);
                if (!region.RawRoads.TryGetValue(id, out var raw)) return (null, null);
                RoadTile tile;
                using (var ms = new MemoryStream(raw.Road, writable: false)) tile = RoadCodec.Decode(ms);   // a fresh copy each call
                return (tile, raw.Keys is { } keys ? RawRoads.ParseKeys(MemoryRegion.Lines(keys).ToArray(), tile.Segments.Count) : null);
            },
            Grid = id => { _reading?.Add(id); return region.Grid(id); },
            Buildings = id =>
            {
                _reading?.Add(id);
                if (!region.Buildings.TryGetValue(id, out var bytes)) return null;
                using var ms = new MemoryStream(bytes, writable: false);
                return BuildingCodec.Decode(ms);
            },
            Parking = _ => [],
            Overlay = data.Overlay, Cantons = data.Cantons, SignalSites = TileRewriter.SignalSites.From(nodes),
            Restrictions = TileRewriter.Restrictions.From(nodes),
            Crossings = TileRewriter.CrossingNodes.From(nodes),
            Stops = TileRewriter.StopSites.From(nodes),   // stop and give-way nodes (#2231)
            Gantries = _gantries, TramStops = data.TramStops, BusStops = data.BusStops, Shared = shared,
            Streets = streets,   // street names and mapped furniture (#2242), a test's own; null = none, as a design has
        };
    }

    public void BeginBlock(int index)
    {
        _reading = [];
        Reads.Add(_reading);
    }

    public void Write(RoadTile tile, byte[] bytes) => Output[tile.Id] = (tile, bytes);

    public void Finish()
    {
        _reading = null;
        if (_gantries is not null && _options.GantryFacts is { } factsPath && !_options.DryRun) _gantries.WriteFacts(factsPath);
    }

    /// <summary>The stage over this loop, its planner failures counted from zero (as a chunk directory's run).</summary>
    public TileRewriter.Stats Run(Action<string> log) => TileRewriter.RunAlone(this, _options, log);

    /// <summary>A region's buildings decoded for caches that outlive a run (#2077), no reads recorded.</summary>
    public static Func<TileId, BuildingTile?> BuildingsOf(MemoryRegion region) => id =>
    {
        if (!region.Buildings.TryGetValue(id, out var bytes)) return null;
        using var ms = new MemoryStream(bytes, writable: false);
        return BuildingCodec.Decode(ms);
    };

    /// <summary>The key of the block a tile falls in (<see cref="TileRewriter.Options.BlockSize"/> km of the LV95 grid).</summary>
    public static (int E, int N) BlockKey(TileId id, int size) => ((int)Math.Floor(id.E / (double)size), (int)Math.Floor(id.N / (double)size));
}
