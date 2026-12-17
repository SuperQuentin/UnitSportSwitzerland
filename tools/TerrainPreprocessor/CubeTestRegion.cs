using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Tools.RoadGen.TestRegion;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// The traffic-lights test region on cube leaves (#1647, G2 C7; docs/notes/tools/signal-test-region.md): the region's design
/// (<see cref="SignalTestRegion"/>) written into <c>.cubl</c> leaves through the cube stages' pieces, so it plays under
/// <c>--frame earth</c> once D deletes the LV95 runtime. Since #1711 (D1) it reads nothing of the LV95 build:
/// <list type="bullet">
/// <item>heights flat at <see cref="SignalTestRegion.Ground"/> metres <b>above sea level</b> (the leaf's undulation added at
/// every vertex: the ellipsoidal heights a leaf holds), the same ground every stage drapes on in the LV95 build;</item>
/// <item>cover at every leaf vertex (<see cref="SignalTestRegion.CoverAt"/>: open grass, the canton borders' band);</item>
/// <item>the box houses (<see cref="SignalTestRegion.BuildingTiles"/>, the floats the LV95 build writes) moved rigorously into
/// the leaf that holds their middle;</item>
/// <item>the source files (<see cref="SignalTestRegion.WriteSources"/>: OSM overlay and nodes, tram stops) in the region's temp;</item>
/// <item>the raw lines cut at leaf edges on each frame's plane (<see cref="FrameRoadSpace"/>), draped on the leaf mesh, then the
/// network stage on work frames (4b's <see cref="FrameTileLoop"/>, the buildings from the leaves), the canton zones and
/// border marks on the plane;</item>
/// <item>the region files in Earth positions: the junctions as places, and the traffic endpoints from the leaves' own lights
/// (<see cref="SignalTestRegion.Endpoints"/>).</item>
/// </list>
/// <see cref="Compare"/> holds it against the LV95 build: junctions, signals, approaches, poles, canton looks and border marks.
/// <code>
/// --cube-test-region DIR [--cube-out REGION] [--no-lv95] [--compare] [--signal-check [--list]]
/// </code>
/// DIR is the LV95 build's (RoadGen's <c>--test-region</c>, built too unless <c>--no-lv95</c>: the comparison's other side); REGION defaults to
/// <c>DIR_cube</c>, the folder the game's earth world reads beside a chunk folder (<c>TerrainPaths.FindLeafDir</c>).
/// </summary>
public static partial class CubeTestRegion
{
    public const int LeafLevel = 14;

    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-test-region");

    /// <summary>Where the leaves of an LV95 build in <paramref name="chunkDir"/> go: its <c>_cube</c> sibling.</summary>
    public static string RegionOf(string chunkDir) => chunkDir.TrimEnd('/', '\\') + "_cube";

    public static int Run(IReadOnlyList<string> args)
    {
        string? chunks = null, region = null;
        bool lv95 = true, compare = false, compareOnly = false;
        (double E, double N, double R)? dump = null;
        bool signalCheck = false, real = false;
        string? at = null;
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-test-region": chunks = args[++i]; break;
                case "--cube-out": region = args[++i]; break;
                case "--no-lv95": lv95 = false; break;
                case "--compare": compare = true; break;
                case "--verbose": Verbose = true; break;
                // RoadGen's signal and lane check (--signal-check) on the leaves' records
                case "--signal-check": signalCheck = true; lv95 = false; break;
                case "--list": break;   // with --signal-check: every finding, not the first few
                case "--at": at = args[++i]; break;
                case "--dump-near":
                    var v = args[++i].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    dump = (v[0], v[1], v[2]);
                    break;
                // only the comparison, of a region built before
                case "--compare-only": compare = true; lv95 = false; compareOnly = true; break;
                // a real region's LV95 build (DIR) against its leaves (--cube-out): how often the leaf cut changes a junction
                case "--compare-real": compare = true; lv95 = false; compareOnly = true; real = true; break;
                case "--compare-box":
                    var bx = args[++i].Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                    box = (bx[0], bx[1], bx[2], bx[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-test-region: unknown option {args[i]}"); return 2;
            }
        }
        if (chunks == null) { Console.Error.WriteLine("--cube-test-region DIR [--cube-out REGION] [--no-lv95] [--compare]"); return 2; }
        region ??= RegionOf(chunks);
        if (dump is { } d) { DumpNear(chunks, region, d.E, d.N, d.R, Console.WriteLine); return 0; }
        if (signalCheck) return SignalCheckLeaves(region, at, Console.WriteLine, args.Contains("--list"));
        string temp = RawRoads.DefaultTempDir(chunks);
        if (lv95)
        {
            int lv = SignalTestRegion.Run(chunks, temp, Console.WriteLine);
            if (lv == 1) return 1;
        }
        int built = compareOnly ? 0 : Build(region, Console.WriteLine);
        if (built != 0 || !compare) return built;
        return Compare(chunks, region, Console.WriteLine, real, box);
    }

