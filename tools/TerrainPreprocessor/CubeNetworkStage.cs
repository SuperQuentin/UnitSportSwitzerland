using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;
using UnitSport.Tools.RoadGen.Rewrite;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// RoadGen's network stage on work frames (#1507, G2 B3 4b; docs/notes/tools/roadgen-units.md): the LV95 build's
/// <c>--rewrite</c> (<see cref="TileRewriter"/>, unchanged) over a cube region, frame by frame in the driver's order,
/// through the frame instance of its seams: <see cref="FrameUnits"/> (each leaf a tile, a plane-aligned square round
/// it), <see cref="FrameGround"/> over the region's heights, and <see cref="FrameTileLoop"/>. It reads the raw kinds
/// the road stage left in the temporary <c>.cubl</c> (<c>--cube-roads</c>: <see cref="LeafKind.Roads"/>,
/// <see cref="LeafKind.RoadKeys"/>, <see cref="LeafKind.Parking"/>), the buildings stage's buildings from the region's leaves
/// (#1711: no LV95 build read) and the region's OSM, SITG, tram stop and place files (its own <c>places.json</c>,
/// <c>--cube-places</c>), moved onto each frame's plane, and writes
/// the network's <see cref="LeafKind.Roads"/> into the region's <c>.cubl</c>, each record in its leaf's anchor frame
/// (<see cref="LeafRecords"/>).
///
/// <code>
/// --cube-network --cube-out REGION [--cube-temp DIR] [--osm DIR] [--cube-box minE,minN,maxE,maxN]
///   [--block N] [--halo N] [--blocks-parallel N]
/// </code>
/// <c>--blocks-parallel N</c> (#2905) runs up to N blocks at once, of one frame and the next, and fewer while memory is short;
/// the bytes are the same whatever N.
/// </summary>
public static class CubeNetworkStage
{
    /// <summary>Leaves a block holds along each side (8 × ~610 m: about the LV95 build's 6 km blocks).</summary>
    public const int DefaultBlock = 8;

    /// <summary>Rings of leaves read round a block for context: 2 × ~610 m, about the LV95 build's 1 km tile.</summary>
    public const int DefaultHalo = 2;

    /// <summary>How far round a frame the driver lists margin leaves (the halo of its edge blocks, with room).</summary>
    public const double MarginM = 1600;

    public static bool Wants(IReadOnlyList<string> args) => args.Contains("--cube-network");

    public static int Run(IReadOnlyList<string> args)
    {
        string? region = null, temp = null, chunks = null, osm = null;
        (double MinE, double MinN, double MaxE, double MaxN)? box = null;
        int block = DefaultBlock, halo = DefaultHalo;
        bool lv95Ground = false, planOnly = false, smooth = true;
        int blocksParallel = 1;
        (double Lat, double Lon)? debugAt = null, debugStreet = null;
        for (int i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--cube-network": break;
                case "--cube-out": region = args[++i]; break;
                case "--cube-temp": temp = args[++i]; break;
                case "--chunks": chunks = args[++i]; break;
                case "--osm": osm = args[++i]; break;
                case "--block": block = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--halo": halo = int.Parse(args[++i], CultureInfo.InvariantCulture); break;
                case "--jobs": i++; break;   // every stage's; this one's threads each hold a block: --blocks-parallel
                // a diagnostic (#1507): drape on the LV95 build's .terr moved onto the plane instead of the leaf mesh
                case "--lv95-ground": lv95Ground = true; break;
                // the frames a box makes, with their leaves' LV95 extent, and nothing built (where to put a box across a frame edge)
                case "--plan-only": planOnly = true; break;
                case "--no-smooth": smooth = false; break;   // junctions only, centrelines left alone (as RoadGen --rewrite --no-smooth)
                case "--blocks-parallel": blocksParallel = Math.Max(1, int.Parse(args[++i], CultureInfo.InvariantCulture)); break;
                // a diagnostic (#2930, as RoadGen's): the plan of every junction within 30 m of lat,lon written to the log (on each
                // frame's plane; one static, so with --blocks-parallel 1), and with --junction-svg as a picture
                case "--debug-junction":
                    var at = args[++i].Split(',');
                    debugAt = (double.Parse(at[0], CultureInfo.InvariantCulture), double.Parse(at[1], CultureInfo.InvariantCulture));
                    break;
                case "--junction-svg": TileRewriter.JunctionSvg = args[++i]; break;
                // a diagnostic (#3552, as RoadGen's --debug-street): every station of the street pieces passing within 3 m of
                // lat,lon written to the log, what each side's rays found and the sidewalk they give (one static: --blocks-parallel 1)
                case "--debug-street":
                    var ds = args[++i].Split(',');
                    debugStreet = (double.Parse(ds[0], CultureInfo.InvariantCulture), double.Parse(ds[1], CultureInfo.InvariantCulture));
                    break;
                case "--cube-box":
                    var v = args[++i].Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
                    if (v.Length != 4) { Console.Error.WriteLine("--cube-box minE,minN,maxE,maxN (LV95 m)"); return 2; }
                    box = (v[0], v[1], v[2], v[3]);
                    break;
                default: Console.Error.WriteLine($"--cube-network: unknown option {args[i]}"); return 2;
            }
        }
        if (region == null) { Console.Error.WriteLine("--cube-network needs --cube-out REGION (heights, buildings and places.json; raw roads in its temp)"); return 2; }
        if (lv95Ground && chunks == null) { Console.Error.WriteLine("--lv95-ground needs --chunks LV95_CHUNKS (the .terr it drapes on)"); return 2; }
        temp ??= region.TrimEnd('/', '\\') + "_temp";
        osm ??= temp;
        string rawDir = CubeRoadStage.RawDir(temp);
        if (!Directory.Exists(rawDir)) { Console.Error.WriteLine($"--cube-network: no raw roads in {rawDir} (run --cube-roads first)"); return 2; }

