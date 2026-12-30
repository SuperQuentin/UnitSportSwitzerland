using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The road stage on work frames (#1507, G2 B3 PR 2; docs/notes/tools/cube-frames.md): the LV95 build's road
/// extraction, tunnel holes and car parks (<see cref="RoadExtractor"/>, <see cref="TunnelCarver"/>,
/// <see cref="ParkingAreaExtractor{TTile}"/>) and BD TOPO's French roads (<see cref="FranceRoads"/>), each run
/// unchanged on a frame's plane through <see cref="FrameRoadSpace"/>, over the leaves of a region whose heights
/// the <c>--cube</c> stage wrote. One frame at a time in the driver's order:
/// <list type="bullet">
/// <item>the region's <c>.cubl</c> gets each core leaf's <see cref="LeafKind.Holes"/> (final, as the LV95 build's
/// <c>.holes</c> beside its terrain);</item>
/// <item>the temporary <c>.cubl</c> (<c>&lt;temp&gt;/roads_raw/</c>) gets the raw kinds the network stage starts from:
/// <see cref="LeafKind.Roads"/> (the raw segments, no Network flag), <see cref="LeafKind.RoadKeys"/> and
/// <see cref="LeafKind.Parking"/>, as <see cref="RawRoads"/> and <see cref="RawParking"/> keep them for LV95.</item>
/// </list>
///
/// <code>
/// --cube-roads --cube-out REGION --tlm GPKG [--route-keys SQLITE] [--cover-overrides JSON] [--cube-bdtopo]
///   [--cube-osm PBF [--cube-osm-rules PROFILE] [--cube-geo-box S,W,N,E] [--geo-dsm [GRID@]TIF]] [--cube-box minE,minN,maxE,maxN] [--cube-temp DIR] [--jobs N]
/// </code>
/// <c>--cube-osm</c> (#2217, a region with no swissTLM3D: Ontario) takes the roads and tracks from OpenStreetMap
/// (<see cref="OsmRoads"/>), each way its own overlay row, and writes the region's OSM files into the temporary folder
/// for the network stage. Without <c>--tlm</c> its surface car parks (<see cref="OsmParking"/>, #2650) are the raw lots too; the areas are
/// read over <c>--cube-geo-box</c>, the buildings and cover stages' box, so that the three share one cached read of the extract
/// (without it, over the leaves' own box, which costs a read). <c>--geo-dsm</c> (#3514) is the lidar's surface model: Ontario's bridge decks
/// are laid on it where it shows them clear, and every end and clearance that changed goes to <c>osm_decks.tsv</c> there.
/// </summary>
public static class CubeRoadStage
{
    /// <summary>How far round a frame its lines are read: the LV95 build's ring of one tile (<see cref="TileRegion.RingM"/>).</summary>
    public const double MarginM = TileRegion.RingM;

    /// <summary>How far round a frame's leaves car park rings are read: a ring's centroid can lie outside it, on a leaf it does not touch.</summary>
    public const double ParkingReadM = 500;

    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-roads");

    /// <summary>Where a region's raw road kinds go: <c>&lt;temp&gt;/roads_raw</c>, one <c>.cubl</c> per frame.</summary>
    public static string RawDir(string tempDir) => Path.Combine(tempDir, RawRoads.DirName);

    public static async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        // the hand-traced car parks and cover (#84), as the LV95 build takes them by default
        string? region = null, temp = null, tlm = null, routeKeys = null, overrides = File.Exists("docs/data/cover_overrides.json") ? "docs/data/cover_overrides.json" : null;
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        bool bdtopo = false;
        string? osmPbf = null, dsmSpec = null;
        (double S, double W, double N, double E)? geoBox = null;
        RulesProfile? osmRules = null;
        int jobs = Math.Max(1, Environment.ProcessorCount / 2);
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-roads": break;
                case "--cube-out": region = args[++i]; break;
                case "--cube-temp": temp = args[++i]; break;
                case "--tlm": tlm = args[++i]; break;
                case "--route-keys": routeKeys = args[++i]; break;
                case "--cover-overrides": overrides = args[++i]; break;
                case "--cube-bdtopo": bdtopo = true; break;
                case "--cube-osm": osmPbf = args[++i]; break;
                case "--geo-dsm": dsmSpec = args[++i]; break;
                // the OSM roads' rules (#2216: lane widths, unposted limits); by default the leaves' own (--cube-profiles).
                // --cube-osm-lanes is #2217's name for it: ontario, or classes (no lane widths: Switzerland's row)
                case "--cube-osm-rules" or "--cube-osm-lanes":
                {
                    string word = args[++i];
                    if (word == "classes") { osmRules = RulesProfile.Switzerland; break; }
                    if (!RulesProfile.TryParse(word, out var id)) { Console.Error.WriteLine($"{args[i - 1]} {word}: a profile ({string.Join(", ", RulesProfile.All.Select(p => p.Name))})"); return 2; }
                    osmRules = RulesProfile.Of(id);
                    break;
                }
                case "--jobs": jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;   // the PBF read's threads; one frame at a time
                case "--cube-geo-box":
                    var g = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (g.Length != 4) { Console.Error.WriteLine("--cube-geo-box S,W,N,E (degrees)"); return 2; }
                    geoBox = (g[0], g[1], g[2], g[3]);
                    break;
                case "--cube-box":
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--cube-box minE,minN,maxE,maxN (LV95 m)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-roads: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null || (tlm == null && !bdtopo && osmPbf == null)) { Console.Error.WriteLine("--cube-roads needs --cube-out REGION (with its heights) and --tlm GPKG, --cube-bdtopo and/or --cube-osm PBF"); return 2; }
        if (osmPbf != null && !File.Exists(osmPbf)) { Console.Error.WriteLine($"OSM extract not found: {osmPbf}"); return 1; }
        if (tlm != null && !File.Exists(tlm)) { Console.Error.WriteLine($"swissTLM3D GeoPackage not found: {tlm}"); return 1; }
        temp ??= region.TrimEnd('/', '\\') + "_temp";
        string rawDir = RawDir(temp);

        var sw = Stopwatch.StartNew();
        var heights = new RegionHeights(region);
        var wanted = heights.Leaves.Where(k => box is not { } b || InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-roads: no leaf with heights in {region}" + (box != null ? " inside the box" : "")); return 2; }
        var driver = new FrameDriver(wanted, MarginM, heights.SeaLevel, heights.FrameLevel);
        // without swissTLM3D (France alone, Brest) only BD TOPO's roads are written
        var extractor = tlm != null ? new RoadExtractor(tlm, routeKeys) : osmPbf != null ? new RoadExtractor() : null;
        List<OsmAreas.Area>? osmLots = null;
        if (osmPbf != null && tlm == null)
        {
            var b = geoBox ?? LatLonBox(wanted, 0);
            OsmAreas.Data? areas = OsmAreas.Load(osmPbf, (b.S - OsmAreas.MarginDeg, b.W - OsmAreas.MarginDeg, b.N + OsmAreas.MarginDeg, b.E + OsmAreas.MarginDeg),
                Path.Combine(temp, "osm"), jobs);
            osmLots = OsmParking.SurfaceLots(areas.Areas);
            Console.WriteLine($"  OSM car parks: {osmLots.Count:N0} surface lots of {areas.Areas.Count(a => a.Tag("amenity") == "parking"):N0} parking areas");
            areas = null;
            GC.Collect();   // two reads of the extract follow each other: the first one's buffers go before the second's come
        }
        // OSM's roads (#2217): read once over the leaves and the frames' margin, the region's files into the temp folder
        OsmRoads.Region? osm = null;
        if (osmPbf != null)
        {
            // one profile for the region's OSM roads: the most common among its leaves. A region across a rules border
            // would want each way's own leaf's; none is built yet (TODO when one is).
            osmRules ??= RulesProfile.Of(wanted.GroupBy(heights.ProfileOf).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key);
            Console.WriteLine($"  OSM roads under the {osmRules.Name} rules");
            osm = OsmRoads.Load(osmPbf, LatLonBox(wanted, MarginM + 1000), osmRules, jobs);
            OsmRoads.WriteFiles(osm, temp);
            if (dsmSpec != null)
            {
                var dsm = GeoDem.Parse(dsmSpec);
                dsm.CacheBytes = 256L << 20;   // a few blocks round each bridge
                var cursor = new GeoDem.Cursor();
                osm.Surface = (lat, lon) => dsm.EllipsoidalHeight(lat, lon, ref cursor) - heights.SeaLevel.Undulation(lat, lon);
                Console.WriteLine($"  bridge decks from the surface model {dsm.Name}" + (osmRules.Id == RulesProfileId.Ontario ? "" : ": not used, Ontario's rules only"));
            }
        }
        Console.WriteLine($"cube roads: {wanted.Count} leaves in {driver.Frames.Count} frames; "
            + (extractor != null ? $"{extractor.CycleKeyCount} cycle / {extractor.MtbKeyCount} MTB route keys" : "no swissTLM3D"));

        var holesWriter = new LeafWriter(region, driver.FrameLevel, [LeafKind.Holes]);
        var rawWriter = new LeafWriter(rawDir, driver.FrameLevel, [LeafKind.Roads, LeafKind.RoadKeys, LeafKind.Parking]);
        using var client = bdtopo ? new BdTopoClient() : null;
        long segments = 0, points = 0, holeQuads = 0, holeLeaves = 0, lots = 0, french = 0, frenchSkipped = 0;
        var byClass = new SortedDictionary<RoadClass, int>();
        foreach (var plan in driver.Frames)
        {
            ct.ThrowIfCancellationRequested();
            var fs = Stopwatch.StartNew();
            var ground = new FrameGround(plan.Frame, heights.Read, driver.LeafLevel);
            var space = new FrameRoadSpace(plan, ground);
            var tiles = plan.Core.ToDictionary(k => k, space.NewTile);
            var keys = plan.Core.ToDictionary(k => k, _ => new List<RoadSourceKey?>());
            var holeQuadsOf = new Dictionary<CubeKey, HashSet<int>>();
            if (extractor != null)
            {
                var x = extractor.Extract(space, osm != null ? OsmRoads.Lines(osm, space) : null);
                (tiles, holeQuadsOf) = (x.Tiles, x.Holes);
                keys = x.SourceKeys.ToDictionary(e => e.Key, e => e.Value.Select(k => k is { } a ? new RoadSourceKey(a.Uuid, a.Part, a.FromM) : (RoadSourceKey?)null).ToList());
            }

            if (client != null)
            {
                var (minLat, minLon, maxLat, maxLon) = LatLonBox(plan);
                var lines = await client.FetchAsync("BDTOPO_V3:troncon_de_route", minLat, minLon, maxLat, maxLon).ConfigureAwait(false);
                var stats = new FranceRoads.Stats();
                foreach (var (leaf, list) in FranceRoads.Build(lines, space, stats))
                {
                    tiles[leaf].Segments.AddRange(list);
                    keys[leaf].AddRange(Enumerable.Repeat((RoadSourceKey?)null, list.Count));
                }
                french += stats.Segments;
                frenchSkipped += stats.Skipped;
            }

            var parking = tlm != null || osmLots != null ? new ParkingAreaExtractor<CubeKey>(tlm, space, ParkingReadM) : null;
            parking?.Extract(overrides);
            if (osmLots != null) parking?.ExtractOsm(osmLots);

            var raw = new Dictionary<CubeKey, List<LeafSection>>();
            var holes = new Dictionary<CubeKey, List<LeafSection>>();
            foreach (var leaf in plan.Core)
            {
                var tile = tiles[leaf];
                var list = new List<LeafSection>();
                if (tile.Segments.Count > 0)
                {
                    list.Add(LeafRoads.Encode(tile));
                    list.Add(LeafRoadKeys.Encode(keys[leaf]));
                }
                if (parking != null && parking.Lots.TryGetValue(leaf, out var ls) && ls.Count > 0)
                {
                    list.Add(LeafParking.Encode(ls.Select(l => ToLeaf(plan, ground, leaf, l)).ToList()));
                    lots += ls.Count;
                }
                raw[leaf] = list;
                holes[leaf] = new List<LeafSection>();
                if (holeQuadsOf.TryGetValue(leaf, out var quads) && quads.Count > 0)
                {
                    holes[leaf].Add(LeafHoles.Encode(quads, plan.Transform(leaf).Bits));
                    holeQuads += quads.Count;
                    holeLeaves++;
                }
                segments += tile.Segments.Count;
                foreach (var s in tile.Segments)
                {
                    points += s.PointCount;
                    byClass[s.Class] = byClass.GetValueOrDefault(s.Class) + 1;
                }
            }
            rawWriter.WriteFrame(plan, raw);
            holesWriter.WriteFrame(plan, holes);
            // the bundle was rewritten: its entries moved, so the next frames' grounds read it by its new index
            heights.Reload(plan.Cell);
            Console.WriteLine($"  frame {plan.Cell.Describe()}: {plan.Core.Count} leaves, {raw.Values.Count(l => l.Count > 0)} with raw roads, "
                + $"{holeQuadsOf.Where(e => space.Writes(e.Key)).Sum(e => e.Value.Count)} hole quads, {fs.Elapsed.TotalSeconds:F1} s, "
                + $"working set {Process.GetCurrentProcess().WorkingSet64 / 1e9:F1} GB; {sw.Elapsed.TotalSeconds:F0} s");
        }

        if (osm?.Surface != null) OsmRoads.WriteDecks(osm, temp);

        var manifestPath = Path.Combine(region, CubeManifest.FileName);
        var sources = File.Exists(manifestPath) ? CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources : new List<string>();
        const string tlmSource = "swissTLM3D roads: tunnel portal holes (LV95 -> WGS84 by SwissGeodesy)";
        if ((tlm != null || osmPbf == null) && !sources.Contains(tlmSource)) sources.Add(tlmSource);   // (as before #2217 without OSM)
        string osmSource = $"OpenStreetMap roads and tracks ({Path.GetFileName(osmPbf ?? "")}, (c) OpenStreetMap contributors, ODbL)";
        if (osmPbf != null && !sources.Contains(osmSource)) sources.Add(osmSource);
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"cube roads: {segments:N0} raw segments ({points:N0} points), {french:N0} of them French ({frenchSkipped:N0} BD TOPO sections skipped), "
            + $"{holeQuads:N0} hole quads in {holeLeaves} leaves, {lots:N0} car parks; {sw.Elapsed.TotalSeconds:F0} s, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        Console.WriteLine("  by class: " + string.Join(", ", byClass.Select(kv => $"{kv.Key}={kv.Value}")));
        Console.WriteLine($"  raw kinds in {rawDir}, holes in {region}");
        return 0;
    }

    /// <summary>A lot's ring from the frame's plane into its leaf, each point on the leaf mesh (0 m where there is none).</summary>
    private static LeafParkingLot ToLeaf(FramePlan plan, IGround ground, CubeKey leaf, RawParking.Lot lot)
    {
        var t = plan.Transform(leaf);
        var pts = new float[lot.Count * 3];
        for (int i = 0; i < lot.Count; i++)
        {
            double x = lot.Ring[i * 2], y = lot.Ring[i * 2 + 1];
            var (lx, ly, lz) = t.PlaneToLocal(x, y, ground.Sample(x, y) ?? 0);
            (pts[i * 3], pts[i * 3 + 1], pts[i * 3 + 2]) = ((float)lx, (float)ly, (float)lz);
        }
        return new LeafParkingLot(lot.Cover, lot.Source, pts);
    }

    /// <summary>The latitude and longitude box round leaves' centres, <paramref name="marginM"/> metres past them (the PBF read).</summary>
    public static (double S, double W, double N, double E) LatLonBox(IReadOnlyCollection<CubeKey> leaves, double marginM)
    {
        double s = leaves.Min(k => k.Centre.LatDeg), n = leaves.Max(k => k.Centre.LatDeg);
        double w = leaves.Min(k => k.Centre.LonDeg), e = leaves.Max(k => k.Centre.LonDeg);
        double dLat = marginM / 111_000.0, dLon = marginM / (111_000.0 * Math.Cos(Math.Max(Math.Abs(s), Math.Abs(n)) * Math.PI / 180));
        return (s - dLat, w - dLon, n + dLat, e + dLon);
    }

    /// <summary>A leaf whose centre lies in an LV95 box (the stages' --cube-box).</summary>
    public static bool InBox(CubeKey k, (double MinE, double MinN, double MaxE, double MaxN) b)
    {
        var c = k.Centre;
        var (e, n) = SwissGeodesy.ToLv95(c.LatDeg, c.LonDeg);
        return e >= b.MinE && e <= b.MaxE && n >= b.MinN && n <= b.MaxN;
    }

    /// <summary>A frame's outline and its margin as a latitude and longitude box (BD TOPO's WFS query).</summary>
    private static (double MinLat, double MinLon, double MaxLat, double MaxLon) LatLonBox(FramePlan plan)
    {
        var (a0, b0, a1, b1) = plan.QueryBox(new GeographicSource(SwissSeaLevel.Instance));
        return (a0, b0, a1, b1);
    }
}