    /// <summary>
    /// RoadGen's signal and lane check (<see cref="RoadGen.Diagnostics.SignalCheck"/>: every plan valid, every approach's poles,
    /// lane records against their pockets and arrows, junction paths) over the leaves' network, positions printed as LV95.
    /// </summary>
    public static int SignalCheckLeaves(string region, string? at, Action<string> log, bool list = false)
    {
        var heights = new RegionHeights(region);
        var anchors = new Dictionary<RoadTile, EnuFrame>(ReferenceEqualityComparer.Instance);
        var tiles = new List<RoadTile>();
        foreach (var leaf in heights.Leaves)
        {
            if (heights.ReadKind(leaf, LeafKind.Roads) is not { } sec) continue;
            var tile = LeafRoads.Decode(sec);
            anchors[tile] = leaf.Anchor;
            tiles.Add(tile);
        }
        log($"signal check on {tiles.Count} leaves with roads in {region}");
        return RoadGen.Diagnostics.SignalCheck.Run(tiles, (t, x, z) =>
        {
            var (e, n, _) = SwissGeodesy.FromEcef(anchors[t].ToEcef(x, 0, z));
            return (e, n);
        }, at, log, list);
    }

    /// <summary>The region's LV95 km tiles.</summary>
    public static List<TileId> Tiles() => SignalTestRegion.Tiles();