        var sw = Stopwatch.StartNew();
        var heights = new RegionHeights(region);
        var raw = new RegionHeights(rawDir);
        var wanted = heights.Leaves.Where(k => box is not { } b || InBox(k, b)).ToList();
        if (wanted.Count == 0) { Console.Error.WriteLine($"--cube-network: no leaf with heights in {region}" + (box != null ? " inside the box" : "")); return 2; }
        var driver = new FrameDriver(wanted, MarginM, heights.SeaLevel, heights.FrameLevel);

        if (planOnly)
        {
            foreach (var plan in driver.Frames)
            {
                var c = plan.Core.Select(k => SwissGeodesy.ToLv95(k.Centre.LatDeg, k.Centre.LonDeg)).ToList();
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  frame {plan.Cell}: {plan.Core.Count} leaves, centres E {c.Min(p => p.E):F0}-{c.Max(p => p.E):F0}, N {c.Min(p => p.N):F0}-{c.Max(p => p.N):F0}"));
            }
            return 0;
        }
        string Beside(string name) => Path.Combine(osm, name);
        var options = new TileRewriter.Options(
            Halo: halo, Smooth: smooth, OsmOverlay: Beside("osm_overlay.tsv"), TramStops: Beside("tram_stops.tsv"), TransitLines: Path.Combine(region, TransitLineFile.FileName),
            SitgSigns: Beside("sitg_signs.tsv"), Places: Path.Combine(region, PlaceIndex.FileName), KeepPlans: false);
        Console.WriteLine($"cube network: {wanted.Count} leaves in {driver.Frames.Count} frames, blocks of {block}x{block} leaves, halo {halo}, {blocksParallel} at a time");
        var data = RegionData.Load(options, Console.WriteLine);
        var gantries = data.LoadGantries(options, Console.WriteLine);

