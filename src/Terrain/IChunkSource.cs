using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>
/// Where chunk data comes from. LocalChunkSource reads shipped files today; an
/// HttpChunkSource can serve all of Switzerland from a CDN later without touching
/// anything else in the game.
/// </summary>
public interface IChunkSource
{
    Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default);

    /// <summary>Returns null when the tile does not exist in this source.</summary>
    Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default);

    /// <summary>
    /// The decimated companion tile, for rings that render one vertex in ten or twenty.
    ///
    /// <para>
    /// Null both when the tile does not exist and when the region was built before coarse tiles
    /// did; the caller falls back to <see cref="LoadChunkAsync"/>, which is correct in either
    /// case and simply reads 490 KB to use 5 of them.
    /// </para>
    /// </summary>
    Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default);

    /// <summary>Roads/railways for a tile; null when the tile has no road file.</summary>
    Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default);

    /// <summary>
    /// Terrain quads to omit (tunnel portals). Empty for the vast majority of tiles.
    /// </summary>
    Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default);

    /// <summary>Buildings for a tile; null when the tile has none.</summary>
    Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default);

    /// <summary>Ground-cover raster for a tile; null when unclassified.</summary>
    Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default);

    /// <summary>
    /// The tile's still water (#299): level per 2 m sample, NaN where dry, optional fetch. Null when
    /// the source has no water layer for it; the runtime then derives the legacy layer from the
    /// cover raster (<see cref="WaterLayer.FromCover"/>). The preprocessor's water file (#298)
    /// answers here; decorators forward it.
    /// </summary>
    Task<WaterTile?> LoadWaterAsync(TileId id, CancellationToken ct = default) => Task.FromResult<WaterTile?>(null);

    /// <summary>Tree instances for a tile; null when the tile has none.</summary>
    Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default);

    /// <summary>
    /// The region-wide far-horizon lattice (<c>horizon.bin</c>); null when the region was built
    /// before it existed, in which case the world simply ends at the last LOD ring as it used to.
    /// </summary>
    Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default);

    /// <summary>
    /// The region's boat landings and harbour jetties (#377, <c>landings.json</c>); null when the
    /// region has none or was built before them. Decorators forward it.
    /// </summary>
    Task<LandingIndex?> LoadLandingsAsync(CancellationToken ct = default) => Task.FromResult<LandingIndex?>(null);

    /// <summary>
    /// The region's OSM aerialways (#915, <c>ropeways.json</c>): the lifts' types, speeds, seats and
    /// names. Null when the region was built without them. Not tile-scoped: a client syncs it once.
    /// </summary>
    Task<RopewayInfoIndex?> LoadRopewayInfoAsync(CancellationToken ct = default) => Task.FromResult<RopewayInfoIndex?>(null);

    /// <summary>
    /// The region's points of interest (#1224, <c>pois.bin</c>, <see cref="PoiFile"/>), raw; null when the
    /// region was built without them. Not tile-scoped: a client syncs it once. Decorators forward it.
    /// </summary>
    Task<byte[]?> LoadPoisAsync(CancellationToken ct = default) => Task.FromResult<byte[]?>(null);

    /// <summary>
    /// The region's airports and their stands (#422, <c>airports.json</c>); null when the region has
    /// none. Only the deciding peer reads it (the server, or a client offline): it is not streamed.
    /// Decorators forward it.
    /// </summary>
    Task<AirportIndex?> LoadAirportsAsync(CancellationToken ct = default) => Task.FromResult<AirportIndex?>(null);

    /// <summary>
    /// The region's airports' networks (#2580, <c>airport_site_*.json</c>), none where it has none; read through
    /// <see cref="World.AirportSites.LoadAsync"/>, which adds the other region folders'. Decorators forward it.
    /// </summary>
    Task<IReadOnlyList<Format.Airports.AirportSite>> LoadAirportSitesAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Format.Airports.AirportSite>>([]);

    /// The tile's farm fields (#494, <c>fields_E_N.fld</c>, <see cref="FieldFormat"/>); null when the
    /// tile has none or the source has no field layer. Decorators forward it; a network client streams
    /// it like the cover (<c>AssetKind.Fields</c>).
    /// </summary>
    Task<List<FieldPolygon>?> LoadFieldsAsync(TileId id, CancellationToken ct = default) => Task.FromResult<List<FieldPolygon>?>(null);

    /// <summary>
    /// The tile's addresses (#2462, <see cref="AddressFormat"/>): the GWR entrances' house numbers and streets, for the street
    /// signs. Null where the tile has none or the source has no address layer. Decorators forward it; a network client reads its
    /// local files only (no streamed asset kind yet).
    /// </summary>
    Task<AddressTile?> LoadAddressesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<AddressTile?>(null);
    /// <summary>
    /// The tile's addresses as a definite answer (#2712): present, or missing (<see cref="AddressAnswer.Known"/> with no tile),
    /// or not known yet, a fetch that failed, which the caller asks again. A load that changes what a tile builds (#2672's
    /// blocks of houses: kinds, storeys, doors) reads this one, so a client never takes a lost fetch for the server having
    /// none. A local source's absent file is missing; a network source and the decorators over it say which it was.
    /// </summary>
    async Task<AddressAnswer> LoadAddressesDefiniteAsync(TileId id, CancellationToken ct = default) =>
        new(await LoadAddressesAsync(id, ct).ConfigureAwait(false), true);
    /// <summary>
    /// The tile's ski slopes (#887, <c>pistes_E_N.pst</c>, <see cref="PisteFormat"/>); null when no slope
    /// touches the tile or the source has no slope layer. Decorators forward it; a network client
    /// streams it (<c>AssetKind.Pistes</c>).
    /// </summary>
    Task<PisteTile?> LoadPistesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<PisteTile?>(null);
}

/// <summary>
/// An address load's answer (#2712): <see cref="Tile"/> when the tile has addresses; <see cref="Known"/> with no tile when it
/// has none; not <see cref="Known"/> when a fetch failed and nothing can be said yet.
/// </summary>
public readonly record struct AddressAnswer(AddressTile? Tile, bool Known);