    /// <summary>
    /// Writes the leaves into <paramref name="region"/> from the region's design, its source files into the region's temp
    /// (#1711: no LV95 build first). Returns 0, 1 when the folder holds something this did not write, 2 when its traffic
    /// endpoints could not be laid.
    /// </summary>
    public static int Build(string region, Action<string> log)
    {
        var sw = Stopwatch.StartNew();
        string regionTemp = region.TrimEnd('/', '\\') + "_temp";
        foreach (string dir in new[] { region, regionTemp })
            if (!Clear(dir, log)) return 1;
        foreach (string dir in new[] { region, regionTemp })
        {
            // first, so a run that stops half way can be cleared by the next
            File.WriteAllText(Path.Combine(dir, SignalTestRegion.MarkerFile), "the traffic-lights test region on cube leaves (#1647)\n");
            File.WriteAllText(Path.Combine(dir, ".gdignore"), "");
        }

        var wanted = FrameDriver.LeavesUnderLv95(Tiles(), LeafLevel);
        var driver = new FrameDriver(wanted, CubeNetworkStage.MarginM, SwissSeaLevel.Instance);
        int frameLevel = driver.FrameLevel;
        log($"cube test region (#1647): {wanted.Count} leaves in {driver.Frames.Count} frames");

        // ---- heights and cover: lattice kinds, every vertex computed (rigorous edges, so the seams copy nothing)
        var heightWriter = new LeafWriter(region, frameLevel, [LeafKind.Heights], [LatticeKind.Heights]);
        var coverWriter = new LeafWriter(region, frameLevel, [LeafKind.Cover], [LatticeKind.Cover]);
        var borders = SignalTestRegion.BorderLines();
        // the region's ground where it is not flat (#2324: embankments, Perly), as the LV95 build's chunks hold it
        var regionGround = SignalTestRegion.Compiled();
        var shaped = regionGround.Terrain.Grids.Keys.ToHashSet();
        long borderVertices = 0;
        foreach (var plan in driver.Frames)
        {
            var heights = new ConcurrentDictionary<CubeKey, List<LeafSection>>();
            var cover = new ConcurrentDictionary<CubeKey, List<LeafSection>>();
            Parallel.ForEach(plan.Core, leaf =>
            {
                var t = plan.Transform(leaf);
                int n = t.Cells + 1;
                var lv95 = GroundOf(plan.Frame, t, regionGround, shaped);
                var h = new float[n * n];
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                        h[j * n + i] = (float)((lv95?[j * n + i] ?? SignalTestRegion.Ground) + t.UndulationAt(i, j));
                heights[leaf] = [LeafHeights.Encode(new CubeTile { Key = leaf, Bits = t.Bits, Heights = h })];
                var cells = CoverOf(plan.Frame, t, borders, out int marked);
                Interlocked.Add(ref borderVertices, marked);
                cover[leaf] = [LeafCover.Encode(cells, t.Bits)];
            });
            heightWriter.WriteFrame(plan, new(heights));
            coverWriter.WriteFrame(plan, new(cover));
        }
        log(string.Create(CultureInfo.InvariantCulture, $"  heights {SignalTestRegion.Ground} m above sea level, cover: {borderVertices:N0} border vertices; {sw.Elapsed.TotalSeconds:F1} s"));
        // the Ontario zone's leaves under Ontario's rules (#2482): in their heads before the network stage reads them
        var ontario = OntarioProfiles();
        var stamped = ontario.Stamp(region, Environment.ProcessorCount);
        log($"  rules: {stamped.PerProfile.GetValueOrDefault(RulesProfileId.Ontario)} leaves of the Ontario zone under Ontario's");

        // ---- buildings: the design's boxes (the floats the LV95 build writes), each in the leaf holding its middle, every vertex rigorous
        var byLeaf = new Dictionary<CubeKey, List<Building>>();
        int buildingCount = 0;
        foreach (var tile in SignalTestRegion.BuildingTiles())
        {
            var id = tile.Id;
            foreach (var b in tile.Buildings)
            {
                var t = b.Triangles;
                double me = 0, mn = 0;
                int count = t.Length / 3;
                for (int k = 0; k + 2 < t.Length; k += 3) { me += id.MinE + t[k]; mn += id.MaxN - t[k + 2]; }
                var g = SwissGeodesy.ToWgs84(me / count, mn / count, SignalTestRegion.Ground);
                var leaf = CubeKey.FromLatLon(g.LatDeg, g.LonDeg, LeafLevel);
                var anchor = leaf.Anchor;
                var local = new float[t.Length];
                float minY = float.MaxValue, maxY = float.MinValue;
                for (int k = 0; k + 2 < t.Length; k += 3)
                {
                    var (x, y, z) = anchor.ToLocal(SwissGeodesy.ToEcef(id.MinE + t[k], id.MaxN - t[k + 2], t[k + 1]));
                    (local[k], local[k + 1], local[k + 2]) = ((float)x, (float)y, (float)z);
                    minY = Math.Min(minY, (float)y);
                    maxY = Math.Max(maxY, (float)y);
                }
                if (!byLeaf.TryGetValue(leaf, out var list)) byLeaf[leaf] = list = new();
                list.Add(new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = minY, MaxY = maxY, Triangles = local });
                buildingCount++;
            }
        }
        var buildingWriter = new LeafWriter(region, frameLevel, [LeafKind.Buildings]);
        foreach (var plan in driver.Frames)
            buildingWriter.WriteFrame(plan, plan.Core.ToDictionary(k => k,
                k => byLeaf.TryGetValue(k, out var l) ? new List<LeafSection> { LeafBuildings.Encode(new BuildingTile { Buildings = l }) } : new List<LeafSection>()));
        log($"  {buildingCount} buildings in {byLeaf.Count} leaves");

