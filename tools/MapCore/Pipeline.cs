using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using UnitSport.Terrain.Format;

namespace UnitSport.Map;

[Flags]
public enum Layers
{
    None = 0,
    Terrain = 1,
    /// <summary>swissTLM3D: roads, railways, rivers, land cover and trees.</summary>
    Roads = 2,
    /// <summary>swissBUILDINGS3D, via a GDAL export.</summary>
    Buildings = 4,
    /// <summary>GWR register: building use, year and storeys; also what the place index is made from.</summary>
    Cadastre = 8,
    /// <summary>Veloland / Mountainbikeland route flags on roads, via a GDAL export.</summary>
    Routes = 16,
    /// <summary>places.json, the in-game Tab search.</summary>
    Places = 32,
    /// <summary>
    /// OpenStreetMap road attributes (one-way, lanes, sidewalks...) conflated onto TLM lines.
    /// Off unless picked by name: tiles built with it are an ODbL derived database
    /// (docs/notes/tools/osm-odbl-licence.md).
    /// </summary>
    Osm = 64,
    /// <summary>Real farm fields (#494): LWB land use per canton from geodienste.ch, fields_E_N.fld per tile.</summary>
    Fields = 128,
    /// <summary>
    /// Ski slopes (#887) from OpenStreetMap, pistes_E_N.pst per tile. Off unless picked by name, like
    /// <see cref="Osm"/>: the files are an ODbL derived database.
    /// </summary>
    Pistes = 256,
    /// <summary>
    /// The map as cube-sphere leaves in true Earth positions (#1507, G2), into <see cref="Paths.CubeRegion"/>: what the
    /// default world reads (#2680). Every cube stage over the selection's box, the region-wide files in latitude and
    /// longitude, and the pyramid where a global region is built.
    /// </summary>
    Cube = 512,
    /// <summary>
    /// With <see cref="Cube"/>: the cube region alone, from the sources, no LV95 build (#1711, G2 D1): every LV95 step is skipped
    /// (terrain, the features pass, RoadGen, places, fields, pistes, fingerprints); the downloads and unpacks stay. The default
    /// (#2680): only <c>--frame flat</c> reads the LV95 tiles. MapSetup's <c>lv95</c> layer builds them too.
    /// </summary>
    CubeOnly = 1024,
}

/// <summary>Which of the two builds a set of layers asks for (#2680).</summary>
public static class LayerSets
{
    /// <summary>The Earth leaves alone: what a build makes unless told otherwise.</summary>
    public const Layers Earth = Layers.Cube | Layers.CubeOnly;

    /// <summary>The same layers for the world that will show them: leaves, or LV95 tiles for <c>--frame flat</c>.</summary>
    public static Layers For(this Layers layers, bool flat) => flat ? layers & ~Earth : layers | Earth;

    public static bool BuildsLeaves(this Layers layers) => layers.HasFlag(Layers.Cube);

    public static bool BuildsLv95(this Layers layers) => !layers.HasFlag(Earth);
}

/// <summary>What MapSetup remembers between runs, in terrain_chunks_temp/mapsetup.json.</summary>
public sealed class SetupState
{
    /// <summary>2 (#2680): the layers say which build is meant. Files before it hold no version (0) and only ever meant LV95 tiles.</summary>
    public const int CurrentVersion = 2;

    public int Version { get; set; }
    public List<string> Tiles { get; set; } = new();
    public Layers Layers { get; set; } = Layers.Terrain | Layers.Roads | Layers.Buildings | Layers.Cadastre | Layers.Places | LayerSets.Earth;
    /// <summary>Tiles ("E-N") whose leaves a run began to write and has not finished: they are built again.</summary>
    public HashSet<string> LeavesStarted { get; set; } = new();
    /// <summary>The layers in the leaves of each tile a run finished. Leaves made elsewhere (a copied region) have no entry and count as whole.</summary>
    public Dictionary<string, Layers> LeavesDone { get; set; } = new();
    /// <summary>Feature layers already extracted per tile ("E-N"), so a re-run does not redo them.</summary>
    public Dictionary<string, Layers> FeaturesDone { get; set; } = new();
    /// <summary>Cantons (lower-case codes, or "ch") the extracted GWR data.sqlite was made from; null = unknown.</summary>
    public List<string>? GwrCantons { get; set; }
    /// <summary>Tiles the road network stage (RoadGen) has already been run over ("E-N").</summary>
    public HashSet<string> JunctionsDone { get; set; } = new();
    public DateTime? LastRun { get; set; }

    public static SetupState Load(Paths paths)
    {
        try
        {
            if (File.Exists(paths.StateFile) && JsonSerializer.Deserialize<SetupState>(File.ReadAllText(paths.StateFile)) is { } state)
            {
                // saved before the Earth world was the default: the same selection and layers, for the world the game opens now
                if (state.Version < CurrentVersion) state.Layers = state.Layers.For(flat: false);
                state.Version = CurrentVersion;
                return state;
            }
        }
        catch (Exception) { /* start over rather than refuse to run */ }
        return new();
    }

    public void Save(Paths paths)
    {
        Version = CurrentVersion;
        Directory.CreateDirectory(paths.Temp);
        // whole or not at all: the map screen reads it while a download writes it, and a half file would read as no state
        string part = paths.StateFile + ".part";
        File.WriteAllText(part, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        SafeReplace.Move(part, paths.StateFile);
    }

    public static string Key(TileId t) => $"{t.E}-{t.N}";
}

/// <summary>Everything a plan is made from.</summary>
public sealed class SetupContext
{
    public required Paths Paths { get; init; }
    public required CountryData Country { get; init; }
    public required LocalState Local { get; init; }
    public required Selection Selection { get; init; }
    public required Layers Layers { get; init; }
    public required Stats Stats { get; init; }
    public required SetupState State { get; init; }
    public int Cores { get; init; } = Environment.ProcessorCount;
    /// <summary>RGE ALTI for the cube heights in place of <see cref="Paths.RgeAltiDir"/> (a sample folder, MapSetup's <c>--rgealti</c>).</summary>
    public string? RgeAlti { get; init; }
}

/// <summary>One stage of the pipeline, with its estimate and, unless skipped, how to run it.</summary>
public sealed class Step
{
    public required string Title { get; init; }
    public string Detail { get; init; } = "";
    public long DownloadBytes { get; init; }
    /// <summary>Space the step leaves on disk, on the drive of <see cref="DiskPath"/>.</summary>
    public long DiskBytes { get; init; }
    public string? DiskPath { get; init; }
    public double Seconds { get; init; }
    /// <summary>Why the step will not run (already done, layer off, GDAL missing); null when it runs.</summary>
    public string? Skip { get; set; }
    public Func<StepRun, Task<bool>>? Run { get; init; }

    /// <summary>The same step, not run, for <paramref name="why"/>.</summary>
    public Step Skipped(string why) => new()
    {
        Title = Title, Detail = Detail, DownloadBytes = DownloadBytes, DiskBytes = DiskBytes, DiskPath = DiskPath,
        Seconds = Seconds, Skip = why, Run = Run,
    };
}

/// <summary>
/// Turns a selection and a set of layers into the ordered list of steps the README describes,
/// each one skipped when what it would produce is already there. Every step shells out to the
/// existing tools (swiss_data.py, the GDAL exporters, TerrainPreprocessor, RoadGen), so this
/// class holds the order and the bookkeeping and none of the data handling.
/// </summary>
public static partial class Planner
{
    private const long BuiltBytesPerTile = 2_200_000;
    private const double TlmExtractFactor = 2.25;   // 4.8 GB zip -> 10.8 GB GeoPackage

