using System.Text.Json;
using Godot;

namespace UnitSport.Core;

public static class TerrainPaths
{
    /// <summary>Written by tools/MapSetup when the data lives on another drive: {"chunks": "...", "data": "..."}.</summary>
    public const string LocationFileName = "terrain_location.json";

    /// <summary>Lets a dedicated server (a service, a container) point somewhere else without flags.</summary>
    public const string ChunksEnvVar = "UNITSPORT_CHUNKS";

    private static string? _chunkDir;
    private static string? _dataDir;

    /// <summary>
    /// Locates the terrain_chunks directory, first match wins:
    /// <list type="number">
    /// <item><c>--chunks &lt;dir&gt;</c> on the command line;</item>
    /// <item>the <c>UNITSPORT_CHUNKS</c> environment variable;</item>
    /// <item>the "chunks" of a <c>terrain_location.json</c> next to the executable, then in the
    /// project folder (MapSetup writes it when told to store the data on another drive);</item>
    /// <item><c>terrain_chunks</c> next to the executable in exported builds, otherwise the project folder.</item>
    /// </list>
    /// <para>
    /// The <c>--chunks</c> override also exists so a client can be pointed at a partial copy of the
    /// world while a server on the same machine serves the full one — which is the only way to
    /// exercise terrain streaming without two computers.
    /// </para>
    /// Resolved once per process (the arguments, the variable and the file do not change) and logged.
    /// </summary>
    /// <summary>
    /// The earth world's leaves (#1510, <c>--frame earth</c>): <c>--leaves &lt;dir&gt;</c>, else the chunk folder's
    /// <c>_cube</c> sibling as the build writes it (<c>terrain_chunks_cube</c>), else the chunk folder itself.
    /// </summary>
    public static string FindLeafDir()
    {
        if (CmdArgs.Value("--leaves") is { } explicitDir) return explicitDir;
        var chunks = FindChunkDir().TrimEnd('/', '\\');
        var cube = chunks + "_cube";
        return Directory.Exists(cube) ? cube : chunks;
    }

    /// <summary>
    /// Where the timetabled lines' <c>transit_lines.json</c> files are read (#2064): <c>--transit-dir</c> alone, else beside the tiles
    /// (on the Earth frame the leaf folder's file in its place when it holds one, #2229), then on the Earth frame every
    /// <c>regions/&lt;name&gt;/</c> under the leaf folder that holds one (#2237's layout: London beside Switzerland).
    /// </summary>
    public static IReadOnlyList<string> FindTransitDirs(string chunkDir)
    {
        if (CmdArgs.Value("--transit-dir") is { } explicitDir) return [explicitDir];
        if (GameSettings.Current.Frame != WorldFrame.Earth) return [chunkDir];
        string file = Terrain.Format.TransitLineFile.FileName, leaves = FindLeafDir();
        var dirs = new List<string> { File.Exists(Path.Combine(leaves, file)) ? leaves : chunkDir };
        foreach (var dir in Terrain.Format.RegionFolders.Extra(leaves))
            if (File.Exists(Path.Combine(dir, file))) dirs.Add(dir);
        return dirs;
    }

    /// <summary>
    /// The leaf folder, then each other region published beside it (<c>regions/&lt;name&gt;/</c>, #2236: London beside
    /// Switzerland), whose region-wide files (<c>places.json</c>, ...) are read from their own folder.
    /// </summary>
    public static IReadOnlyList<string> FindRegionDirs() => Terrain.Format.RegionFolders.Dirs(FindLeafDir());

    /// <summary>
    /// The globe's pyramid on this copy's disk, the local install (#1656; no drive letter in the code): <c>--globe DIR</c>,
    /// else the chunk folder's <c>_globe</c> sibling (as <c>_cube</c> is the leaves'), else <c>cube_global</c> beside the
    /// chunk folder (where <c>--cube-global</c>/<c>--cube-swiss</c> write it today); null where none has a manifest, or
    /// with <c>--globe off</c> (then no globe is drawn at all, <see cref="GlobeOff"/>). <c>--globe res://assets/bodies/earth</c>
    /// names the shipped base alone: no local layer.
    /// </summary>
    public static string? FindGlobeDir()
    {
        if (GlobeOff) return null;
        if (CmdArgs.Value("--globe") is { } explicitDir)
            return explicitDir.StartsWith("res://", StringComparison.Ordinal) || !HasCubeManifest(explicitDir) ? null : explicitDir;
        var chunks = FindChunkDir().TrimEnd('/', '\\');
        foreach (var dir in new[] { chunks + "_globe", Path.Combine(Path.GetDirectoryName(chunks) ?? ".", "cube_global") })
            if (HasCubeManifest(dir)) return dir;
        return null;
    }

    /// <summary>
    /// The other bodies' data on this copy's disk, the local install (each body's pyramid in <c>&lt;dir&gt;/&lt;body&gt;/cube</c>):
    /// <c>--bodies DIR</c>, else the "bodies" of a <c>terrain_location.json</c> (next to the executable, then the project's),
    /// else <c>planets</c> or <c>bodies</c> beside the chunk folder. Null where none is there: the server's and the shipped
    /// base serve then (World/Bodies/BodyData).
    /// </summary>
    public static string? FindBodiesDir()
    {
        if (CmdArgs.Value("--bodies") is { Length: > 0 } explicitDir) return explicitDir;
        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";
        foreach (string dir in new[] { exeDir, ProjectSettings.GlobalizePath("res://") })
            if (ReadLocation(Path.Combine(dir, LocationFileName), "bodies") is { } saved && Directory.Exists(saved)) return saved;
        var parent = Path.GetDirectoryName(FindChunkDir().TrimEnd('/', '\\')) ?? ".";
        foreach (var name in new[] { "planets", "bodies" })
            if (Directory.Exists(Path.Combine(parent, name))) return Path.Combine(parent, name);
        return null;
    }