/// <summary>
/// A cube region's leaf heights as a stage reads them (#1507): which leaves have a <see cref="LeafKind.Heights"/>
/// section, and each one decoded on demand from its frame's <c>.cubl</c> (indexes read once). Thread-safe.
/// </summary>
public sealed class RegionHeights
{
    private readonly string _dir;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<CubeKey, Dictionary<CubeKey, (long Offset, int Length)>> _index = new();

    public IReadOnlyList<CubeKey> Leaves { get; }

    public int FrameLevel { get; }

    /// <summary>The sea level the region's frames work above (<see cref="SeaLevelOf"/>): every stage builds its frames on it.</summary>
    public ISeaLevel SeaLevel { get; }

    /// <summary>
    /// The sea level a region's frames work above (#2217, every stage since #2238): EGM2008 for a region of geo sources alone (its manifest names
    /// only <c>Egm2008SeaLevel</c> heights, as <c>--cube</c> chose them: Ontario), else Switzerland's LHN95.
    /// </summary>
    public static ISeaLevel SeaLevelOf(string region)
    {
        var path = Path.Combine(region, CubeManifest.FileName);
        if (!File.Exists(path)) return SwissSeaLevel.Instance;
        var sources = CubeManifest.FromJson(File.ReadAllText(path)).Sources;
        bool geoOnly = sources.Any(s => s.Contains("Egm2008SeaLevel", StringComparison.Ordinal))
            && !sources.Any(s => s.StartsWith("swissALTI3D", StringComparison.Ordinal) || s.Contains("(dz ", StringComparison.Ordinal));
        return geoOnly ? Egm2008SeaLevel.Instance : SwissSeaLevel.Instance;
    }