    public static string SelectionTilesFile(Paths p) => Path.Combine(p.Temp, "mapsetup_selection.txt");
    public static string DownloadTilesFile(Paths p) => Path.Combine(p.Temp, "mapsetup_download.txt");
    public static string BuildingsOut(Paths p) => Path.Combine(p.BuildingsDir, "mapsetup_selection.gpkg");
    private static string NationwideBuildingsGpkg(Paths p) => Path.Combine(p.BuildingsDir, "buildings_ch.gpkg");
    private static string NationwideBuildingsZip(Paths p) => Path.Combine(p.BuildingsDir, "swissbuildings3d_3_0_2026_2056_5728.gdb.zip");

    /// <summary>
    /// The network stage's time in one frame, a rough one. Junction planning is nearly all of it, and a town has far more to plan
    /// than its area says (<see cref="CountryData.BuiltDensity"/>, held at 4: nothing denser was measured). Measured: the
    /// server region's 825 tiles in 86 min on a free machine (#1508), Geneva's 25 in 59-79 min and 2 of its tiles in 22 min
    /// (#2680) on busy ones; the rate lies between the two. The leaves round the selection are planned too, which counts for
    /// a small one.
    /// </summary>
    public static double NetworkSeconds(CountryData country, IEnumerable<TileId> tiles)
    {
        int count = 0;
        double seconds = 0;
        foreach (var t in tiles)
        {
            double built = Math.Min(country.BuiltDensity(t), 4);
            seconds += 3 + 9 * built * built;
            count++;
        }
        return count == 0 ? 0 : 30 + seconds * (1 + 1.5 / Math.Sqrt(count));
    }

    /// <summary>
    /// The cube region's steps (#1507, G2 B3 row 8): every cube stage over the selection's LV95 box, in their order, each a
    /// <c>TerrainPreprocessor</c> switch (docs/notes/tools/cube-region-files.md), from the sources and the region's own leaves:
    /// nothing of the LV95 build is read (#1711, G2 D1), so with <see cref="Layers.CubeOnly"/> it is not built at all. The
    /// network's source files (OSM overlay, tram stops) go into the region's temp. The leaves' photos are a Godot tool mode
    /// (<c>--cubephotos</c>), run apart.
    /// </summary>
    private static void AddCubeSteps(SetupContext c, CubeWork work, List<Step> steps, bool wantFields, bool wantPistes, bool wantBuildings,
        Func<List<string>> buildingSources)
    {
        var p = c.Paths;
        string region = p.CubeRegion;
        string? skip = !c.Layers.HasFlag(Layers.Cube) ? "cube layer off" : c.Selection.Count == 0 ? "nothing selected"
            : !work.Any ? "every selected tile is ready" : null;
        string Box()
        {
            var (e0, n0, e1, n1) = work.Box!.Value;
            return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{e0:F0},{n0:F0},{e1:F0},{n1:F0}");
        }
        int tiles = work.Tiles.Count();
        // the stages that work over the whole region, not the box
        int regionTiles = c.Local.LeafReady.Union(work.ToBuild).Count();
        bool wantRoads = c.Layers.HasFlag(Layers.Roads);
        void Add(string title, string detail, double seconds, string? why, Func<List<string>?> args, long diskBytes = 0,
            Action? before = null, Action? after = null, bool needsTlm = false) => steps.Add(new Step
        {
            Title = title, Detail = detail, Seconds = seconds, Skip = skip ?? (needsTlm && !wantRoads ? "roads layer off" : why),
            DiskBytes = diskBytes, DiskPath = region,
            Run = async r =>
            {
                // asked when the step runs, not when the plan is made: on a fresh machine this very run downloads it
                if (needsTlm && p.TlmGpkg == null) { r.Fail("no swissTLM3D GeoPackage in " + p.TlmDir); return false; }
                before?.Invoke();
                if (args() is not { } a) { r.Fail($"{title}: a source file it reads is not in {p.Data}"); return false; }
                if (!await r.Tool("TerrainPreprocessor", a, LineProgress.None)) return false;
                after?.Invoke();
                return true;
            },
        });
        void Started()
        {
            foreach (var t in work.Tiles.Concat(work.Partly)) c.State.LeavesStarted.Add(SetupState.Key(t));
            c.State.Save(p);
        }
        void Finished()
        {
            // a stage that did not run left the leaves its kinds from before
            foreach (var key in work.ToBuild.Select(SetupState.Key))
                c.State.LeavesDone[key] = c.State.LeavesDone.GetValueOrDefault(key) | (c.Layers & CubeWork.InLeaves);
            foreach (var t in work.Tiles) c.State.LeavesStarted.Remove(SetupState.Key(t));
            c.State.Save(p);
        }
        // every height source here (#1578): swissALTI3D 0.5 m, then 2 m where 0.5 m has none (the stage takes the finest), and
        // IGN RGE ALTI where swissALTI3D has nothing (France, its own dz)
        string? alti2m = Directory.Exists(p.Alti2mDir) ? p.Alti2mDir : null;
        string? rgeAlti = c.RgeAlti ?? (Directory.Exists(p.RgeAltiDir) ? p.RgeAltiDir : null);
        string heightSources = "swissALTI3D 0.5 m" + (alti2m != null ? ", 2 m" : "") + (rgeAlti != null ? ", RGE ALTI" : "");
        Add("Cube heights", $"level-14 leaves of the selection into {region} (.cubl, one bundle per level-9 frame) from {heightSources}", 10 + tiles * 0.2, null,
            () =>
            {
                var a = new List<string> { "--cube", "--cube-out", region, "--in", p.AltiDir };
                if (alti2m != null) a.AddRange(["--in", alti2m]);
                if (rgeAlti != null) a.AddRange(["--rgealti", rgeAlti]);
                a.AddRange(["--cube-box", Box(), "--cube-cache", Path.Combine(p.Temp, "cube_cache")]);
                return a;
            }, diskBytes: tiles * CubeCacheBytesPerTile + work.ToBuild.Count * LeafBytesPerTile, before: Started);
        Add("Cube roads", "raw roads, tunnel holes and car parks per leaf (swissTLM3D)", 10 + tiles * 0.06, null,
            () =>
            {
                var a = new List<string> { "--cube-roads", "--cube-out", region, "--tlm", p.TlmGpkg!, "--cube-box", Box() };
                if (File.Exists(p.RouteKeys)) a.AddRange(["--route-keys", p.RouteKeys]);
                return a;
            }, needsTlm: true);
        // blocks side by side (#2905): RoadGen is one thread a block, a block and its share of a frame want up to ~3 GB; as many as the free memory
        // holds after 6 GB kept for the rest of the machine, 1-4 (the memory in use, not the total: the total says nothing of other work)
        var gc = GC.GetGCMemoryInfo();
        long free = gc.TotalAvailableMemoryBytes - gc.MemoryLoadBytes;
        int blocks = (int)Math.Clamp((free - (6L << 30)) / (3L << 30), 1, 4);
        Add("Cube buildings", "swissBUILDINGS3D with the GWR on the leaves", 120 + tiles * 0.2, !wantBuildings ? "buildings layer off" : null,
            () => ["--cube-buildings", "--cube-out", region, .. buildingSources(), "--cube-box", Box()]);
        // the network's source files over the region's own extent (#1711): the OSM overlay and nodes (OSM layer), the tram stops
        bool osm = c.Layers.HasFlag(Layers.Osm) && c.Layers.HasFlag(Layers.Roads);
        Add("Cube road sources", (osm ? "the OpenStreetMap overlay and nodes, " : "") + "tram stops and street names, into the region's temp", 10 + regionTiles * 0.01, null,
            () => osm && p.OsmPbf is { } pbf ? ["--cube-sources", "--cube-out", region, "--tlm", p.TlmGpkg!, "--osm-pbf", pbf] : ["--cube-sources", "--cube-out", region, "--tlm", p.TlmGpkg!],
            needsTlm: true);
        // before the network, which stands the lines' stops
        Add("Cube timetabled lines", "the listed bus and tram lines' weekday hour from GTFS on their OSM routes (transit_lines.json)", 60,
            !osm ? "OSM layer off" : p.Root == null ? NoLineList : null,
            () => p.OsmPbf is { } pbf && p.GtfsZip is { } gtfs
                ? ["--transit", "--cube-out", region, "--tlm", p.TlmGpkg!, "--osm", pbf, "--gtfs", gtfs, "--transit-lines", LineList(p)] : null,
            needsTlm: true);
        bool wantPlaces = c.Layers.HasFlag(Layers.Places);
        PlaceIndex? placesBefore = null;
        Add("Cube places", "places.json from the GWR towns and the TLM's summits and passes, in Earth positions", 6, !wantPlaces ? "places layer off" : null,
            () =>
            {
                var a = new List<string> { "--cube-places", "--cube-out", region, "--gwr", p.GwrSqlite };
                if (p.TlmGpkg is { } tlm) a.AddRange(["--tlm", tlm]);
                return a;
            },
            before: () => placesBefore = ReadPlaces(region),
            // the register on disk may be this selection's canton alone: the towns of a region built before from another stay
            after: () =>
            {
                if (placesBefore == null || ReadPlaces(region) is not { } now || now.Merge(placesBefore) == 0) return;
                File.WriteAllText(Path.Combine(region, PlaceIndex.FileName), now.ToJson());
            });
        Add("Cube road network", $"RoadGen's network stage on the work frames, {blocks} blocks at a time", NetworkSeconds(c.Country, work.Tiles) / blocks, null,
            () => ["--cube-network", "--cube-out", region, "--cube-box", Box(), "--blocks-parallel", blocks.ToString(System.Globalization.CultureInfo.InvariantCulture)],
            needsTlm: true);
        Add("Cube land cover", "the cover classes at every leaf vertex", 10 + tiles * 0.03, null,
            () => ["--cube-cover", "--cube-out", region, "--tlm", p.TlmGpkg!, "--cube-box", Box()], needsTlm: true);
        Add("Cube water", "lakes and rivers, beds and still levels on the leaves", 20 + regionTiles * 0.1, null,
            () => Directory.Exists(p.BathyDir) ? ["--cube-water", "--cube-out", region, "--bathy", p.BathyDir] : ["--cube-water", "--cube-out", region]);
        Add("Cube cover from the network", "street paving, tunnel roofs and laid-out car parks", 10 + tiles * 0.05, null,
            () => ["--cube-cover-network", "--cube-out", region, "--cube-box", Box()], needsTlm: true);
        Add("Cube trees", "surveyed trees and the scatter, seeded from the global lattice", 10 + tiles * 0.05, null,
            () => ["--cube-trees", "--cube-out", region, "--tlm", p.TlmGpkg!, "--cube-box", Box()], needsTlm: true);
        Add("Cube farm fields", "the fields whole into every leaf they touch", 30 + tiles * 0.01, !wantFields ? "fields layer off" : null,
            () =>
            {
                var a = new List<string> { "--cube-fields", "--cube-out", region, "--fields", p.LwbDir, "--cube-box", Box() };
                if (p.OsmPbf is { } pbf && File.Exists(p.GwrSqlite)) a.AddRange(["--osm-pbf", pbf, "--gwr", p.GwrSqlite]);
                return a;
            });
        bool gwrComes = File.Exists(p.GwrSqlite) || c.Layers.HasFlag(Layers.Cadastre) || c.Layers.HasFlag(Layers.Places);
        Add("Cube addresses", "street names and house numbers from the register of buildings (GWR)", 5 + tiles * 0.05,
            !wantBuildings ? "buildings layer off" : !gwrComes ? "cadastre and places off, and no register here" : null,
            () => File.Exists(p.GwrSqlite) ? ["--cube-addresses", "--cube-out", region, "--gwr", p.GwrSqlite, "--cube-box", Box()] : null);
        Add("Cube ski slopes", "the slopes at every leaf vertex (OSM, ODbL)", 20 + tiles * 0.01, !wantPistes ? "pistes layer off" : null,
            () => p.OsmPbf is { } pbf ? ["--cube-pistes", "--cube-out", region, "--osm-pbf", pbf, "--cube-box", Box()] : null);
        Add("Cube region files", "POIs, landings, airports, lifts from the sources on the leaves, in latitude, longitude and ellipsoidal height", 240 + regionTiles * 0.05, null,
            () =>
            {
                var a = new List<string> { "--cube-region-files", "--cube-out", region };
                if (p.TlmGpkg is { } tlm) a.AddRange(["--tlm", tlm]);
                if (p.OsmPbf is { } pbf) a.AddRange(["--osm-pbf", pbf]);
                if (File.Exists(p.GwrSqlite)) a.AddRange(["--gwr", p.GwrSqlite]);
                var bake = Path.Combine(p.Temp, "mapsetup_bake");
                if (Directory.Exists(bake) && Directory.GetFiles(bake, "swissboundaries3d_*.gpkg").OrderDescending(StringComparer.Ordinal).FirstOrDefault() is { } boundaries)
                    a.AddRange(["--boundaries", boundaries]);
                return a;
            }, after: Finished);
        bool global = Directory.Exists(p.CubeGlobal) && Directory.Exists(p.EtopoDir);
        Add("Cube pyramid", "levels 5-13 from the leaves into the global region", 60 + tiles * 0.3, global ? null : "no global region or ETOPO",
            () => ["--cube-swiss", "--cube-leaves", region, "--etopo", p.EtopoDir, "--cube-out", p.CubeGlobal]);
    }