        var writer = new LeafWriter(region, driver.FrameLevel, [LeafKind.Roads]);
        var totals = new FrameTileLoop.Counts();
        var controls = new ControlPlanner.Stats();   // #2231: the junction control decided, over every frame
        var look = new TileRewriter.StreetLookStats();   // #2242: the street look placed, over every frame
        var lane = new LaneFurniture.Stats();   // #3009: what the last step moved off the carriageway, over every frame
        var seams = new UnitSport.Tools.RoadGen.Rewrite.CapSeams.Stats();   // #3244: the caps put on their pieces' heights, over every frame
        var cycles = new int[14];                     // #2246: shared-arrow cycles, over every frame; #2438: STOP HERE ON RED at, and without room
        long cutPlaces = 0, sharedStretches = 0;     // #2835: crossroads on a shared vertex
        double shortestPiece = double.PositiveInfinity;
        var bikes = new double[13];                  // #2439: bike lane and path sides (km), lines left to OSM's tags, median streets, raised medians; #2516: two-way left-turn lanes
        // every frame is written at the end, in the driver's order: a written bundle's entries move, and the other frames read
        // their margins' heights from it meanwhile
        var done = new Dictionary<CubeKey, Dictionary<CubeKey, List<LeafSection>>>();
        // a stopped run's finished frames, from its temp folder (#3219): those frames are not worked again, only written
        var resume = new NetworkResume(temp, NetworkResume.StampOf(args, NetworkResume.InputsOf(rawDir, osm, region)));
        foreach (var plan in driver.Frames)
            if (resume.Load(plan.Cell) is { } kept) done[plan.Cell] = kept;
        if (done.Count > 0)
            Console.WriteLine($"  resumed (#3219): {done.Count} of {driver.Frames.Count} frames taken from a stopped run's {Path.Combine(temp, NetworkResume.FolderName)}; their counts are not in the totals below");
        if (resume.Refused > 0)
            Console.WriteLine($"  resume (#3219): {resume.Refused} kept frame(s) in {Path.Combine(temp, NetworkResume.FolderName)} not taken: another stamp "
                + "(the build, the arguments, or a file in the raw roads, the OSM folder or the region changed since; a run stopped while writing the region counts too) or torn; those frames are worked again");
        TileRewriter.LoopWork WorkOf(FramePlan plan)
        {
            var fs = new Stopwatch();
            int junctions = 0, blocksDone = 0;
            var weights = FrameTileLoop.BlocksOf(plan, block).Select(leaves => leaves.Sum(k => (long)raw.EntryBytes(k))).ToList();
            return new TileRewriter.LoopWork(
                () =>
                {
                    fs.Start();
                    if (debugAt is { } dj) TileRewriter.DebugJunction = plan.Frame.Plane.ToPlane(dj.Lat, dj.Lon);
                    if (debugStreet is { } dst)
                    {
                        StreetPlanner.Debug = plan.Frame.Plane.ToPlane(dst.Lat, dst.Lon);
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  street trace (#3552) at {StreetPlanner.Debug.Value.E:F1},{StreetPlanner.Debug.Value.N:F1} on the frame's plane"));
                    }
                    return new FrameTileLoop(plan, driver.LeafLevel, heights, raw, chunks, data, gantries, options, block, totals, lv95Ground, FrameBuildings.Cached * Math.Min(blocksParallel, 4)); },
                weights,
                stats =>
                {
                    var net = stats.Network;
                    junctions += stats.Junctions;
                    // #3219: progress inside a frame, whose own line comes only once all its blocks are done
                    int blocksNow = Interlocked.Increment(ref blocksDone);
                    Console.WriteLine($"  frame {plan.Cell.Describe()}: block {blocksNow} of {weights.Count} done, {fs.Elapsed.TotalSeconds:F0} s, "
                        + $"working set {Process.GetCurrentProcess().WorkingSet64 / 1e9:F1} GB; {sw.Elapsed.TotalSeconds:F0} s");
                    controls.Add(net.Priority.Controls); look.Add(net.StreetLook); lane.Add(net.LaneFurniture); seams.Add(net.CapSeams);
                    cutPlaces += net.Priority.SharedVerticesNoded; sharedStretches += net.Priority.SharedStretchVertices;
                    shortestPiece = Math.Min(shortestPiece, net.Priority.ShortestSharedPiece);
                    var (b, x, lw) = (net.Bikes, net.Explicit, net.LayoutWrite);
                    bikes[0] += b.LaneSideKm; bikes[1] += b.TrackSideKm.Sum(); bikes[2] += b.UntaggedKm; bikes[3] += x.Pieces;
                    bikes[4] += x.Km; bikes[5] += x.Medians; bikes[6] += x.MedianKm;
                    bikes[11] += x.SeamTapers; bikes[12] += x.SeamTapersShort; bikes[7] += x.TurnLanePieces; bikes[8] += x.TurnLaneKm; bikes[9] += x.TurnLaneShort; bikes[10] += x.TurnLanePairs;
                    cycles[0] += lw.SharedPermissive; cycles[1] += lw.SharedProtected; cycles[2] += lw.SharedDualLefts; cycles[3] += lw.SharedAdvanceLefts;
                    cycles[4] += lw.SharedRightArrows; cycles[5] += lw.SharedBrtJunctions; cycles[6] += lw.SharedBrtLefts;
                    cycles[9] += lw.SingleLeftGuides; cycles[7] += lw.FarSideStopHere; cycles[8] += lw.FarSideStopHereNoRoom;
                    cycles[10] += lw.HeldAtCrossing; cycles[11] += lw.KerbWins; cycles[12] += lw.HeldOld; cycles[13] += lw.CoresAtCap;
                },
                made =>
                {
                    var loop = (FrameTileLoop)made;
                    done[plan.Cell] = loop.Sections;
                    resume.Save(plan.Cell, loop.Sections);
                    if (loop.Inputs.CrossingSpans is { } spans) Console.WriteLine($"  frame {plan.Cell.Describe()}:{spans}");
                    if (loop.Inputs.ClampedLitArms(plan.Frame.Plane.FromPlane) is { } clamped) Console.WriteLine($"  frame {plan.Cell.Describe()}:{clamped}");
                    Console.WriteLine($"  frame {plan.Cell.Describe()}: {plan.Core.Count} leaves in {loop.Blocks.Count} blocks, {loop.Sections.Count(e => e.Value.Count > 0)} with roads, "
                        + $"{junctions:N0} junctions, {loop.Frame.Signals} signals, {fs.Elapsed.TotalSeconds:F1} s, "
                        + $"working set {Process.GetCurrentProcess().WorkingSet64 / 1e9:F1} GB; {sw.Elapsed.TotalSeconds:F0} s");
                });
        }
        TileRewriter.RunSideBySide(driver.Frames.Where(p => !done.ContainsKey(p.Cell)).Select(WorkOf).ToList(), options, blocksParallel, new BlockRoom().Has);
        foreach (var plan in driver.Frames)
        {
            writer.WriteFrame(plan, done[plan.Cell]);
            heights.Reload(plan.Cell);
        }
        resume.Clear();

        var manifestPath = Path.Combine(region, CubeManifest.FileName);
        var sources = File.Exists(manifestPath) ? CubeManifest.FromJson(File.ReadAllText(manifestPath)).Sources : new List<string>();
        const string source = "road network (RoadGen's network stage on work frames, #1507)";
        if (!sources.Contains(source)) sources.Add(source);
        LeafWriter.WriteManifest(region, driver.LeafLevel, driver.FrameLevel, sources);
        Console.WriteLine($"cube network: {totals.Tiles:N0} leaves with roads, {totals.Segments:N0} segments, {totals.Junctions:N0} junction records, "
            + $"{totals.Signals:N0} signals, {totals.Approaches:N0} approaches, {totals.Paint:N0} paint; {sw.Elapsed.TotalSeconds:F0} s, "
            + $"peak {Process.GetCurrentProcess().PeakWorkingSet64 / 1e9:F1} GB");
        // #3178: tools/build-london.sh reads this line, and fails on 0 totems when the region has its timetable
        Console.WriteLine($"cube network: bus stops {totals.BusStops:N0} totems, {totals.StopFurniture:N0} benches, shelters and bins");
        if (!File.Exists(options.TransitLines))
            Console.WriteLine($"    WARNING: bus stops (#3178): no {TransitLineFile.FileName} in {region}, so no timetabled stop gets its totem; "
                + "a region with a timetable runs its GTFS stage (--cube-gtfs) before this one");
        Console.Write(controls.Format());
        if (cutPlaces + sharedStretches > 0)
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"      crossroads on a shared vertex (#2835): {cutPlaces:N0} cut (blocks and halos count a place more than once), "
                + $"{sharedStretches:N0} vertices on stretches two links share left uncut, shortest piece {shortestPiece:F1} m"));
        if (cycles[0] + cycles[1] > 0)
            Console.WriteLine($"      cycles (#2246): {cycles[0]:N0} junctions permissive only, {cycles[1]:N0} with protected turns ({cycles[2]:N0} dual-left arrows, "
                + $"{cycles[3]:N0} advance arrows, {cycles[4]:N0} right arrows), {cycles[5]:N0} BRT junctions with {cycles[6]:N0} protected-only left heads");
        if (cycles[7] + cycles[8] > 0)
            Console.WriteLine($"      STOP HERE ON RED (#2438): {cycles[7]:N0} signs at signalled stop lines, {cycles[8]:N0} lines with no clear spot on the right");
        if (look.Streets > 0) Console.WriteLine("    " + look);
        if (lane.Moved + lane.Dropped + lane.KeptAt.Count > 0) Console.WriteLine("    " + lane);
        Console.WriteLine("    " + seams.Format());
        Console.WriteLine($"    junction mouths (#2930): {cycles[13]:N0} written cores with a mouth held at the most; {cycles[10]:N0} mouths held at their mapped crossing "
            + $"({cycles[11]:N0} at a kerb line nearer than the crossing, {TileRewriter.HoldsReleased:N0} let go where the core failed held, {cycles[12]:N0} junctions with a held mouth not written, "
            + $"{TileRewriter.ClaimsMoved:N0} crosswalks not where the mouth was held)");
        // (#2991: counted at the end, so that a build with many junctions fallen back does not look healthy; blocks and halos count a junction more than once)
        if (TileRewriter.PlannerFailuresAll is { Threw: > 0 } failed)
            Console.WriteLine($"    WARNING: junction planner (#1427, #2991): {failed.Threw:N0} plans threw and fell back, {failed.NotBuilt:N0} of them in a transition, an exterior or a transition's paint (not written: capped without transitions or laid apart); see the [WARN] lines");
        if (TileRewriter.StillNotWrittenAll is { Count: > 0 } still)
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"    WARNING: junction planner (#2991): still not written: {still.Count:N0}, at {string.Join("; ", still.At.Select(p => $"{p.X:F0},{p.Y:F0}"))}{(still.Count > still.At.Count ? "; ..." : "")} (the roads stage's cap and plain paint there)"));
        Console.WriteLine($"    cores failing their checks, written (#3019): {TileRewriter.FailingWritten:N0}; outline crossing itself {TileRewriter.FailingNotSimple:N0}, else kerbs not tangent and connectors outside {TileRewriter.FailingTangentAndOutside:N0}, kerbs not tangent only {TileRewriter.FailingTangentOnly:N0}, connectors outside only {TileRewriter.FailingOutsideOnly:N0} (#3241)");
        if (TileRewriter.GoresWritten > 0)
            Console.WriteLine($"    gores in written cores (#3201): {TileRewriter.GoresWritten:N0}, of them between a loop's two legs (no mouth pushed out): {TileRewriter.LoopGoresWritten:N0} ([loop-gore] lines: where); beside a service lane or drive aisle (#3241, no mouth pushed out): {TileRewriter.LaneGoresWritten:N0}; between a divided road's two carriageways (#3241, none pushed out): {TileRewriter.TwinGoresWritten:N0}");
        if (TileRewriter.MergesTooLarge + TileRewriter.FallbacksLarge + TileRewriter.MergesWrittenTooLarge > 0)
            Console.WriteLine($"    slabs held off (#3019): {TileRewriter.MergesTooLarge:N0} merged cores refused for paving far more than their members ([merge-refused] lines: where); {TileRewriter.MergesWrittenTooLarge:N0} failing merged cores whose plain core would pave as much, taken apart (#3197, [fallback-large] ... taken apart); {TileRewriter.FallbacksLarge:N0} failing cores' plain cores paving as much, written ([fallback-large])");
        if (TileRewriter.HeldSeamsShort > 0)
            Console.WriteLine($"    WARNING: layout write (#2944): {TileRewriter.HeldSeamsShort:N0} held transitions end more than 2 m before their link's end; see the [WARN] lines");
        if (TileRewriter.TransitionsWrittenShort > 0)
            Console.WriteLine($"    WARNING: layout write (#2998): {TileRewriter.TransitionsWrittenShort:N0} transitions written over less street than planned; see the [WARN] lines");
        if (TileRewriter.MouthsMeeting > 0)
            Console.WriteLine($"    Joined transitions with no street left between their mouths (#3017, one junction): {TileRewriter.MouthsMeeting:N0}");
        if (UnitSport.Tools.RoadGen.Layout.TransitionPlanner.HoldsDropped > 0)
            Console.WriteLine($"    transition planner (#2944): {UnitSport.Tools.RoadGen.Layout.TransitionPlanner.HoldsDropped:N0} held ends planned as without the hold, their street too short past the seam for the far end");
        if (!UnitSport.Tools.RoadGen.Layout.TransitionPlanner.ShortMedianStreets.IsEmpty)
        {
            var sm = UnitSport.Tools.RoadGen.Layout.TransitionPlanner.ShortMedianStreets;
            Console.WriteLine($"    transition planner (#2998): {sm.Count:N0} held streets of 1.5-12 m with the far median still easing at the near mouth, {sm.Values.Count(v => !v.TakenOff):N0} of them kept on there (a far pocket out of it, under 6 m)");
            foreach (var (link, v) in sm.OrderBy(kv => kv.Value.Street))
                Console.WriteLine(FormattableString.Invariant($"      short median street: link {link} {v.Street:F2} m, median {v.Across:F2} m {(v.TakenOff ? "taken off" : "kept")}, mouth at {v.At.X:F1},{v.At.Y:F1}"));
        }
        if (UnitSport.Tools.RoadGen.Layout.TransitionPlanner.LanesKept > 0)
            Console.WriteLine($"    transition planner (#2998): {UnitSport.Tools.RoadGen.Layout.TransitionPlanner.LanesKept:N0} held joins kept steeper, a less steep one losing a lane or a pocket's storage");
        if (UnitSport.Tools.RoadGen.Layout.TransitionPlanner.UnbuildableJoined > 0)
            Console.WriteLine($"    WARNING: transition planner (#2991): {UnitSport.Tools.RoadGen.Layout.TransitionPlanner.UnbuildableJoined:N0} joined transitions could not be built and were planned another way; see the [WARN] lines");
        // (#3298) mouths past their arm's link, on the street beyond, or shared across a short street: how many, by how much
        foreach (var line in UnitSport.Tools.RoadGen.Rewrite.TileRewriter.MouthHeightReport(
                     tsv: Environment.GetEnvironmentVariable("UNITSPORT_MOUTHS_TSV")))
            Console.WriteLine(line);
        {
            // (#2998) every transition begins on its mouth: the core's paths are laid on it
            var j = UnitSport.Tools.RoadGen.Layout.TransitionPlanner.Joins;
            Console.WriteLine(FormattableString.Invariant(
                $"    Transitions joined across a short street: {j.Joined:N0}, planned apart {j.Apart:N0}; ends off their mouth: {j.OffJoined} joined, {j.OffApart} apart, {j.OffOwn} own; joined steeper than 1:{UnitSport.Tools.RoadGen.Layout.TransitionPlanner.EasePerMetre:F0} {j.Steep}, steepest {j.Steepest:F3} m/m (streets of a metre or more); joined across under a metre {j.UnderMetre} (#3017)"));
        }
        Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"    bikes (#120, #2439): lane sides {bikes[0]:F1} km, path sides {bikes[1]:F1} km; candidate lines left to OSM's tags {bikes[2]:F1} km; "
            + $"explicit cross sections (#2113, merged dual carriageways) {bikes[3]:N0} pieces, {bikes[4]:F1} km, raised medians {bikes[5]:N0} ({bikes[6]:F1} km), {bikes[11]:N0} narrowed to the neighbour's at a seam ({bikes[12]:N0} over less than a taper, #2930); {cycles[9]:N0} single left lanes' guides painted toward an exit's median"));
        if (bikes[7] > 0)
            Console.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"    two-way left-turn lanes (#2516): {bikes[7]:N0} pieces, {bikes[8]:F2} km, {bikes[9]:N0} under {TileRewriter.TurnLaneArrowMinLength:F0} m with no arrow pair, {bikes[10]:N0} arrow pairs"));
        if (!TileRewriter.UnmarkedLeftTurns.IsEmpty)
            Console.WriteLine($"    unmarked lanes (#2183): {TileRewriter.UnmarkedLeftTurns.Count:N0} approaches where OSM's unmarked lanes leave a marked lane's turn to it");
        if (!TileRewriter.UnmarkedLostTurns.IsEmpty)
        {
            Console.WriteLine($"    unmarked lanes (#2821): {TileRewriter.UnmarkedLostTurns.Count:N0} approaches with a turn no lane makes (its outer lane marked for something else)");
            foreach (var k in TileRewriter.UnmarkedLostTurns.Keys.Order(StringComparer.Ordinal).Take(20)) Console.WriteLine($"      {k}");
        }
        return 0;
    }

    private static bool InBox(CubeKey k, (double MinE, double MinN, double MaxE, double MaxN) b)
    {
        var c = k.Centre;
        var (e, n) = SwissGeodesy.ToLv95(c.LatDeg, c.LonDeg);
        return e >= b.MinE && e <= b.MaxE && n >= b.MinN && n <= b.MaxN;
    }
}

