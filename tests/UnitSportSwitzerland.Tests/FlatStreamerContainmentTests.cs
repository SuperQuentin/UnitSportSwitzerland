using System.Text.RegularExpressions;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2670: in the earth world, the default since #1726, the flat streamer (<c>ChunkManager</c>) is built but out of the tree:
/// it loads no tile and nobody anchors on it. A system wired to it compiles, runs, and gets nothing: no trunk to hit, no
/// stone to gather, no forest to hear. So nobody holds one but the files listed here; everything else takes an
/// <c>IWorldGround</c> (its queries, <c>Content</c>, <c>ContentName</c>, <c>CollisionAnchors</c>), which each world
/// answers itself. The lists may only shrink: G2's step D empties them. Pure source scan, no Godot.
/// </summary>
public class FlatStreamerContainmentTests
{
    /// <summary>What the game itself still hands the streamer to, and why.</summary>
    private static readonly HashSet<string> Game = new()
    {
        // the wiring: they make it, and choose which world's ground everyone gets
        "src/Core/ClientWorld.cs", "src/Core/ServerWorld.cs", "src/Net/Regions/ServerRegion.cs", "src/Net/Regions/ServerRegions.cs",
        // hands it from there to the probes that test the flat world
        "src/Core/Probes/ProbeContext.cs",
        // the earth world takes its materials, detail and rings from it
        "src/Terrain/Earth/EarthWorld.Furnish.cs",
        // the flat world's own streaming, readouts and drawing, beside the earth's
        "src/Net/ClientTerrainSync.cs", "src/Net/ServerStats.cs", "src/Core/DebugMenu.cs", "src/Core/DebugOverlay.cs", "src/Core/PerfOverlay.cs",
        "src/Core/PerfRecorder.cs", "src/Core/GeneratedTerrainNote.cs", "src/Terrain/LanePlanDebug.cs", "src/World/Globe/Globe.cs",
        "src/Player/FootPlayer.cs", "src/World/Traffic.cs", "src/Farming/FarmField.cs", "src/World/Snow/PisteLayer.cs",
        "src/Gpx/ReplayWorld.cs", "src/Gpx/VideoExporter.cs", "src/Gpx/ExportSource.cs", "src/Gpx/ExportPrefetcher.cs", "src/Movie/MovieExport.cs",
        // Realistic's aerial photos, on LV95 tiles only: not on the leaves yet
        "src/Terrain/PhotoLayer.cs",
        // films of the flat map
        "src/Core/StreetFlight.cs", "src/Trailer/Actor.cs", "src/Trailer/TrailerDirector.cs",
    };

    /// <summary>Checks and probes, dev tools: they compare the two worlds or test the flat one.</summary>
    private static readonly Regex Probe = new(@"(Probe|Check|Film|Shots|Bench|Harness)(\.\w+)?\.cs$", RegexOptions.Compiled);

    private static readonly Regex Holds = new(@"\bChunkManager\b(?!\.\w)", RegexOptions.Compiled);
    private static readonly Regex Comment = new(@"//.*?$|/\*.*?\*/", RegexOptions.Compiled | RegexOptions.Multiline | RegexOptions.Singleline);
    private static readonly Regex Strings = new(@"@?""(?:[^""\\\n]|\\.)*""", RegexOptions.Compiled);

    [Fact]
    public void Nothing_new_holds_the_flat_streamer()
    {
        var held = Holders();
        var fresh = held.Where(f => !Game.Contains(f) && !Probe.IsMatch(f)).ToList();
        Assert.True(fresh.Count == 0, "These hold the flat ChunkManager, which is empty in the default earth world: take an IWorldGround (#2670).\n"
            + string.Join("\n", fresh));
    }

    [Fact]
    public void The_list_of_holders_only_shrinks()
    {
        var held = Holders().ToHashSet();
        var gone = Game.Where(f => !held.Contains(f)).ToList();
        Assert.True(gone.Count == 0, "No longer hold a ChunkManager: take them off the list.\n" + string.Join("\n", gone));
    }

    private static List<string> Holders()
    {
        string root = Root();
        var held = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("src/Terrain/ChunkManager", StringComparison.Ordinal)) continue;
            if (Holds.IsMatch(Strings.Replace(Comment.Replace(File.ReadAllText(file), ""), "\"\""))) held.Add(relative);
        }
        return held;
    }

    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "project.godot"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("project root not found");
    }
}