    /// <summary>A km² of leaves with every layer (~0.94 MB measured over Geneva's region), and the parsed heights kept in the cache.</summary>
    private const long LeafBytesPerTile = 950_000, CubeCacheBytesPerTile = 20_000_000;

    /// <summary>What a finished km² takes on disk, for a quick total before there is a plan.</summary>
    public static long BuiltBytes(Layers layers) => (layers.BuildsLv95() ? BuiltBytesPerTile : 0)
        + (layers.BuildsLeaves() ? LeafBytesPerTile + CubeCacheBytesPerTile : 0);

    private const string NoLineList = "the list of lines is in the repository, which the game does not have";

    private static string LineList(Paths p) => Path.Combine(p.RepoRoot, "docs", "data", "transit_lines.txt");

    private static PlaceIndex? ReadPlaces(string dir)
    {
        var path = Path.Combine(dir, PlaceIndex.FileName);
        try { return File.Exists(path) ? PlaceIndex.FromJson(File.ReadAllText(path)) : null; }
        catch (Exception e) when (e is IOException or JsonException) { return null; }
    }

    /// <summary>The steps that build the LV95 tiles, skipped by <see cref="Layers.CubeOnly"/> (#1711).</summary>
    public static readonly IReadOnlySet<string> Lv95Steps = new HashSet<string>(StringComparer.Ordinal)
    {
        "Build terrain", "OpenStreetMap overlay", "Extract roads, cover and buildings", "Road network (RoadGen)", "Place index",
        "Farm fields", "Ski slopes", "Fingerprint tiles", "Street addresses", "Timetabled lines",
    };

