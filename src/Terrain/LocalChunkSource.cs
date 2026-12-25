using Godot;
using UnitSport.Terrain.Format;

namespace UnitSport.Terrain;

/// <summary>Reads .terr chunks + manifest.json from a local directory.</summary>
public sealed class LocalChunkSource : IChunkSource
{
    private readonly string _dir;

    /// <summary>
    /// The Earth leaves' folder beside <see cref="_dir"/> (#2680), for the region-wide files alone (places to find, landings,
    /// airports, lifts): a downloaded region has them there and nothing in the chunk folder. Null for any folder but the
    /// game's own, and in the flat world.
    /// </summary>
    private readonly string? _leafDir;

    public LocalChunkSource(string dir)
    {
        _dir = dir;
        if (string.IsNullOrEmpty(dir) || Core.GameSettings.Current.Frame != Core.WorldFrame.Earth) return;
        string leaves = Core.TerrainPaths.FindLeafDir();
        if (Map.Paths.SamePath(dir, Core.TerrainPaths.FindChunkDir()) && !Map.Paths.SamePath(dir, leaves)) _leafDir = leaves;
    }

    /// <summary>A region-wide file from the chunk folder and from the leaf folder, as one.</summary>
    private async Task<T?> Both<T>(Func<string, Task<T?>> read, Func<T?, T?, T?> merge) where T : class =>
        merge(await read(_dir).ConfigureAwait(false), _leafDir == null ? null : await read(_leafDir).ConfigureAwait(false));

    /// <summary>
    /// Reads manifest.json, or returns an empty manifest when there is none.
    ///
    /// <para>
    /// A fresh clone has no <c>terrain_chunks/</c> at all — the generated data is 5.3 GB and
    /// is not in the repository — so "no manifest" is an ordinary state, not an error. An
    /// empty manifest is the truthful answer: this source has no tiles. The caller decides
    /// what to do about it, and with a server to join the answer is "nothing, it will all
    /// stream".
    /// </para>
    /// </summary>
    public async Task<TerrainManifest> LoadManifestAsync(CancellationToken ct = default)
    {
        string path = Path.Combine(_dir, "manifest.json");

        if (!File.Exists(path))
        {
            GD.PushWarning($"[terrain] no manifest at {path}; this copy has no terrain data");
            return new TerrainManifest();
        }

        try
        {
            string json = await File.ReadAllTextAsync(path, ct);
            return TerrainManifest.FromJson(json).UseFormat();
        }
        catch (Exception e)
        {
            // A truncated or half-written manifest should not take the boot down either.
            GD.PushError($"[terrain] {path} could not be read: {e.Message}");
            return new TerrainManifest();
        }
    }

