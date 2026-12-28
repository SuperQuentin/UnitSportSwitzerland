using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Keeps decoded tiles in memory, so ground that is left and returned to is not read twice.
///
/// <para>
/// <see cref="IChunkSource"/> is the established seam — <see cref="NetworkChunkSource"/> already
/// decorates <see cref="LocalChunkSource"/> with the shipped → cache → server tiering — so this
/// slots in without any caller knowing.
/// </para>
///
/// <para>
/// It exists because <see cref="ChunkManager.EvaluateRings"/> unloads a tile once it drifts past
/// the rings and rebuilds it from disk on the way back. That is right for a player wandering off,
/// and wrong for a route that doubles back: <c>france.gpx</c> retreads <b>30.5%</b> of its own
/// ground, and a video export of it therefore decoded a third of its terrain twice for nothing.
/// It is also where the export prefetcher puts what it fetches ahead of the clock.
/// </para>
/// </summary>
public sealed partial class CachingChunkSource : IChunkSource
{
    private readonly IChunkSource _inner;
    private readonly long _budgetBytes;

    /// <summary>
    /// Cached entries, newest use last. A plain dictionary plus a tick counter rather than a
    /// linked list: eviction happens rarely and in bulk, so an O(n log n) sweep when the budget
    /// is exceeded costs less than maintaining order on every hit.
    /// </summary>
    private readonly Dictionary<(AssetSlot Slot, TileId Id), Entry> _entries = new();

    private readonly object _gate = new();
    private long _bytes;
    private long _tick;
    private long _epoch;   // bumped by Clear, so a fetch that straddles it is not cached

    public long CachedBytes { get { lock (_gate) return _bytes; } }
    public int CachedEntries { get { lock (_gate) return _entries.Count; } }
    public long Hits { get; private set; }
    public long Misses { get; private set; }

    public double HitRate => Hits + Misses == 0 ? 0 : (double)Hits / (Hits + Misses);

    private enum AssetSlot { Chunk, Coarse, Roads, Holes, Buildings, Cover, Trees, Water, Fields, Pistes }

    private sealed class Entry
    {
        public object? Value;      // null is a real answer: "this tile has none" (never for a grid: GetAsync)
        public long Bytes;
        public long LastUsed;
    }

    public CachingChunkSource(IChunkSource inner, long budgetBytes = 256L * 1024 * 1024)
    {
        _inner = inner;
        _budgetBytes = budgetBytes;
    }