    public static List<Step> Build(SetupContext c)
    {
        var p = c.Paths;
        var steps = new List<Step>();
        var sel = c.Selection.Tiles.ToList();
        var stats = c.Stats;

        // ---- which tiles need what -------------------------------------------------------
        bool lv95 = c.Layers.BuildsLv95();
        var cube = c.Layers.BuildsLeaves() ? CubeWork.For(sel, c.Local, c.State, c.Layers) : CubeWork.None;
        // with the leaves alone and every one of them here, there is nothing to fetch or unpack either
        bool work = lv95 || cube.Any;
        const string nothing = "every selected tile is ready";
        // a tile outside the country has no swissALTI3D to fetch
        var toDownload = (lv95 ? sel.Where(t => !c.Local.Built.Contains(t)) : [])
            .Union(cube.ToBuild).Union(cube.Again.Where(t => c.Country.SizeBytes(t) > 0))
            .Where(t => !c.Local.Downloaded.Contains(t)).ToList();
        var toBuild = sel.Where(t => !c.Local.Built.Contains(t)).ToList();
        bool wantRoads = c.Layers.HasFlag(Layers.Roads);
        // No GDAL gate since #537: the preprocessor reads the FileGDB itself, so the buildings
        // layer only needs its sheets downloaded.
        bool wantBuildings = c.Layers.HasFlag(Layers.Buildings);
        bool haveNationwideGpkg = File.Exists(NationwideBuildingsGpkg(p));
        var featureTiles = sel.Where(t =>
            (wantRoads && !RoadsDone(c, t)) || (wantBuildings && !BuildingsDone(c, t))).ToList();

        long downloadBytes = toDownload.Sum(c.Country.SizeBytes);
        steps.Add(new Step
        {
            Title = "Download terrain tiles",
            Detail = $"{toDownload.Count:N0} swissALTI3D tiles"
                     + (sel.Count > toDownload.Count ? $" ({sel.Count - toDownload.Count:N0} already here)" : ""),
            DownloadBytes = downloadBytes,
            DiskBytes = downloadBytes,
            DiskPath = p.AltiDir,
            Seconds = downloadBytes / stats.EffectiveDownload + (toDownload.Count > 0 ? 5 : 0),
            // No Python needed since #515 phase 1: SwissDownload talks to the STAC API itself, and
            // shares swiss_data.py's manifest, so neither tool re-downloads what the other fetched.
            Skip = toDownload.Count == 0 ? (work ? "all tiles already downloaded or built" : nothing) : null,
            Run = r =>
            {
                // still written: the terminal tool's --resume and swiss_data.py --tiles-file read it
                WriteTiles(DownloadTilesFile(p), toDownload);
                return r.Download(() => SwissDownload.AltiAsync(p.AltiDir, toDownload, r.Progress, r.Cancellation));
            },
        });

        // ---- swissTLM3D --------------------------------------------------------------------
        long tlmZip = c.Country.Extras.GetValueOrDefault("swisstlm3d", 4_800_000_000);
        bool needTlm = work && wantRoads && !c.Local.TlmExtracted;
        steps.Add(new Step
        {
            Title = "Download swissTLM3D",
            Detail = "roads, rail, rivers, land cover, trees — one nationwide file, fetched once",
            DownloadBytes = needTlm && !c.Local.TlmZip ? tlmZip : 0,
            DiskBytes = needTlm && !c.Local.TlmZip ? tlmZip : 0,
            DiskPath = p.TlmDir,
            Seconds = tlmZip / stats.EffectiveDownload + 5,
            Skip = !wantRoads ? "roads layer off" : !needTlm || c.Local.TlmZip ? "already here" : null,
            Run = r => r.Download(() => SwissDownload.TlmAsync(p.TlmDir, r.Progress, r.Cancellation)),
        });

        // ---- buildings sheets -----------------------------------------------------------------
        // the leaves shared with a finished tile are written again, so its buildings are needed as well
        var buildingTiles = (lv95 ? sel : []).Union(cube.Tiles).ToList();
        var sheets = c.Country.Sheets.Where(s => buildingTiles.Any(s.Touches)).ToList();
        // the buildings' sources for a stage (the LV95 features pass, the cube's buildings, #1508)
        List<string> BuildingSources()
        {
            var args = new List<string>();
            // A GeoPackage left by an older run (or the nationwide one) is still read; a
            // fresh region goes straight from the published sheet zips (#537).
            string gpkg = File.Exists(NationwideBuildingsGpkg(p)) ? NationwideBuildingsGpkg(p) : BuildingsOut(p);
            if (File.Exists(gpkg)) args.AddRange(["--buildings", gpkg]);
            else
                foreach (var sheet in sheets)
                {
                    // The newest flight of the sheet, not whichever the filesystem lists
                    // first: a folder holds two years of a sheet once it has been re-flown
                    // and re-downloaded (#597).
                    string zip = Directory.Exists(p.BuildingsDir)
                        ? SwissStacUtil.NewestSheetFile(
                            Directory.EnumerateFiles(p.BuildingsDir, $"swissbuildings3d_3_0_*_{sheet.Key}_*.gdb.zip")) ?? ""
                        : "";
                    if (zip.Length > 0) args.AddRange(["--buildings-gdb", zip]);
                }
            if (File.Exists(p.GwrSqlite)) args.AddRange(["--gwr", p.GwrSqlite]);
            return args;
        }
        bool haveNationwideZip = File.Exists(NationwideBuildingsZip(p));
        var sheetsToGet = sheets.Where(s => !c.Local.BuildingSheets.Contains(s.Key)).ToList();
        bool needSheets = wantBuildings && ((lv95 && featureTiles.Count > 0) || cube.Any) && !haveNationwideGpkg && !haveNationwideZip;
        long sheetBytes = sheetsToGet.Sum(s => s.Size);
        steps.Add(new Step
        {
            Title = "Download buildings",
            Detail = $"{sheets.Count} swissBUILDINGS3D sheets touch the selection",
            DownloadBytes = needSheets ? sheetBytes : 0,
            DiskBytes = needSheets ? sheetBytes : 0,
            DiskPath = p.BuildingsDir,
            Seconds = sheetBytes / stats.EffectiveDownload + 5,
            Skip = !c.Layers.HasFlag(Layers.Buildings) ? "buildings layer off"
                 : haveNationwideGpkg || haveNationwideZip ? "nationwide buildings already here"
                 : !needSheets || sheetsToGet.Count == 0 ? "already here" : null,
            Run = r =>
            {
                // still written: the terminal tool's --resume and swiss_data.py --tiles-file read it
                WriteTiles(SelectionTilesFile(p), sel);
                return r.Download(() => SwissDownload.BuildingsAsync(p.BuildingsDir, buildingTiles, r.Progress, r.Cancellation));
            },
        });

        // ---- GWR cadastre ----------------------------------------------------------------------
        var cantons = (work ? sel.Union(cube.Again) : sel).Select(t => c.Country.CantonAt(t)?.Code.ToLowerInvariant()).OfType<string>().Distinct().ToList();
        string gwrPick = cantons.Count == 1 ? cantons[0] : "ch";
        bool gwrCovered = c.Local.GwrSqlite && (c.State.GwrCantons is not { } had
                                                || had.Contains("ch") || cantons.All(had.Contains));
        bool wantGwr = work && (c.Layers.HasFlag(Layers.Cadastre) || c.Layers.HasFlag(Layers.Places));
        long gwrZip = c.Country.Extras.GetValueOrDefault("gwr_" + gwrPick, gwrPick == "ch" ? 945_000_000 : 60_000_000);
        long gwrSqlite = gwrPick == "ch" ? 1_710_000_000 : gwrZip * 2;
        steps.Add(new Step
        {
            Title = "Download GWR cadastre",
            Detail = gwrPick == "ch" ? "national register (the selection spans several cantons)" : $"register of {gwrPick.ToUpperInvariant()}",
            DownloadBytes = wantGwr && !gwrCovered && !c.Local.GwrZips.Contains(gwrPick) ? gwrZip : 0,
            DiskBytes = wantGwr && !gwrCovered && !c.Local.GwrZips.Contains(gwrPick) ? gwrZip : 0,
            DiskPath = p.GwrDir,
            Seconds = gwrZip / stats.EffectiveDownload + 3,
            Skip = !work ? nothing : !wantGwr ? "cadastre and places off" : gwrCovered ? "data.sqlite already covers the selection"
                 : c.Local.GwrZips.Contains(gwrPick) ? "already here" : null,
            Run = r => r.Download(() => SwissDownload.GwrAsync(p.GwrDir, gwrPick, r.Progress, r.Cancellation)),
        });

        // ---- cycle routes -----------------------------------------------------------------------
        bool wantRoutes = work && c.Layers.HasFlag(Layers.Routes) && wantRoads;
        long routesZip = c.Country.Extras.GetValueOrDefault("veloland", 40_000_000) + c.Country.Extras.GetValueOrDefault("mountainbikeland", 50_000_000);
        steps.Add(new Step
        {
            Title = "Download cycle routes",
            Detail = "Veloland + Mountainbikeland (ASTRA)",
            DownloadBytes = wantRoutes && !c.Local.RouteKeys && !c.Local.RoutesZips ? routesZip : 0,
            DiskBytes = wantRoutes && !c.Local.RouteKeys && !c.Local.RoutesZips ? routesZip : 0,
            DiskPath = p.RoutesDir,
            Seconds = routesZip / stats.EffectiveDownload + 4,
            // Neither Python nor GDAL since #537: the zips come down through SwissDownload and the
            // FileGDB inside them is read in-process.
            Skip = !work ? nothing : !wantRoutes ? "routes layer off"
                 : c.Local.RouteKeys || c.Local.RoutesZips ? "already here" : null,
            Run = async r =>
            {
                bool RoutesGdb(string key) => key.EndsWith("_2056.gdb.zip", StringComparison.OrdinalIgnoreCase);
                return await r.Download(() => SwissDownload.CollectionAsync(p.RoutesDir, "ch.astra.veloland",
                           null, r.Progress, r.Cancellation, assetFilter: RoutesGdb))
                    && await r.Download(() => SwissDownload.CollectionAsync(p.RoutesDir, "ch.astra.mountainbikeland",
                           null, r.Progress, r.Cancellation, assetFilter: RoutesGdb));
            },
        });

        // ---- OpenStreetMap (optional) -----------------------------------------------------------
        bool wantPistes = c.Layers.HasFlag(Layers.Pistes);
        bool wantOsm = work && ((c.Layers.HasFlag(Layers.Osm) && wantRoads) || wantPistes);
        long osmPbf = c.Country.Extras.GetValueOrDefault("osm", 550_000_000);
        steps.Add(new Step
        {
            Title = "Download OpenStreetMap",
            Detail = "Geofabrik Switzerland extract (ODbL), for one-way, lanes, sidewalks, cycleways and ski slopes",
            DownloadBytes = wantOsm && p.OsmPbf == null ? osmPbf : 0,
            DiskBytes = wantOsm && p.OsmPbf == null ? osmPbf : 0,
            DiskPath = p.OsmDir,
            Seconds = osmPbf / stats.EffectiveDownload + 3,
            Skip = !work ? nothing : !wantOsm ? "OSM layer off" : p.OsmPbf != null ? "already here" : null,
            Run = r => r.Download(() => SwissDownload.OsmAsync(p.OsmDir, r.Progress, r.Cancellation)),
        });

        // ---- the Swiss GTFS timetable (#2064), for the timetabled lines: with the OSM layer, whose route relations they follow
        bool wantTransit = work && p.Root != null && c.Layers.HasFlag(Layers.Osm) && wantRoads;
        const long gtfsZip = 290_000_000;
        steps.Add(new Step
        {
            Title = "Download timetable",
            Detail = "the Swiss GTFS timetable (opentransportdata.swiss, free), for the timetabled bus and tram lines",
            DownloadBytes = wantTransit && p.GtfsZip == null ? gtfsZip : 0,
            DiskBytes = wantTransit && p.GtfsZip == null ? gtfsZip : 0,
            DiskPath = p.GtfsDir,
            Seconds = gtfsZip / stats.EffectiveDownload + 3,
            Skip = !work ? nothing : p.Root == null ? NoLineList : !wantTransit ? "OSM layer off" : p.GtfsZip != null ? "already here" : null,
            Run = r => r.Download(() => SwissDownload.GtfsAsync(p.GtfsDir, r.Progress, r.Cancellation)),
        });

        // ---- farm fields (#494) -----------------------------------------------------------------
        bool wantFields = c.Layers.HasFlag(Layers.Fields);
        bool haveLwb = Directory.Exists(p.LwbDir) && Directory.EnumerateFiles(p.LwbDir, "lwb_nutzungsflaechen_*_lv95.zip").Any();
        steps.Add(new Step
        {
            Title = "Download farm fields",
            Detail = "LWB Nutzungsflaechen per canton (geodienste.ch, the freely published ones)",
            DownloadBytes = work && wantFields && !haveLwb ? 1_150_000_000 : 0,
            DiskBytes = work && wantFields && !haveLwb ? 1_150_000_000 : 0,
            DiskPath = p.LwbDir,
            Seconds = 1_150_000_000 / stats.EffectiveDownload + 5,
            Skip = !work ? nothing : !wantFields ? "fields layer off" : haveLwb ? "already here" : null,
            Run = r => r.Download(() => SwissDownload.LwbAsync(p.LwbDir, r.Progress, r.Cancellation)),
        });

        // ---- unpack ------------------------------------------------------------------------------
        steps.Add(new Step
        {
            Title = "Unpack swissTLM3D",
            Detail = "the preprocessor reads the GeoPackage itself",
            DiskBytes = needTlm ? (long)(tlmZip * TlmExtractFactor) : 0,
            DiskPath = p.TlmDir,
            Seconds = tlmZip * TlmExtractFactor / stats.ExtractBytesPerSec,
            Skip = !wantRoads ? "roads layer off" : !needTlm ? "already unpacked" : null,
            Run = r => r.Extract(p.TlmDir, "*.gpkg.zip", e => e.Name.EndsWith(".gpkg", StringComparison.OrdinalIgnoreCase), p.TlmDir),
        });
        steps.Add(new Step
        {
            Title = "Unpack GWR cadastre",
            Detail = $"data.sqlite from gwr_{gwrPick}.zip",
            DiskBytes = wantGwr && !gwrCovered ? gwrSqlite : 0,
            DiskPath = p.GwrDir,
            Seconds = gwrSqlite / stats.ExtractBytesPerSec,
            Skip = !work ? nothing : !wantGwr ? "cadastre and places off" : gwrCovered ? "data.sqlite already covers the selection" : null,
            Run = async r =>
            {
                bool ok = await r.Extract(p.GwrDir, $"gwr_{gwrPick}.zip", e => e.Name == "data.sqlite", p.GwrDir, overwrite: true);
                if (ok)
                {
                    c.State.GwrCantons = gwrPick == "ch" ? ["ch"] : cantons;
                    c.State.Save(p);
                }
                return ok;
            },
        });

        // ---- GDAL exports --------------------------------------------------------------------------
        steps.Add(new Step
        {
            Title = "Export cycle routes",
            Detail = "route_keys.sqlite: which roads are on a signed route",
            Seconds = 20,
            Skip = !work ? nothing : !wantRoutes ? "routes layer off" : c.Local.RouteKeys ? "already exported" : null,
            Run = r => r.Tool("TerrainPreprocessor",
                ["--export-route-keys", p.RoutesDir, "--temp", p.Temp], LineProgress.None),
        });

        var bounds = c.Selection.Bounds();
        // No "export buildings" step any more (#537): the preprocessor reads the swissBUILDINGS3D
        // FileGDB zips itself, so there is no GeoPackage to convert to first and no GDAL to need.

        // ---- processing ------------------------------------------------------------------------------
        int builtTotal = c.Local.Built.Count + toBuild.Count;
        steps.Add(new Step
        {
            Title = "Build terrain",
            Detail = $"{toBuild.Count:N0} tiles -> .terr + .terrc, then the far horizon",
            DiskBytes = toBuild.Count * 510_000L,
            DiskPath = p.Chunks,
            Seconds = stats.ToolStartSec + toBuild.Count * stats.TerrainCoreSecPerTile / c.Cores
                      + builtTotal * 0.0006 + c.Local.Downloaded.Count * 0.0005,
            Skip = toBuild.Count == 0 ? "all selected tiles already built" : null,
            Run = async r =>
            {
                var clock = Stopwatch.StartNew();
                bool ok = await r.Tool("TerrainPreprocessor", ["--in", p.AltiDir, "--out", p.Chunks], LineProgress.Counter);
                if (ok && toBuild.Count >= 20)
                    stats.TerrainCoreSecPerTile = Stats.Blend(stats.TerrainCoreSecPerTile,
                        Math.Max(0, clock.Elapsed.TotalSeconds - stats.ToolStartSec) * c.Cores / toBuild.Count);
                return ok;
            },
        });

        string? osmSkip = !(c.Layers.HasFlag(Layers.Osm) && wantRoads) ? "OSM layer off"
            : toBuild.Count == 0 && featureTiles.Count == 0 && File.Exists(Path.Combine(p.Temp, "osm_overlay.tsv"))
              && File.Exists(Path.Combine(p.Temp, "osm_nodes.tsv")) ? "overlay up to date" : null; // osm_nodes.tsv: #347
        // Before the extraction: the road network stage at its end reads the overlay. The whole
        // built region, not just the selection, so a second selection does not shrink it.
        steps.Add(new Step
        {
            Title = "OpenStreetMap overlay",
            Detail = "OSM road attributes, signals and turn restrictions matched to TLM lines (osm_overlay.tsv, osm_nodes.tsv, temp dir)",
            Seconds = 10 + builtTotal * 0.01,
            Skip = osmSkip,
            Run = r =>
            {
                if (p.TlmGpkg is not { } tlm) { r.Fail("no swissTLM3D GeoPackage in " + p.TlmDir); return Task.FromResult(false); }
                if (p.OsmPbf is not { } pbf) { r.Fail("no switzerland-*.osm.pbf in " + p.OsmDir); return Task.FromResult(false); }
                return r.Tool("TerrainPreprocessor", ["--out", p.Chunks, "--tlm", tlm, "--osm-overlay", pbf], LineProgress.None);
            },
        });

        // the timetabled lines (#2064) of TransitLines.DefaultFile whose stops lie in the built region, before the extraction:
        // the network stage at its end stands their stop props (transit_lines.json in the chunks)
        bool transitLayer = c.Layers.HasFlag(Layers.Osm) && wantRoads;
        steps.Add(new Step
        {
            Title = "Timetabled lines",
            Detail = "the listed bus and tram lines' weekday hour from GTFS on their OSM routes (transit_lines.json)",
            Seconds = 60,
            Skip = p.Root == null ? NoLineList : !transitLayer ? "OSM layer off"
                 : toBuild.Count == 0 && featureTiles.Count == 0 && File.Exists(Path.Combine(p.Chunks, TransitLineFile.FileName)) ? "lines up to date" : null,
            Run = r =>
            {
                if (p.TlmGpkg is not { } tlm) { r.Fail("no swissTLM3D GeoPackage in " + p.TlmDir); return Task.FromResult(false); }
                if (p.OsmPbf is not { } pbf) { r.Fail("no switzerland-*.osm.pbf in " + p.OsmDir); return Task.FromResult(false); }
                if (p.GtfsZip is not { } gtfs) { r.Fail("no gtfs_fp*.zip in " + p.GtfsDir); return Task.FromResult(false); }
                var list = LineList(p);
                return r.Tool("TerrainPreprocessor", ["--transit", "--out", p.Chunks, "--tlm", tlm, "--osm", pbf, "--gtfs", gtfs, "--transit-lines", list], LineProgress.None);
            },
        });

        var tlmGpkgFuture = () => p.TlmGpkg;
        steps.Add(new Step
        {
            Title = "Extract roads, cover and buildings",
            Detail = $"{featureTiles.Count:N0} tiles: "
                     + string.Join(", ", new[] { wantRoads ? "roads, rivers, land cover, trees" : null, wantBuildings ? "buildings" : null }.OfType<string>()),
            DiskBytes = featureTiles.Count * (BuiltBytesPerTile - 510_000L),
            DiskPath = p.Chunks,
            Seconds = stats.ToolStartSec * 2 + featureTiles.Count * stats.FeaturesCoreSecPerTile / c.Cores,
            Skip = featureTiles.Count == 0 ? (wantRoads || wantBuildings ? "already extracted for every tile" : "roads and buildings off") : null,
            Run = async r =>
            {
                WriteTiles(SelectionTilesFile(p), featureTiles);
                var args = new List<string> { "--out", p.Chunks, "--features-only", "--tiles-file", SelectionTilesFile(p) };
                if (wantRoads)
                {
                    if (tlmGpkgFuture() is not { } tlm) { r.Fail("no swissTLM3D GeoPackage in " + p.TlmDir); return false; }
                    args.AddRange(["--tlm", tlm, "--cover"]);
                    if (File.Exists(p.RouteKeys)) args.AddRange(["--route-keys", p.RouteKeys]);
                    // the cover pass ends with the lake and river beds (#298): surveyed where the zips are
                    if (Directory.Exists(p.BathyDir)) args.AddRange(["--bathy", p.BathyDir]);
                }
                if (wantBuildings) args.AddRange(BuildingSources());
                var clock = Stopwatch.StartNew();
                bool ok = await r.Tool("TerrainPreprocessor", args, LineProgress.Batch);
                if (!ok) return false;
                var done = (wantRoads ? Layers.Roads : 0) | (wantBuildings ? Layers.Buildings : 0);
                foreach (var t in featureTiles)
                {
                    c.State.FeaturesDone[SetupState.Key(t)] = c.State.FeaturesDone.GetValueOrDefault(SetupState.Key(t)) | done;
                    // TerrainPreprocessor ends the road extraction with the network stage
                    if (wantRoads) c.State.JunctionsDone.Add(SetupState.Key(t));
                }
                c.State.Save(p);
                if (featureTiles.Count >= 20)
                    stats.FeaturesCoreSecPerTile = Stats.Blend(stats.FeaturesCoreSecPerTile,
                        Math.Max(0, clock.Elapsed.TotalSeconds - 2 * stats.ToolStartSec) * c.Cores / featureTiles.Count);
                return true;
            },
        });

        steps.Add(new Step
        {
            Title = "Road network (RoadGen)",
            Detail = "junctions and v3 road attributes again, from the kept raw roads (new OSM overlay)",
            Seconds = 3 + sel.Count * stats.RoadGenSecPerTile,
            // the extraction step ends with the network stage for the tiles it extracted; this
            // reruns it for the selection when the overlay changed or a tile predates the stage
            Skip = !wantRoads ? "roads layer off"
                 : sel.All(featureTiles.Contains) ? "done by the extraction step"
                 : osmSkip == null ? null
                 : sel.All(t => featureTiles.Contains(t) || c.State.JunctionsDone.Contains(SetupState.Key(t))) ? "all done" : null,
            Run = async r =>
            {
                WriteTiles(SelectionTilesFile(p), sel);
                // --skip-rewritten: a tile rewritten before the raw input was kept is left alone,
                // never trimmed twice; every other tile rebuilds from its raw input
                bool ok = await r.Tool("RoadGen", ["--rewrite", "--chunks", p.Chunks, "--tiles-file", SelectionTilesFile(p), "--skip-rewritten"], LineProgress.None);
                if (ok)
                {
                    foreach (var t in sel) c.State.JunctionsDone.Add(SetupState.Key(t));
                    c.State.Save(p);
                }
                return ok;
            },
        });

        bool wantPlaces = c.Layers.HasFlag(Layers.Places);
        steps.Add(new Step
        {
            Title = "Place index",
            Detail = "places.json for the in-game Tab search (towns, summits, passes), then pois.bin, the adventure's places (#1224)",
            Seconds = 6 + builtTotal * 0.0003,
            Skip = !wantPlaces ? "places layer off"
                 : toBuild.Count == 0 && File.Exists(Path.Combine(p.Chunks, PlaceIndex.FileName)) ? "no new terrain" : null,
            Run = r =>
            {
                if (!File.Exists(p.GwrSqlite)) { r.Fail("places need the GWR data.sqlite"); return Task.FromResult(false); }
                var args = new List<string> { "--out", p.Chunks, "--places-only", "--gwr", p.GwrSqlite };
                if (p.TlmGpkg is { } tlm) args.AddRange(["--tlm", tlm]);
                // the points of interest follow the places (#1224): castles from OSM, cantons from swissBOUNDARIES3D
                // (MapSetup's country bake caches it) when they are here, else the nearest town's canton
                if (p.OsmPbf is { } osm) args.AddRange(["--osm-pbf", osm]);
                var bake = Path.Combine(p.Temp, "mapsetup_bake");
                if (Directory.Exists(bake) && Directory.GetFiles(bake, "swissboundaries3d_*.gpkg").OrderDescending(StringComparer.Ordinal).FirstOrDefault() is { } boundaries)
                    args.AddRange(["--boundaries", boundaries]);
                return r.Tool("TerrainPreprocessor", args, LineProgress.None);
            },
        });

        steps.Add(new Step
        {
            Title = "Street addresses",
            Detail = "addr_E_N.adr for every built tile: GWR entrances, the street names and house numbers on the walls (#2462)",
            Seconds = 10 + builtTotal * 0.005,
            Skip = !wantBuildings ? "buildings layer off" : !File.Exists(p.GwrSqlite) ? "no GWR data.sqlite" : null,
            Run = r => r.Tool("TerrainPreprocessor", ["--out", p.Chunks, "--addresses", "--gwr", p.GwrSqlite], LineProgress.None),
        });

        steps.Add(new Step
        {
            Title = "Farm fields",
            Detail = "fields_E_N.fld for every built tile (LWB polygons; OSM for the gated cantons if the OSM extract and GWR are here)",
            Seconds = 60 + builtTotal * 0.02,
            Skip = !wantFields ? "fields layer off" : null,
            Run = r =>
            {
                var args = new List<string> { "--out", p.Chunks, "--fields", p.LwbDir };
                if (p.OsmPbf is { } pbf && File.Exists(p.GwrSqlite)) args.AddRange(["--osm-pbf", pbf, "--gwr", p.GwrSqlite]);
                return r.Tool("TerrainPreprocessor", args, LineProgress.None);
            },
        });

        steps.Add(new Step
        {
            Title = "Ski slopes",
            Detail = "pistes_E_N.pst for every built tile (OSM piste:type, ODbL)",
            Seconds = 20 + builtTotal * 0.01,
            Skip = !wantPistes ? "pistes layer off" : null,
            Run = r =>
            {
                if (p.OsmPbf is not { } pbf) { r.Fail("ski slopes need the OpenStreetMap extract"); return Task.FromResult(false); }
                return r.Tool("TerrainPreprocessor", ["--out", p.Chunks, "--pistes", "--osm-pbf", pbf], LineProgress.None);
            },
        });

        AddCubeSteps(c, cube, steps, wantFields, wantPistes, wantBuildings, BuildingSources);

        // last: every preprocessor pass refreshes the tiles' content hashes itself, but RoadGen's
        // rewrite runs on its own; incremental (a file is read again only when its size or time
        // changed), so a run that changed nothing only lists the tiles (#924)
        steps.Add(new Step
        {
            Title = "Fingerprint tiles",
            Detail = "each tile's content hash into manifest.json (what a film was rendered on)",
            Seconds = 3 + toBuild.Count * 0.03 + featureTiles.Count * 0.02,
            Run = r => r.Tool("TerrainPreprocessor", ["--out", p.Chunks, "--temp", p.Temp, "--manifest-hash"], LineProgress.None),
        });

        // the cube region alone (#1711): no LV95 step, the cube steps read the sources and their own leaves
        if (!lv95)
            foreach (var st in steps.Where(st => Lv95Steps.Contains(st.Title)))
                st.Skip = "cube only: no LV95 build (#1711)";

        // the C# tools are built once, just before the first step that needs them
        int firstTool = steps.FindIndex(st => st.Title == "Build terrain");
        bool anyTool = steps.Skip(firstTool).Any(st => st.Skip == null);
        steps.Insert(firstTool, new Step
        {
            Title = "Prepare processing tools",
            Detail = "dotnet build of RoadGen (Release); the preprocessor runs in-process",
            // No repository means the game, which has the processing tools compiled into it and no
            // .NET SDK to build anything with: there is nothing for this step to do there.
            Seconds = p.Root == null ? 0
                : File.Exists(StepRun.ToolDll(p, "TerrainPreprocessor")) && File.Exists(StepRun.ToolDll(p, "RoadGen")) ? 8 : 45,
            Skip = p.Root == null ? "built into the game" : !lv95 ? "the cube stages run in this process" : anyTool ? null : "nothing to process",
            Run = r => r.BuildTools(),
        });
        return steps;
    }

