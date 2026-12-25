namespace UnitSport.Tools.RoadGenWasm;

using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using UnitSport.Tools.RoadGen;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Export;
using UnitSport.Tools.RoadGen.TestRegion;

/// <summary>
/// RoadGen in a browser's Web Worker (#2061): a design document built in memory (<see cref="RunDesign"/>), or the test region built
/// into the runtime's in-memory file system (<see cref="Run"/>), timed, and its JSON export handed to the page
/// (tools/traffic-web/src/worker.ts calls these).
/// </summary>
[SupportedOSPlatform("browser")]
public static partial class Bench
{
    public static void Main() { }

    /// <summary>The worker's progress line (worker.ts posts it to the page).</summary>
    [JSImport("log", "roadgen")]
    private static partial void Log(string line);

    /// <summary>How far the running build is (#2760, <see cref="BuildProgress"/>): the worker posts it while the call goes on.</summary>
    [JSImport("progress", "roadgen")]
    private static partial void Progress(string stage, double done);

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

    /// <summary>
    /// A design document (#2069, JSON text: what the editor will send) built in memory, exported, and its first
    /// <paramref name="edits"/> edits (<c>DesignCommands.Edits</c>) rebuilt; returns the summary line.
    /// </summary>
    [JSExport]
    public static string RunDesign(string designJson, int edits, bool verbose)
    {
        var result = RegionBench.RunDesign(designJson, Log, edits, verbose: verbose);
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

    // ---- the editor (#2086): a design checked, then built from the last build, its export kept for Json()

    private static DesignBuild? _build;

    /// <summary>
    /// The design's errors and warnings (<see cref="DesignValidator.Validate"/>, or the reader's when the JSON is no design) as a
    /// JSON array of <c>{severity, id, path, message}</c>; <c>[]</c> when it is clean. Fast: no build.
    /// </summary>
    [JSExport]
    public static string Validate(string designJson) => ErrorsJson(Check(designJson, out _));

    /// <summary>
    /// The design built (<see cref="Incremental"/>) and exported (<see cref="Json"/>), unless it has errors. Returns
    /// <c>{ok, errors, mode, changed, tiles, roads, reach, context, buildSeconds, exportSeconds, phases}</c>: <c>mode</c> <c>full</c> (built whole: the first
    /// build, a swapped design, a rebuild that failed and fell back, or an edit of the area), <c>rebuild</c> (#2077: the edit's
    /// context alone) or <c>same</c> (nothing to build); <c>changed</c> the km tiles (LV95 E, N) the build replaced (all of them
    /// for a whole build); <c>reach</c> and <c>context</c> a rebuild's roads (those the edit reaches, those built again);
    /// <c>phases</c> a rebuild's own (compile, diff, scope, context, build) in ms.
    /// </summary>
    [JSExport]
    public static string BuildDesign(string designJson)
    {
        var errors = Check(designJson, out var design);
        if (design is null || errors.Any(e => e.Severity == DesignSeverity.Error))
            return $"{{\"ok\":false,\"errors\":{ErrorsJson(errors)}}}";
        using var watched = BuildProgress.Watch((stage, done) => Progress(stage.ToString(), done));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        bool whole = _build is null;
        DesignBuild next;
        try { next = Incremental(_build, design); }
        catch (DesignException e) { _build = null; return $"{{\"ok\":false,\"errors\":{ErrorsJson([.. e.Errors])}}}"; }
        catch (Exception e) when (!whole)
        {
            // a rebuild that fails is retried whole at once: the edit still lands, and the next one rebuilds from that build
            Log($"[editor] the rebuild failed ({e.GetType().Name}: {e.Message}); building the design whole");
            _build = null;
            whole = true;
            try { next = DesignBuild.Run(design); }
            catch (DesignException d) { return $"{{\"ok\":false,\"errors\":{ErrorsJson([.. d.Errors])}}}"; }
        }
        catch { _build = null; throw; }   // a failed whole build keeps nothing: the next one starts whole too
        bool same = !whole && next.Changed.Count == 0 && next.Ran.Count == 0 && ReferenceEquals(next.Tiles, _build!.Tiles);
        whole |= !same && next.Phases.Count == 0;   // Rebuild built it whole (the area, ids or zones changed): no phases
        _build = next;
        double buildS = clock.Elapsed.TotalSeconds;
        clock.Restart();
        if (!same)
        {
            // with its traffic endpoints, for the simulation (#2085)
            var region = JsonWriter.Region.FromBuild(next);
            _json = JsonWriter.Write(region);
            _states = JsonWriter.SignalStates(region);
        }
        double exportS = clock.Elapsed.TotalSeconds;
        var changed = whole ? next.Tiles.Keys : next.Changed;
        string tiles = string.Join(",", changed.OrderBy(t => t.E).ThenBy(t => t.N).Select(t => $"[{t.E},{t.N}]"));
        string phases = string.Join(",", next.Phases.Select(p => FormattableString.Invariant($"\"{p.Name}\":{p.Ms:F1}")));
        string mode = whole ? "full" : same ? "same" : "rebuild";
        // a rebuild's scope (#2077): the roads the edit reaches, and the roads their tiles are planned from (all of a dense area's)
        int reach = mode == "rebuild" ? next.Edit?.Reach.Count ?? 0 : 0, context = mode == "rebuild" ? next.Edit?.Context.Count ?? 0 : 0;
        return FormattableString.Invariant(
            $"{{\"ok\":true,\"errors\":{ErrorsJson(errors)},\"mode\":\"{mode}\",\"changed\":[{tiles}],\"tiles\":{next.Tiles.Count},\"roads\":{design.Roads.Count},\"reach\":{reach},\"context\":{context},\"buildSeconds\":{buildS:F3},\"exportSeconds\":{exportS:F3},\"phases\":{{{phases}}}}}");
    }

    /// <summary>
    /// The one place an edit is built: the whole design the first time, else #2077's rebuild from the last build (the edited
    /// design diffed by id, only the edit's context built again; byte for byte a full build's). The last build is kept: it holds
    /// the building caches.
    /// </summary>
    private static DesignBuild Incremental(DesignBuild? before, RoadDesign design) =>
        before is null ? DesignBuild.Run(design) : before.Rebuild(design);

    private static byte[] _previewJson = [];

    /// <summary>
    /// #2150: the edited design's preview from the last build (<see cref="DesignBuild.Preview"/>: its changed roads and a street
    /// round them built alone, inexact), exported for <see cref="PreviewJson"/>; the last build is kept as it was (the exact
    /// <see cref="BuildDesign"/> comes next). Returns <c>{ok, mode, covers, roads, buildSeconds, exportSeconds}</c>: <c>mode</c>
    /// <c>preview</c>, or <c>none</c> where there is nothing to preview (no build yet, an edit RoadGen builds whole or not at all);
    /// <c>covers</c> the km tiles (LV95 E, N) the preview stands in for. <c>ok</c> false: no preview (errors, or it threw: logged),
    /// the exact build goes on.
    /// </summary>
    [JSExport]
    public static string PreviewDesign(string designJson)
    {
        var errors = Check(designJson, out var design);
        if (_build is null || design is null || errors.Any(e => e.Severity == DesignSeverity.Error)) return "{\"ok\":true,\"mode\":\"none\"}";
        var clock = System.Diagnostics.Stopwatch.StartNew();
        DesignBuild.PreviewBuild? preview;
        try { preview = _build.Preview(design); }
        catch (Exception e)
        {
            Log($"[editor] the preview failed ({e.GetType().Name}: {e.Message}); the exact rebuild goes on");
            return "{\"ok\":false,\"mode\":\"none\"}";
        }
        if (preview is null) return "{\"ok\":true,\"mode\":\"none\"}";
        double buildS = clock.Elapsed.TotalSeconds;
        clock.Restart();
        _previewJson = JsonWriter.Write(JsonWriter.Region.FromBuild(preview.Build));
        double exportS = clock.Elapsed.TotalSeconds;
        string covers = string.Join(",", preview.Covers.OrderBy(t => t.E).ThenBy(t => t.N).Select(t => $"[{t.E},{t.N}]"));
        return FormattableString.Invariant(
            $"{{\"ok\":true,\"mode\":\"preview\",\"covers\":[{covers}],\"roads\":{preview.Roads},\"buildSeconds\":{buildS:F3},\"exportSeconds\":{exportS:F3}}}");
    }

    /// <summary>The last preview's region.json (UTF-8 bytes, #2150).</summary>
    [JSExport]
    public static byte[] PreviewJson() => _previewJson;

    /// <summary>Forgets the last build: the next <see cref="BuildDesign"/> builds whole (a design opened from a file).</summary>
    [JSExport]
    public static void Reset() => _build = null;

    private static List<DesignError> Check(string json, out RoadDesign? design)
    {
        try { design = DesignJson.Read(json); }
        catch (DesignException e) { design = null; return [.. e.Errors]; }
        return DesignValidator.Validate(design);
    }

    private static string ErrorsJson(List<DesignError> errors)
    {
        using var ms = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(ms))
        {
            w.WriteStartArray();
            foreach (var e in errors)
            {
                w.WriteStartObject();
                w.WriteString("severity", e.Severity == DesignSeverity.Error ? "error" : "warning");
                w.WriteString("id", e.Id);
                w.WriteString("path", e.Path);
                w.WriteString("message", e.Message);
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>A region already in the file system (e.g. one block rebuilt) exported again.</summary>
    [JSExport]
    public static string Export(string chunkDir)
    {
        var region = JsonWriter.Region.Read(chunkDir);
        _json = JsonWriter.Write(region);
        _states = JsonWriter.SignalStates(region);
        return JsonWriter.Sha256(_json);
    }

    /// <summary>
    /// #2090: an OpenStreetMap area (Overpass JSON, as tools/traffic-web/src/import/overpass.ts fetches it, or a .osm file's XML) as a
    /// design. <paramref name="optionsJson"/>: <c>{"bbox": [s, w, n, e], "paths", "buildings", "tracks", "name"}</c>, all optional.
    /// Returns <c>{ok, design, warnings: [{severity, id, path, message}], counts}</c>; the design's <c>source</c> holds the attribution
    /// the page must show (© OpenStreetMap contributors, ODbL).
    /// </summary>
    [JSExport]
    public static string ImportOsm(string osmText, string optionsJson) =>
        UnitSport.Tools.RoadGen.Design.Osm.OsmCommands.ResultJson(osmText, optionsJson);
}
