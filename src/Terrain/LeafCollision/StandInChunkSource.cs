using UnitSport.Terrain.Format;

namespace UnitSport.Terrain.Leaves;

/// <summary>
/// A chunk source that also answers a leaf's stand-in tile (#1510, <see cref="LeafStandIn"/>): its grid, roads,
/// buildings and trees as the leaf's <see cref="LeafStand"/> holds them, so what loads a tile by its name (an
/// interior's building, a venue's roads) loads a leaf's the same way. Every real tile goes to the source underneath.
/// Goes with step D, when the systems ask leaves themselves.
/// </summary>
public sealed class StandInChunkSource(IChunkSource inner, Func<CubeKey, LeafStand?> stands, Func<CubeKey, CubeLeafContent?> leaves) : IChunkSource
{
    public IChunkSource Inner { get; } = inner;

    private Task<LeafStand?> Stand(CubeKey leaf, CancellationToken ct) => Task.Run(() => stands(leaf), ct);

    /// <summary>A leaf's whole stand-in by its name; null for a real tile, or a leaf that is not there.</summary>
    public async Task<LeafStand?> StandAsync(TileId id, CancellationToken ct = default) => LeafStandIn.TryLeaf(id, out var leaf) ? await Stand(leaf, ct) : null;

    /// <summary>A leaf's own content with its stand-in (the herds', #3279); null for a real tile, or a leaf that is not there.</summary>
    public async Task<(CubeLeafContent Leaf, LeafStand Stand)?> LeafAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.TryLeaf(id, out var leaf) && await Stand(leaf, ct).ConfigureAwait(false) is { } stand && leaves(leaf) is { } content ? (content, stand) : null;