        // ---- raw roads: each line onto the frame's plane, cut at leaf edges, densified and draped on the leaf mesh
        string rawDir = CubeRoadStage.RawDir(regionTemp);
        Directory.CreateDirectory(rawDir);
        var rawWriter = new LeafWriter(rawDir, frameLevel, [LeafKind.Roads, LeafKind.RoadKeys, LeafKind.Parking]);
        var heightsRead = new RegionHeights(region);
        var lines = SignalTestRegion.RawLines();
        long rawSegments = 0;
        foreach (var plan in driver.Frames)
        {
            var ground = new FrameGround(plan.Frame, heightsRead.Read, LeafLevel);
            var space = new FrameRoadSpace(plan, ground);
            var segs = plan.Core.ToDictionary(k => k, _ => new List<RoadSegment>());
            var keys = plan.Core.ToDictionary(k => k, _ => new List<RoadSourceKey?>());
            foreach (var line in lines)
            {
                var pts = line.Points;
                var x = new double[pts.Length];
                var y = new double[pts.Length];
                var z = new double[pts.Length];
                for (int i = 0; i < pts.Length; i++)
                {
                    (x[i], y[i]) = space.FromLv95(pts[i].E, pts[i].N, SignalTestRegion.Ground);
                    // the line's height above the region's ground (#2324: raised roads and Perly's lie on shaped ground)
                    z[i] = line.Above?[i] ?? line.Height - SignalTestRegion.Ground;
                }
                double along = 0;
                foreach (var piece in space.Split(new GeoPackageReader.Polyline(x, y, z)))
                {
                    var p = piece.Points;
                    if (space.Writes(piece.Tile))
                    {
                        // densified with the height above the ground carried along
                        var dense = new List<(double X, double Y, double Z)> { (p[0].E, p[0].N, p[0].Z) };
                        for (int i = 1; i < p.Count; i++)
                        {
                            double d = Math.Sqrt((p[i].E - p[i - 1].E) * (p[i].E - p[i - 1].E) + (p[i].N - p[i - 1].N) * (p[i].N - p[i - 1].N));
                            int steps = Math.Max(1, (int)Math.Ceiling(d / SignalTestRegion.RawSpacing));
                            for (int s = 1; s <= steps; s++)
                                dense.Add((p[i - 1].E + (p[i].E - p[i - 1].E) * s / steps, p[i - 1].N + (p[i].N - p[i - 1].N) * s / steps,
                                    p[i - 1].Z + (p[i].Z - p[i - 1].Z) * s / steps));
                        }
                        var arr = new float[dense.Count * 3];
                        for (int i = 0; i < dense.Count; i++)
                        {
                            // the extractor's drape: the leaf mesh under the point, lifted as the LV95 build lifts it off its ground
                            double h = (ground.Sample(dense[i].X, dense[i].Y) ?? SignalTestRegion.Ground) + dense[i].Z;
                            (arr[i * 3], arr[i * 3 + 1], arr[i * 3 + 2]) = space.ToTile(piece.Tile, dense[i].X, dense[i].Y, h);
                        }
                        var tpl = line.Template;
                        segs[piece.Tile].Add(new RoadSegment
                        {
                            Class = tpl.Class, Surface = tpl.Surface, Flags = tpl.Flags, Width = tpl.Width, Points = arr, Attributes = tpl.Attributes,
                        });
                        keys[piece.Tile].Add(new RoadSourceKey(line.Uuid, line.Part, line.FromM + along));
                        rawSegments++;
                    }
                    for (int i = 1; i < p.Count; i++)
                        along += Math.Sqrt((p[i].E - p[i - 1].E) * (p[i].E - p[i - 1].E) + (p[i].N - p[i - 1].N) * (p[i].N - p[i - 1].N));
                }
            }
            rawWriter.WriteFrame(plan, plan.Core.ToDictionary(k => k, k => segs[k].Count == 0 ? new List<LeafSection>()
                : new List<LeafSection> { LeafRoads.Encode(new RoadTile { Segments = segs[k] }), LeafRoadKeys.Encode(keys[k]) }));
        }
        log($"  {lines.Count} lines as {rawSegments:N0} raw pieces; {sw.Elapsed.TotalSeconds:F1} s");