    private static bool RoadsDone(SetupContext c, TileId t) =>
        c.State.FeaturesDone.GetValueOrDefault(SetupState.Key(t)).HasFlag(Layers.Roads)
        || File.Exists(Path.Combine(c.Paths.Chunks, CoverFormat.FileName(t)));

    private static bool BuildingsDone(SetupContext c, TileId t) =>
        c.State.FeaturesDone.GetValueOrDefault(SetupState.Key(t)).HasFlag(Layers.Buildings)
        || File.Exists(Path.Combine(c.Paths.Chunks, BuildingFormat.FileName(t)));

    private static void WriteTiles(string path, IEnumerable<TileId> tiles)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllLines(path, tiles.OrderBy(t => t.E).ThenBy(t => t.N).Select(SetupState.Key));
    }
}

public enum LineProgress { None, Counter, Batch, Source }

/// <summary>
/// Where a running step reports to. The terminal tool implements this over a Spectre progress
/// bar; the game implements it over <c>DownloadJob</c>, which the map screen polls. Keeping it
/// this small is the point: a step may only move a bar, say what it is doing, and write its log.
/// </summary>
public interface IStepProgress
{
    /// <summary>How far the step has got, 0-100.</summary>
    double Value { set; }

    /// <summary>
    /// The step's latest line, shown beside the bar. Already trimmed and shortened by
    /// <see cref="StepRun"/>; an implementation that renders markup must escape it itself.
    /// </summary>
    void Show(string text);