    /// <summary><c>--globe off</c> (or 0): no globe and no pyramid at all.</summary>
    public static bool GlobeOff => CmdArgs.Value("--globe") is "off" or "0";

    private static bool HasCubeManifest(string dir) =>
        !dir.StartsWith("res://", StringComparison.Ordinal) && File.Exists(Path.Combine(dir, Terrain.Format.CubeManifest.FileName));

    public static string FindChunkDir()
    {
        // a test world's own folder (#999); a fixture course has none and falls back as --chunks fixture:x does
        if (WorldChoice.Active is { ChunksArg: { } testDir } && Directory.Exists(testDir)) return testDir;
        if (_chunkDir != null) return _chunkDir;
        var (dir, source) = ResolveChunkDir();
        GD.Print($"[paths] terrain chunks: {dir} ({source})");
        return _chunkDir = dir;
    }

    private static (string Dir, string Source) ResolveChunkDir()
    {
        if (ParseChunkDirArg() is { } explicitDir)
        {
            if (Directory.Exists(explicitDir)) return (explicitDir, "--chunks");
            GD.PushWarning($"[paths] --chunks {explicitDir} does not exist; falling back");
        }

        if (System.Environment.GetEnvironmentVariable(ChunksEnvVar) is { Length: > 0 } envDir)
        {
            if (Directory.Exists(envDir)) return (envDir, ChunksEnvVar);
            GD.PushWarning($"[paths] {ChunksEnvVar}={envDir} does not exist; falling back");
        }

        // res:// is inside the APK (or the iOS app's pck) there, where System.IO cannot read; user:// is a real
        // folder. It stays empty (#63: no terrain ships in the app) and the client streams from the server.
        if (OS.GetName() is "Android" or "iOS") return (ProjectSettings.GlobalizePath("user://terrain_chunks"), "app storage");

        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";
        foreach (string dir in new[] { exeDir, ProjectSettings.GlobalizePath("res://") })
        {
            string file = Path.Combine(dir, LocationFileName);
            if (ReadLocation(file, "chunks") is not { } saved) continue;
            if (Directory.Exists(saved)) return (saved, file);
            GD.PushWarning($"[paths] {file} points at {saved}, which does not exist; falling back");
        }

        string next = Path.Combine(exeDir, "terrain_chunks");
        if (Directory.Exists(next)) return (next, "next to the executable");
        return (ProjectSettings.GlobalizePath("res://terrain_chunks"), "project folder");
    }

    /// <summary>
    /// One entry ("chunks" or "data") of a terrain_location.json, resolved relative to the file;
    /// null if the file, the key or its value is missing or unreadable.
    /// </summary>
    private static string? ReadLocation(string file, string key)
    {
        if (!File.Exists(file)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var prop in doc.RootElement.EnumerateObject())
                if (prop.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                    && prop.Value.ValueKind == JsonValueKind.String
                    && prop.Value.GetString() is { Length: > 0 } value)
                    return Path.GetFullPath(value, Path.GetDirectoryName(Path.GetFullPath(file))!);
        }
        catch (Exception e)
        {
            GD.PushWarning($"[paths] cannot read {file}: {e.Message}");
        }
        return null;
    }

    /// <summary>
    /// Where the downloaded source data (swissALTI3D zips, the TLM GeoPackage, GWR...) lives, for
    /// the in-game downloader (#515): <c>--data &lt;dir&gt;</c>, then the "data" of the same
    /// <c>terrain_location.json</c> <see cref="FindChunkDir"/> reads, then <c>data/</c> beside the
    /// tiles. A release has no <c>ressources/data</c> to fall back on, which is why the last step is
    /// relative to the tiles rather than to the repository.
    /// </summary>
    public static string FindDataDir()
    {
        if (_dataDir != null) return _dataDir;
        var (dir, source) = ResolveDataDir();
        GD.Print($"[paths] source data: {dir} ({source})");
        return _dataDir = dir;
    }

    private static (string Dir, string Source) ResolveDataDir()
    {
        if (CmdArgs.Value("--data") is { Length: > 0 } explicitDir) return (explicitDir, "--data");

        string exeDir = Path.GetDirectoryName(OS.GetExecutablePath()) ?? ".";
        foreach (string dir in new[] { exeDir, ProjectSettings.GlobalizePath("res://") })
        {
            string file = Path.Combine(dir, LocationFileName);
            if (ReadLocation(file, "data") is { } saved) return (saved, file);
        }

        // Beside the tiles, whichever directory those resolved to — including a drive the player
        // picked, so the downloads and what is built from them stay together.
        return (Path.Combine(Path.GetDirectoryName(FindChunkDir().TrimEnd('/', '\\')) ?? exeDir, "data"),
                "beside the terrain chunks");
    }

    /// <summary>Reads an optional "--chunks &lt;dir&gt;" from the command line; a test world's own (#999) wins.</summary>
    public static string? ParseChunkDirArg() => WorldChoice.Active?.ChunksArg ?? CmdArgs.Value("--chunks");

    /// <summary>
    /// Where streamed terrain is cached. Overridable with <c>--cache &lt;dir&gt;</c> so two
    /// clients on one machine do not share a cache during testing.
    /// </summary>
    public static string FindCacheDir() => CmdArgs.Value("--cache") ?? ProjectSettings.GlobalizePath("user://chunk_cache");
}
