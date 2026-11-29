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
    /// <summary>The tiles a rebuild replaced (every tile when it built whole, none for a full build).</summary>
    public required IReadOnlySet<TileId> Changed { get; init; }
    /// <summary>A rebuild's edit: what changed, what it reaches, the context planned again (null for a full build).</summary>
    public DesignEdit? Edit { get; init; }
    /// <summary>A rebuild's build of its context alone (null for a full build or one built whole).</summary>
    public DesignBuild? Part { get; init; }
    /// <summary>The building caches this build read and filled, for the next rebuild (#2077).</summary>
    public SharedBuildings? Buildings { get; init; }
    /// <summary>A rebuild's phases and their milliseconds (compile, diff, scope, context, build).</summary>
    public IReadOnlyList<(string Name, double Ms)> Phases { get; init; } = [];
    public required TileRewriter.Stats Stats { get; init; }
    public required TimeSpan Elapsed { get; init; }
    /// <summary>The stage's numbers and lines, as a file run logs them.</summary>
    public required IReadOnlyList<string> Log { get; init; }

    /// <summary>The finished tiles in id order.</summary>
    public RoadTile[] RoadTiles => Tiles.OrderBy(t => t.Key.E).ThenBy(t => t.Key.N).Select(t => t.Value.Tile).ToArray();

    /// <summary>The design built whole.</summary>
    public static DesignBuild Run(RoadDesign design, DesignBuildOptions? options = null, Action<string>? log = null) =>
        Run(DesignCompiler.Compile(design), options ?? new(), log);

    /// <param name="buildings">The building caches of an earlier build of the same area and buildings (#2077); null = new ones.</param>
    /// <param name="wanted">The tiles to finish (null = every tile with roads); the others are context, planned as far as those need them.</param>
    public static DesignBuild Run(CompiledDesign compiled, DesignBuildOptions options, Action<string>? log = null, SharedBuildings? buildings = null,
        IReadOnlySet<TileId>? wanted = null)
    {
        var clock = Stopwatch.StartNew();
        var lines = new List<string>();
        void Log(string s) { lines.Add(s); log?.Invoke(s); }
        buildings = SharedBuildings.For(compiled, buildings);
        var loop = new MemoryTileLoop(compiled.Region, StageOptions(compiled, options), Log, shared: buildings.Caches, wanted: wanted);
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
            Buildings = buildings,
        };
    }

    /// <summary>
    /// The stage's building caches (walls, density, footprints: <see cref="TileRewriter.BuildingCaches"/>) for a design's area and
    /// buildings (#2077): a rebuild over the same ones reads them instead of working them out again, the same answers to the bit.
    /// </summary>
    public sealed record SharedBuildings(string Key, TileRewriter.BuildingCaches Caches)
    {
        /// <summary><paramref name="earlier"/> when it is of the same area and buildings, else new caches over <paramref name="compiled"/>'s.</summary>
        public static SharedBuildings For(CompiledDesign compiled, SharedBuildings? earlier)
        {
            var ctx = DesignJsonContext.Default;
            string key = JsonSerializer.Serialize(compiled.Design.Area, ctx.DesignArea) + JsonSerializer.Serialize(compiled.Design.Buildings, ctx.ListDesignBuilding);
            return earlier is not null && earlier.Key == key ? earlier
                : new SharedBuildings(key, new TileRewriter.BuildingCaches(MemoryTileLoop.BuildingsOf(compiled.Region), Geometry.Lv95Units.Instance));
        }
    }

    /// <summary>The stage's options for an in-memory build: no paths, the design's cantons and border marks.</summary>
    public static TileRewriter.Options StageOptions(CompiledDesign compiled, DesignBuildOptions options) => new(
        BlockSize: options.BlockSize, NewJunctions: options.NewJunctions, WriteJunctions: options.WriteJunctions,
        Cantons: compiled.Cantons, Decorate: compiled.Zones.MarkBorders);

    /// <summary>
    /// <paramref name="edited"/> built from this build (#2077): only the roads the edit reaches are planned again, every other tile is
    /// kept. The edit's <see cref="DesignEdit"/> names the tiles whose bytes it may change (the roads a few hops of the road graph from
    /// what changed, old and new) and the roads those tiles are planned from (every road near them and a few hops beyond); that
    /// context is built alone, as a design of its own on the same blocks, and its tiles replace those. A change to the area, ids,
    /// names or zones builds it whole. The result equals a full
    /// build of <paramref name="edited"/> (<c>--design-check</c> checks every edit kind and a sweep of edits).
    /// </summary>
    public DesignBuild Rebuild(RoadDesign edited, Action<string>? log = null, DesignEdit.Scope? scope = null)
    {
        var clock = Stopwatch.StartNew();
        var phases = new List<(string, double)>();
        double last = 0;
        void Phase(string name) { double now = clock.Elapsed.TotalMilliseconds; phases.Add((name, now - last)); last = now; }
        var next = DesignCompiler.Compile(edited);
        Phase("compile");
        var edit = DesignEdit.Between(Compiled.Design, edited);
        Phase("diff");
        if (!SameFrame(Compiled.Design, edited) || edit.Zones) return Whole(next, edit, clock, log);
        var wanted = new HashSet<TileId>(next.Region.RoadTiles.Where(next.Region.RawRoads.ContainsKey));
        if (edit.IsEmpty)
            return new DesignBuild
            {
                Compiled = next, Options = Options, Tiles = Tiles, Blocks = Blocks, Ran = [], Changed = new HashSet<TileId>(), Edit = edit,
                Stats = Stats, Elapsed = clock.Elapsed, Log = [], Buildings = Buildings,
            };

        edit.Resolve(Compiled, next, scope ?? DesignEdit.Scope.Default);
        Phase("scope");
        var context = DesignCompiler.Compile(edit.Reduced(edited));
        SameBlocks(context.Region, next.Region);
        Phase("context");
        var part = Run(context, Options, log, Buildings, (scope ?? DesignEdit.Scope.Default).WantedOnly ? edit.Tiles : null);
        Phase("build");

        var tiles = Tiles.Where(t => wanted.Contains(t.Key) && !edit.Tiles.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value);
        foreach (var id in edit.Tiles)
            if (wanted.Contains(id))
                tiles[id] = part.Tiles.TryGetValue(id, out var built) ? built
                    : throw new InvalidOperationException($"rebuild: tile {id.E}-{id.N} has roads but its context built none (#2077)");
        return new DesignBuild
        {
            Compiled = next, Options = Options, Tiles = tiles, Blocks = Blocks, Ran = part.Ran,
            Changed = edit.Tiles.Where(wanted.Contains).ToHashSet(), Edit = edit, Part = part, Stats = part.Stats, Elapsed = clock.Elapsed, Log = part.Log,
            Buildings = part.Buildings, Phases = phases,
        };
    }

    /// <summary>
    /// The context's region given an empty raw tile wherever the whole design has roads and the context none (#2077), in the whole
    /// design's order: its blocks then hold the whole build's tiles, so each is planned in the same frame (<c>BlockFrame.Over</c>,
    /// centred on its tiles; a road 3 km off moved a bike path's vertices by a rounding when its tile was left out).
    /// </summary>
    private static void SameBlocks(MemoryRegion context, MemoryRegion whole)
    {
        foreach (var id in whole.RoadTiles)
            if (whole.RawRoads.ContainsKey(id) && !context.RawRoads.ContainsKey(id))
            {
                using var ms = new MemoryStream();
                RoadCodec.Encode(new RoadTile { Id = id, Segments = [] }, ms);
                context.RawRoads[id] = (ms.ToArray(), null);
            }
        context.RoadTiles.Clear();
        context.RoadTiles.AddRange(whole.RoadTiles);
    }

    /// <summary>A rebuild that builds the edited design whole.</summary>
    private DesignBuild Whole(CompiledDesign next, DesignEdit edit, Stopwatch clock, Action<string>? log)
    {
        var whole = Run(next, Options, log, Buildings);
        return new DesignBuild
        {
            Compiled = next, Options = Options, Tiles = whole.Tiles, Blocks = whole.Blocks, Ran = whole.Ran, Changed = whole.Tiles.Keys.ToHashSet(),
            Edit = edit, Stats = whole.Stats, Elapsed = clock.Elapsed, Log = whole.Log, Buildings = whole.Buildings,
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
