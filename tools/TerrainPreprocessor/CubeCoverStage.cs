using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The cover on work frames (#1507, G2 B3 PR 5a; docs/notes/tools/cube-cover.md): <see cref="CoverExtractor"/>'s area
/// layers and overrides at every vertex of a region's leaves (<see cref="FrameCoverSpace"/>), one frame at a time in the
/// driver's order, written as each leaf's <see cref="LeafKind.Cover"/> through the <see cref="LeafWriter"/>'s cover seam
/// (a vertex two leaves share takes its owner's class). The passes that need the network stage's final roads (street
/// paving, tunnel roofs, laid-out car parks) and the buildings' facades, and the trees, come with B3 4b and PR 5b.
///
/// <code>
/// --cube-cover --cube-out REGION --tlm GPKG [--cover-overrides JSON] [--cube-box minE,minN,maxE,maxN] [--jobs N]
/// --cube-cover --cube-out REGION --cube-geo-box S,W,N,E --osm-pbf PBF [--land-cover [GRID@]TIF] [--ohn-water GEOJSON ...]
///   [--ohn-courses GEOJSON ...] [--geo-dtm [GRID@]TIF] [--cube-temp DIR]
/// </code>
/// The second form (#2218, Ontario P3): <see cref="GeoCover"/>, a land-cover raster, OSM's areas and the Ontario Hydro
/// Network instead of swissTLM3D.
/// </summary>
public static class CubeCoverStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-cover");

    public static int Run(IReadOnlyList<string> args, CancellationToken ct)
    {
        string? osmPbf = null, landCover = null, dtmSpec = null, temp = null;
        var ohnWater = new List<string>();
        var ohnCourses = new List<string>();
        (double S, double W, double N, double E)? geoBox = null;
        string? region = null, tlm = null, overrides = File.Exists("docs/data/cover_overrides.json") ? "docs/data/cover_overrides.json" : null;
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-cover": break;
                case "--cube-out": region = args[++i]; break;
                case "--tlm": tlm = args[++i]; break;
                case "--osm-pbf": osmPbf = args[++i]; break;
                case "--land-cover": landCover = args[++i]; break;
                case "--ohn-water": ohnWater.Add(args[++i]); break;
                case "--ohn-courses": ohnCourses.Add(args[++i]); break;
                case "--geo-dtm": dtmSpec = args[++i]; break;
                case "--cube-temp": temp = args[++i]; break;
                case "--cube-geo-box":
                    var g = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (g.Length != 4) { Console.Error.WriteLine("--cube-geo-box S,W,N,E (degrees)"); return 2; }
                    geoBox = (g[0], g[1], g[2], g[3]);
                    break;
                case "--cover-overrides": overrides = args[++i]; break;
                case "--jobs": jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--cube-box":
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--cube-box minE,minN,maxE,maxN (LV95 m)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-cover: unknown option {args[i]}"); return 2;
            }
        }
        if (geoBox != null) return RunGeo(region, geoBox.Value, osmPbf, landCover, ohnWater, ohnCourses, dtmSpec, temp, box, jobs, ct);
        if (region == null || tlm == null) { Console.Error.WriteLine("--cube-cover needs --cube-out REGION (with its heights) and --tlm GPKG"); return 2; }
        if (!File.Exists(tlm)) { Console.Error.WriteLine($"swissTLM3D GeoPackage not found: {tlm}"); return 1; }

        var sw = Stopwatch.StartNew();
        var heights = new RegionHeights(region);
        var wanted = heights.Leaves.Where(k => box is not { } b || CubeRoadStage.InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-cover: no leaf with heights in {region}"); return 2; }
        var driver = new FrameDriver(wanted, 0, heights.SeaLevel, heights.FrameLevel);
        Console.WriteLine($"cube cover: {wanted.Count} leaves in {driver.Frames.Count} frames");
        var writer = new LeafWriter(region, driver.FrameLevel, [LeafKind.Cover], [LatticeKind.Cover]);
        var histogram = new SortedDictionary<CoverClass, long>();
        long vertices = 0, copied = 0, samples = 0;
        using var conn = GeoPackageReader.Open(tlm);
        foreach (var plan in driver.Frames)
        {
            ct.ThrowIfCancellationRequested();
            var fs = Stopwatch.StartNew();
            var space = new FrameCoverSpace(plan, new FrameGround(plan.Frame, heights.Read, driver.LeafLevel));
            var x = new CoverExtractor(tlm) { OverridesPath = overrides };
            // no margin: an area that touches no wanted leaf draws on none (as the LV95 build's tiles)
            x.RasteriseLayers(conn, space, plan.Region(Lv95Source.Instance, 0));
            var sections = new Dictionary<CubeKey, List<LeafSection>>();
            foreach (var leaf in plan.Core)
            {
                var cells = space.Cover[leaf];
                sections[leaf] = [LeafCover.Encode(cells, plan.Transform(leaf).Bits)];
                vertices += cells.Length;
                foreach (byte c in cells) histogram[(CoverClass)c] = histogram.GetValueOrDefault((CoverClass)c) + 1;
            }
            var seams = writer.WriteFrame(plan, sections);
            heights.Reload(plan.Cell);
            foreach (var st in seams) { samples += st.Samples; copied += st.Copied; }
            Console.WriteLine($"  frame {plan.Cell.Describe()}: {plan.Core.Count} leaves, {x.LayerRings.Values.Sum()} rings, {fs.Elapsed.TotalSeconds:F1} s; "
                + string.Join(", ", seams.Select(st => $"seam: {st.Copied} of {st.Samples} shared vertices copied ({st.CopiedAcrossFrames} across frames)"))
                + $"; {sw.Elapsed.TotalSeconds:F0} s");
        }
        var manifestPath = Path.Combine(region, CubeManifest.FileName);
        var sources = File.Exists(manifestPath) ? CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources : new List<string>();
        const string source = "swissTLM3D area layers and the cover overrides: land cover at every leaf vertex (LV95 -> WGS84 by SwissGeodesy)";
        if (!sources.Contains(source)) sources.Add(source);
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"cube cover: {vertices:N0} vertices in {wanted.Count} leaves, {copied:N0} of {samples:N0} shared vertices copied from their owner; "
            + $"{sw.Elapsed.TotalSeconds:F0} s, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        Console.WriteLine("  " + string.Join(", ", histogram.Select(kv => $"{kv.Key}={100.0 * kv.Value / vertices:F2}%")));
        return 0;
    }

    /// <summary>The cover from geo sources (#2218): <see cref="GeoCover"/> frame by frame, written as the TLM form writes it.</summary>
    private static int RunGeo(string? region, (double S, double W, double N, double E) geoBox, string? osmPbf, string? landCover,
        List<string> ohnWater, List<string> ohnCourses, string? dtmSpec, string? temp,
        (double MinE, double MinN, double MaxE, double MaxN)? box, int jobs, CancellationToken ct)
    {
        if (region == null || osmPbf == null) { Console.Error.WriteLine("--cube-cover with --cube-geo-box needs --cube-out REGION and --osm-pbf PBF"); return 2; }
        var sw = Stopwatch.StartNew();
        var heights = new RegionHeights(region);
        var wanted = heights.Leaves.Where(k => box is not { } b || CubeRoadStage.InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-cover: no leaf with heights in {region}"); return 2; }
        var driver = new FrameDriver(wanted, 0, heights.SeaLevel, heights.FrameLevel);
        string tempDir = temp ?? region.TrimEnd('/', '\\') + "_temp";
        var osm = OsmAreas.Load(osmPbf, (geoBox.S - 0.05, geoBox.W - 0.05, geoBox.N + 0.05, geoBox.E + 0.05),
            Path.Combine(tempDir, "osm"), jobs);
        // the airfields' paving, from the network --airport-sites writes later (the same box, so one cached read of the extract)
        var airfields = new List<GeoCover.Paving>();
        foreach (var raw in AirportOsm.Load(osmPbf, CubeRoadStage.LatLonBox(heights.Leaves, 1000), tempDir, jobs))
        {
            var site = AirportStage.Named(raw, 0);
            AirportSiteBuilder.Build(site, AirportOsm.OnPlane(raw, site));
            var paving = GeoCover.Airfield(site);
            if (paving.Count > 0) Console.WriteLine($"  {site.Code} {site.Name}: {paving.Count} paved shapes, {site.Runways.Count} runways");
            airfields.AddRange(paving);
        }
        var stats = new GeoCover.Stats();
        using var olc = landCover == null ? null : GeoClassRaster.Parse(landCover);
        var cover = new GeoCover(olc, osm, ohnWater, ohnCourses, dtmSpec == null ? null : GeoDem.Parse(dtmSpec), stats, airfields);
        Console.WriteLine($"cube cover (geo): {wanted.Count} leaves in {driver.Frames.Count} frames; {osm.Areas.Count:N0} OSM areas, {stats.Streams} streams "
            + $"({stats.StreamVertices:N0} points, moved {stats.SnappedMetres:N0} m in all into their channels); {sw.Elapsed.TotalSeconds:F0} s");
        var writer = new LeafWriter(region, driver.FrameLevel, [LeafKind.Cover], [LatticeKind.Cover]);
        var histogram = new SortedDictionary<CoverClass, long>();
        long vertices = 0;
        foreach (var plan in driver.Frames)
        {
            ct.ThrowIfCancellationRequested();
            var fs = Stopwatch.StartNew();
            var space = new FrameCoverSpace(plan, new FrameGround(plan.Frame, heights.Read, driver.LeafLevel));
            cover.Rasterise(plan, space, stats, jobs);
            var sections = new Dictionary<CubeKey, List<LeafSection>>();
            foreach (var leaf in plan.Core)
            {
                var cells = space.Cover[leaf];
                sections[leaf] = [LeafCover.Encode(cells, plan.Transform(leaf).Bits)];
                vertices += cells.Length;
                foreach (byte c in cells) histogram[(CoverClass)c] = histogram.GetValueOrDefault((CoverClass)c) + 1;
            }
            writer.WriteFrame(plan, sections);
            heights.Reload(plan.Cell);
            Console.WriteLine($"  frame {plan.Cell.Describe()}: {plan.Core.Count} leaves, {fs.Elapsed.TotalSeconds:F1} s");
        }
        var manifestPath = Path.Combine(region, CubeManifest.FileName);
        var sources = File.Exists(manifestPath) ? CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources : new List<string>();
        foreach (var src in new[]
        {
            landCover != null ? "land cover: Ontario Land Cover v1.0 (Open Government Licence - Ontario)" : null,
            "land use: OpenStreetMap (ODbL)",
            ohnWater.Count + ohnCourses.Count > 0 ? "water: Ontario Hydro Network waterbodies and watercourses (Open Government Licence - Ontario)" : null,
        })
            if (src != null && !sources.Contains(src)) sources.Add(src);
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"cube cover (geo): {vertices:N0} vertices, {stats.Stamped:N0} areas stamped; {sw.Elapsed.TotalSeconds:F0} s, "
            + $"peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        Console.WriteLine("  " + string.Join(", ", histogram.Where(kv => kv.Value > 0).Select(kv => $"{kv.Key}={100.0 * kv.Value / vertices:F2}%")));
        return 0;
    }
}
