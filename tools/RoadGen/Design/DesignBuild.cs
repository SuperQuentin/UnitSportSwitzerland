namespace UnitSport.Tools.RoadGen.Design;

using System.Diagnostics;
using System.Text.Json;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Rewrite;

/// <summary>A finished tile of a build: the stage's records and their encoded <c>.road</c> bytes.</summary>
public sealed record BuiltTile(RoadTile Tile, byte[] Bytes);

/// <summary>How a design is built: the stage's block size (km per side, its halo a tile around) and the junction planner's mode.</summary>
/// <param name="CellM">The cells a design is planned on (m, #2123), overriding its <see cref="DesignArea.CellM"/>; 1000 = the km tiles.</param>
public sealed record DesignBuildOptions(int BlockSize = 6, bool NewJunctions = true, bool WriteJunctions = true, double? CellM = null, bool KerbParking = true,
    bool BikeCorrals = true);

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
    /// <summary>A design planned on cells (#2123): the cells' grid, and every finished cell (<see cref="Tiles"/> are them merged into km tiles).</summary>
    public CellRegion? Grid { get; init; }
    public IReadOnlyDictionary<TileId, BuiltTile>? Cells { get; init; }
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
        if (CellMOf(compiled.Design, options) < 1000) return RunCells(compiled, options, log, buildings, wanted, null);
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

    /// <summary>The cells a design is planned on (m): the options', else the design's, else the km tiles (1000).</summary>
    public static double CellMOf(RoadDesign design, DesignBuildOptions options) => options.CellM ?? design.Area.CellM ?? 1000;

    /// <summary>
    /// A design built on its cells (#2123): the stage on <see cref="GridUnits"/> over a <see cref="CellRegion"/>, in blocks of
    /// <see cref="DesignBuildOptions.BlockSize"/> km and a km of halo, as the km build; the finished cells merged into km tiles, the
    /// border marks on those. <paramref name="whole"/>: a context's whole design, whose cells its blocks hold (empty where the
    /// context has none), so every block plans in the whole build's frame (<see cref="SameBlocks"/>).
    /// </summary>
    private static DesignBuild RunCells(CompiledDesign compiled, DesignBuildOptions options, Action<string>? log, SharedBuildings? buildings,
        IReadOnlySet<TileId>? wanted, CellRegion? whole)
    {
        var clock = Stopwatch.StartNew();
        var lines = new List<string>();
        void Log(string s) { lines.Add(s); log?.Invoke(s); }
        double cellM = CellMOf(compiled.Design, options);
        var grid = CellRegion.Of(compiled, cellM);
        if (whole is not null)
            foreach (var cell in whole.Cells)
                if (!grid.Roads.ContainsKey(cell)) grid.Roads[cell] = [];
        var targets = grid.Roads.Keys.OrderBy(c => c.E).ThenBy(c => c.N).ToList();
        // the walls, density and footprints on the km building tiles, as the km build has them: a cell's own square holds every
        // building a km round it, so per cell they were worked out 16 times over at 250 m (the plane is LV95 here: one place either way)
        buildings = SharedBuildings.For(compiled, buildings);
        var stage = StageOptions(compiled, options) with { Halo = (int)Math.Ceiling(1000 / cellM), Decorate = null };
        var region = compiled.Region;
        var data = RegionData.From(OsmOverlayReader.Parse(MemoryRegion.Lines(region.OsmOverlay)), OsmNodesReader.Parse(MemoryRegion.Lines(region.OsmNodes)),
            region.Cantons, TileRewriter.ParseTramStops(MemoryRegion.Lines(region.TramStops)), Log, TileRewriter.ParseBusStops(region.TransitLines));
        var inputs = data.On(grid.Units, (e, n) => (e, n), (_, _, deg) => deg, (x, y) => (x, y), grid.RoadsOf, grid.GroundOver, grid.BuildingsOf,
            null, data.LoadGantries(stage, Log), buildings.Caches);
        var loop = new CellTileLoop(grid, targets, Math.Max(1, (int)Math.Round(options.BlockSize * 1000 / cellM)), wanted, inputs);
        var stats = TileRewriter.RunAlone(loop, stage, Log);
        var cells = loop.Output.ToDictionary(kv => kv.Key, kv => new BuiltTile(kv.Value.Tile, kv.Value.Bytes));
        var tiles = CellRegion.Merge(cells, grid, null, compiled.Zones.MarkBorders);
        return new DesignBuild
        {
            Compiled = compiled, Options = options, Tiles = tiles, Blocks = new Dictionary<(int, int), Block>(), Ran = [], Changed = new HashSet<TileId>(),
            Stats = stats, Elapsed = clock.Elapsed, Log = lines, Buildings = buildings, Grid = grid, Cells = cells,
        };
    }

    /// <summary>
    /// The stage's building caches (walls, density, footprints: <see cref="TileRewriter.BuildingCaches"/>) for a design's area and
    /// buildings (#2077): a rebuild over the same ones reads them instead of working them out again, the same answers to the bit.
    /// </summary>
    public sealed record SharedBuildings(string Key, TileRewriter.BuildingCaches Caches)
    {
        /// <summary><paramref name="earlier"/> when it is of the same area and buildings, else new caches over <paramref name="compiled"/>'s.</summary>
        public static SharedBuildings For(CompiledDesign compiled, SharedBuildings? earlier, CellRegion? cells = null)
        {
            var ctx = DesignJsonContext.Default;
            string key = JsonSerializer.Serialize(compiled.Design.Area, ctx.DesignArea) + JsonSerializer.Serialize(compiled.Design.Buildings, ctx.ListDesignBuilding)
                + (cells is null ? "" : "/cells " + cells.Units);
            return earlier is not null && earlier.Key == key ? earlier
                : new SharedBuildings(key, cells is null
                    ? new TileRewriter.BuildingCaches(MemoryTileLoop.BuildingsOf(compiled.Region), Geometry.Lv95Units.Instance)
                    : new TileRewriter.BuildingCaches(cells.BuildingsOf, cells.Units));
        }
    }

    /// <summary>The stage's options for an in-memory build: no paths, the design's cantons and border marks.</summary>
    public static TileRewriter.Options StageOptions(CompiledDesign compiled, DesignBuildOptions options) => new(
        BlockSize: options.BlockSize, NewJunctions: options.NewJunctions, WriteJunctions: options.WriteJunctions,
        Cantons: compiled.Cantons, Decorate: compiled.Zones.MarkBorders, KerbParking: options.KerbParking, BikeCorrals: options.BikeCorrals, Rules: compiled.Rules);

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

        if (Grid is not null && Cells is not null)
        {
            // (#2123) on the design's cells: the edit's cells, their context on the whole design's cells, those cells replaced and
            // the km tiles holding them merged again
            var nextGrid = CellRegion.Of(next, Grid.Units.CellM);
            edit.Resolve(Compiled, next, scope ?? DesignEdit.Scope.Default, DesignEdit.Grid.Cells(Grid.Units, edited.Area.Origin));
            Phase("scope");
            var contextOfCells = DesignCompiler.Compile(edit.Reduced(edited));
            Phase("context");
            var wantedCells = edit.Tiles.Where(nextGrid.Roads.ContainsKey).ToHashSet();
            var partOfCells = RunCells(contextOfCells, Options, log, Buildings, (scope ?? DesignEdit.Scope.Default).WantedOnly ? wantedCells : null, nextGrid);
            Phase("build");
            var cells = Cells.Where(c => nextGrid.Roads.ContainsKey(c.Key) && !edit.Tiles.Contains(c.Key)).ToDictionary(c => c.Key, c => c.Value);
            foreach (var id in wantedCells)
                cells[id] = partOfCells.Cells!.TryGetValue(id, out var built) ? built
                    : throw new InvalidOperationException($"rebuild: cell {id.E}-{id.N} has roads but its context built none (#2123)");
            var kmChanged = edit.Tiles.Select(nextGrid.KmOf).ToHashSet();
            var kmTiles = Tiles.Where(t => !kmChanged.Contains(t.Key) && cells.Keys.Any(c => nextGrid.KmOf(c) == t.Key)).ToDictionary(t => t.Key, t => t.Value);
            foreach (var (id, tile) in CellRegion.Merge(cells, nextGrid, kmChanged, next.Zones.MarkBorders)) kmTiles[id] = tile;
            Phase("merge");
            return new DesignBuild
            {
                Compiled = next, Options = Options, Tiles = kmTiles, Blocks = Blocks, Ran = [], Changed = kmChanged.Where(kmTiles.ContainsKey).ToHashSet(),
                Edit = edit, Part = partOfCells, Stats = partOfCells.Stats, Elapsed = clock.Elapsed, Log = partOfCells.Log,
                Buildings = partOfCells.Buildings, Phases = phases, Grid = nextGrid, Cells = cells,
            };
        }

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

    /// <summary>
    /// A preview of an edit (#2150): what <see cref="Preview"/> built (a build of its roads alone: <see cref="DesignBuild.Tiles"/>
    /// hold only their records, exported as any build is), the km tiles it stands in for (the old build's there is out of date
    /// until the exact rebuild lands), how many roads it planned, and how long it took.
    /// </summary>
    public sealed record PreviewBuild(DesignBuild Build, IReadOnlySet<TileId> Covers, int Roads, TimeSpan Elapsed)
    {
        public IReadOnlyDictionary<TileId, BuiltTile> Tiles => Build.Tiles;
    }

    /// <summary>
    /// <paramref name="edited"/>'s preview from this build (#2150): the changed roads and <paramref name="hops"/> streets round them
    /// built alone (<see cref="DesignEdit.ResolvePreview"/>), on this build's grid and building caches. **Not exact**: what lies
    /// beyond is left out, so its junctions at the edge may differ from a full build; draw it over <see cref="PreviewBuild.Covers"/>
    /// until <see cref="Rebuild"/>'s result lands, and never rebuild from it. Null where the edit changes nothing, or changes the
    /// area, ids, names or zones (a whole build: no preview).
    /// </summary>
    public PreviewBuild? Preview(RoadDesign edited, Action<string>? log = null, int hops = 1)
    {
        var clock = Stopwatch.StartNew();
        var next = DesignCompiler.Compile(edited);
        var edit = DesignEdit.Between(Compiled.Design, edited);
        if (edit.IsEmpty || edit.Zones || !SameFrame(Compiled.Design, edited)) return null;
        edit.ResolvePreview(Compiled, next, hops);
        var reduced = edit.Reduced(edited);
        var part = Run(DesignCompiler.Compile(reduced), Options, log, Buildings);
        return new PreviewBuild(part, edit.Tiles, reduced.Roads.Count, clock.Elapsed);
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
        a.Area.Origin == b.Area.Origin && a.Area.TilesE == b.Area.TilesE && a.Area.TilesN == b.Area.TilesN && a.Area.Ground == b.Area.Ground && a.Area.CellM == b.Area.CellM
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
        Diff(before.Design.BusStops ?? [], after.Design.BusStops ?? [], b => b.Id, (c, b) => [TileAt(c.Lv95(b.At))], ctx.DesignBusStop);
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