/// <summary>
/// One work frame's tile loop for the network stage (#1507): its core leaves in blocks of
/// <c>block</c> × <c>block</c> leaves (by their index on their face), the frame's inputs on its plane, and the finished
/// tiles turned into their leaves' anchor frames as <see cref="LeafKind.Roads"/> sections (<see cref="Sections"/>).
/// </summary>
public sealed class FrameTileLoop : ITileLoop
{
    /// <summary>What a run wrote, summed over frames.</summary>
    public sealed class Counts
    {
        public long Tiles, Segments, Junctions, Signals, Approaches, Paint;
        /// <summary>The timetabled stops' totems and their benches, shelters and bins written (#3178).</summary>
        public long BusStops, StopFurniture;
    }

    private readonly FrameUnits _units;
    private readonly Counts _totals;

    public FramePlan Plan { get; }
    public IReadOnlyList<HashSet<TileId>> Blocks { get; }
    public HashSet<TileId> Wanted { get; }
    public TileRewriter.Inputs Inputs { get; }

    /// <summary>The core leaves' sections, every one listed (empty: no roads), for <see cref="LeafWriter.WriteFrame"/>.</summary>
    public Dictionary<CubeKey, List<LeafSection>> Sections { get; } = new();

    /// <summary>This frame's counts.</summary>
    public Counts Frame { get; } = new();

