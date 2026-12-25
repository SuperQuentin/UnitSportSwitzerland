namespace UnitSport.Tools.RoadGen.Design.Osm;

using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using UnitSport.Terrain.Format;

/// <summary>
/// The OSM import's commands (#2090): <c>--design-from-osm FILE --out design.json</c> imports an Overpass JSON or .osm file,
/// <c>--design-osm-check [DIR]</c> imports, validates and builds every fixture. And the bridge's answer as JSON
/// (<see cref="ResultJson"/>, tools/RoadGenWasm's <c>ImportOsm</c>). docs/notes/tools/osm-design-import.md.
/// </summary>
public static class OsmCommands
{
    /// <summary>The fixtures: small Overpass extracts with their box, ODbL (fixtures/README.md).</summary>
    public const string FixturesDir = "tools/RoadGen/Design/Osm/fixtures";

    /// <summary>The options from the command line: <c>--bbox S,W,N,E</c>, <c>--osm-paths</c>, <c>--no-buildings</c>, <c>--no-tracks</c>, <c>--name N</c>.</summary>
    public static OsmImportOptions Options(Func<string, string?> arg, Func<string, bool> flag, string? name = null)
    {
        (double, double, double, double)? box = null;
        if (arg("--bbox") is { } b)
        {
            var v = b.Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
            if (v.Length != 4) throw new ArgumentException("--bbox south,west,north,east");
            box = (v[0], v[1], v[2], v[3]);
        }
        return new OsmImportOptions
        {
            Box = box, Paths = flag("--osm-paths"), Buildings = !flag("--no-buildings"), Tracks = !flag("--no-tracks"),
            Name = arg("--name") ?? name ?? "osm",
        };
    }

    /// <summary><c>--design-from-osm FILE --out design.json</c>: the design written, the report printed.</summary>
    public static int FromOsm(string file, string outFile, OsmImportOptions options, Action<string> log)
    {
        var clock = Stopwatch.StartNew();
        OsmImportResult result;
        try { result = OsmImporter.Import(File.ReadAllText(file), options); }
        catch (DesignException e) { foreach (var x in e.Errors) log(x.ToString()); log("[osm] RESULT: FAILED"); return 2; }
        foreach (var w in result.Warnings) log(w.ToString());
        File.WriteAllText(outFile, DesignJson.Write(result.Design) + "\n");
        var d = result.Design;
        log(string.Create(CultureInfo.InvariantCulture,
            $"[osm] {file}: {d.Roads.Count} roads, {d.Signals.Count} signals, {d.Crossings.Count} crossings, {d.TramStops.Count} tram stops, {d.Buildings.Count} buildings on {d.Area.TilesE} x {d.Area.TilesN} tiles ({d.Source?.Projection}) in {clock.Elapsed.TotalSeconds:F2} s -> {outFile}"));
        log(result.Ok ? "[osm] RESULT: ok" : "[osm] RESULT: FAILED (the design has errors)");
        return result.Ok ? 0 : 2;
    }