    public Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default) => Inner.LoadManifestAsync(ct);

    // the grid the leaf's buildings were planned on (LeafStand.PlanGrid, #2673): what loads a tile by its name plans its doors
    // again, and finds the leaf's own; it differs from the walked ground only on paving the grade moved, never at a facade's foot
    public async Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.TryLeaf(id, out var leaf) ? (await Stand(leaf, ct))?.PlanGrid : await Inner.LoadChunkAsync(id, ct);

    public async Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.TryLeaf(id, out var leaf) ? (await Stand(leaf, ct))?.PlanGrid.Decimate(ChunkFormat.CoarseStride) : await Inner.LoadCoarseChunkAsync(id, ct);

    public async Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.TryLeaf(id, out var leaf) ? (await Stand(leaf, ct))?.Roads : await Inner.LoadRoadsAsync(id, ct);

    public async Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.TryLeaf(id, out var leaf) ? (await Stand(leaf, ct))?.Buildings : await Inner.LoadBuildingsAsync(id, ct);

    // a leaf's holes and cover are on its lattice, not a tile's grid: none through a tile name
    public Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.IsStandIn(id) ? Task.FromResult<HashSet<int>?>(null) : Inner.LoadHolesAsync(id, ct);

    public Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.IsStandIn(id) ? Task.FromResult<byte[]?>(null) : Inner.LoadCoverAsync(id, ct);

    public Task<WaterTile?> LoadWaterAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.IsStandIn(id) ? Task.FromResult<WaterTile?>(null) : Inner.LoadWaterAsync(id, ct);

    public async Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return await Inner.LoadTreesAsync(id, ct);
        var content = await Task.Run(() => leaves(leaf), ct);
        return content?.Trees is { } trees ? LeafStandIn.Trees(trees) : null;
    }

    public Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default) => Inner.LoadHorizonAsync(ct);
    public Task<LandingIndex?> LoadLandingsAsync(CancellationToken ct = default) => Inner.LoadLandingsAsync(ct);
    public Task<RopewayInfoIndex?> LoadRopewayInfoAsync(CancellationToken ct = default) => Inner.LoadRopewayInfoAsync(ct);
    public Task<byte[]?> LoadPoisAsync(CancellationToken ct = default) => Inner.LoadPoisAsync(ct);
    public Task<AirportIndex?> LoadAirportsAsync(CancellationToken ct = default) => Inner.LoadAirportsAsync(ct);
    public Task<IReadOnlyList<Format.Airports.AirportSite>> LoadAirportSitesAsync(CancellationToken ct = default) => Inner.LoadAirportSitesAsync(ct);

    /// <summary>A leaf's addresses (#2707, <see cref="AddressesOnLeaf"/>): its own section's, else the region's LV95 files' beneath; a real tile's from beneath.</summary>
    public async Task<AddressTile?> LoadAddressesAsync(TileId id, CancellationToken ct = default) =>
        (await LeafAddressesAsync(id, definite: false, ct).ConfigureAwait(false)).Tile;

    /// <summary>
    /// The same as a definite answer (#2712): a leaf's own section is known; read from the LV95 files beneath, it is known
    /// only when every one of them is, so an earth client never takes a lost fetch for a leaf without doors.
    /// </summary>
    public Task<AddressAnswer> LoadAddressesDefiniteAsync(TileId id, CancellationToken ct = default) =>
        LeafAddressesAsync(id, definite: true, ct);

    private async Task<AddressAnswer> LeafAddressesAsync(TileId id, bool definite, CancellationToken ct)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf))
            return definite ? await Inner.LoadAddressesDefiniteAsync(id, ct).ConfigureAwait(false)
                : new(await Inner.LoadAddressesAsync(id, ct).ConfigureAwait(false), true);
        if ((await Task.Run(() => leaves(leaf), ct).ConfigureAwait(false))?.Addresses is { } own)
            return new(AddressesOnLeaf.OfSection(leaf, own), true);
        var on = await Task.Run(() => new SourceOnLeaf(LeafFrames.Swiss, leaf, Lv95Source.Instance), ct).ConfigureAwait(false);
        return await AddressesOnLeaf.FromFilesAsync(on, async t => definite ? await Inner.LoadAddressesDefiniteAsync(t, ct).ConfigureAwait(false)
            : new(await Inner.LoadAddressesAsync(t, ct).ConfigureAwait(false), true)).ConfigureAwait(false);
    }

    public Task<List<FieldPolygon>?> LoadFieldsAsync(TileId id, CancellationToken ct = default) =>
        LeafStandIn.IsStandIn(id) ? Task.FromResult<List<FieldPolygon>?>(null) : Inner.LoadFieldsAsync(id, ct);

    /// <summary>A leaf's ski slopes on its stand-in's 1 m grid (#1735, <see cref="LeafStandIn.Pistes"/>); a real tile's from beneath.</summary>
    public async Task<PisteTile?> LoadPistesAsync(TileId id, CancellationToken ct = default)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return await Inner.LoadPistesAsync(id, ct);
        var content = await Task.Run(() => leaves(leaf), ct);
        if (content?.Pistes is not { Records.Count: > 0 } pistes) return null;
        var stand = await Stand(leaf, ct);
        return stand == null ? null : LeafStandIn.Pistes(pistes, id, (1 << content.Bits) + 1, stand.Nearest);
    }

    /// <summary>
    /// A leaf's cover (<see cref="CoverClass"/>) at its stand-in's 2 m samples, <see cref="WaterTile.Size"/> a side: the class of the lattice
    /// vertex nearest each, <see cref="CoverClass.Open"/> off the leaf; null for a real tile or a leaf without cover (#3370).
    /// </summary>
    public async Task<byte[]?> LoadLeafCoverAsync(TileId id, CancellationToken ct = default)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return null;
        if ((await Task.Run(() => leaves(leaf), ct))?.Cover is not { } cover || await Stand(leaf, ct) is not { } stand) return null;
        return Array.ConvertAll(stand.Nearest, k => k >= 0 && k < cover.Length ? cover[k] : (byte)CoverClass.Open);
    }

    /// <summary>
    /// A leaf's still water as its stand-in's 2 m layer (#1735, <see cref="LeafStandIn.Water"/>, levels and bed in the
    /// stand-in's frame), as the leaf's furnishing draws it; null for a real tile, a dry leaf or one not prepared.
    /// What a tile's water layer (<c>ChunkManager.LoadWaterLayerAsync</c>) is to an LV95 tile: the marina's berths read it.
    /// </summary>
    public async Task<WaterLayer?> LoadLeafWaterAsync(TileId id, CancellationToken ct = default)
    {
        if (!LeafStandIn.TryLeaf(id, out var leaf)) return null;
        var content = await Task.Run(() => leaves(leaf), ct);
        if (content?.Water is not { } water || content.Heights is not { } heights) return null;
        var stand = await Stand(leaf, ct);
        return stand == null ? null
            : LeafStandIn.Water(water, LeafFrames.Swiss.TransformOf(leaf), (1 << heights.Bits) + 1, stand.Nearest, stand.Grid);
    }
}