    /// <summary>
    /// How far from the frame's leaves (m) a point of the region's files is still put at its ground's height (#2905). A block reads
    /// about 1.2 km past its leaves, and along a line to its end; sampling the ground under every point of the region loaded every
    /// leaf of the region into each frame (1015 MB for one of Geneva's, 465 MB with this). A point further out keeps its place at
    /// sea level, metres off, where nothing looks.
    /// </summary>
    public const double NearM = 15_000;

    /// <summary>A frame's core leaves in blocks of <paramref name="block"/> × <paramref name="block"/>, in <see cref="Blocks"/>' order.</summary>
    public static List<List<CubeKey>> BlocksOf(FramePlan plan, int block) => plan.Core
        .GroupBy(k => (k.Face, k.X / block, k.Y / block))
        .OrderBy(g => g.Key.Face).ThenBy(g => g.Key.Item3).ThenBy(g => g.Key.Item2)
        .Select(g => g.ToList()).ToList();

    public FrameTileLoop(FramePlan plan, int leafLevel, RegionHeights heights, RegionHeights raw, string? lv95Chunks,
        RegionData data, GantryContext? gantries, TileRewriter.Options options, int block, Counts totals, bool lv95Ground = false,
        int buildingLeaves = FrameBuildings.Cached)
    {
        Plan = plan;
        _totals = totals;
        _units = new FrameUnits(plan.Frame, plan.Transform, leafLevel, heights.ProfileOf);
        var units = _units;
        var frame = plan.Frame;
        IGround ground = lv95Ground ? new Lv95OnPlane(frame, lv95Chunks!) : new FrameGround(frame, heights.Read, leafLevel);

        foreach (var leaf in plan.Core) Sections[leaf] = new List<LeafSection>();
        Wanted = plan.Core.Select(units.Tile).ToHashSet();
        Blocks = BlocksOf(plan, block).Select(leaves => leaves.Select(units.Tile).ToHashSet()).ToList();

        // an LV95 point onto the plane at its ground's height (the region's LV95 files took latitudes and longitudes on
        // the built ground, GeoInput); a bearing by a 10 m step along it; a plane point back to LV95 (the canton lattice)
        double west = Wanted.Min(units.West) - NearM, east = Wanted.Max(units.West) + FrameUnits.Box + NearM;
        double south = Wanted.Min(units.South) - NearM, north = Wanted.Max(units.North) + NearM;
        (double X, double Y) FromLv95(double e, double n)
        {
            var (x0, y0, _) = frame.FromSource(Lv95Source.Instance, e, n, 0);
            if (x0 < west || x0 > east || y0 < south || y0 > north) return (x0, y0);
            double h = ground.Sample(x0, y0) ?? 0;
            var (x, y, _) = frame.FromSource(Lv95Source.Instance, e, n, h);
            return (x, y);
        }
        double Bearing(double e, double n, double deg)
        {
            double r = deg * Math.PI / 180;
            var (x0, y0) = FromLv95(e, n);
            var (x1, y1) = FromLv95(e + 10 * Math.Sin(r), n + 10 * Math.Cos(r));
            return (Math.Atan2(x1 - x0, y1 - y0) * 180 / Math.PI + 360) % 360;
        }
        (double E, double N) ToLv95(double x, double y)
        {
            var (lat, lon) = frame.Plane.FromPlane(x, y);
            return SwissGeodesy.ToLv95(lat, lon);
        }

        var buildings = new FrameBuildings(heights, frame, units, buildingLeaves);
        // (#2217) a region's OSM files on its own plane come through latitude and longitude, exactly
        (double X, double Y) FromLatLon(double lat, double lon) => frame.Plane.ToPlane(lat, lon);
        Inputs = data.On(units, FromLv95, Bearing, ToLv95,
            roads: id => RawRoads(raw, units, id),
            ground: _ => ground,
            buildings: buildings.For,
            parking: id => RawLots(raw, units, id),
            gantries: gantries, fromLatLon: FromLatLon);
    }

