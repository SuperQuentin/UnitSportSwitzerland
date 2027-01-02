using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The realistic engine's cover pass over a region with its cover, water and network cover (#3565, docs/notes/tools/surface-cover.md):
/// <see cref="SurfaceCover"/> on every leaf, then the official survey's areas where a file of it was given.
///
/// <code>
/// --cube-surface-cover --cube-out REGION --surface-dsm DIR --alti DIR [...] [--cube-box minE,minN,maxE,maxN]
///   [--cadastre GPKG --canton XX] [--edge M] [--rock-slope DEG] [--alti-cache DIR] [--cube-temp DIR] [--jobs N]
/// </code>
/// Every leaf is computed from the cover as it was, so the bytes are the same for any <c>--jobs</c>. A second run is refused (exit 3): it would move
/// the edges again.
/// </summary>
public static class CubeSurfaceCoverStage
{
    public const string Mark = "ground cover corrected by swissSURFACE3D (#3565)";

    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-surface-cover");

    public static int Run(IReadOnlyList<string> args, CancellationToken ct)
    {
        string? cadastreFile = null, canton = null, region = null, surface = null, cache = null, temp = null, error = null;
        var alti = new List<string>();
        (double, double, double, double)? box = null;
        double edge = 15, rockSlope = 50;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count && error == null; i++)
        {
            string option = args[i];
            if (option == "--cube-surface-cover") continue;
            if (i + 1 >= args.Count || args[i + 1].StartsWith('-')) { error = $"{option} wants a value"; break; }
            string value = args[++i];
            double In(double lo, double hi)
            {
                if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) && d >= lo && d <= hi) return d;
                error = $"{option} is a number from {lo} to {hi}";
                return lo;
            }
            switch (option)
            {
                case "--cube-out": region = value; break;
                case "--surface-dsm": surface = value; break;
                case "--alti": alti.Add(value); break;
                case "--alti-cache": cache = value; break;
                case "--cube-temp": temp = value; break;
                case "--cadastre": cadastreFile = value; break;
                case "--canton": canton = value; break;
                case "--edge": edge = In(2, 30); break;
                case "--rock-slope": rockSlope = In(35, 80); break;
                case "--jobs": jobs = (int)In(1, 256); break;
                case "--cube-box":
                    var v = value.Split(',').Select(s => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN).ToArray();
                    if (v.Length == 4 && v[0] < v[2] && v[1] < v[3]) box = (v[0], v[1], v[2], v[3]); else error = "--cube-box minE,minN,maxE,maxN (LV95 m)";
                    break;
                default: error = $"unknown option {option}"; break;
            }
        }
        if (error == null && (region == null || surface == null || alti.Count == 0)) error = "needs --cube-out REGION, --surface-dsm DIR and --alti DIR";
        if (error == null && (cadastreFile == null) != (canton == null)) error = "--cadastre FILE and --canton XX go together";
        if (error != null) { Console.Error.WriteLine($"--cube-surface-cover: {error}"); return 2; }
        CadastreGeoPackage? cadastre = null;
        if (cadastreFile != null)
        {
            try { cadastre = new CadastreGeoPackage(cadastreFile, canton!); }
            catch (UnauthorizedAccessException e) { Console.Error.WriteLine($"--cadastre: {e.Message}"); return 3; }
            catch (Exception e) when (e is InvalidDataException or FileNotFoundException) { Console.Error.WriteLine($"--cadastre: {e.Message}"); return 2; }
            Console.WriteLine($"{cadastre.Attribution}. {CantonPolicy.RedistributionReminder}");
        }
        return Run(region!, surface!, alti, cache ?? Path.Combine(temp ?? region!.TrimEnd('/', '\\') + "_temp", "cube_cache", "alti"), box,
            new SurfaceCover.Options(edge, rockSlope), cadastre, jobs, ct);
    }

    public static int Run(string region, string surface, IReadOnlyList<string> alti, string cache, (double, double, double, double)? box,
        SurfaceCover.Options options, CadastreGeoPackage? cadastre, int jobs, CancellationToken ct)
    {
        string manifestPath = Path.Combine(region, CubeManifest.FileName);
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"--cube-surface-cover: no {CubeManifest.FileName} in {region}"); return 2; }
        var sources = CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources.ToList();
        if (sources.Any(s => s.StartsWith(Mark, StringComparison.Ordinal))) { Console.Error.WriteLine($"--cube-surface-cover: {region} was corrected already: run --cube-cover again first"); return 3; }

        var clock = Stopwatch.StartNew();
        using var canopy = new SwissCanopy(surface, alti, cache);
        var heights = new RegionHeights(region);
        var wanted = heights.Leaves.Where(k => box is not { } b || CubeRoadStage.InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-surface-cover: no leaf with heights in {region}"); return 2; }
        var driver = new FrameDriver(wanted, 0, heights.SeaLevel, heights.FrameLevel);
        // the cover as it was, of every leaf and its ring, before the first is written (0.26 MB a leaf)
        var before = new Dictionary<CubeKey, byte[]>();
        foreach (var k in wanted.Concat(wanted.SelectMany(k => k.Neighbours())).Distinct())
            if (heights.ReadKind(k, LeafKind.Cover) is { } s) before[k] = LeafCover.Decode(s);
        if (!wanted.Any(before.ContainsKey)) { Console.Error.WriteLine("--cube-surface-cover: no cover in the region: run --cube-cover first"); return 2; }

        var writer = new LeafWriter(region, driver.FrameLevel, [LeafKind.Cover], [LatticeKind.Cover]);
        var stats = new SurfaceCover.Stats();
        long surveyed = 0, blind = 0;
        bool marked = false;
        foreach (var plan in driver.Frames)
        {
            ct.ThrowIfCancellationRequested();
            var survey = cadastre == null ? null : Survey(plan, cadastre);
            var sections = new Dictionary<CubeKey, List<LeafSection>>();
            Parallel.ForEach(plan.Core, new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = ct }, key =>
            {
                if (!before.TryGetValue(key, out var own) || heights.Read(key) is not { } tile) return;
                var t = plan.Transform(key);
                int n = t.Cells, side = n + 1;
                double cell = key.Vertex(t.Bits, 0, 0, 0).DistanceTo(key.Vertex(t.Bits, n, 0, 0)) / n;
                int m = SurfaceCover.Margin(cell, options), w = side + 2 * m;
                (double E, double N) Lv95(int i, int j)
                {
                    var (x, y) = t.LatticeToPlane(i, j);
                    var (lat, lon) = plan.Frame.Plane.FromPlane(x, y);
                    return Lv95Source.Instance.FromLatLon(lat, lon);
                }
                var cover = new byte[w * w];
                var tall = new float[w * w];
                long seen = 0;
                for (int j = -m; j <= n + m; j++)
                    for (int i = -m; i <= n + m; i++)
                    {
                        int k = (j + m) * w + i + m;
                        cover[k] = At(before, key, own, n, i, j);
                        var (e, nn) = Lv95(i, j);
                        tall[k] = canopy.Height(e, nn);
                        if (!float.IsNaN(tall[k])) seen++;
                    }
                if (seen == 0) Interlocked.Increment(ref blind);
                var buildings = LeafNeighbourBuildings.Around(key, k => heights.ReadKind(k, LeafKind.Buildings) is { } s ? LeafBuildings.Decode(s) : null);
                var mine = new SurfaceCover.Stats();
                var result = SurfaceCover.Refine(n, m, cell, cover, tall, GeoTrees.Footprints(t, tile, buildings, 2), (i, j) =>
                {
                    var (e, nn) = Lv95(i, j);
                    return canopy.SlopeDeg(e, nn);
                }, options, mine);
                if (survey != null)
                {
                    var areas = survey.Cover[key];
                    for (int k = 0; k < result.Length; k++)
                        if (areas[k] != SurfaceCover.Unknown && SurfaceCover.Yields((CoverClass)own[k])) { result[k] = areas[k]; Interlocked.Increment(ref surveyed); }
                }
                stats.Add(mine);
                lock (sections) sections[key] = [LeafCover.Encode(result, t.Bits)];
            });
            if (!marked)
            {
                if (blind == plan.Core.Count && driver.Frames.Count == 1) { Console.Error.WriteLine($"--cube-surface-cover: no swissSURFACE3D tile of {surface} (with its heights) lies under the region"); return 1; }
                // before the first leaf: a run stopped half way leaves a region that refuses a second one
                sources.Add(string.Create(CultureInfo.InvariantCulture, $"{Mark}: edges {options.EdgeM} m, rock from {options.RockSlopeDeg} degrees (\u00a9 swisstopo)"));
                if (cadastre != null) sources.Add(cadastre.Attribution + " (land cover)");
                LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
                marked = true;
            }
            writer.WriteFrame(plan, sections);
            heights.Reload(plan.Cell);
        }
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"surface cover: {stats.Vertices:N0} vertices in {wanted.Count} leaves: {stats.ToWood:N0} to wood, {stats.ToOpen:N0} to open, {stats.ToShrub:N0} to shrub, "
            + $"{stats.ToRock:N0} to rock{(cadastre != null ? $", {surveyed:N0} from the cadastral survey" : "")}{(blind > 0 ? $"; {blind} leaves without surface data kept theirs" : "")}; "
            + $"{clock.Elapsed.TotalSeconds:F1} s, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        return 0;
    }

    /// <summary>The cover at a vertex of the window: the leaf's own, or a neighbour's of the same cube face.</summary>
    private static byte At(Dictionary<CubeKey, byte[]> cover, CubeKey key, byte[] own, int n, int i, int j)
    {
        int dx = i < 0 ? -1 : i > n ? 1 : 0, dy = j < 0 ? -1 : j > n ? 1 : 0;
        if (dx == 0 && dy == 0) return own[j * (n + 1) + i];
        return key.Neighbour(dx, dy) is { } k && k.Face == key.Face && cover.TryGetValue(k, out var c) ? c[(j - dy * n) * (n + 1) + i - dx * n] : SurfaceCover.Unknown;
    }

    private static FrameCoverSpace Survey(FramePlan plan, ICadastreCover cadastre)
    {
        var space = new FrameCoverSpace(plan);
        foreach (var cells in space.Cover.Values) Array.Fill(cells, SurfaceCover.Unknown);
        var (e0, n0, e1, n1) = plan.QueryBox(Lv95Source.Instance);
        foreach (var area in cadastre.AreasIn(e0, n0, e1, n1))
            space.StampPlane(area.Rings.Select(r => (IReadOnlyList<(double, double)>)r.Select(p =>
            {
                var (x, y, _) = plan.Frame.FromSource(Lv95Source.Instance, p.E, p.N, 500);
                return (x, y);
            }).ToList()).ToList(), area.Class, overWater: true);
        return space;
    }
}
