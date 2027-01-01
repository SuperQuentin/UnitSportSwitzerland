using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The buildings stage on cube leaves (#1507, G2 B3 PR 3): swissBUILDINGS3D with GWR, and French buildings from
/// BD TOPO, written as each leaf's <see cref="LeafKind.Buildings"/> section in its anchor frame. The same
/// <see cref="BuildingExtractor"/> and <see cref="FranceBuildings"/> as the LV95 build, through a
/// <see cref="FrameFeatureSpace"/> per work frame: solids cleaned and joined to GWR in LV95, placed on the frame's
/// plane, owned whole by the leaf under their centre (as an LV95 tile owns them), re-seated on the leaf mesh
/// (<see cref="FrameGround"/> over the heights already in the region's <c>.cubl</c>), written through the
/// <see cref="LeafWriter"/>. French buildings take the stage's <c>YearBuilt</c> marker, as in the LV95 tiles.
///
/// <code>
/// --cube-buildings --cube-out REGION (--buildings-gdb ZIP ... | --buildings GPKG) [--gwr data.sqlite]
///   [--france minLon,minLat,maxLon,maxLat] [--cube-box minE,minN,maxE,maxN] [--tiles-file F] [--temp DIR]
///   [--cube-margin 250] [--jobs N]
/// --cube-buildings --cube-out REGION --odb GPKG --osm-pbf PBF --geo-dsm [GRID@]TIF --geo-dtm [GRID@]TIF --cube-geo-box S,W,N,E
/// </code>
/// The second form (#2218, Ontario P3) builds footprints with no solids: <see cref="GeoBuildings"/> (ODB ∪ OSM, heights from
/// the surface model less the ground model, use from context) through BD TOPO's eave-and-ridge rule.
/// </summary>
public static class CubeBuildingStage
{
    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-buildings");

    /// <summary>
    /// How far round a frame its sources are read (metres): a building is kept by the frame owning its centre, and
    /// after the stray-face pass one spans at most a few hundred metres, so a vertex of every owned one is in reach.
    /// </summary>
    public const double DefaultMarginM = 250;

    public static async Task<int> RunAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        string? dir = null, gpkg = null, gwr = null, temp = null, france = null, tilesFile = null;
        string? odb = null, osmPbf = null, dsmSpec = null, dtmSpec = null;
        string? settlementTiles = null;
        (double S, double W, double N, double E)? geoBox = null;
        var gdb = new List<string>();
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        double margin = DefaultMarginM;
        int jobs = Environment.ProcessorCount;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-buildings": break;
                case "--cube-out": dir = args[++i]; break;
                case "--buildings-gdb": gdb.Add(args[++i]); break;
                case "--buildings": gpkg = args[++i]; break;
                case "--gwr": gwr = args[++i]; break;
                case "--temp": temp = args[++i]; break;
                case "--france": france = args[++i]; break;
                case "--tiles-file": tilesFile = args[++i]; break;
                case "--jobs": jobs = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--odb": odb = args[++i]; break;
                case "--osm-pbf": osmPbf = args[++i]; break;
                case "--geo-dsm": dsmSpec = args[++i]; break;
                case "--geo-dtm": dtmSpec = args[++i]; break;
                case "--settlement-tiles": settlementTiles = args[++i]; break;
                case "--cube-geo-box":
                    var g = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (g.Length != 4) { Console.Error.WriteLine("--cube-geo-box S,W,N,E (degrees)"); return 2; }
                    geoBox = (g[0], g[1], g[2], g[3]);
                    break;
                case "--cube-margin": margin = double.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--cube-box":
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--cube-box minE,minN,maxE,maxN (LV95 m)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-buildings: unknown option {args[i]}"); return 2;
            }
        }
        bool geo = odb != null || dsmSpec != null;
        if (geo && (odb == null || osmPbf == null || dsmSpec == null || dtmSpec == null || geoBox == null))
        {
            Console.Error.WriteLine("--cube-buildings with geo sources needs --odb GPKG --osm-pbf PBF --geo-dsm TIF --geo-dtm TIF --cube-geo-box S,W,N,E");
            return 2;
        }
        if (dir == null || (gdb.Count == 0 && gpkg == null && france == null && !geo))
        {
            Console.Error.WriteLine("--cube-buildings needs --cube-out REGION and --buildings-gdb ZIP / --buildings GPKG and/or --france BOX");
            return 2;
        }
        string manifestPath = Path.Combine(dir, CubeManifest.FileName);
        if (!File.Exists(manifestPath)) { Console.Error.WriteLine($"no {CubeManifest.FileName} in {dir}: build the heights first (--cube)"); return 2; }
        var manifest = CubeManifest.FromJson(File.ReadAllText(manifestPath));
        var franceBox = france == null ? null : FranceStage.ParseBox(france);
        if (france != null && franceBox == null) { Console.Error.WriteLine("--france wants minLon,minLat,maxLon,maxLat in degrees"); return 2; }

        // the leaves with heights (the ground), inside the box and under the listed LV95 tiles if given
        var wanted = new HashSet<CubeKey>();
        foreach (var t in manifest.Tiles)
        {
            if (!t.Kinds.Contains(nameof(LeafKind.Heights))) continue;
            var key = CubeKey.Parse(t.Key);
            if (key.Level != manifest.LeafLevel) continue;
            if (box is { } b)
            {
                var c = key.Centre;
                var (e, n) = SwissGeodesy.ToLv95(c.LatDeg, c.LonDeg);
                if (e < b.MinE || e > b.MaxE || n < b.MinN || n > b.MaxN) continue;
            }
            wanted.Add(key);
        }
        if (tilesFile != null) wanted.IntersectWith(FrameDriver.LeavesUnderLv95(TileId.ReadList(tilesFile), manifest.LeafLevel));
        if (wanted.Count == 0) { Console.Error.WriteLine("--cube-buildings: no leaf with heights to put buildings on"); return 2; }

        var sw = Stopwatch.StartNew();
        BuildingExtractor? extractor = null;
        if (gdb.Count > 0) extractor = BuildingStage.OpenGdb(gdb, Path.Combine(temp ?? dir.TrimEnd('/', '\\') + "_temp", "buildgdb"), gwr);
        else if (gpkg != null) extractor = BuildingStage.OpenGeoPackage(gpkg, gwr);
        if ((gdb.Count > 0 || gpkg != null) && extractor == null) return 1;
        // each solid with an old house under it, for measuring #3151's share (appended: one file over several boxes)
        if (extractor != null && Environment.GetEnvironmentVariable("UNITSPORT_OLDUNDER_CSV") is { Length: > 0 } oldLog)
            extractor.OldUnderLog = new StreamWriter(oldLog, append: true) { AutoFlush = true };

        // BD TOPO once for the box, as the LV95 stage fetches it; each frame keeps what it owns
        List<BdFeature> footprints = new();
        if (franceBox is { } fb)
        {
            using var client = new BdTopoClient();
            footprints = await client.FetchAsync("BDTOPO_V3:batiment", fb.MinLat, fb.MinLon, fb.MaxLat, fb.MaxLon).ConfigureAwait(false);
            Console.WriteLine($"cube buildings: fetched {footprints.Count} BD TOPO footprints in {client.Requests} requests");
        }

        // footprints, heights and use read once for the box; each frame keeps what its core owns
        var geoStats = new GeoBuildings.Stats();
        List<FranceBuildings.Footprint> geoFootprints = new();
        if (geo)
        {
            var gb = geoBox!.Value;
            var osm = OsmAreas.Load(osmPbf!, (gb.S - OsmMarginDeg, gb.W - OsmMarginDeg, gb.N + OsmMarginDeg, gb.E + OsmMarginDeg),
                Path.Combine(temp ?? dir.TrimEnd('/', '\\') + "_temp", "osm"), jobs);
            var source = new GeoBuildings(GeoDem.Parse(dsmSpec!), GeoDem.Parse(dtmSpec!), osm);
            geoFootprints = source.Footprints(odb!, gb, geoStats, jobs);
            Console.WriteLine($"cube buildings: {geoFootprints.Count:N0} geo footprints ({geoStats.Osm:N0} OSM, {geoStats.Odb:N0} ODB alone, "
                + $"{geoStats.OdbDropped:N0} ODB under an OSM one) in {sw.Elapsed.TotalSeconds:F0} s");
        }

        var driver = new FrameDriver(wanted, margin, RegionHeights.SeaLevelOf(dir), manifest.BundleLevel);
        var writer = new LeafWriter(dir, manifest.BundleLevel, LeafKinds.BuildingsStage);
        // the size of the place from the register (#3141): a small place's dense core is a village's on the leaves
        var placeSize = settlementTiles != null && gwr != null ? PlaceSize.Load(gwr) : null;
        // the place's size also sets how much of a merged roof old houses need to keep it old (#3151)
        if (extractor != null && placeSize != null)
            extractor.SmallPlace = (e, n) => placeSize.Within(e, n) < Settlement.TownFromDwellings;
        var settlement = settlementTiles != null ? new FlatSettlement(settlementTiles, placeSize) : null;
        Console.WriteLine($"cube buildings: {wanted.Count} leaves in {driver.Frames.Count} frames, margin {margin} m; setup {sw.Elapsed.TotalSeconds:F1} s");

        var franceStats = new FranceBuildings.Stats();
        long blocks = 0;
        long geoBuilt = 0, swiss = 0, french = 0, triangles = 0, bytes = 0, leaves = 0;
        var byKind = new SortedDictionary<BuildingKind, int>();
        foreach (var plan in driver.Frames)
        {
            ct.ThrowIfCancellationRequested();
            var frameClock = Stopwatch.StartNew();
            int frameGeo = 0;
            var ground = new FrameGround(plan.Frame, key => ReadHeights(writer, key, manifest.BundleLevel), manifest.LeafLevel);
            var space = new FrameFeatureSpace(plan, ground, margin);
            var byLeaf = extractor?.Extract(space) ?? plan.Core.ToDictionary(k => k, _ => new List<Building>());
            int frameSwiss = byLeaf.Values.Sum(l => l.Count), frameFrench = 0;
            foreach (var (leaf, list) in FranceBuildings.BuildFootprints(geoFootprints, space, franceStats))
            {
                byLeaf[leaf].AddRange(list);
                frameGeo += list.Count;
            }
            foreach (var (leaf, list) in FranceBuildings.Build(footprints, space, franceStats))
            {
                foreach (var b in list)
                    byLeaf[leaf].Add(new Building
                    {
                        Kind = b.Kind, Egid = b.Egid, YearBuilt = FranceStage.FrenchMarker, Floors = b.Floors,
                        MinY = b.MinY, MaxY = b.MaxY, Triangles = b.Triangles,
                    });
                frameFrench += list.Count;
            }

            // blocks the GWR files under a minor record read as buildings (#2385, #2672), the game's rule, written into the records
            if (gwr != null && extractor != null) blocks += ReadBlocks(byLeaf, space, gwr);

            var sections = new ConcurrentDictionary<CubeKey, List<LeafSection>>();
            Parallel.ForEach(byLeaf.Where(kv => kv.Value.Count > 0), new ParallelOptions { MaxDegreeOfParallelism = jobs, CancellationToken = ct }, kv =>
            {
                var list = new List<LeafSection> { LeafBuildings.Encode(new BuildingTile { Buildings = kv.Value, RegisterYears = extractor?.RegisterYears == true, Periods = extractor?.PeriodsOf(kv.Value), RegisterDwellings = extractor?.RegisterDwellings == true }) };
                // the flat world's classes over the leaf (#2697): its buildings keep their flat class, lamps and walkers too
                if (settlement != null) list.Add(LeafSettlement.Encode(LeafSettlement.Sample(kv.Key, settlement.Map, LeafSettlement.Own(kv.Value))));
                sections[kv.Key] = list;
            });
            writer.WriteFrame(plan, new Dictionary<CubeKey, List<LeafSection>>(sections));

            foreach (var b in byLeaf.Values.SelectMany(l => l))
            {
                triangles += b.TriangleCount;
                byKind[b.Kind] = byKind.GetValueOrDefault(b.Kind) + 1;
            }
            long frameBytes = sections.Values.Sum(l => (long)l[0].Payload.Length);
            swiss += frameSwiss;
            geoBuilt += frameGeo;
            french += frameFrench;
            bytes += frameBytes;
            leaves += sections.Count;
            Console.WriteLine($"  frame {plan.Cell.Describe()}: {frameSwiss} Swiss + {frameFrench} French + {frameGeo} geo buildings in {sections.Count} of {plan.Core.Count} leaves, "
                + $"{frameBytes / 1e6:F1} MB, {frameClock.Elapsed.TotalSeconds:F1} s, working set {Process.GetCurrentProcess().WorkingSet64 / 1e9:F1} GB");
        }

        var sources = manifest.Sources.ToList();
        if (extractor != null) sources.Add("swissBUILDINGS3D 3.0 with GWR (LV95 -> WGS84 by SwissGeodesy)");
        if (franceBox != null) sources.Add("IGN BD TOPO batiment (Licence Ouverte 2.0)");
        if (geo) sources.Add("buildings: Statistics Canada Open Database of Buildings (Open Government Licence - Canada) and OpenStreetMap (ODbL), "
            + "heights from NRCan HRDEM DSM - DTM (Open Government Licence - Canada)");
        LeafWriter.WriteManifest(dir, manifest.LeafLevel, manifest.BundleLevel, sources.Distinct());

        Console.WriteLine($"cube buildings: {swiss} Swiss + {french} French buildings in {leaves} leaves, {triangles:N0} triangles, {bytes / 1e6:F1} MB; "
            + $"{sw.Elapsed.TotalSeconds:F0} s, peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        if (extractor != null)
        {
            double pct = extractor.Total == 0 ? 0 : 100.0 * extractor.Matched / extractor.Total;
            Console.WriteLine($"  cadastre matched: {extractor.Matched}/{extractor.Total} ({pct:F0}%), {extractor.SpokenFor} told by a larger building in them, {extractor.MadeOld} kept old by a house from before 1919 under them; re-seated on the leaf mesh: {extractor.Reseated}, max shift {extractor.MaxLift:F1} m; "
                + $"stray faces dropped: {extractor.StrayFaces} from {extractor.StrayBuildings} buildings; solids read twice dropped: {extractor.Twins}");
        }
        if (franceBox != null)
            Console.WriteLine($"  French: {franceStats.Built} built ({franceStats.Pitched} pitched, {franceStats.Flat} flat), {franceStats.NoHeight} with no usable height, {franceStats.Skipped} skipped, {franceStats.Reversed} rings turned round in their tile's frame");
        if (geo) { GeoReport(geoStats, geoBuilt);
            Console.WriteLine($"  geo years: {geoStats.YearsTagged:N0} from start_date, {geoStats.YearsEstimated:N0} houses from their lot pattern; "
                + string.Join(", ", geoStats.ByEra.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key} {kv.Value:N0}"))); Console.WriteLine($"  geo: {franceStats.Reversed:N0} rings turned round in their tile's frame (ran clockwise there)"); }
        Console.WriteLine("  by kind: " + string.Join(", ", byKind.Select(kv => $"{kv.Key}={kv.Value}")));
        if (gwr != null && extractor != null) Console.WriteLine($"  town blocks and blocks of houses under a minor record read as buildings: {blocks}");
        if (settlement != null) Console.WriteLine($"  settlement classes from the flat tiles in {settlementTiles} on every leaf with buildings (#2697)");
        if (settlement != null && placeSize != null)
        {
            var (city, village) = settlement.PlaceSizeCells;
            Console.WriteLine($"  place size (#3141): {placeSize.Dwellings:N0} dwellings in {placeSize.Buildings:N0} register buildings; {village:N0} of {city:N0} city cells "
                + $"under {Settlement.TownFromDwellings:N0} dwellings within {Settlement.PlaceRadiusM:F0} m read as villages");
        }
        else if (settlement != null) Console.WriteLine("  place size (#3141): no --gwr, the flat classes as they are");
        return 0;
    }

    /// <summary>
    /// The game's town-block rule (<see cref="TownBlockRule.ApplyOnLeaf"/>, #2672) on each leaf of the frame: the register's
    /// entrances in reach (every entrance of the frame's box in the leaf's anchor frame, so a door the next leaf owns still
    /// counts), the kinds read written into the records. The game's own pass over the leaf then keeps them.
    /// </summary>
    private static int ReadBlocks(Dictionary<CubeKey, List<Building>> byLeaf, FrameFeatureSpace space, string gwr)
    {
        if (!byLeaf.Values.Any(TownBlockRule.Candidates)) return 0;
        var (minE, minN, maxE, maxN) = space.SourceBox(Lv95Source.Instance);
        var placed = AddressStage.Read(gwr, minE, minN, maxE, maxN)
            .Where(r => !TownBlockRule.Secondary(r.Number))
            .Select(r => (r.Egid, r.Year, r.Class, P: space.FromSource(Lv95Source.Instance, r.E, r.N, 0))).ToList();
        int count = 0;
        foreach (var (leaf, list) in byLeaf)
        {
            if (!TownBlockRule.Candidates(list)) continue;
            var doors = new List<Entrance>();
            foreach (var (egid, year, cls, p) in placed)
            {
                var (x, _, z) = space.ToLocal(leaf, p.X, p.Y, 0);
                if (Math.Abs(x) <= 700 && Math.Abs(z) <= 700) doors.Add(new Entrance(egid, 0, "", x, z, year, cls));
            }
            count += TownBlockRule.ApplyOnLeaf(list, doors);
        }
        return count;
    }

    /// <summary>How far past the box OSM is read (degrees), so an area reaching out of it is still whole.</summary>
    private const double OsmMarginDeg = 0.05;

    /// <summary>The geo buildings against the surface model: counts, where the use came from, heights by kind (#2218).</summary>
    private static void GeoReport(GeoBuildings.Stats s, long built)
    {
        Console.WriteLine($"  geo: {built:N0} built of {s.Heights.Count:N0} footprints; {s.Pitched:N0} pitched, {s.Flat:N0} flat; {s.Sheds:N0} sheds; "
            + $"{s.Bare:N0} bare in the DSM (built since: the use's default), {s.NoSamples:N0} with no DSM sample, {s.Clamped:N0} clamped to their use's storeys");
        Console.WriteLine("  geo use from: " + string.Join(", ", s.UseFrom.OrderByDescending(kv => kv.Value).Select(kv => $"{kv.Key} {kv.Value:N0}")));
        Console.WriteLine("  geo heights by kind (DSM - DTM median read | wall built | ridge built: p10/p50/p90 m):");
        foreach (var g in s.Heights.GroupBy(h => h.Kind).OrderBy(g => g.Key))
        {
            var med = g.Select(h => h.Median).Where(v => !double.IsNaN(v)).OrderBy(v => v).ToList();
            var wall = g.Select(h => h.Wall).OrderBy(v => v).ToList();
            var ridge = g.Select(h => h.Ridge).OrderBy(v => v).ToList();
            string P(List<double> l) => l.Count == 0 ? "-" : string.Create(CultureInfo.InvariantCulture,
                $"{GeoBuildings.Percentile(l, 0.1):F1}/{GeoBuildings.Percentile(l, 0.5):F1}/{GeoBuildings.Percentile(l, 0.9):F1}");
            Console.WriteLine($"    {g.Key,-17} {g.Count(),7:N0}  {P(med),-16} | {P(wall),-16} | {P(ridge)}");
        }
    }

    /// <summary>A leaf's heights from its frame's bundle, null when it has none.</summary>
    private static CubeTile? ReadHeights(LeafWriter writer, CubeKey key, int frameLevel)
    {
        string path = writer.PathOf(key.AncestorAt(frameLevel));
        if (!File.Exists(path) || CubeBundle.ReadBytes(path, key, CubeBundle.LeafMagic) is not { } bytes) return null;
        return CubeLeafCodec.ReadSection(bytes, LeafKind.Heights) is { } s ? LeafHeights.Decode(s) : null;
    }
}