    /// <summary>A leaf's raw roads and keys from the temporary <c>.cubl</c>, in the stage's tile-local frame (a fresh copy).</summary>
    private static (RoadTile? Tile, RawRoads.Key?[]? Keys) RawRoads(RegionHeights raw, FrameUnits units, TileId id)
    {
        var leaf = units.Leaf(id);
        if (raw.ReadKind(leaf, LeafKind.Roads) is not { } sec) return (null, null);
        var d = LeafRoads.Decode(sec);
        var tile = new RoadTile
        {
            Id = id, Segments = d.Segments, Junctions = d.Junctions, Version = d.Version, Flags = d.Flags,
            Paint = d.Paint, PointProps = d.PointProps, LinearProps = d.LinearProps, AreaProps = d.AreaProps,
            Signals = d.Signals, Approaches = d.Approaches, Transitions = d.Transitions, Parking = d.Parking,
            JunctionPaths = d.JunctionPaths, CatenarySupports = d.CatenarySupports, CatenaryWires = d.CatenaryWires, Switches = d.Switches,
            Stations = d.Stations, Platforms = d.Platforms, RailSignals = d.RailSignals, MotorwaySigns = d.MotorwaySigns, Names = d.Names,
        };
        LeafRecords.FromLeaf(tile, units, id);
        RawRoads.Key?[]? keys = raw.ReadKind(leaf, LeafKind.RoadKeys) is { } ks
            ? LeafRoadKeys.Decode(ks).Select(k => k is { } a ? new RawRoads.Key(a.Uuid, a.Part, a.FromM) : (RawRoads.Key?)null).ToArray()
            : null;
        return (tile, keys);
    }