    /// <summary>Every line the step produced, verbatim, for the step's log file.</summary>
    void Log(string line);
}

/// <summary>
/// Runs one step: starts the tool, logs every line to the step's log file, turns the tool's own
/// progress output into the progress bar, and shows its latest line beside it.
/// </summary>
public sealed partial class StepRun
{
    private readonly SetupContext _c;
    private readonly IStepProgress _progress;
    private readonly string _title;
    private readonly StreamWriter _log;
    private readonly CancellationToken _ct;

    public string? Error { get; private set; }

    public StepRun(SetupContext c, IStepProgress progress, string title, StreamWriter log, CancellationToken ct)
    {
        _c = c;
        _progress = progress;
        _title = title;
        _log = log;
        _ct = ct;
    }

    public void Fail(string message)
    {
        Error = message;
        Log("error: " + message);
    }

    private void Log(string line)
    {
        lock (_log) _log.WriteLine(line);
        _progress.Log(line);
    }

    /// <summary>The step's latest line, shortened to fit beside a progress bar.</summary>
    private void Show(string line)
    {
        var text = line.Trim();
        if (text.Length > 60) text = text[..59] + "…";
        _progress.Show(text);
    }

    /// <summary>
    /// The built tool, under whichever target framework folder it landed in — the preprocessor moved
    /// from net9.0 to net8.0 when the game started hosting it (#515 phase 2), and a machine may
    /// still have the old build lying beside the new one.
    /// </summary>
    public static string ToolDll(Paths p, string name)
    {
        string release = Path.Combine(p.Tools, name, "bin", "Release");
        foreach (string framework in new[] { "net8.0", "net9.0" })
        {
            string dll = Path.Combine(release, framework, name + ".dll");
            if (File.Exists(dll)) return dll;
        }
        return Path.Combine(release, "net8.0", name + ".dll");
    }

