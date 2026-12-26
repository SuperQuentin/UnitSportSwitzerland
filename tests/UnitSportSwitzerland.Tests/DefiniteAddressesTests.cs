using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2712: a tile whose buildings #2672's blocks-of-houses rule reads waits for a definite address answer
/// (<see cref="CachingChunkSource.DefiniteAddressesAsync"/>), so a client whose fetch failed once reads the same kinds,
/// storeys and doors as the server, and a tile that has no address file is not held up.
/// </summary>
public class DefiniteAddressesTests
{
    private static readonly TileId Coppet = new(2504, 1130);
    private static readonly TimeSpan[] Quick = [TimeSpan.FromMilliseconds(1)];

    /// <summary>
    /// The network source's two answers when it has nothing: <see cref="Fails"/> failed fetches first (not known), then the
    /// tile, or the server's "missing" when <see cref="Tile"/> is null. <see cref="LoadAddressesAsync"/> is the old null for both.
    /// </summary>
    private sealed class FlakySource : IChunkSource
    {
        public int Fails, Asks;
        public AddressTile? Tile;

        public Task<AddressTile?> LoadAddressesAsync(TileId id, CancellationToken ct = default) =>
            Task.FromResult(Asks++ < Fails ? null : Tile);
        public Task<AddressAnswer> LoadAddressesDefiniteAsync(TileId id, CancellationToken ct = default) =>
            Task.FromResult(Asks++ < Fails ? new AddressAnswer(null, false) : new AddressAnswer(Tile, true));

        public Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default) => Task.FromResult<ChunkGrid?>(null);
        public Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default) => Task.FromResult<ChunkGrid?>(null);
        public Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default) => Task.FromResult<RoadTile?>(null);
        public Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default) => Task.FromResult(new TerrainManifest());
        public Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<HashSet<int>?>(null);
        public Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default) => Task.FromResult<BuildingTile?>(null);
        public Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default) => Task.FromResult<byte[]?>(null);
        public Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<List<TreeInstance>?>(null);
        public Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default) => Task.FromResult<HorizonIndex?>(null);
    }

    /// <summary>A row of houses the GWR files as a 14 m annex, with two other houses' doors on its street side.</summary>
    private static BuildingTile Row() => new()
    {
        Id = Coppet,
        Buildings =
        [
            new Building
            {
                Kind = BuildingKind.Annex, Egid = 280016782, MinY = 400f, MaxY = 414f,
                Triangles =
                [
                    100, 414, 100, 180, 414, 100, 100, 414, 120,
                    180, 414, 100, 180, 414, 120, 100, 414, 120,
                ],
            },
        ],
    };

    private static AddressTile Doors() => new()
    {
        Streets = ["Grand-Rue"],
        Entrances = [new(808001, 0, "2", 110f, 100.6f), new(808002, 0, "4", 130f, 100.6f)],
    };

    [Fact]
    public async Task A_fetch_that_fails_once_reads_the_same_kinds_as_one_that_succeeds_at_once()
    {
        TownBlocks.Off = false;
        var flaky = new FlakySource { Fails = 1, Tile = Doors() };
        var steady = new FlakySource { Tile = Doors() };

        var late = await CachingChunkSource.DefiniteAddressesAsync(flaky, Coppet, default, Quick);
        var once = await CachingChunkSource.DefiniteAddressesAsync(steady, Coppet, default, Quick);
        Assert.Equal(2, flaky.Asks);
        Assert.Equal(1, steady.Asks);

        var a = Row(); var b = Row();
        TownBlocks.Apply(a, late);
        TownBlocks.Apply(b, once);
        Assert.Equal(BuildingKind.Other, a.Buildings[0].Kind);
        Assert.Equal(b.Buildings[0].Kind, a.Buildings[0].Kind);

        // before #2712: the failed fetch's null read as "no addresses", and the client kept the annex the server read again
        var old = Row();
        TownBlocks.Apply(old, await new FlakySource { Fails = 1, Tile = Doors() }.LoadAddressesAsync(Coppet));
        Assert.Equal(BuildingKind.Annex, old.Buildings[0].Kind);
    }

    [Fact]
    public async Task A_tile_with_no_address_file_is_not_held_up()
    {
        var missing = new FlakySource();
        Assert.Null(await CachingChunkSource.DefiniteAddressesAsync(missing, Coppet, default, Quick));
        Assert.Equal(1, missing.Asks);
        // a local source's absent file is missing, by the interface's default
        IChunkSource local = new NoAddressLayerSource();
        Assert.Equal(new AddressAnswer(null, true), await local.LoadAddressesDefiniteAsync(Coppet));
    }

    [Fact]
    public async Task A_load_that_is_given_up_stops_asking()
    {
        var never = new FlakySource { Fails = int.MaxValue };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            CachingChunkSource.DefiniteAddressesAsync(never, Coppet, cts.Token, Quick));
    }

    [Fact]
    public async Task An_earth_leaf_read_from_the_files_beneath_is_known_only_once_they_all_are()
    {
        // #2707 reads a leaf without its own section from the LV95 files under it: a lost fetch of one is no leaf without doors
        double e = 2_504_080, n = 1_130_191;   // Coppet
        var leaf = Terrain.Leaves.SourceOnLeaf.LeafOf(Lv95Source.Instance, e, n);
        var (x, z) = Coppet.Local(e, n);
        var inner = new FlakySource
        {
            Fails = 1,
            Tile = new AddressTile { Id = Coppet, Streets = ["Grand-Rue"], Entrances = [new(808001, 0, "2", (float)x, (float)z)] },
        };
        var on = new Terrain.Leaves.SourceOnLeaf(Terrain.Leaves.LeafFrames.Swiss, leaf, Lv95Source.Instance);
        // Coppet's file is lost once, then comes; the leaf's other files have none
        Task<AddressAnswer> Load(TileId t) => t == Coppet ? inner.LoadAddressesDefiniteAsync(t) : Task.FromResult(new AddressAnswer(null, true));
        Assert.False((await Terrain.Leaves.AddressesOnLeaf.FromFilesAsync(on, Load)).Known);   // the first fetch was lost
        var answer = await Terrain.Leaves.AddressesOnLeaf.FromFilesAsync(on, Load);
        Assert.True(answer.Known);
        Assert.Equal(808001u, Assert.Single(answer.Tile!.Entrances).Egid);
        Assert.Equal(Terrain.Leaves.LeafStandIn.Id(leaf), answer.Tile.Id);
    }

    /// <summary>A source with no address layer: the interface's own address answers.</summary>
    private sealed class NoAddressLayerSource : IChunkSource
    {
        public Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default) => Task.FromResult<ChunkGrid?>(null);
        public Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default) => Task.FromResult<ChunkGrid?>(null);
        public Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default) => Task.FromResult<RoadTile?>(null);
        public Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default) => Task.FromResult(new TerrainManifest());
        public Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<HashSet<int>?>(null);
        public Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default) => Task.FromResult<BuildingTile?>(null);
        public Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default) => Task.FromResult<byte[]?>(null);
        public Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default) => Task.FromResult<List<TreeInstance>?>(null);
        public Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default) => Task.FromResult<HorizonIndex?>(null);
    }
}
