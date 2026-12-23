using Godot;
using UnitSport.Core;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.World;

/// <summary>
/// The airports' networks (#2580, <see cref="AirportSite"/>) this copy of the game has: the chunk source's own (a fixture
/// course makes its airport's), then each region folder's (<see cref="TerrainPaths.FindRegionDirs"/>), an airport once.
/// Read off the main thread, for whoever needs them: the debug view, the terminals, the flights. Not streamed: a client
/// without the region's files has none. See <c>docs/notes/world/airports.md</c>.
/// </summary>
public static class AirportSites
{
    public static async Task<IReadOnlyList<AirportSite>> LoadAsync(IChunkSource? source, CancellationToken ct = default)
    {
        var all = new List<AirportSite>();
        if (source != null) all.AddRange(await source.LoadAirportSitesAsync(ct));
        // a fixture world is its course alone
        if (Systems.FixtureCourse == null)
        {
            var dirs = TerrainPaths.FindRegionDirs();
            foreach (var site in await Task.Run(() => dirs.SelectMany(Read).ToList(), ct))
                if (!all.Any(a => a.Code == site.Code)) all.Add(site);
        }
        return all;
    }

    /// <summary>A folder's sites; one that does not parse, or is of a later version, is logged and skipped.</summary>
    public static List<AirportSite> Read(string folder)
    {
        var list = new List<AirportSite>();
        if (!Directory.Exists(folder)) return list;
        foreach (var file in AirportSite.FilesIn(folder))
            try { list.Add(AirportSite.FromJson(File.ReadAllText(file))); }
            catch (Exception e) { GD.PushWarning($"[airports] {file}: {e.Message}"); }
        return list;
    }
}