        // ---- the network stage on work frames, with the LV95 build's options (the same overlay, nodes, tram stops, cantons, marks)
        SignalTestRegion.WriteSources(regionTemp);
        var options = new TileRewriter.Options(
            Halo: CubeNetworkStage.DefaultHalo, OsmOverlay: Path.Combine(regionTemp, "osm_overlay.tsv"), TramStops: Path.Combine(regionTemp, "tram_stops.tsv"),
            Cantons: TileRewriter.Cantons.Of(SignalTestRegion.CantonTiles), GantryFacts: Path.Combine(regionTemp, "gantry_facts.tsv"),
            MotorwaySigns: File.Exists(Path.Combine(regionTemp, SignalTestRegion.MotorwaySignsFile)) ? Path.Combine(regionTemp, SignalTestRegion.MotorwaySignsFile) : null);
        var data = RegionData.Load(options, log);
        var gantries = data.LoadGantries(options, log);
        var raw = new RegionHeights(rawDir);
        var roadWriter = new LeafWriter(region, frameLevel, [LeafKind.Roads]);
        var totals = new FrameTileLoop.Counts();
        foreach (var plan in driver.Frames)
        {
            var frame = plan.Frame;
            var frameOptions = options with
            {
                Decorate = tile => SignalTestRegion.MarkBorders(tile, (px, py) =>
                {
                    var (lat, lon) = frame.Plane.FromPlane(px, py);
                    return SwissGeodesy.ToLv95(lat, lon);
                }),
            };
            var loop = new FrameTileLoop(plan, LeafLevel, heightsRead, raw, null, data, gantries, frameOptions, CubeNetworkStage.DefaultBlock, totals);
            var stats = TileRewriter.Run(loop, frameOptions, _ => { });
            roadWriter.WriteFrame(plan, loop.Sections);
            heightsRead.Reload(plan.Cell);
            log($"  frame {plan.Cell.Describe()}: {plan.Core.Count} leaves, {loop.Sections.Count(e => e.Value.Count > 0)} with roads, {stats.Junctions} junctions, {loop.Frame.Signals} signals");
        }
        log($"  network: {totals.Tiles} leaves with roads, {totals.Segments:N0} segments, {totals.Junctions} junction records, {totals.Signals} signals, {totals.Approaches} approaches");

