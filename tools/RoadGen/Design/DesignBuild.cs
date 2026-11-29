namespace UnitSport.Tools.RoadGen.Design;

using System.Diagnostics;
using System.Text.Json;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>A finished tile of a build: the stage's records and their encoded <c>.road</c> bytes.</summary>
public sealed record BuiltTile(RoadTile Tile, byte[] Bytes);

/// <summary>How a design is built: the stage's block size (km per side, its halo a tile around) and the junction planner's mode.</summary>
public sealed record DesignBuildOptions(int BlockSize = 6, bool NewJunctions = true, bool WriteJunctions = true);

/// <summary>
/// A design built in memory (#2069): <see cref="DesignCompiler.Compile"/> then the network stage over a <see cref="MemoryTileLoop"/>,
/// no file read or written, the tiles byte-identical to the file build of the same design (<c>--design-check</c>). It keeps what
/// each block read, so <see cref="Rebuild"/> can run only the blocks an edit touches and keep the rest.
/// </summary>
public sealed class DesignBuild
{
    /// <summary>A block of the build: the tiles it holds and every tile it read (its halo, the lines it followed out, their buildings and ground).</summary>
    public sealed record Block((int E, int N) Key, IReadOnlySet<TileId> Tiles, IReadOnlySet<TileId> Reads);

    public required CompiledDesign Compiled { get; init; }
    public required DesignBuildOptions Options { get; init; }
    /// <summary>Every finished tile, by id.</summary>
    public required IReadOnlyDictionary<TileId, BuiltTile> Tiles { get; init; }
    /// <summary>Every block of the design, by key (the ones a rebuild kept from before and the ones it ran).</summary>
    public required IReadOnlyDictionary<(int E, int N), Block> Blocks { get; init; }
    /// <summary>The blocks this build ran (all for a full build).</summary>
    public required IReadOnlyList<(int E, int N)> Ran { get; init; }
    /// <summary>The tiles an edit changed the input of (empty for a full build).</summary>
    public required IReadOnlySet<TileId> Changed { get; init; }
    public required TileRewriter.Stats Stats { get; init; }
    public required TimeSpan Elapsed { get; init; }
    /// <summary>The stage's numbers and lines, as a file run logs them.</summary>
    public required IReadOnlyList<string> Log { get; init; }

    /// <summary>The finished tiles in id order.</summary>
    public RoadTile[] RoadTiles => Tiles.OrderBy(t => t.Key.E).ThenBy(t => t.Key.N).Select(t => t.Value.Tile).ToArray();

    /// <summary>The design built whole.</summary>
    public static DesignBuild Run(RoadDesign design, DesignBuildOptions? options = null, Action<string>? log = null) =>
        Run(DesignCompiler.Compile(design), options ?? new(), log);

    public static DesignBuild Run(CompiledDesign compiled, DesignBuildOptions options, Action<string>? log = null)
    {
        var clock = Stopwatch.StartNew();
        var lines = new List<string>();
        void Log(string s) { lines.Add(s); log?.Invoke(s); }
        var loop = new MemoryTileLoop(compiled.Region, StageOptions(compiled, options), Log);
        var stats = loop.Run(Log);
        var blocks = new Dictionary<(int, int), Block>();
        for (int i = 0; i < loop.Blocks.Count; i++)
        {
            var key = MemoryTileLoop.BlockKey(loop.Blocks[i].First(), options.BlockSize);
            blocks[key] = new Block(key, loop.Blocks[i], loop.Reads[i]);
        }
        return new DesignBuild
        {
            Compiled = compiled, Options = options, Tiles = loop.Output.ToDictionary(kv => kv.Key, kv => new BuiltTile(kv.Value.Tile, kv.Value.Bytes)),
            Blocks = blocks, Ran = blocks.Keys.ToList(), Changed = new HashSet<TileId>(), Stats = stats, Elapsed = clock.Elapsed, Log = lines,
        };
    }

    /// <summary>The stage's options for an in-memory build: no paths, the design's cantons and border marks.</summary>
    public static TileRewriter.Options StageOptions(CompiledDesign compiled, DesignBuildOptions options) => new(
        BlockSize: options.BlockSize, NewJunctions: options.NewJunctions, WriteJunctions: options.WriteJunctions,
        Cantons: compiled.Cantons, Decorate: compiled.Zones.MarkBorders);

    /// <summary>
    /// <paramref name="edited"/> built from this build (#2069): only the blocks the edit touches run, every other tile is kept. A
    /// block runs when it holds a tile whose input changed (<see cref="ChangedTiles"/>) or read one in this build (its halo, a line
    /// followed out of it); a change to the area, the ids or the build options builds it whole. The result equals a full build of
    /// <paramref name="edited"/> (<c>--design-check</c> checks it).
    /// </summary>
    public DesignBuild Rebuild(RoadDesign edited, Action<string>? log = null)
    {
        var clock = Stopwatch.StartNew();
        var next = DesignCompiler.Compile(edited);
        if (!SameFrame(Compiled.Design, edited)) return Run(next, Options, log);

        var changed = ChangedTiles(Compiled, next);
        int size = Options.BlockSize;
        bool Runs(HashSet<TileId> block)
        {
            var key = MemoryTileLoop.BlockKey(block.First(), size);
            return block.Overlaps(changed) || Blocks.TryGetValue(key, out var before) && before.Reads.Overlaps(changed);
        }
        var lines = new List<string>();
        void Log(string s) { lines.Add(s); log?.Invoke(s); }
        var loop = new MemoryTileLoop(next.Region, StageOptions(next, Options), Log, Runs);
        var stats = loop.Run(Log);

        var ran = loop.Blocks.Select(b => MemoryTileLoop.BlockKey(b.First(), size)).ToList();
        var ranSet = new HashSet<(int, int)>(ran);
        var wanted = new HashSet<TileId>(next.Region.RoadTiles);
        var tiles = Tiles.Where(t => wanted.Contains(t.Key) && !ranSet.Contains(MemoryTileLoop.BlockKey(t.Key, size)))
            .ToDictionary(t => t.Key, t => t.Value);
        foreach (var (id, (tile, bytes)) in loop.Output) tiles[id] = new BuiltTile(tile, bytes);
        // the blocks after the edit: those it ran, the rest as before while they still hold a tile with roads
        var blocks = new Dictionary<(int, int), Block>();
        for (int i = 0; i < loop.Blocks.Count; i++) blocks[ran[i]] = new Block(ran[i], loop.Blocks[i], loop.Reads[i]);
        foreach (var (key, block) in Blocks)
            if (!blocks.ContainsKey(key) && block.Tiles.Any(wanted.Contains)) blocks[key] = block;
        return new DesignBuild
        {
            Compiled = next, Options = Options, Tiles = tiles, Blocks = blocks, Ran = ran, Changed = changed, Stats = stats,
            Elapsed = clock.Elapsed, Log = lines,
        };
    }