    public Task<ChunkGrid?> LoadChunkAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, ChunkFormat.ChunkFileName(id));
            if (!File.Exists(path)) return (ChunkGrid?)null;
            using var fs = File.OpenRead(path);
            return ChunkCodec.Decode(fs);
        }, ct);
    }

    public Task<ChunkGrid?> LoadCoarseChunkAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, ChunkFormat.CoarseFileName(id));
            if (!File.Exists(path)) return (ChunkGrid?)null;
            using var fs = File.OpenRead(path);
            return ChunkCodec.Decode(fs);
        }, ct);
    }

    public Task<HashSet<int>?> LoadHolesAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, HoleFormat.FileName(id));
            if (!File.Exists(path)) return (HashSet<int>?)null;
            using var fs = File.OpenRead(path);
            return HoleFormat.Decode(fs);
        }, ct);
    }

    public Task<BuildingTile?> LoadBuildingsAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, BuildingFormat.FileName(id));
            if (!File.Exists(path)) return (BuildingTile?)null;
            using var fs = File.OpenRead(path);
            return Stadiums.StadiumClip.Clip(BuildingCodec.Decode(fs));
        }, ct);
    }

    public Task<byte[]?> LoadCoverAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, CoverFormat.FileName(id));
            if (!File.Exists(path)) return (byte[]?)null;
            using var fs = File.OpenRead(path);
            return CoverFormat.Decode(fs);
        }, ct);
    }

    /// <summary>The preprocessor's <c>.water</c> layer (#298), on the runtime's 2 m lattice; null where the tile has no water file.</summary>
    public Task<WaterTile?> LoadWaterAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, WaterFormat.FileName(id));
            if (!File.Exists(path)) return (WaterTile?)null;
            using var fs = File.OpenRead(path);
            return WaterFormat.Decode(fs).ToTile();
        }, ct);
    }

    public Task<List<TreeInstance>?> LoadTreesAsync(TileId id, CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, TreeFormat.FileName(id));
            if (!File.Exists(path)) return (List<TreeInstance>?)null;
            using var fs = File.OpenRead(path);
            return Stadiums.StadiumClip.Trees(id, TreeFormat.Decode(fs));
        }, ct);
    }

    public Task<HorizonIndex?> LoadHorizonAsync(CancellationToken ct = default)
    {
        return BuildScheduler.Run(() =>
        {
            string path = Path.Combine(_dir, HorizonFormat.FileName);
            if (!File.Exists(path)) return (HorizonIndex?)null;
            using var fs = File.OpenRead(path);
            return HorizonFormat.Decode(fs);
        }, ct);
    }

    public Task<LandingIndex?> LoadLandingsAsync(CancellationToken ct = default) =>
        Both(d => ReadLandingsAsync(d, ct), RegionMerge.Landings);

    public Task<RopewayInfoIndex?> LoadRopewayInfoAsync(CancellationToken ct = default) =>
        Both(d => ReadRopewayInfoAsync(d, ct), RegionMerge.Ropeways);

    public Task<byte[]?> LoadPoisAsync(CancellationToken ct = default) =>
        Both(d => ReadPoisAsync(d, ct), RegionMerge.Pois);

    /// <summary><c>pois.bin</c> (#1224) in a directory, raw, or null.</summary>
    public static Task<byte[]?> ReadPoisAsync(string dir, CancellationToken ct = default) => Task.Run(() =>
    {
        string path = Path.Combine(dir, PoiFile.FileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }, ct);

    /// <summary><c>ropeways.json</c> in a directory, or null; a file that does not parse is logged and skipped.</summary>
    public static Task<RopewayInfoIndex?> ReadRopewayInfoAsync(string dir, CancellationToken ct = default) => Task.Run(() =>
    {
        string path = Path.Combine(dir, RopewayInfoIndex.FileName);
        if (!File.Exists(path)) return (RopewayInfoIndex?)null;
        try { return RopewayInfoIndex.FromJson(File.ReadAllText(path)); }
        catch (System.Exception e)
        {
            Godot.GD.PushWarning($"[ropeways] {path} does not parse: {e.Message}");
            return null;
        }
    }, ct);

    /// <summary>The airports' networks (#2580), <c>airport_site_*.json</c>.</summary>
    public Task<IReadOnlyList<Format.Airports.AirportSite>> LoadAirportSitesAsync(CancellationToken ct = default) =>
        Task.Run(() => (IReadOnlyList<Format.Airports.AirportSite>)World.AirportSites.Read(_dir), ct);

    /// <summary><c>airports.json</c> (#422), or null; a file that does not parse is logged and skipped.</summary>
    public Task<AirportIndex?> LoadAirportsAsync(CancellationToken ct = default) =>
        Both(d => ReadAirportsAsync(d, ct), RegionMerge.Airports);

    private static Task<AirportIndex?> ReadAirportsAsync(string dir, CancellationToken ct) => Task.Run(() =>
    {
        string path = Path.Combine(dir, AirportIndex.FileName);
        if (!File.Exists(path)) return (AirportIndex?)null;
        try { return AirportIndex.FromJson(File.ReadAllText(path)); }
        catch (Exception e)
        {
            Godot.GD.PushWarning($"[airports] {path} does not parse: {e.Message}");
            return null;
        }
    }, ct);
    /// <summary>
    /// <c>--addresses DIR</c>: the address files from another folder than the tiles' (a newer build's v2 files beside today's
    /// tiles, #2711's shots); a tile without one there reads its own.
    /// </summary>
#if GODOT
    private static readonly string? AddressDir = Core.CmdArgs.Value(Core.CmdArgs.All, "--addresses");
#else
    private static readonly string? AddressDir = null;
#endif

    /// <summary>The preprocessor's <c>addr_E_N.adr</c> (#2462); null where the tile has no addressed entrance.</summary>
    public Task<AddressTile?> LoadAddressesAsync(TileId id, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string path = Path.Combine(_dir, AddressFormat.FileName(id));
            if (AddressDir != null && Path.Combine(AddressDir, AddressFormat.FileName(id)) is var other && File.Exists(other)) path = other;
            return File.Exists(path) ? AddressFormat.Read(path) : null;
        }, ct);
    }

    /// <summary>The preprocessor's <c>fields_E_N.fld</c> (#494); null where the tile has no fields.</summary>
    public Task<List<FieldPolygon>?> LoadFieldsAsync(TileId id, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string path = Path.Combine(_dir, FieldFormat.FileName(id));
            if (!File.Exists(path)) return (List<FieldPolygon>?)null;
            using var fs = File.OpenRead(path);
            return FieldFormat.Decode(fs);
        }, ct);
    }

    /// <summary>The preprocessor's <c>pistes_E_N.pst</c> (#887); null where no slope touches the tile.</summary>
    public Task<PisteTile?> LoadPistesAsync(TileId id, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string path = Path.Combine(_dir, PisteFormat.FileName(id));
            if (!File.Exists(path)) return (PisteTile?)null;
            using var fs = File.OpenRead(path);
            return PisteFormat.Decode(fs);
        }, ct);
    }

    /// <summary><c>landings.json</c> in a directory, or null; a file that does not parse is logged and skipped.</summary>
    public static Task<LandingIndex?> ReadLandingsAsync(string dir, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string path = Path.Combine(dir, LandingIndex.FileName);
            if (!File.Exists(path)) return (LandingIndex?)null;
            try { return LandingIndex.FromJson(File.ReadAllText(path)); }
            catch (Exception e)
            {
                Godot.GD.PushWarning($"[landings] {path} does not parse: {e.Message}");
                return null;
            }
        }, ct);
    }

    public Task<RoadTile?> LoadRoadsAsync(TileId id, CancellationToken ct = default)
    {
        return Task.Run(() =>
        {
            string path = Path.Combine(_dir, RoadFormat.FileName(id));
            if (!File.Exists(path)) return (RoadTile?)null;
            using var fs = File.OpenRead(path);
            return Stadiums.StadiumClip.Walls(RoadCodec.Decode(fs));
        }, ct);
    }
}