        // ---- the region files in Earth positions (places, traffic endpoints), then the manifest
        ontario.Stamp(region, Environment.ProcessorCount);   // any leaf the later stages added
        int files = WriteRegionFiles(region, heightsRead, log);
        LeafWriter.WriteManifest(region, LeafLevel, frameLevel, [
            "the traffic-lights test region (#386, #1647): flat at 500 m above sea level, RoadGen's design through the cube stages",
        ]);
        foreach (string dir in new[] { region, regionTemp })
        {
            File.WriteAllText(Path.Combine(dir, SignalTestRegion.MarkerFile), "the traffic-lights test region on cube leaves (#1647)\n");
            File.WriteAllText(Path.Combine(dir, ".gdignore"), "");
        }
        log(string.Create(CultureInfo.InvariantCulture, $"cube test region: {sw.Elapsed.TotalSeconds:F1} s, leaves in {region}"));
        return files == 0 ? 0 : 2;
    }

    /// <summary>
    /// The signal test region's Ontario zone (#2482, <see cref="SignalTestRegion.IsOntarioTile"/>) as a rules boundary: its LV95
    /// rectangle's corners in WGS84; a leaf whose centre is inside it is Ontario's (the zone lies 2 km clear of every Swiss tile).
    /// </summary>
    private static LeafProfiles OntarioProfiles()
    {
        double e0 = SignalTestRegion.OntarioMinTileE * 1000.0, e1 = (SignalTestRegion.OntarioMaxTileE + 1) * 1000.0;
        double n0 = SignalTestRegion.OntarioMinTileN * 1000.0, n1 = (SignalTestRegion.OntarioMaxTileN + 1) * 1000.0;
        var ring = new List<double>();
        foreach (var (e, n) in new[] { (e0, n0), (e1, n0), (e1, n1), (e0, n1), (e0, n0) })
        {
            var g = SwissGeodesy.ToWgs84(e, n, SignalTestRegion.Ground);
            ring.Add(g.LatDeg);
            ring.Add(g.LonDeg);
        }
        return new LeafProfiles([new RulesBoundary(RulesProfileId.Ontario, "the signal test region's Ontario zone (#2482)", [ring.ToArray()])]);
    }

    /// <summary>
    /// The region files in Earth positions (#1711: written here, nothing converted from an LV95 build): the junctions as places
    /// and the traffic endpoints (#1134) from the leaves' own lights, each at the region's ground (<see cref="SignalTestRegion.Ground"/>
    /// above sea level, the height every leaf vertex holds), headings also from true north. Returns 0, or 2 with no endpoint.
    /// </summary>
    private static int WriteRegionFiles(string region, RegionHeights heights, Action<string> log)
    {
        const double h = SignalTestRegion.Ground;
        var places = SignalTestRegion.Places();
        foreach (var p in places.Places) p.Geo = GeoPoint.FromLv95(p.E, p.N, h);
        File.WriteAllText(Path.Combine(region, PlaceIndex.FileName), places.ToJson());

        var lights = LightsOnLeaves(heights, SignalTestRegion.Junctions);
        var endpoints = SignalTestRegion.Endpoints(lights, log).Select(x =>
        {
            // the heading: radians counter-clockwise from grid east; as a grid bearing, then true
            double grid = 90 - x.Heading * 180 / Math.PI;
            return x with { Geo = GeoPoint.FromLv95(x.E, x.N, h), GeoHeading = GeoPoint.TrueBearing(grid, x.E, x.N, h) };
        }).ToList();
        TrafficEndpointsFile.Write(Path.Combine(region, TrafficEndpointsFile.FileName), endpoints);
        log($"  region files: {places.Places.Count} places, {endpoints.Count} traffic endpoints at {lights.Count} lit junctions");
        return endpoints.Count > 0 ? 0 : 2;
    }

    /// <summary>
    /// Every lit junction in the leaves' network as <see cref="SignalTestRegion.ReadLights"/> reads the LV95 build's: its place,
    /// stop lines and arm headings taken to LV95 (anchor frame to ECEF to LV95, a heading by a metre along it), its plan and lanes as built.
    /// </summary>
    public static List<SignalTestRegion.Lights> LightsOnLeaves(RegionHeights heights, IReadOnlyList<SignalTestRegion.Junction> junctions)
    {
        var list = new List<SignalTestRegion.Lights>();
        foreach (var leaf in heights.Leaves.OrderBy(k => k.Face).ThenBy(k => k.Y).ThenBy(k => k.X))
        {
            if (heights.ReadKind(leaf, LeafKind.Roads) is not { } sec) continue;
            var tile = LeafRoads.Decode(sec);
            var anchor = leaf.Anchor;
            (double E, double N) Lv95(double x, double y, double z)
            {
                var (e, n, _) = SwissGeodesy.FromEcef(anchor.ToEcef(x, y, z));
                return (e, n);
            }
            double Heading(double x, double y, double z, double heading)
            {
                // plan headings: east 0, north π/2; the anchor frame's x east, z south
                var a = Lv95(x, y, z);
                var b = Lv95(x + Math.Cos(heading), y, z - Math.Sin(heading));
                return Math.Atan2(b.N - a.N, b.E - a.E);
            }
            for (int k = 0; k < tile.Signals.Count; k++)
            {
                var s = tile.Signals[k];
                var (e, n) = Lv95(s.X, s.Y, s.Z);
                for (int arm = 0; arm < s.Plan.Arms.Count; arm++)
                    s.Plan.Arms[arm] = s.Plan.Arms[arm] with { Heading = Heading(s.X, s.Y, s.Z, s.Plan.Arms[arm].Heading) };
                var named = junctions.Where(j => Math.Abs(j.E - e) < 20 && Math.Abs(j.N - n) < 20).MinBy(j => Math.Abs(j.E - e) + Math.Abs(j.N - n));
                var approaches = new Dictionary<int, RoadApproach>();
                foreach (var a in tile.Approaches.Where(a => a.Signal == k)) approaches[a.SignalArm] = a;
                var stops = approaches.ToDictionary(x => x.Key, x => Lv95(x.Value.X, x.Value.Y, x.Value.Z));
                list.Add(new SignalTestRegion.Lights(named?.Name ?? string.Create(CultureInfo.InvariantCulture, $"L{e:F0},{n:F0}"), e, n, s.Plan, approaches, stops));
            }
        }
        return list;
    }

    /// <summary>A leaf's cover lattice (j·side + i): LV95 at every 32nd vertex rigorously, bilinear between (a millimetre).</summary>
    /// <summary>
    /// A leaf's ground above sea level per lattice vertex from the region's shaped ground (#2324), null where the leaf lies on none of
    /// its shaped tiles (flat). LV95 positions on a control grid every 32 vertices, bilinear between (as <see cref="CoverOf"/>).
    /// </summary>
    private static double[]? GroundOf(WorkFrame frame, LeafTransform t, CompiledDesign region, HashSet<TileId> shaped)
    {
        if (shaped.Count == 0) return null;
        int side = t.Cells + 1, step = 32, c = t.Cells / step + 1;
        var ctl = new (double E, double N)[c * c];
        double minE = double.MaxValue, minN = double.MaxValue, maxE = double.MinValue, maxN = double.MinValue;
        for (int cj = 0; cj < c; cj++)
            for (int ci = 0; ci < c; ci++)
            {
                var (x, y) = t.LatticeToPlane(ci * step, cj * step);
                var (lat, lon) = frame.Plane.FromPlane(x, y);
                var p = ctl[cj * c + ci] = SwissGeodesy.ToLv95(lat, lon);
                (minE, minN, maxE, maxN) = (Math.Min(minE, p.E), Math.Min(minN, p.N), Math.Max(maxE, p.E), Math.Max(maxN, p.N));
            }
        bool any = false;
        for (int te = (int)Math.Floor(minE / 1000); te <= (int)Math.Floor(maxE / 1000) && !any; te++)
            for (int tn = (int)Math.Floor(minN / 1000); tn <= (int)Math.Floor(maxN / 1000) && !any; tn++)
                any = shaped.Contains(new TileId(te, tn));
        if (!any) return null;
        var h = new double[side * side];
        for (int j = 0; j < side; j++)
        {
            int cj = Math.Min(j / step, c - 2);
            double fj = (j - cj * step) / (double)step;
            for (int i = 0; i < side; i++)
            {
                int ci = Math.Min(i / step, c - 2);
                double fi = (i - ci * step) / (double)step;
                var a = ctl[cj * c + ci];
                var b = ctl[cj * c + ci + 1];
                var d = ctl[(cj + 1) * c + ci];
                var e = ctl[(cj + 1) * c + ci + 1];
                double pe = (a.E * (1 - fi) + b.E * fi) * (1 - fj) + (d.E * (1 - fi) + e.E * fi) * fj;
                double pn = (a.N * (1 - fi) + b.N * fi) * (1 - fj) + (d.N * (1 - fi) + e.N * fi) * fj;
                h[j * side + i] = region.GroundAt(pe, pn);
            }
        }
        return h;
    }

    private static byte[] CoverOf(WorkFrame frame, LeafTransform t, IReadOnlyList<(bool AlongN, double At, double From, double To)> borders, out int marked)
    {
        int side = t.Cells + 1, step = 32, c = t.Cells / step + 1;
        var ctl = new (double E, double N)[c * c];
        double minE = double.MaxValue, minN = double.MaxValue, maxE = double.MinValue, maxN = double.MinValue;
        for (int cj = 0; cj < c; cj++)
            for (int ci = 0; ci < c; ci++)
            {
                var (x, y) = t.LatticeToPlane(ci * step, cj * step);
                var (lat, lon) = frame.Plane.FromPlane(x, y);
                var p = ctl[cj * c + ci] = SwissGeodesy.ToLv95(lat, lon);
                (minE, minN, maxE, maxN) = (Math.Min(minE, p.E), Math.Min(minN, p.N), Math.Max(maxE, p.E), Math.Max(maxN, p.N));
            }
        var cells = new byte[side * side];
        marked = 0;
        // no border within reach of the leaf: open grass all over
        const double reach = 10;
        if (!borders.Any(b => b.AlongN
                ? b.At >= minE - reach && b.At <= maxE + reach && b.To >= minN - reach && b.From <= maxN + reach
                : b.At >= minN - reach && b.At <= maxN + reach && b.To >= minE - reach && b.From <= maxE + reach))
            return cells;
        for (int j = 0; j < side; j++)
        {
            int cj = Math.Min(j / step, c - 2);
            double fj = (j - cj * step) / (double)step;
            for (int i = 0; i < side; i++)
            {
                int ci = Math.Min(i / step, c - 2);
                double fi = (i - ci * step) / (double)step;
                var (a, b, d, e) = (ctl[cj * c + ci], ctl[cj * c + ci + 1], ctl[(cj + 1) * c + ci], ctl[(cj + 1) * c + ci + 1]);
                double pe = (a.E * (1 - fi) + b.E * fi) * (1 - fj) + (d.E * (1 - fi) + e.E * fi) * fj;
                double pn = (a.N * (1 - fi) + b.N * fi) * (1 - fj) + (d.N * (1 - fi) + e.N * fi) * fj;
                var cls = SignalTestRegion.CoverAt(pe, pn, borders);
                if (cls == CoverClass.Open) continue;
                cells[j * side + i] = (byte)cls;
                marked++;
            }
        }
        return cells;
    }

    /// <summary>Empties a folder this wrote before (it holds the marker); refuses one that holds anything else.</summary>
    private static bool Clear(string dir, Action<string> log)
    {
        if (!Directory.Exists(dir)) { Directory.CreateDirectory(dir); return true; }
        if (!Directory.EnumerateFileSystemEntries(dir).Any()) return true;
        if (!File.Exists(Path.Combine(dir, SignalTestRegion.MarkerFile)))
        {
            log($"{dir} is not empty and was not written by --cube-test-region (no {SignalTestRegion.MarkerFile}): refusing to clear it");
            return false;
        }
        foreach (string f in Directory.EnumerateFiles(dir)) File.Delete(f);
        foreach (string d in Directory.EnumerateDirectories(dir)) Directory.Delete(d, recursive: true);
        return true;
    }
}