    public Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default) =>
        _inner.LoadManifestAsync(ct);

    public Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Chunk, id, () => _inner.LoadChunkAsync(id, ct), Weigh);

    public Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Coarse, id, () => _inner.LoadCoarseChunkAsync(id, ct), Weigh);

    public Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Roads, id, () => _inner.LoadRoadsAsync(id, ct), Weigh);

    public Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Holes, id, () => _inner.LoadHolesAsync(id, ct),
            h => 64 + h.Count * 8L);

    /// <summary>Waits between asks for a tile's addresses after a failed fetch (#2712), the last one repeated.</summary>
    internal static readonly TimeSpan[] AddressRetry =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(8)];

    /// <summary>
    /// A tile's addresses once its source can say (#2712): asked again after each failed fetch, waiting
    /// <paramref name="retry"/> (default <see cref="AddressRetry"/>) between, until present, missing or cancelled. The tile's
    /// buildings wait for it only where #2672's rule needs the entrances, so server and client read the same kinds and doors.
    /// </summary>
    internal static async Task<AddressTile?> DefiniteAddressesAsync(IChunkSource source, TileId id, CancellationToken ct,
        TimeSpan[]? retry = null)
    {
        retry ??= AddressRetry;
        for (int attempt = 0; ; attempt++)
        {
            var answer = await source.LoadAddressesDefiniteAsync(id, ct).ConfigureAwait(false);
            if (answer.Known) return answer.Tile;
            await Task.Delay(retry[Math.Min(attempt, retry.Length - 1)], ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The tile's buildings, each floor lifted to the street in front of it (#2271, <see cref="FloorLift"/>). Done here, at
    /// the top of every peer's chain like the trees below, so the facades, doors, interiors and collision all agree.
    /// </summary>
    public Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Buildings, id, async () =>
            {
                var tile = await _inner.LoadBuildingsAsync(id, ct).ConfigureAwait(false);
                // a town block the cadastre files as a shed, garage or works is read as one (#2385), and a block of houses under
                // such a record wherever it stands, by the other buildings' entrances on it (#2672), before the lift reads its storeys
                if (tile != null)
                {
                    bool entrances = false;
                    WantsEntrances(tile, ref entrances);
                    var addresses = entrances ? await DefiniteAddressesAsync(_inner, id, ct).ConfigureAwait(false) : null;
                    ReadTownBlocks(id, tile, addresses);
                    // a terminal or a hangar by its apron stays a hall (#3036): the cover only where a big works could be one
                    bool airfield = false;
                    WantsAirfieldCover(id, tile, ref airfield);
                    if (airfield) TownWorks.NoteCover(tile, await LoadCoverAsync(id, ct).ConfigureAwait(false));
                }
                bool lift = false;
                LiftsFloors(ref lift);
                if (tile == null || !lift) return tile;
                // once per tile and session: a building tile the budget evicted comes back with the lifts it had
                bool known = false;
                KnownLifts(id, tile, ref known);
                if (known) return tile;
                var grid = await LoadChunkAsync(id, ct).ConfigureAwait(false);
                var roads = await LoadRoadsAsync(id, ct).ConfigureAwait(false);
                LiftFloors(id, tile, grid, roads);
                return tile;
            }, Weigh);

    // In CachingChunkSource.FloorLift.cs, which the unit tests leave out (FloorLift needs the mesh builders): without it
    // the tests' cache loads buildings as stored.
    partial void ReadTownBlocks(TileId id, BuildingTile tile, AddressTile? addresses);
    partial void WantsAirfieldCover(TileId id, BuildingTile tile, ref bool wanted);
    partial void WantsEntrances(BuildingTile tile, ref bool want);
    static partial void LiftsFloors(ref bool on);
    partial void KnownLifts(TileId id, BuildingTile tile, ref bool known);
    partial void LiftFloors(TileId id, BuildingTile tile, ChunkGrid? grid, RoadTile? roads);
    partial void ForgetLifts();

    public Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Cover, id, () => _inner.LoadCoverAsync(id, ct), c => c.LongLength + 32);

    public Task<WaterTile?> LoadWaterAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Water, id, () => _inner.LoadWaterAsync(id, ct),
            w => 64 + w.Level.LongLength * 4 + (w.FetchM?.LongLength ?? 0) * 4);

    /// <summary>
    /// The tile's trees, less those standing on a ski slope (#887): runs are cleared through the
    /// forest. Done here, at the top of every peer's chain, so the drawn trees, their colliders,
    /// gathering and the birds all agree.
    /// </summary>
    public Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Trees, id, async () =>
            {
                var trees = await _inner.LoadTreesAsync(id, ct).ConfigureAwait(false);
                if (trees is not { Count: > 0 } || await LoadPistesAsync(id, ct).ConfigureAwait(false) is not { } pistes) return trees;
                return trees.FindAll(t => !OnSlope(pistes, t));
            },
            t => 64 + t.Count * 17L);

    /// <summary>Inside a slope, not on its outer metre: trees still line the run.</summary>
    private static bool OnSlope(PisteTile pistes, TreeInstance t)
    {
        int col = (int)MathF.Round(t.X), row = (int)MathF.Round(t.Z);
        if ((uint)col >= PisteFormat.Size || (uint)row >= PisteFormat.Size) return false;
        int i = row * PisteFormat.Size + col;
        return pistes.Slot[i] != 0 && PisteFormat.MaskOf(pistes.Aux[i]) > 0.3f;
    }

    // One object for the whole region, read once at boot: nothing to cache.
    /// <summary>
    /// The horizon lattice, decoded once and shared: it is the whole region (megabytes, and the
    /// generated fill merged in), and the Battle Royale map and site search ask for it every match.
    /// Forgotten with the rest of the cache (<see cref="Invalidate"/>).
    /// </summary>
    public Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (_horizon is { IsFaulted: false, IsCanceled: false } cached) return cached;
            return _horizon = _inner.LoadHorizonAsync(CancellationToken.None);
        }
    }

    private Task<HorizonIndex?>? _horizon;

    /// <summary>Not cached: read once at boot and when a server sends its own.</summary>
    public Task<AirportIndex?> LoadAirportsAsync(CancellationToken ct = default) => _inner.LoadAirportsAsync(ct);
    public Task<IReadOnlyList<Format.Airports.AirportSite>> LoadAirportSitesAsync(CancellationToken ct = default) => _inner.LoadAirportSitesAsync(ct);

    public Task<LandingIndex?> LoadLandingsAsync(CancellationToken ct = default) => _inner.LoadLandingsAsync(ct);

    public Task<RopewayInfoIndex?> LoadRopewayInfoAsync(CancellationToken ct = default) => _inner.LoadRopewayInfoAsync(ct);

    public Task<byte[]?> LoadPoisAsync(CancellationToken ct = default) => _inner.LoadPoisAsync(ct);

    /// <summary>The tile's addresses (#2462): a few kilobytes, read when its buildings are furnished, not cached.</summary>
    public Task<AddressTile?> LoadAddressesAsync(TileId id, CancellationToken ct = default) => _inner.LoadAddressesAsync(id, ct);
    public Task<AddressAnswer> LoadAddressesDefiniteAsync(TileId id, CancellationToken ct = default) =>
        _inner.LoadAddressesDefiniteAsync(id, ct);

    /// <summary>The tile's farm fields (#494), cached like the trees (rings: 4 bytes a coordinate).</summary>
    public Task<List<FieldPolygon>?> LoadFieldsAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Fields, id, () => _inner.LoadFieldsAsync(id, ct),
            f => 64 + f.Sum(p => 48 + p.Rings.Sum(r => r.LongLength * 4 + 24)));

    /// <summary>The tile's ski slopes (#887): the two rasters (3 bytes a vertex) and the paths.</summary>
    public Task<PisteTile?> LoadPistesAsync(TileId id, CancellationToken ct = default) =>
        GetAsync(AssetSlot.Pistes, id, () => _inner.LoadPistesAsync(id, ct),
            t => 64 + t.Slot.LongLength * 3 + t.Records.Sum(r => 64 + r.Path.LongLength * 4));

    private static long Weigh(ChunkGrid g) => g.Heights.LongLength * 2 + 64;
    private static long Weigh(RoadTile t)
    {
        long n = 128;
        foreach (var s in t.Segments) n += s.Points.LongLength * 4 + 48;
        foreach (var j in t.Junctions) n += j.Vertices.LongLength * 4 + j.Indices.LongLength * 2 + 48;
        return n;
    }
    private static long Weigh(BuildingTile t)
    {
        long n = 128;
        foreach (var b in t.Buildings) n += b.Triangles.LongLength * 4 + 48;
        return n;
    }

    /// <summary>
    /// Serves from the cache or from the inner source.
    ///
    /// <para>
    /// Two loads of the same tile can race here and both fetch. That is deliberate: holding the
    /// lock across the await would serialise every worker behind whichever tile is slowest, and
    /// the duplicate is a wasted read, not a wrong answer. <c>ChunkManager</c> only builds a tile
    /// once at a time anyway, so it happens when the prefetcher and the rings meet in the middle.
    /// </para>
    /// </summary>
    private async Task<T?> GetAsync<T>(AssetSlot slot, TileId id, Func<Task<T?>> fetch,
        Func<T, long> weigh) where T : class
    {
        var key = (slot, id);
        long epoch;

        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var hit))
            {
                hit.LastUsed = ++_tick;
                Hits++;
                return (T?)hit.Value;
            }
            Misses++;
            epoch = _epoch;
        }

        var value = await fetch().ConfigureAwait(false);

        lock (_gate)
        {
            // fetched from a world that has since changed underneath (real tiles arriving where
            // generated ones were): the caller may still use it, but it must not outlive the
            // Clear or Invalidate
            if (epoch != _epoch) return value;
            // A missing grid is never "this tile has none": the rings only ask for tiles that exist, so
            // it is a fetch that could not happen yet (no server link, a timeout, a cancelled build).
            // Remembered, that tile's grid was never asked for again (#1816): a join from the menu
            // builds its spawn tile before the link is up, and the player never reached the ground.
            if (value == null && slot is AssetSlot.Chunk or AssetSlot.Coarse) return value;
            long bytes = value == null ? 32 : weigh(value);
            if (_entries.TryGetValue(key, out var existing)) _bytes -= existing.Bytes;
            _entries[key] = new Entry { Value = value, Bytes = bytes, LastUsed = ++_tick };
            _bytes += bytes;
            if (_bytes > _budgetBytes) Evict();
        }

        return value;
    }

    /// <summary>Drops the least recently used quarter, so eviction is rare rather than constant.</summary>
    private void Evict()
    {
        long target = _budgetBytes * 3 / 4;
        var order = _entries.OrderBy(kv => kv.Value.LastUsed).ToList();

        foreach (var (key, entry) in order)
        {
            if (_bytes <= target) break;
            _entries.Remove(key);
            _bytes -= entry.Bytes;
        }
    }

    /// <summary>
    /// Forgets everything, including whatever is still being fetched. For leaving a mode that
    /// warmed the cache for its own route, and for a world thrown away by a rebase.
    /// </summary>
    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            _bytes = 0;
            _epoch++;
        }
        ForgetLifts();
    }

    /// <summary>
    /// Forgets every asset of the tiles <paramref name="affected"/> selects (all of them when
    /// null) — real tiles arriving where generated ones were cached, and the generated tiles
    /// round them whose blend just changed. Nothing in flight is cached either, whichever tile it
    /// is for: telling those apart would mean keeping the predicate for ever.
    /// </summary>
    public void Invalidate(Func<TileId, bool>? affected)
    {
        lock (_gate) _horizon = null;
        if (affected == null) { Clear(); return; }
        lock (_gate)
        {
            var drop = _entries.Keys.Where(k => affected(k.Id)).ToList();
            foreach (var key in drop)
            {
                _bytes -= _entries[key].Bytes;
                _entries.Remove(key);
            }
            _epoch++;
        }
    }
}