    /// <summary>
    /// <c>--design-osm-check [DIR] [--out DIR]</c>: every fixture (<c>*.json</c>) imported, validated (no errors), built in memory
    /// (<see cref="DesignBuild.Run"/>) with no planner failure; its design and report into <c>--out</c> when given.
    /// </summary>
    public static int Check(string dir, string? outDir, Action<string> log)
    {
        int bad = 0;
        var files = Directory.GetFiles(dir, "*.json").Order(StringComparer.Ordinal).ToList();
        if (files.Count == 0) { log($"[osm-check] no fixtures in {dir}"); return 2; }
        if (outDir is not null) Directory.CreateDirectory(outDir);
        foreach (string file in files)
        {
            string name = Path.GetFileNameWithoutExtension(file);
            var clock = Stopwatch.StartNew();
            OsmImportResult result;
            try { result = OsmImporter.Import(File.ReadAllText(file), new OsmImportOptions { Name = name }); }
            catch (DesignException e) { log($"[osm-check] {name}: FAILED to import: {e.Message}"); bad++; continue; }
            double importS = clock.Elapsed.TotalSeconds;
            var errors = result.Warnings.Where(w => w.Severity == DesignSeverity.Error).ToList();
            var d = result.Design;
            if (outDir is not null)
            {
                File.WriteAllText(Path.Combine(outDir, name + ".design.json"), DesignJson.Write(d) + "\n");
                File.WriteAllLines(Path.Combine(outDir, name + ".report.txt"), result.Warnings.Select(w => w.ToString()));
            }
            log(string.Create(CultureInfo.InvariantCulture,
                $"[osm-check] {name}: {d.Roads.Count} roads, {d.Signals.Count} signals, {d.Crossings.Count} crossings, {d.TramStops.Count} stops, {d.Buildings.Count} buildings, {d.Area.TilesE}x{d.Area.TilesN} tiles; imported in {importS:F2} s"));
            foreach (var w in result.Warnings.Where(w => w.Path.StartsWith("import.", StringComparison.Ordinal) && w.Path is "import.roads" or "import.signals")) log("    " + w.Message);
            if (errors.Count > 0) { foreach (var e in errors.Take(10)) log("    " + e); log($"[osm-check] {name}: FAILED, {errors.Count} errors"); bad++; continue; }
            clock.Restart();
            DesignBuild build;
            try { build = DesignBuild.Run(d); }
            catch (Exception e) { log($"[osm-check] {name}: FAILED to build: {e.GetType().Name}: {e.Message}"); bad++; continue; }
            int failures = build.Log.Count(l => l.Contains("[WARN]", StringComparison.Ordinal));
            var thrown = build.Log.FirstOrDefault(l => l.Contains("plans threw", StringComparison.Ordinal));
            log(string.Create(CultureInfo.InvariantCulture,
                $"    built {build.Tiles.Count} road tiles in {build.Elapsed.TotalSeconds:F1} s; planner warnings {failures}{(thrown is null ? "" : "; " + thrown.Trim())}"));
            log("    " + LaneWidths(build));
            if (outDir is not null) File.WriteAllLines(Path.Combine(outDir, name + ".build.txt"), build.Log);
            if (thrown is not null || failures > 0) { log($"[osm-check] {name}: FAILED, the planners fell back"); bad++; }
            // (a roundabout refused by the ring's planner is a star of asphalt; one it laid paves its ring, #2759)
            else if (build.Stats.Network.LayoutWrite is { } rings && rings.RingsPlain.Concat(rings.RingsUnpaved.Select(v => v.At)).Distinct().ToList() is { Count: > 0 } broken)
            {
                log(string.Create(CultureInfo.InvariantCulture, $"[osm-check] {name}: FAILED, {broken.Count} roundabouts not laid as a ring or not all paved: "
                    + $"{string.Join(" ", broken.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.X:F0},{v.Y:F0}")))}"));
                bad++;
            }
        }
        log(bad == 0 ? "[osm-check] RESULT: ok" : $"[osm-check] RESULT: FAILED {bad}");
        return bad == 0 ? 0 : 2;
    }

    /// <summary>
    /// Car lanes per metre in a build (#2153): the car segments, and how many have lanes narrower than 2.75 m and 2.5 m (the
    /// carriageway's width over its lanes as the paint counts them: a one-way's lanes, else at least one each way). A two-way
    /// road under 4.5 m with one lane each way is counted apart: its two directions share the road (#700, LaneGraph).
    /// </summary>
    public static string LaneWidths(DesignBuild build)
    {
        int cars = 0, under275 = 0, under25 = 0, shared = 0;
        var narrow = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var t in build.RoadTiles)
            foreach (var s in t.Segments)
            {
                if (!Network.CrossSectionPlanner.IsCarRoad(s)) continue;
                var a = s.Attributes;
                int lanes = a.OneWay != 0 ? Math.Max(1, (int)Math.Max(a.LanesForward, a.LanesBackward)) : Math.Max(1, (int)a.LanesForward) + Math.Max(1, (int)a.LanesBackward);
                double lane = s.Width / lanes;
                cars++;
                if (a.OneWay == 0 && lanes == 2 && s.Width < 4.5f) { shared++; continue; }
                if (lane < 2.75 - 1e-3)
                {
                    under275++;
                    string key = string.Create(CultureInfo.InvariantCulture, $"{s.Class}{((s.Flags & RoadFlags.Divided) != 0 ? " divided" : "")} {lanes} in {s.Width:0.##} m");
                    narrow[key] = narrow.GetValueOrDefault(key) + 1;
                }
                if (lane < 2.5 - 1e-3) under25++;
            }
        return string.Create(CultureInfo.InvariantCulture,
            $"car lanes: {cars} segments, {shared} two-way under 4.5 m (one shared lane), {under275} others under 2.75 m a lane, {under25} under 2.5 m{(narrow.Count > 0 ? "; most: " + string.Join(", ", narrow.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal).Take(6).Select(k => $"{k.Key} x{k.Value}")) : "")}");
    }

    /// <summary>
    /// The bridge's answer (#2090): <c>{"ok", "design", "warnings": [{severity, id, path, message}], "counts": {...}}</c>, or
    /// <c>{"ok": false, "warnings": [...]}</c> when the data could not be imported.
    /// </summary>
    public static string ResultJson(string osmText, string? optionsJson)
    {
        OsmImportOptions options;
        OsmImportResult result;
        try
        {
            options = ParseOptions(optionsJson);
            result = OsmImporter.Import(osmText, options);
        }
        catch (DesignException e) { return Failed(e.Errors); }
        catch (Exception e) when (e is FormatException or JsonException or System.Xml.XmlException or ArgumentException)
        {
            return Failed([new DesignError(DesignSeverity.Error, "", "import", $"not OSM data: {e.Message}")]);
        }
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            w.WriteStartObject();
            w.WriteBoolean("ok", result.Ok);
            w.WritePropertyName("design");
            w.WriteRawValue(DesignJson.Write(result.Design));
            Errors(w, result.Warnings);
            w.WriteStartObject("counts");
            foreach (var (k, n) in result.Counts) w.WriteNumber(k, n);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray());

        static string Failed(IEnumerable<DesignError> errors)
        {
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                w.WriteStartObject();
                w.WriteBoolean("ok", false);
                Errors(w, errors);
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }
    }

    private static void Errors(Utf8JsonWriter w, IEnumerable<DesignError> errors)
    {
        w.WriteStartArray("warnings");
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

    /// <summary>The bridge's options: <c>{"bbox": [s, w, n, e], "paths": false, "buildings": true, "tracks": true, "name": "osm"}</c>, all optional.</summary>
    public static OsmImportOptions ParseOptions(string? json)
    {
        var o = new OsmImportOptions();
        if (string.IsNullOrWhiteSpace(json)) return o;
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.TryGetProperty("bbox", out var b) && b.ValueKind == JsonValueKind.Array && b.GetArrayLength() == 4)
            o = o with { Box = (b[0].GetDouble(), b[1].GetDouble(), b[2].GetDouble(), b[3].GetDouble()) };
        if (r.TryGetProperty("paths", out var p) && p.ValueKind is JsonValueKind.True or JsonValueKind.False) o = o with { Paths = p.GetBoolean() };
        if (r.TryGetProperty("buildings", out var bl) && bl.ValueKind is JsonValueKind.True or JsonValueKind.False) o = o with { Buildings = bl.GetBoolean() };
        if (r.TryGetProperty("tracks", out var t) && t.ValueKind is JsonValueKind.True or JsonValueKind.False) o = o with { Tracks = t.GetBoolean() };
        if (r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && n.GetString() is { Length: > 0 } name) o = o with { Name = name };
        return o;
    }
}