    /// <summary>A leaf's car park rings on the plane.</summary>
    private static List<RawParking.Lot> RawLots(RegionHeights raw, FrameUnits units, TileId id)
    {
        var leaf = units.Leaf(id);
        if (raw.ReadKind(leaf, LeafKind.Parking) is not { } sec) return [];
        var t = units.TransformOf(id);
        var lots = new List<RawParking.Lot>();
        foreach (var lot in LeafParking.Decode(sec))
        {
            var ring = new double[lot.Count * 2];
            for (int i = 0; i < lot.Count; i++)
            {
                var (x, y, _) = t.LocalToPlane(lot.Points[i * 3], lot.Points[i * 3 + 1], lot.Points[i * 3 + 2]);
                (ring[i * 2], ring[i * 2 + 1]) = (x, y);
            }
            lots.Add(new RawParking.Lot(lot.Cover, lot.Source, ring));
        }
        return lots;
    }

    public void Write(RoadTile tile, byte[] bytes)
    {
        foreach (var c in (ReadOnlySpan<Counts>)[Frame, _totals])
        lock (c)
        {
            c.Tiles++;
            c.Segments += tile.Segments.Count;
            c.Junctions += tile.Junctions.Count;
            c.Signals += tile.Signals.Count;
            c.Approaches += tile.Approaches.Count;
            c.Paint += tile.Paint.Count;
            foreach (var p in tile.PointProps)
                if (p.Type == PointPropType.BusStop) c.BusStops++;
                else if (p.Type == PointPropType.StopFurniture) c.StopFurniture++;
        }
        LeafRecords.ToLeaf(tile, _units);
        List<LeafSection> section = [LeafRoads.Encode(tile)];
        lock (Sections) Sections[_units.Leaf(tile.Id)] = section;
    }

    public void Finish() { }
}

/// <summary>
/// The region's buildings as the network stage reads them on a work frame (#1507; from the leaves since #1711, D1): each
/// leaf's <see cref="LeafKind.Buildings"/> section (the buildings stage's, in the leaf's anchor frame) moved onto the frame's
/// plane rigorously (through ECEF, <see cref="WorkFrame.FromEcef"/>), each leaf once (a set number kept, the
/// longest unused going first: a block reads a few km round itself). Safe to call from several threads. A leaf owns a building whole by its centre, as an LV95 tile did, so a tile's square
/// (<see cref="FrameUnits.Box"/>, 1 km round a ~610 m leaf) is reached by the buildings of the leaves within
/// <see cref="Rings"/> of its own; a tile's buildings are every one whose plane box reaches the square, in that square's
/// tile-local frame (the walls the street planner stops at, the footprints poles keep off), heights above sea level as the
/// stage reads them. Plane positions are kept as floats: a millimetre at 15 km from the frame's centre, against the walls'
/// 0.5 m raster.
/// </summary>
public sealed class FrameBuildings(RegionHeights region, WorkFrame frame, FrameUnits units, int cached = FrameBuildings.Cached)
{
    /// <summary>Leaves kept for each block that runs at once.</summary>
    public const int Cached = 200;

    /// <summary>Rings of leaves read round a tile's own: its square reaches ~200 m past the leaf, a building a few hundred more.</summary>
    public const int Rings = 2;

    /// <summary>A building on the plane: x, height above sea level, y per vertex, and its plane box.</summary>
    private sealed record Moved(Building Source, float[] Plane, double MinX, double MinY, double MaxX, double MaxY);

    private sealed class Kept(Lazy<List<Moved>> leaf) { public readonly Lazy<List<Moved>> Leaf = leaf; public long Used; }

    private readonly Dictionary<CubeKey, Kept> _leaves = new();
    private long _asked;

