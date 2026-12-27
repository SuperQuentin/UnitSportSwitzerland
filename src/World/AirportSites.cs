using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Leaves;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.World;

/// <summary>
/// The airports' networks (#2580, <see cref="AirportSite"/>) this copy of the game has: the chunk source's own (a fixture
/// course makes its airport's), then each region folder's (<see cref="TerrainPaths.FindRegionDirs"/>), an airport once.
/// Read off the main thread, for whoever needs them: the debug view, the terminals, the flights. A client gets its server's on
/// join (<see cref="Net.AssetKind.AirportSites"/>), before its own of the same code: a reader that loads once also hears
/// <see cref="Came"/>. See <c>docs/notes/world/airports.md</c>.
/// </summary>
public static class AirportSites
{
    private static volatile IReadOnlyList<AirportSite> _served = [];

    /// <summary>The joined server's networks, once they are here; none offline or before.</summary>
    public static IReadOnlyList<AirportSite> Served => _served;

    /// <summary>The server's networks arrived (all of them). Raised on any thread; they may come long after the world stands.</summary>
    public static event Action<IReadOnlyList<AirportSite>>? Came;

    /// <summary>The joined server's networks, from now on part of <see cref="LoadAsync"/>.</summary>
    public static void Use(IReadOnlyList<AirportSite> served)
    {
        foreach (var site in served) Airports.Terminal.TerminalFit.Settle(site);
        _served = served;
        Came?.Invoke(served);
    }

    /// <summary>The server was left: its networks are not the next world's.</summary>
    public static void Forget() => _served = [];

    public static async Task<IReadOnlyList<AirportSite>> LoadAsync(IChunkSource? source, CancellationToken ct = default)
    {
        var all = new List<AirportSite>(_served);
        if (source != null)
            foreach (var site in await source.LoadAirportSitesAsync(ct))
                if (!all.Any(a => a.Code == site.Code)) all.Add(Airports.Terminal.TerminalFit.Settle(site));
        if (CmdArgs.Has("--airportdock")) for (int i = 0; i < all.Count; i++) all[i] = Airports.Terminal.ShuttleProbe.WithDock(all[i]);
        if (CmdArgs.Has("--airportbuses")) for (int i = 0; i < all.Count; i++) all[i] = Airports.Passenger.ApronBusProbe.ByBus(all[i]);
        // a fixture world is its course alone
        if (Systems.FixtureCourse == null)
        {
            var dirs = TerrainPaths.FindRegionDirs();
            foreach (var site in await Task.Run(() => dirs.SelectMany(Read).ToList(), ct))
                if (!all.Any(a => a.Code == site.Code)) all.Add(site);
        }
        return all;
    }

    // the files of this run whose heights were filled in, by when they were written
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<(string File, DateTime Written), Lazy<string>> Filled = new();

    /// <summary>
    /// A site; one written before the ground at its terminals' walls and kerbs was (#2653) gets it from the folder's own leaves,
    /// so no region has to be built again for it. A client has its server's.
    /// </summary>
    private static AirportSite WithLevels(string file, string folder)
    {
        var site = AirportSite.FromJson(File.ReadAllText(file));
        if (!SiteLevels.Missing(site)) return site;
        string filled = Filled.GetOrAdd((Path.GetFullPath(file), File.GetLastWriteTimeUtc(file)), _ => new(() =>
        {
            var leaves = LeafStore.Open(folder, 1);
            if (leaves.Count == 0) return "";
            var held = new Dictionary<CubeKey, CubeTile?>();
            SiteLevels.Fill(site, p =>
            {
                var g = site.ToGeo(p);
                var (face, u, v) = CubeSphere.FromLatLon(g.Lat, g.Lon);
                var key = CubeKey.FromFace(face, u, v, LeafFrames.LeafLevel);
                if (!held.TryGetValue(key, out var tile)) held[key] = tile = leaves.HeightsOf(key);
                return tile == null ? double.NaN : SiteLevels.HeightOn(tile, u, v) - site.Origin.H;
            });
            return site.ToJson();
        })).Value;
        return filled.Length > 0 ? AirportSite.FromJson(filled) : site;
    }

    /// <summary>A folder's sites; one that does not parse, or is of a later version, is logged and skipped.</summary>
    public static List<AirportSite> Read(string folder)
    {
        var list = new List<AirportSite>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in AirportSite.FilesIn(folder))
            try { list.Add(Airports.Terminal.TerminalFit.Settle(WithLevels(file, folder))); }
            catch (Exception e) { GD.PushWarning($"[airports] {file}: {e.Message}"); }
        return list;
    }
}