    /// <summary>Whether two designs share the area, the ground and the ids' scheme (else every tile changes).</summary>
    private static bool SameFrame(RoadDesign a, RoadDesign b) =>
        a.Area.Origin == b.Area.Origin && a.Area.TilesE == b.Area.TilesE && a.Area.TilesN == b.Area.TilesN && a.Area.Ground == b.Area.Ground
        && a.Ids.UuidPrefix == b.Ids.UuidPrefix && a.Ids.OsmIdBase == b.Ids.OsmIdBase && a.Name == b.Name && a.Label == b.Label;

    /// <summary>
    /// The tiles whose input an edit changes: where a tile's raw roads (bytes or keys) or buildings differ, every tile of a road
    /// whose OSM rows or tags changed (old and new places), the tiles of a changed signal's nodes, a crossing, a tram stop, and a
    /// changed zone's tile with its neighbours (their border marks).
    /// </summary>
    public static HashSet<TileId> ChangedTiles(CompiledDesign before, CompiledDesign after)
    {
        var changed = new HashSet<TileId>();
        var (a, b) = (before.Region, after.Region);
        foreach (var id in a.RawRoads.Keys.Union(b.RawRoads.Keys))
            if (!a.RawRoads.TryGetValue(id, out var x) || !b.RawRoads.TryGetValue(id, out var y) || !x.Road.AsSpan().SequenceEqual(y.Road) || x.Keys != y.Keys)
                changed.Add(id);
        foreach (var id in a.Buildings.Keys.Union(b.Buildings.Keys))
            if (!a.Buildings.TryGetValue(id, out var x) || !b.Buildings.TryGetValue(id, out var y) || !x.AsSpan().SequenceEqual(y))
                changed.Add(id);

        void Diff<T>(IEnumerable<T> was, IEnumerable<T> now, Func<T, string> id, Func<CompiledDesign, T, IEnumerable<TileId>> tiles,
            System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> json)
        {
            var old = was.ToDictionary(id);
            var @new = now.ToDictionary(id);
            foreach (var key in old.Keys.Union(@new.Keys))
            {
                old.TryGetValue(key, out var o);
                @new.TryGetValue(key, out var n);
                if (o is not null && n is not null && JsonSerializer.Serialize(o, json) == JsonSerializer.Serialize(n, json)) continue;
                if (o is not null) changed.UnionWith(tiles(before, o));
                if (n is not null) changed.UnionWith(tiles(after, n));
            }
        }
        var ctx = DesignJsonContext.Default;
        Diff(before.Design.Roads, after.Design.Roads, r => r.Id, (c, r) => c.TilesOf(c.Road(r.Id)), ctx.DesignRoad);
        Diff(before.Design.Signals, after.Design.Signals, s => s.Id,
            (c, s) => (s.Nodes ?? [s.At]).Append(s.At).Select(p => TileAt(c.Lv95(p))), ctx.DesignSignal);
        Diff(before.Design.Crossings, after.Design.Crossings, x => x.Id, (c, x) =>
        {
            if (c.Roads.FirstOrDefault(r => r.Road.Id == x.Road) is not { } road) return [];
            return [TileAt(DesignCompiler.PointAlong(road.Points, x.Along)), TileAt(road.Points[0]), TileAt(road.Points[^1])];
        }, ctx.DesignCrossing);
        Diff(before.Design.TramStops, after.Design.TramStops, t => t.Id, (c, t) => [TileAt(c.Lv95(t.At))], ctx.DesignTramStop);
        var zonesBefore = before.Zones.Tiles;
        var zonesAfter = after.Zones.Tiles;
        foreach (var key in zonesBefore.Keys.Union(zonesAfter.Keys))
            if (zonesBefore.GetValueOrDefault(key) != zonesAfter.GetValueOrDefault(key))
                for (int de = -1; de <= 1; de++)
                    for (int dn = -1; dn <= 1; dn++)
                        changed.Add(new TileId(key.E + de, key.N + dn));
        return changed;

        static TileId TileAt((double E, double N) p) => TileId.FromLv95(p.E, p.N);
    }

    /// <summary>The tiles two builds disagree on: present in one only, or other bytes.</summary>
    public static List<TileId> Differences(IReadOnlyDictionary<TileId, BuiltTile> a, IReadOnlyDictionary<TileId, BuiltTile> b) =>
        a.Keys.Union(b.Keys).Where(id => !a.TryGetValue(id, out var x) || !b.TryGetValue(id, out var y) || !x.Bytes.AsSpan().SequenceEqual(y.Bytes))
            .OrderBy(id => id.E).ThenBy(id => id.N).ToList();
}