    public BuildingTile? For(TileId id)
    {
        double west = units.West(id), north = units.North(id), east = west + FrameUnits.Box, south = north - FrameUnits.Box;
        var own = units.Leaf(id);
        var list = new List<Building>();
        for (int dy = -Rings; dy <= Rings; dy++)
            for (int dx = -Rings; dx <= Rings; dx++)
            {
                if ((dx == 0 && dy == 0 ? own : own.Neighbour(dx, dy)) is not { } leaf) continue;
                foreach (var m in Leaf(leaf))
                {
                    if (m.MaxX < west || m.MinX > east || m.MaxY < south || m.MinY > north) continue;
                    var tris = new float[m.Plane.Length];
                    for (int k = 0; k + 2 < tris.Length; k += 3)
                        (tris[k], tris[k + 1], tris[k + 2]) = ((float)(m.Plane[k] - west), m.Plane[k + 1], (float)(north - m.Plane[k + 2]));
                    var b = m.Source;
                    list.Add(new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = b.MinY, MaxY = b.MaxY, Triangles = tris });
                }
            }
        return list.Count == 0 ? null : new BuildingTile { Id = id, Buildings = list };
    }

    private List<Moved> Leaf(CubeKey key)
    {
        Kept? kept;
        lock (_leaves)
        {
            if (!_leaves.TryGetValue(key, out kept))
            {
                if (_leaves.Count >= cached)
                    foreach (var old in _leaves.OrderBy(e => e.Value.Used).Take(Math.Max(1, cached / 4)).Select(e => e.Key).ToList()) _leaves.Remove(old);
                _leaves[key] = kept = new Kept(new Lazy<List<Moved>>(() => Load(key)));
            }
            kept.Used = ++_asked;
        }
        return kept.Leaf.Value;   // made outside the lock: two blocks load two leaves at once
    }

    private List<Moved> Load(CubeKey key)
    {
        var list = new List<Moved>();
        if (!region.Has(key) || region.ReadKind(key, LeafKind.Buildings) is not { } sec) return list;
        var anchor = key.Anchor;
        foreach (var b in LeafBuildings.Decode(sec).Buildings)
        {
            var t = b.Triangles;
            var plane = new float[t.Length];
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            double minH = double.MaxValue, maxH = double.MinValue;
            for (int k = 0; k + 2 < t.Length; k += 3)
            {
                var (x, y, h) = frame.FromEcef(anchor.ToEcef(t[k], t[k + 1], t[k + 2]));
                (plane[k], plane[k + 1], plane[k + 2]) = ((float)x, (float)h, (float)y);
                (minX, minY, maxX, maxY) = (Math.Min(minX, x), Math.Min(minY, y), Math.Max(maxX, x), Math.Max(maxY, y));
                (minH, maxH) = (Math.Min(minH, h), Math.Max(maxH, h));
            }
            // the leaf's MinY/MaxY are its anchor frame's; the stage's, as an LV95 tile held them, above sea level
            var source = new Building { Kind = b.Kind, Egid = b.Egid, YearBuilt = b.YearBuilt, Floors = b.Floors, MinY = (float)minH, MaxY = (float)maxH, Triangles = [] };
            list.Add(new Moved(source, plane, minX, minY, maxX, maxY));
        }
        return list;
    }
}

/// <summary>
/// Whether another block of the network stage may start (#2905): each one counts <see cref="BlockBytes"/>, those begun less than
/// <see cref="GrowS"/> seconds ago too (they have not taken theirs yet), and <see cref="KeptBytes"/> stay free for the rest of the
/// machine. What is free is the garbage collector's own reading at its last collection, of the container or the heap limit where
/// there is one; the blocks that run collect all the time, so it is seconds old.
/// </summary>
public sealed class BlockRoom
{
    public const long BlockBytes = 2L << 30, KeptBytes = 3L << 30;
    private const double GrowS = 45;
    private readonly Queue<long> _begun = new();

    /// <summary>Asked under the queue's lock before a block starts beside <paramref name="running"/> others; a yes counts as its start, and none running is always a yes.</summary>
    public bool Has(int running)
    {
        while (_begun.Count > 0 && Stopwatch.GetElapsedTime(_begun.Peek()).TotalSeconds > GrowS) _begun.Dequeue();
        if (running > 0 && Free() - _begun.Count * BlockBytes < BlockBytes + KeptBytes) return false;
        _begun.Enqueue(Stopwatch.GetTimestamp());
        return true;
    }

    private static long Free()
    {
        var gc = GC.GetGCMemoryInfo();
        bool limited = GC.GetConfigurationVariables().TryGetValue("GCHeapHardLimit", out var limit) && Convert.ToInt64(limit, CultureInfo.InvariantCulture) > 0;
        return limited ? Convert.ToInt64(limit, CultureInfo.InvariantCulture) - gc.HeapSizeBytes : gc.TotalAvailableMemoryBytes - gc.MemoryLoadBytes;
    }
}

/// <summary>
/// A diagnostic ground (#1507, <c>--lv95-ground</c>): the LV95 build's <c>.terr</c> at a plane point taken to LV95 (its
/// latitude and longitude), so a frame run's differences from the LV95 build can be split into the ground's share
/// (the leaf mesh against the 1 m grid) and the rest. Heights above sea level in both.
/// </summary>
public sealed class Lv95OnPlane(WorkFrame frame, string lv95Chunks) : IGround
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<TileId, ChunkGrid?> _grids = new();

    public double? Sample(double x, double y)
    {
        var (lat, lon) = frame.Plane.FromPlane(x, y);
        var (e, n) = SwissGeodesy.ToLv95(lat, lon);
        var id = TileId.FromLv95(e, n);
        var grid = _grids.GetOrAdd(id, k => TileRewriter.LoadGrid(lv95Chunks, k));
        return grid?.SampleHeight(e, n);
    }
}