    public async Task<bool> BuildTools()
    {
        foreach (var name in new[] { "TerrainPreprocessor", "RoadGen" })
        {
            Show("building " + name);
            if (await Exec("dotnet", ["build", Path.Combine(_c.Paths.Tools, name), "-c", "Release", "-nologo", "-v", "q"],
                    LineProgress.None) != 0)
            {
                Fail($"dotnet build {name} failed (see the log)");
                return false;
            }
        }
        _progress.Value = 100;
        return true;
    }

    /// <summary>
    /// Runs one of the C# tools. The preprocessor runs <b>in-process</b> since #515 phase 2 — no
    /// .NET SDK, no subprocess, and cancellation reaches its stage loops directly — which is what
    /// lets the game build tiles at all. RoadGen is still a subprocess: its entry point is
    /// top-level statements with no library seam, and its one step is skipped in practice (the
    /// extraction step does the network pass).
    /// </summary>
    public async Task<bool> Tool(string name, IReadOnlyList<string> args, LineProgress parse)
    {
        if (name == "TerrainPreprocessor")
        {
            Log($"$ {name} {string.Join(' ', args)}  (in-process)");
            int inProcess = await UnitSport.Tools.Preprocessor.Preprocessor.RunAsync(
                args, new ToolLog(this, parse), _ct);
            if (inProcess != 0) Fail($"{name} returned {inProcess}");
            return inProcess == 0;
        }

        if (_c.Paths.Root == null)
        {
            Fail($"{name} can only run from the repository, and this is not one");
            return false;
        }
        var dll = ToolDll(_c.Paths, name);
        if (!File.Exists(dll)) { Fail($"{dll} missing (the tools step did not run?)"); return false; }
        int code = await Exec("dotnet", [dll, .. args], parse);
        if (code != 0) Fail($"{name} exited with {code}");
        return code == 0;
    }