    public RegionHeights(string dir)
    {
        _dir = dir;
        SeaLevel = SeaLevelOf(dir);
        var leaves = new List<CubeKey>();
        int frameLevel = WorkFrame.Level;
        foreach (var path in Directory.EnumerateFiles(dir, "*.cubl").Order(StringComparer.Ordinal))
        {
            using var fs = File.OpenRead(path);
            var index = CubeBundle.ReadIndex(fs, CubeBundle.LeafMagic);
            if (index.Count == 0) continue;
            // F{face}_L{level}_{x}_{y}.cubl
            var stem = Path.GetFileNameWithoutExtension(path).Split('_');
            var frame = new CubeKey(int.Parse(stem[0][1..], CultureInfo.InvariantCulture), int.Parse(stem[1][1..], CultureInfo.InvariantCulture),
                int.Parse(stem[2], CultureInfo.InvariantCulture), int.Parse(stem[3], CultureInfo.InvariantCulture));
            frameLevel = frame.Level;
            _index[frame] = index;
            foreach (var (key, (offset, length)) in index)
            {
                fs.Position = offset;
                var head = new byte[CubeLeafCodec.HeadBytes];
                fs.ReadExactly(head);
                int count = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(6));
                var table = new byte[count * CubeLeafCodec.TableEntryBytes];
                fs.ReadExactly(table);
                for (int k = 0; k < count; k++)
                    if ((LeafKind)System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(k * CubeLeafCodec.TableEntryBytes)) == LeafKind.Heights)
                    {
                        leaves.Add(key);
                        break;
                    }
            }
        }
        Leaves = leaves;
        FrameLevel = frameLevel;
    }

    /// <summary>Reads a frame's bundle index again, after a stage rewrote the bundle (its entries move).</summary>
    public void Reload(CubeKey frame)
    {
        string path = Path.Combine(_dir, CubeBundle.LeafFileName(frame));
        if (!File.Exists(path)) { _index.TryRemove(frame, out _); return; }
        using var fs = File.OpenRead(path);
        _index[frame] = CubeBundle.ReadIndex(fs, CubeBundle.LeafMagic);
    }

    /// <summary>A leaf's heights, or null when the region has none for it.</summary>
    public CubeTile? Read(CubeKey leaf) => ReadSection(leaf) is { } s ? LeafHeights.Decode(s) : null;

    /// <summary>
    /// A leaf's rules profile from its entry's head (#2216, <c>--cube-profiles</c>); Switzerland where the region has no
    /// entry or no profile pass ran. Kept once read.
    /// </summary>
    public RulesProfileId ProfileOf(CubeKey leaf) => _profiles.GetOrAdd(leaf, k =>
    {
        var frame = k.AncestorAt(FrameLevel);
        if (!_index.TryGetValue(frame, out var index) || !index.TryGetValue(k, out var at)) return RulesProfileId.Switzerland;
        using var fs = File.OpenRead(Path.Combine(_dir, CubeBundle.LeafFileName(frame)));
        fs.Position = at.Offset;
        var head = new byte[CubeLeafCodec.HeadBytes];
        fs.ReadExactly(head);
        return CubeLeafCodec.ReadProfile(head);
    });

    private readonly System.Collections.Concurrent.ConcurrentDictionary<CubeKey, RulesProfileId> _profiles = new();

    /// <summary>Whether the region has the leaf (an entry in its frame's bundle).</summary>
    public bool Has(CubeKey leaf) => _index.TryGetValue(leaf.AncestorAt(FrameLevel), out var index) && index.ContainsKey(leaf);

    /// <summary>How long a leaf's entry is on disk, every kind together (0: none): what a block costs, near enough to order the blocks (#2905).</summary>
    public int EntryBytes(CubeKey leaf) => _index.TryGetValue(leaf.AncestorAt(FrameLevel), out var index) && index.TryGetValue(leaf, out var at) ? at.Length : 0;

    /// <summary>A leaf's entry bytes, or null.</summary>
    private byte[]? Entry(CubeKey leaf)
    {
        var frame = leaf.AncestorAt(FrameLevel);
        if (!_index.TryGetValue(frame, out var index) || !index.TryGetValue(leaf, out var at)) return null;
        using var fs = File.OpenRead(Path.Combine(_dir, CubeBundle.LeafFileName(frame)));
        fs.Position = at.Offset;
        var bytes = new byte[at.Length];
        fs.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>A leaf's heights section as it is, or null.</summary>
    public LeafSection? ReadSection(CubeKey leaf) => Entry(leaf) is { } bytes ? CubeLeafCodec.ReadSection(bytes, LeafKind.Heights) : null;

    /// <summary>A leaf's section of one kind (#1507: the network stage reads the raw kinds this way), or null.</summary>
    public LeafSection? ReadKind(CubeKey leaf, LeafKind kind) => Entry(leaf) is { } bytes ? CubeLeafCodec.ReadSection(bytes, kind) : null;

    /// <summary>A leaf with every section, or null.</summary>
    public CubeLeaf? ReadLeaf(CubeKey leaf) => Entry(leaf) is { } bytes ? CubeLeafCodec.Decode(bytes) : null;

    /// <summary>The heights section of every leaf in a frame's bundle, as it is: what a stage that rewrites heights passes for the leaves it leaves alone.</summary>
    public Dictionary<CubeKey, List<LeafSection>> AllHeightSections(CubeKey frame)
    {
        var all = new Dictionary<CubeKey, List<LeafSection>>();
        string path = Path.Combine(_dir, CubeBundle.LeafFileName(frame));
        if (!File.Exists(path)) return all;
        foreach (var (k, bytes) in CubeBundle.ReadAllEntries(path))
            if (CubeLeafCodec.ReadSection(bytes, LeafKind.Heights) is { } s) all[k] = [s];
        return all;
    }
}
