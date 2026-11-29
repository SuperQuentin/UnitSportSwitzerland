namespace UnitSport.Tools.RoadGenWasm;

using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using UnitSport.Tools.RoadGen.Export;
using UnitSport.Tools.RoadGen.TestRegion;

/// <summary>
/// RoadGen in a browser's Web Worker (#2061): the test region built into the runtime's in-memory file system, timed, and its
/// JSON export handed to the page (tools/traffic-web/src/worker.ts calls these).
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class Bench
{
    public static void Main() { }

    /// <summary>The worker's progress line (worker.ts posts it to the page).</summary>
    [JSImport("log", "roadgen")]
    private static partial void Log(string line);

    private static byte[] _json = [];
    private static byte[] _states = [];

    /// <summary>
    /// Builds the region under <paramref name="root"/> (the in-memory file system), exports it, rebuilds one block
    /// <paramref name="blocks"/> times; returns the summary line (<see cref="RegionBench.Result.Summary"/>).
    /// </summary>
    [JSExport]
    public static string Run(string root, int blocks, bool verbose)
    {
        var result = RegionBench.Run(root, Log, blocks, verbose);
        _json = result.Json;
        _states = result.States;
        return result.Summary();
    }

    /// <summary>The last run's region.json (UTF-8 bytes).</summary>
    [JSExport]
    public static byte[] Json() => _json;

    /// <summary>The last run's signal_states.json (UTF-8 bytes).</summary>
    [JSExport]
    public static byte[] States() => _states;

    /// <summary>A region already in the file system (e.g. one block rebuilt) exported again.</summary>
    [JSExport]
    public static string Export(string chunkDir)
    {
        var region = JsonWriter.Region.Read(chunkDir);
        _json = JsonWriter.Write(region);
        _states = JsonWriter.SignalStates(region);
        return JsonWriter.Sha256(_json);
    }
}