    /// <summary>
    /// The in-process preprocessor's output, turned into exactly what the subprocess path makes of
    /// the same lines — so a step's bar and its log read the same either way.
    /// </summary>
    private sealed class ToolLog : UnitSport.Tools.Preprocessor.IPreprocessorLog
    {
        private readonly StepRun _run;
        private readonly LineProgress _parse;

        public ToolLog(StepRun run, LineProgress parse)
        {
            _run = run;
            _parse = parse;
        }

        public void Line(string text) => _run.OnToolLine(text, _parse);

        public void Progress(string stage, double fraction)
        {
            if (stage.Length > 0) _run.Show(stage);
            _run._progress.Value = Math.Clamp(fraction * 100.0, 0, 100);
        }
    }

    /// <summary>One line of a tool's output: logged, shown, and scanned for its own counter.</summary>
    private void OnToolLine(string line, LineProgress parse)
    {
        Log(line);
        Show(line);
        var m = parse switch
        {
            LineProgress.Counter => CounterLine().Match(line),
            LineProgress.Batch or LineProgress.Source => BatchLine().Match(line),
            _ => Match.Empty,
        };
        if (m.Success && double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out double total) && total > 0)
            _progress.Value = 100.0 * double.Parse(m.Groups[1].Value,
                System.Globalization.CultureInfo.InvariantCulture) / total;
    }

    /// <summary>The step's progress sink, for a stage that reports its own progress.</summary>
    public IStepProgress Progress => _progress;

    /// <summary>Cancelled when the player stops the download.</summary>
    public CancellationToken Cancellation => _ct;

    /// <summary>
    /// Runs one of the C# downloads and folds what it measured back into this machine's rate, so
    /// the estimates keep converging on the real connection rather than the author's.
    /// </summary>
    public async Task<bool> Download(Func<Task<DownloadResult>> download)
    {
        var result = await download();
        if (result.Error != null)
        {
            Fail(result.Error);
            return false;
        }
        Log($"{result.Files} files, {result.Bytes:N0} bytes in {result.Seconds:F1} s ({result.Skipped} already current)");
        if (result.Bytes > 50_000_000 && result.Seconds > 1)
            _c.Stats.DownloadBytesPerSec = Stats.Blend(_c.Stats.DownloadBytesPerSec, result.Bytes / result.Seconds);
        return true;
    }

    public Task<bool> Extract(string dir, string zipPattern, Func<ZipArchiveEntry, bool> pick, string outDir, bool overwrite = false)
    {
        return Task.Run(() =>
        {
            var zip = Directory.Exists(dir)
                ? Directory.EnumerateFiles(dir, zipPattern).OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault()
                : null;
            if (zip == null) { Fail($"no {zipPattern} in {dir}"); return false; }
            using var archive = ZipFile.OpenRead(zip);
            var entries = archive.Entries.Where(pick).ToList();
            if (entries.Count == 0) { Fail($"nothing to unpack in {Path.GetFileName(zip)}"); return false; }
            long total = entries.Sum(e => e.Length), done = 0;
            var buffer = new byte[1 << 20];
            foreach (var entry in entries)
            {
                var dest = Path.Combine(outDir, entry.Name);
                if (File.Exists(dest) && !overwrite) continue;
                Show($"{entry.Name} ({entry.Length / 1e9:F1} GB)");
                Log($"unpacking {entry.FullName} from {zip} to {dest}");
                var tmp = dest + ".part";
                using (var src = entry.Open())
                using (var dst = File.Create(tmp))
                {
                    int n;
                    while ((n = src.Read(buffer)) > 0)
                    {
                        _ct.ThrowIfCancellationRequested();
                        dst.Write(buffer, 0, n);
                        done += n;
                        _progress.Value = 100.0 * done / Math.Max(1, total);
                    }
                }
                File.Move(tmp, dest, overwrite: true);
            }
            return true;
        }, _ct);
    }

    [GeneratedRegex(@"\[(\d+)/(\d+)\]")]
    private static partial Regex CounterLine();

    [GeneratedRegex(@"(?:batch|source) (\d+)/(\d+)")]
    private static partial Regex BatchLine();

    private async Task<int> Exec(string exe, IReadOnlyList<string> args, LineProgress parse)
    {
        var psi = new ProcessStartInfo(exe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _c.Paths.Root,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["PYTHONUNBUFFERED"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        Log($"$ {exe} {string.Join(' ', args.Select(a => a.Contains(' ') ? $"\"{a}\"" : a))}");

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("could not start " + exe);
        void OnLine(string? line)
        {
            if (line == null) return;
            Log(line);
            Show(line);
            var m = parse switch
            {
                LineProgress.Counter => CounterLine().Match(line),
                LineProgress.Batch or LineProgress.Source => BatchLine().Match(line),
                _ => Match.Empty,
            };
            if (m.Success && double.TryParse(m.Groups[2].Value, out double total) && total > 0)
                _progress.Value = 100.0 * double.Parse(m.Groups[1].Value) / total;
        }
        proc.OutputDataReceived += (_, e) => OnLine(e.Data);
        proc.ErrorDataReceived += (_, e) => OnLine(e.Data);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        try
        {
            await proc.WaitForExitAsync(_ct);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            throw;
        }
        return proc.ExitCode;
    }

}
