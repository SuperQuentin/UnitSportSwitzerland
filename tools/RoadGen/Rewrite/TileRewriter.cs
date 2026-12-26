namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using System.IO.Compression;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Rewrites already-built <c>.road</c> tiles in place: trims carriageways back from their
/// junctions, adds the junction polygons that fill the gap, and optionally smooths the
/// centrelines.
///
/// <para>
/// Deliberately a post-process rather than a change to <c>RoadExtractor</c>. That extractor
/// carries a lot of measured, hard-won behaviour — approach ramping onto bridge decks, tunnel
/// carve masks, per-class gradient limits, structure-end detection — and re-deriving
/// centrelines inside it would put all of that at risk for a defect that lives entirely in the
/// plan view. Running afterwards also means a change can be tried against a built region in
/// seconds instead of a fourteen-minute rebuild.
/// </para>
/// </summary>
public static partial class TileRewriter
{
    /// <param name="BlockSize">Tiles per side processed together.</param>
    /// <param name="Halo">
    /// Extra ring of tiles loaded for context but not written. Roads are clipped at tile
    /// boundaries, so a junction sitting on one is split across two files; without the halo
    /// each side sees a dead end and no junction is built at all.
    /// </param>
    public sealed record Options(
        int BlockSize = 6,
        int Halo = 1,
        bool Smooth = true,
        double SimplifyTolerance = 0.6,
        double ChordTolerance = 0.05,
        double DividedScale = 1.0,
        bool DryRun = false,
        bool Force = false,
        /// <summary>Run the overlap analysis and the before-comparison. Slow; off for production runs.</summary>
        bool Measure = false,
        /// <summary>Audit output heights against the real terrain. Needs the .terr files.</summary>
        bool AuditHeights = true,
        /// <summary>
        /// Largest height change smoothing may introduce at any one vertex, in metres. Past
        /// this the vertex is put back on the original line. See <see cref="ApplyCliffGuard"/>.
        /// </summary>
        double MaxHeightShift = 1.0,
        /// <summary>
        /// Where the raw extractor output lives (<see cref="RawRoads"/>); null =
        /// <c>&lt;chunks&gt;_temp/roads_raw</c>. The stage always reads from here, so a rerun
        /// rebuilds from the same input and writes the same bytes.
        /// </summary>
        string? RawDir = null,
        /// <summary><c>osm_overlay.tsv</c>; null or missing = no OSM attributes.</summary>
        string? OsmOverlay = null,
        /// <summary><c>tram_stops.tsv</c> (#1057, the preprocessor's <c>--tram-stops</c>); null or missing = no tram stops.</summary>
        string? TramStops = null,
        /// <summary><c>transit_lines.json</c> (#2064, the preprocessor's <c>--transit</c>); null or missing = no bus stops.</summary>
        string? TransitLines = null,
        /// <summary>Leave rewritten tiles that have no raw input alone instead of refusing.</summary>
        bool SkipRewritten = false,
        /// <summary>
        /// Run the junction planner (#818; the default, <c>--junctions old</c> turns it off): its plans are kept in
        /// <see cref="NetworkStats.Layouts"/> and reported.
        /// </summary>
        bool NewJunctions = true,
        /// <summary>Keep every block's junction plans for the summary lines (#1425); false = nationwide, where they would never fit in memory.</summary>
        bool KeepPlans = true,
        /// <summary>
        /// Write the planner's junctions into the tiles (#818, the default; <c>--junctions new</c> plans only): cores, trims,
        /// transitions, exteriors and paths where its checks pass; the old layout builds the rest (and nothing of its own there).
        /// </summary>
        bool WriteJunctions = true,
        /// <summary>The canton of each tile; null = <c>switzerland.bin</c>'s (<see cref="Cantons.Find"/>). A test world's own zones (#1038).</summary>
        Cantons? Cantons = null,
        /// <summary>
        /// The rules profile each tile's roads are built under where the units do not say: the one way to set a build's rules (#2223, #2265:
        /// a design's own <c>rules</c>, <c>--test-region DIR --rules ontario</c>); null = the units' (<see cref="IUnits.Rules"/>: a leaf's
        /// stamped profile on the cube stages, Switzerland on LV95).
        /// </summary>
        Func<TileId, RulesProfileId>? Rules = null,
        /// <summary>Called on each tile as it is about to be written (#1038: a test world's border marks); null = none.</summary>
        Action<RoadTile>? Decorate = null,
        /// <summary>
        /// Gantries of lane signs (#1110): <c>sitg_signs.tsv</c> (the preprocessor's <c>--sitg-signs</c>; null or missing: the rule
        /// everywhere), the region's <c>places.json</c> (the signs' destinations) and where to write every lit approach's facts
        /// (<c>gantry_facts.tsv</c>, for <c>--gantry-benchmark</c>); <see cref="Gantries"/> false: none at all.
        /// </summary>
        string? SitgSigns = null, string? Places = null, string? GantryFacts = null, bool Gantries = true,
        /// <summary>
        /// The most tiles a block reads past its halo to follow its lines to their ends (#1660, <see cref="Close"/>); 0 = none (a
        /// source that makes tiles on demand, the game's generated leaves: a line leaving the halo is then cut where it leaves it).
        /// </summary>
        int CloseTiles = 64,
        /// <summary>
        /// Kerbside parking (#2258, <see cref="KerbParkingPlanner"/>): parking strips on the urban streets with room for them, cut
        /// into bays in <c>PARK</c>. False: none (the streets as before).
        /// </summary>
        bool KerbParking = true,
        /// <summary>Bike corrals in some kerbside bays near shops, schools, stops and stations (#2374). False: every bay a car's.</summary>
        bool BikeCorrals = true,
        /// <summary><c>motorway_signs.tsv</c> (#2196, the preprocessor's <c>--motorway-signs</c> or <c>--osm-overlay</c>); null or missing = no motorway signs.</summary>
        string? MotorwaySigns = null);

    public sealed record Stats(
        int TilesRead, int TilesWritten, int Junctions, int SegmentsWritten, int SegmentsDropped,
        double OverlapBefore, double OverlapAfter, double CarriagewayArea,
        HeightAudit Heights, int VerticesReverted, NetworkStats Network);

    /// <summary>Region numbers for the v3 attributes (#115): counts are segments, km are 2D.</summary>
    public sealed class NetworkStats
    {
        public int Roads, OneWay, Divided, DividedResolved, Urban, Osm, Roundabout, OsmTiles;
        public double RoadKm, OneWayKm, UrbanKm, OsmKm;
        public long Bytes, DeflatedBytes;
        /// <summary>Per part of the file ("v2" = header, segments, junctions; then each v3 section tag): raw bytes, and deflated alone.</summary>
        public readonly SortedDictionary<string, (long Raw, long Deflated)> Parts = new(StringComparer.Ordinal);
        /// <summary>Paint stored as a segment reference / as geometry, and primitives the decoder rebuilt differently (must be 0).</summary>
        public int PaintRefs, PaintGeometry, PaintMismatch;
        /// <summary>Overlap area per class pair (<c>--measure</c>), e.g. "motorway+motorway".</summary>
        public SortedDictionary<string, double> OverlapPairs = new(StringComparer.Ordinal);
        public readonly CrossSectionPlanner.Stats Carriageways = new();
        /// <summary>The junction planner's plans (#818, <see cref="Options.NewJunctions"/>), block after block.</summary>
        public readonly List<Layout.JunctionPlan> Layouts = new();
        /// <summary>What the planner wrote (#818 phase 3, <see cref="Options.WriteJunctions"/>).</summary>
        public readonly LayoutWriteStats LayoutWrite = new();
        /// <summary>Kerbside parking (#2258): streets given strips, bays cut.</summary>
        public readonly KerbStats Kerb = new();
        public readonly ExplicitStats Explicit = new();   // #2113
        public readonly MergeStats Merge = new();
        public readonly RoundaboutShaper.Stats Roundabouts = new();
        public readonly TurnLaneStats TurnLanes = new();
        public readonly SignalStats Signals = new();
        public readonly LaneStats Lanes = new();
        /// <summary>Terrain under each shifted carriageway vertex vs under the TLM line it came from.</summary>
        public HeightAudit Shifted = HeightAudit.Empty;
        public int MaxBytes;
        public string MaxBytesTile = "";
        public readonly PaintEmitter.Tally Paint = new();
        public readonly RailRoadOverlap.Tally Rail = new();
        /// <summary>Overhead lines over electrified rail (#1052).</summary>
        public readonly CatenaryPlanner.Stats Catenary = new();
        /// <summary>Separate tracks (#2063).</summary>
        public readonly RailTracks.Stats Tracks = new();
        /// <summary>Switches, crossings and buffer stops (#2063 phase 4).</summary>
        public readonly RailSwitches.Stats Switches = new();
        /// <summary>Stations and platforms (#2063 phase 5).</summary>
        public readonly RailPlatforms.Stats Platforms = new();
        /// <summary>Rail signals (#2063 phase 6).</summary>
        public readonly RailSignals.Stats RailSignals = new();
        public readonly MotorwaySignStats MotorwaySigns = new();   // #2196
        /// <summary>Ontario's street furniture, posted limits, ONE WAY signs and name blades (#2242).</summary>
        public readonly StreetLookStats StreetLook = new();
        public readonly PriorityPlanner.Stats Priority = new();
        public readonly BikePlanner.Stats Bikes = new();
        /// <summary>Whole lines (#1660): raw pieces joined across cuts, tiles read past the halo to close a line, lines cut when written.</summary>
        public readonly TileCut.Stats Cut = new();
        public int PiecesJoined, LinesClosed, TilesClosed, LinesLeftOpen;

        private string FormatParts(int tiles) => "    parts     " + string.Join(", ", Parts.Select(kv =>
            string.Create(CultureInfo.InvariantCulture,
                $"{kv.Key} {kv.Value.Raw / 1024.0 / Math.Max(1, tiles):F2}/{kv.Value.Deflated / 1024.0 / Math.Max(1, tiles):F2}")))
            + " KB/tile raw/deflated alone\n"
            + $"    paint encoding: {PaintRefs:N0} lines along a segment, {PaintGeometry:N0} as geometry, {PaintMismatch} decoded differently";

        public string Format(int tiles)
        {
            var c = CultureInfo.InvariantCulture;
            string Pct(int n, int of) => of == 0 ? "-" : (100.0 * n / of).ToString("F1", c) + "%";
            return string.Create(c, $"""
                  network (v3): {Roads:N0} road segments, {RoadKm:F1} km
                    one-way   {OneWay:N0} ({OneWayKm:F1} km)   divided with a direction {DividedResolved:N0}/{Divided:N0} ({Pct(DividedResolved, Divided)})
                    urban     {Urban:N0} ({UrbanKm:F1} km)   roundabout {Roundabout:N0}
                    OSM       {Osm:N0} ({OsmKm:F1} km) on {OsmTiles} tiles flagged OSM
                    bytes     {Bytes / 1024.0:F0} KB, {(double)Bytes / Math.Max(1, tiles) / 1024:F1} KB/tile, max {MaxBytes / 1024.0:F1} KB ({MaxBytesTile}), deflated on the wire {(double)DeflatedBytes / Math.Max(1, tiles) / 1024:F1} KB/tile
                """) + "\n" + FormatParts(tiles) + "\n" + Paint.Format(tiles) + "\n" + Carriageways.Format() + "\n" + Roundabouts.Format() + "\n" + Rail.Format() + "\n" + Tracks.Format() + "\n" + Switches.Format() + "\n" + Platforms.Format() + "\n" + RailSignals.Format() + "\n" + MotorwaySigns.Format() + (StreetLook.Streets > 0 ? "\n    " + StreetLook : "") + "\n" + Catenary.Format() + "\n" + Priority.Format() + "\n" + TurnLanes.Format() + "\n" + Signals.Format() + Lanes.Format() + "\n" + Bikes.Format() + "\n" + Network.BusLanePlanner.Report() + "\n" + string.Create(CultureInfo.InvariantCulture,
                    $"    whole lines (#1660): {PiecesJoined:N0} raw pieces joined across cuts, {LinesClosed:N0} lines followed past the halo ({TilesClosed:N0} tiles read), {LinesLeftOpen:N0} left open; written: {Cut.Segments:N0} segments, {Cut.Cut:N0} cut into {Cut.Pieces:N0} pieces, {Cut.PaintCut:N0} paint lines and {Cut.TransitionsCut:N0} transitions cut, {Cut.PropsCut:N0} walls cut, {Cut.Orphans} orphans")
                + (Layouts.Count > 0 ? "\n" + Layout.JunctionPlan.Summary(Layouts) + "\n" + Layout.JunctionPlan.CoreSummary(Layouts) + "\n" + Merge.Summary() + "\n" + Layout.JunctionPlan.TransitionSummary(Layouts) + (LayoutWrite.Junctions + LayoutWrite.Skipped > 0 ? "\n" + LayoutWrite.Format() : "") : "")
                + (Explicit.Pieces > 0 ? "\n" + Explicit.Format() : "")
                + (Kerb.Streets > 0 ? "\n" + Kerb.Format() : "");
        }
    }

    /// <summary>
    /// How much worse the smoothing made each road's fit to the ground.
    ///
    /// <para>
    /// The absolute distance from a road to the terrain is not the question — the extractor
    /// deliberately leaves approach ramps above the ground and structures well above it. What
    /// matters is the <i>change</i>: a smoothed centreline takes its height from the original
    /// line at the nearest point, so wherever smoothing moved the line across a slope, it
    /// carries a height from slightly the wrong place. On flat ground that is nothing. On the
    /// cliff-edge alpine paths where swissALTI3D drops 90 m between adjacent cells, it is the
    /// one thing that could go badly wrong.
    /// </para>
    /// </summary>
    public sealed record HeightAudit(
        int Samples, double WorstDelta, double MeanDelta, double P99Delta,
        double WorstDisplacement, string WorstWhere)
    {
        public static readonly HeightAudit Empty = new(0, 0, 0, 0, 0, "");

        public string Format()
        {
            if (Samples == 0) return "  heights: not audited (no .terr files found)";
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return $"""
                  heights vs terrain, change introduced by smoothing ({Samples:N0} samples)
                    mean {MeanDelta.ToString("F3", c)} m   p99 {P99Delta.ToString("F2", c)} m   worst {WorstDelta.ToString("F2", c)} m
                    largest plan-view shift {WorstDisplacement.ToString("F2", c)} m{(WorstWhere.Length > 0 ? "   worst at " + WorstWhere : "")}
                """;
        }
    }

    /// <summary>Carried on each link so the output can find its way home.</summary>
    private sealed class Source
    {
        public required TileId Tile { get; init; }
        public required RoadSegment Segment { get; init; }
        public required Vec2[] Plan { get; init; }     // LV95 plan view of the original
        public required float[] Height { get; init; }  // altitude at each original vertex
        public RawRoads.Key? Key { get; init; }         // TLM uuid/part/along-line, for OSM rows
        public required CrossSectionPlanner.Line Line { get; init; }  // width, lanes, one-way (#117)

        /// <summary>2D distance along the original to the point nearest <paramref name="p"/>.</summary>
        public double AlongOf(Vec2 p)
        {
            double best = double.MaxValue, result = 0, travelled = 0;
            for (int i = 1; i < Plan.Length; i++)
            {
                var a = Plan[i - 1];
                var ab = Plan[i] - a;
                double len = Math.Sqrt(ab.LengthSquared);
                double t = len < 1e-9 ? 0 : Math.Clamp((p - a).Dot(ab) / (len * len), 0, 1);
                double d = p.DistanceSquaredTo(a + ab * t);
                if (d < best) { best = d; result = travelled + t * len; }
                travelled += len;
            }
            return result;
        }

        /// <summary>
        /// Altitude at an arbitrary plan-view point, taken from the original polyline.
        ///
        /// <para>
        /// Heights are not recomputed from the terrain here on purpose. The originals already
        /// carry everything the extractor worked out — the drape, the surveyed bridge deck, the
        /// tunnel's own Z, the approach ramps blended into the abutments. Re-draping would throw
        /// all of that away and drop every viaduct into its gorge. Since smoothing moves a line
        /// by less than the simplify tolerance, reading the original's height at the nearest
        /// point keeps every one of those decisions intact.
        /// </para>
        /// </summary>
        public float SampleHeight(Vec2 p)
        {
            if (Plan.Length == 0) return 0;
            if (Plan.Length == 1) return Height[0];

            double best = double.MaxValue;
            float result = Height[0];

            for (int i = 1; i < Plan.Length; i++)
            {
                var a = Plan[i - 1];
                var ab = Plan[i] - a;
                double lenSq = ab.LengthSquared;
                double t = lenSq < 1e-18 ? 0 : Math.Clamp((p - a).Dot(ab) / lenSq, 0, 1);
                double d = p.DistanceSquaredTo(a + ab * t);
                if (d >= best) continue;
                best = d;
                result = (float)(Height[i - 1] + t * (Height[i] - Height[i - 1]));
            }

            return result;
        }
    }

    /// <summary>
    /// Thrown when the tiles have already been rewritten.
    ///
    /// <para>
    /// This pass is <b>not</b> idempotent, and the second run is destructive in a way that is
    /// not obvious: the roads are already trimmed back, so the trims computed the second time
    /// are nearly zero and the junction caps come out tiny — but they still replace the
    /// full-size caps written the first time. The result is a hole at every intersection. The
    /// only safe input is freshly extracted tiles.
    /// </para>
    /// </summary>
    public sealed class AlreadyRewrittenException(string message) : Exception(message);

    /// <summary>A run of its own (#2069, <see cref="MemoryTileLoop"/>): its planner failures counted from zero, as a chunk directory's run counts them.</summary>
    internal static Stats RunAlone(ITileLoop loop, Options options, Action<string> log)
    {
        _plannerFailures = 0;
        return Run(loop, options, log);
    }

    /// <summary>The stage over a chunk directory's tiles, in LV95 (<see cref="Lv95TileLoop"/>).</summary>
    public static Stats Run(string chunkDir, IReadOnlyList<TileId> tiles, Options options, Action<string> log)
    {
        _plannerFailures = 0;
        return Run(new Lv95TileLoop(chunkDir, tiles, options, log), options, log);
    }

    /// <summary>
    /// The stage over a tile loop (#1507): its blocks one after another, each finished tile handed to
    /// <see cref="ITileLoop.Write"/>, on the loop's units.
    /// </summary>
    public static Stats Run(ITileLoop loop, Options options, Action<string> log)
    {
        using var units = Plane.Use(loop.Inputs.Units);
        var session = new Session(options, loop.Inputs);
        var blocks = loop.Blocks;

        int blockIndex = 0, before = 0, all = blocks.Sum(b => b.Count);
        foreach (var block in blocks)
        {
            loop.BeginBlock(blockIndex);
            BuildProgress.Block(before, block.Count, all);
            before += block.Count;
            blockIndex++;
            WriteBlock(session, loop, block, options);

            if (blockIndex % 10 == 0 || blockIndex == blocks.Count)
                log($"  block {blockIndex}/{blocks.Count}  {session.TilesWritten} tiles, {session.JunctionCount} junctions");
        }

        loop.Finish();
        return session.Finish(log);
    }

    /// <summary>One block through <paramref name="session"/>, each finished tile encoded, counted and handed to <see cref="ITileLoop.Write"/>.</summary>
    private static void WriteBlock(Session session, ITileLoop loop, HashSet<TileId> block, Options options)
    {
        foreach (var tile in session.Block(block, loop.Wanted))
        {
            options.Decorate?.Invoke(tile);
            // an LV95 tile carries its rules profile (#2482: the test region's Ontario zone), written only when not Swiss; a
            // leaf's is its leaf's (FrameUnits), never written in its bytes
            if (options.Rules is { } tileRules && loop.Inputs.Units is not FrameUnits) tile.Profile = tileRules(tile.Id);
            var bytes = Encode(tile);
            Count(session.Net, tile, bytes);
            if (!options.DryRun) loop.Write(tile, bytes);
            session.TilesWritten++;
        }
    }

    /// <summary>
    /// Where the stage reads its input. The preprocessor reads files (<see cref="Run"/>); a
    /// generated world hands in what its generator built (#559), with one <see cref="Facades"/> and
    /// <see cref="UrbanField"/> shared across calls: both depend on position and walls only, so a
    /// shared pair gives the same bytes and is not rebuilt for every tile of every halo.
    /// </summary>
    public sealed class Inputs
    {
        /// <summary>
        /// A tile's raw (never rewritten) roads and their keys; (null, null) for none. A fresh copy
        /// on every call: the stage writes into the segments (road heights in town, #119).
        /// </summary>
        public required Func<TileId, (RoadTile? Tile, RawRoads.Key?[]? Keys)> Roads { get; init; }
        /// <summary>A tile's full-resolution ground, or null: the LV95 instance's ground (<see cref="Lv95TileGround"/>).</summary>
        public Func<TileId, ChunkGrid?>? Grid { get; init; }
        /// <summary>
        /// The ground over a block and its halo (#1507), null for none at all (no lots, walls or height audit then);
        /// unset = <see cref="Lv95TileGround"/> over <see cref="Grid"/>'s tiles. A frame instance hands in its frame's.
        /// </summary>
        public Func<IReadOnlyCollection<TileId>, IGround?>? Ground { get; init; }

        internal IGround? GroundOver(IReadOnlyCollection<TileId> tiles) =>
            Ground is { } ground ? ground(tiles) : Grid is { } grid ? Lv95TileGround.Over(grid, tiles) : null;
        /// <summary>A tile's buildings, or null: the walls streets stop at, the footprints poles keep off.</summary>
        public required Func<TileId, BuildingTile?> Buildings { get; init; }
        /// <summary>A tile's car parks (#499); null = none anywhere.</summary>
        public Func<TileId, List<RawParking.Lot>>? Parking { get; init; }
        /// <summary>Shared walls and density, both or neither; null = a new pair per block (the preprocessor's memory bound).</summary>
        public Facades? Facades { get; init; }
        public UrbanField? Field { get; init; }
        /// <summary>The walls, density and footprints kept across runs over the same buildings (#2077); null = per block.</summary>
        public BuildingCaches? Shared { get; init; }
        internal OsmOverlayReader? Overlay { get; init; }
        /// <summary>The OSM rail overlay (#2063): tracks' role, number, speed.</summary>
        internal OsmRailReader? OsmRail { get; init; }
        /// <summary>OSM's switches and buffer stops on the inputs' plane (#2063 phase 4).</summary>
        public List<RailSwitches.OsmNode> RailNodes { get; init; } = [];
        /// <summary>OSM's platforms and swissTLM3D's railway stations on the inputs' plane (#2063 phase 5).</summary>
        public List<RailPlatforms.OsmPlatform> RailPlatforms { get; init; } = [];
        public List<RailPlatforms.Station> RailStations { get; init; } = [];
        /// <summary>OSM's rail signals with a facing on the inputs' plane (#2063 phase 6).</summary>
        public List<RailSignals.OsmSignal> RailSignals { get; init; } = [];
        internal Cantons? Cantons { get; init; }
        internal SignalSites? SignalSites { get; init; }
        internal Restrictions? Restrictions { get; init; }
        internal CrossingNodes? Crossings { get; init; }
        /// <summary>What the crossings' lines shared out (#2725), over every block run so far; null = no crossings.</summary>
        public string? CrossingSpans => Crossings?.SpansReport();
        /// <summary>
        /// OSM's walkers' crossings over a tram track left without lights (#1176), with the inputs so that any thread can run any block
        /// (#2905); null = <see cref="UncontrolledTramCrossings"/> as the thread has it.
        /// </summary>
        internal List<Vec2>? UncontrolledTram { get; init; }
        /// <summary>OSM stop and give-way nodes (#2231), read by the rules profile's junction control.</summary>
        internal StopSites? Stops { get; init; }
        /// <summary>The gantries' data and rule (#1110); null = no gantries.</summary>
        public GantryContext? Gantries { get; init; }
        /// <summary>The region's tram stops on the inputs' plane (#1057, #1507); null = read <see cref="Options.TramStops"/>.</summary>
        public List<(string Name, Vec2 At)>? TramStops { get; init; }
        /// <summary>The region's bus stops on the inputs' plane (#2064); null = read <see cref="Options.TransitLines"/>.</summary>
        public List<BusStop>? BusStops { get; init; }
        /// <summary>The region's trolleybus routes on the inputs' plane (#1107); null = read <see cref="Options.TransitLines"/>.</summary>
        public List<Vec2[]>? TrolleyRoutes { get; init; }
        /// <summary>The region's motorway sign sites on the inputs' plane (#2196); null = read <see cref="Options.MotorwaySigns"/>.</summary>
        public List<MotorwaySite>? MotorwaySites { get; init; }
        /// <summary>The region's street names and mapped furniture on the inputs' plane (#2242); null = none.</summary>
        public StreetData? Streets { get; init; }
        /// <summary>The official street names by swissTLM3D uuid (#2771); null = never looked up, and the tiles say so.</summary>
        public Dictionary<string, string>? StreetNames { get; init; }
        /// <summary>The plane the inputs are on and its tiles (#1507); LV95 unless a frame says otherwise.</summary>
        public IUnits Units { get; init; } = Lv95Units.Instance;
    }

    /// <summary>
    /// The stage on one block in memory, no files (#559): the block's tiles that have roads,
    /// finished. Not thread-safe while it shares <see cref="Inputs.Facades"/> (their tile caches):
    /// one call at a time per shared pair.
    /// </summary>
    public static List<RoadTile> Rewrite(HashSet<TileId> block, Options options, Inputs inputs) =>
        new Session(options, inputs).Block(block, block);

    /// <summary>
    /// What the stage works out from the buildings alone, kept across runs over the same buildings (#2077: an editor's rebuilds): the
    /// walls (<see cref="Facades"/>), the density from them (<see cref="UrbanField"/>) and the footprints signs and cores keep off,
    /// each a function of position and the walls round it only, so a run reading them gives the same bytes as one making its own.
    /// Not thread-safe (their caches): one run at a time. A change to any building needs new ones.
    /// </summary>
    public sealed class BuildingCaches(Func<TileId, BuildingTile?> buildings, IUnits units)
    {
        public Facades Facades { get; } = new(buildings, units);
        public UrbanField Field => _field ??= new UrbanField(Facades);
        internal Footprints Footprints { get; } = new(buildings, units);
        private UrbanField? _field;
    }

    /// <summary>One run of the stage: its inputs and the region's numbers, block after block.</summary>
    public sealed class Session(Options options, Inputs inputs)
    {
        public readonly NetworkStats Net = new();
        public int TilesWritten { get; set; }
        public int JunctionCount => junctionCount;

        private int tilesRead, junctionCount, written, dropped, guarded;
        private double overlapBefore, overlapAfter, carriageway;
        private readonly HeightAuditor audit = new();
        private readonly HeightAuditor shiftAudit = new();
        private readonly EmbankmentPlanner.Stats embankments = new();
        private readonly StreetPlanner.Stats streetStats = new();
        private readonly CornerPlanner.Stats cornerStats = new();
        private readonly RoadHeights.Stats heightStats = new();
        private readonly RailingPlanner.Stats railings = new();
        private readonly RampPlanner.Stats ramps = new();
        private readonly LaneDrops.Stats laneDrops = new();
        private readonly ForkPlanner.Stats forks = new();
        private readonly ParkingStats parkingStats = new();
        // one block's, made in Block: a session-long cache held every building tile it ever saw (#1425)
        private Footprints buildings = null!;
        /// <summary>The region's tram stops (#1057, <see cref="Options.TramStops"/>), none without the file.</summary>
        private readonly List<(string Name, Vec2 At)> tramStops = inputs.TramStops ?? (options.TramStops is { } stopsPath ? ReadAllTramStops(stopsPath) : []);
        /// <summary>The region's bus stops (#2064, <see cref="Options.TransitLines"/>), none without the file.</summary>
        // what decides a bike corral (#2374): each tile's settlement map and drawing buildings, the stations
        private readonly CorralSites? corralSites = options.BikeCorrals
            ? new CorralSites(inputs.Buildings, inputs.Units, inputs.RailStations.Select(st => st.At).ToList()) : null;
        private readonly List<BusStop> busStops = inputs.BusStops ?? (options.TransitLines is { } linesPath ? ReadBusStops(linesPath) : []);

        /// <summary>The region's motorway sign sites (#2196, <see cref="Options.MotorwaySigns"/>), none without the file.</summary>
        private readonly List<MotorwaySite> motorwaySites = inputs.MotorwaySites ?? MotorwaySitesReader.Read(options.MotorwaySigns);

        /// <summary>The region's trolleybus routes (#1107, <see cref="Options.TransitLines"/>), none without the file.</summary>
        private readonly List<Vec2[]> trolleyRoutes = inputs.TrolleyRoutes ?? (options.TransitLines is { } routesPath ? ReadTrolleyRoutes(routesPath) : []);

        /// <summary>
        /// Rewrites one block: its tiles and a halo of <see cref="Options.Halo"/> read for context;
        /// returns the block's tiles in <paramref name="wanted"/> that have roads, finished.
        /// </summary>
        public List<RoadTile> Block(HashSet<TileId> block, HashSet<TileId> wanted)
        {
            var netStats = Net;
            var overlay = inputs.Overlay;
            var cantons = inputs.Cantons;
            var signalSites = inputs.SignalSites;
            var stopSites = inputs.Stops;
            var restrictions = inputs.Restrictions;
            var crossingNodes = inputs.Crossings;
            var built = new List<RoadTile>();
            if (inputs.UncontrolledTram is { } tramWalks) UncontrolledTramCrossings = tramWalks;
            using var units = Plane.Use(inputs.Units);
            using var rules = Plane.UseRules(options.Rules);

            var real = inputs.Units;
            buildings = inputs.Shared?.Footprints ?? new Footprints(inputs.Buildings, real);
            var context = WithHalo(block, options.Halo);
            // building walls, for the streets, and the density from them: on the real tiles, as the buildings come
            var facades = inputs.Facades ?? inputs.Shared?.Facades ?? new Facades(inputs.Buildings, real);
            var field = inputs.Field ?? inputs.Shared?.Field ?? new UrbanField(facades);

            var net = new RoadNetwork();
            var lines = new List<CrossSectionPlanner.Line>();
            var loaded = new Dictionary<TileId, RoadTile>();
            // the tiles this block writes (TileCut keeps only them): what the region report counts lands there (#2510)
            bool Writes(TileId t) => block.Contains(t) && wanted.Contains(t) && loaded.ContainsKey(t);
            // cableways, watercourses and walls: carried through as they came, written where they lie in the block
            var passthrough = new List<(RoadSegment Segment, bool Write)>();

            // (#1660, the user: "junctions should be generated the same, no matter where the tile edges are") the raw pieces of
            // the block and its halo joined back into whole lines across every tile cut, a line leaving the halo followed to its
            // end (Close); nothing from here on sees a tile edge: every line lies under BlockFrame.Lines in one frame centred on
            // the block, and the finished records are cut at the tile edges only when they are written (TileCut)
            var rawPieces = new List<LineJoin.Piece>();
            foreach (var id in context)
            {
                var (tile, rawKeys) = inputs.Roads(id);
                if (tile is null) continue;
                loaded[id] = tile;
                if (block.Contains(id)) tilesRead++;
                for (int si = 0; si < tile.Segments.Count; si++) rawPieces.Add(new LineJoin.Piece(id, si, tile.Segments[si], rawKeys?[si]));
            }
            var whole = Close(rawPieces, context, real, inputs.Roads, options.CloseTiles, netStats);
            // (#1691) in one order whatever the block: by their points on the plane, not by the order the block read its tiles in
            whole.Sort(LineOrder);
            var frame = BlockFrame.Over(real, block);
            using var blockFrame = Plane.Use(frame);
            foreach (var line in whole)
            {
                var segment = LineJoin.ToSegment(line, frame, BlockFrame.Lines);
                bool write = line.Parts.Any(p => block.Contains(p.Tile)) || Beside(line, block, real, ReachOf(segment.Class));
                // Aerial ropeways and watercourses are carried in the same file but are not
                // carriageways, and must not enter the graph. A cableway would be snapped to
                // the road it flies over; a stream confluence would be handed a junction
                // polygon and rendered as a patch of tarmac in the middle of a river.
                if (RoadFormat.IsAerial(segment.Class) || RoadFormat.IsWatercourse(segment.Class) || RoadFormat.IsWall(segment.Class))
                {
                    passthrough.Add((segment, write));
                    continue;
                }
                lines.Add(new CrossSectionPlanner.Line { Tile = BlockFrame.Lines, Segment = segment, Key = line.Key, Write = write });
            }

            // separate tracks (#2063): one track per rail line, a missing partner generated, before anything reads the lines
            PlanTracks(lines, context, inputs.OsmRail, netStats.Tracks);
            CrossSectionPlanner.Plan(lines, overlay, netStats.Carriageways);
            // road heights against the ground (#119), before anything reads them
            RoadHeights.Apply(lines, field, heightStats, count: true);
            // bike lanes (#120), before the junctions read the lines; by rule only where the profile says so (#2439)
            BikePlanner.PlanLines(lines, field, netStats.Bikes, Plane.Rules(BlockFrame.Lines).BikesByRule);
            // roundabout rings rebuilt as arcs before anything is built from them (#122)
            var islands = new Dictionary<TileId, List<RoadAreaProp>>();
            var rings = new List<RoundaboutShaper.Ring>();   // tight ones laid whole by the junction planner (#854)
            foreach (var ring in RoundaboutShaper.Shape(lines, netStats.Roundabouts))
            {
                rings.Add(ring);
                var at = Plane.TileAt(ring.Centre.X, ring.Centre.Y);
                if (!block.Contains(at) || RoundaboutShaper.Island(ring, at) is not { } island) continue;
                if (!islands.TryGetValue(at, out var list)) islands[at] = list = new List<RoadAreaProp>();
                list.Add(island);
                netStats.Roundabouts.Islands++;
            }
            foreach (var line in lines) AddSegment(net, line, options.DividedScale);

            var rails = new RailRoadOverlap(lines, netStats.Rail);
            var output = new Dictionary<TileId, List<RoadSegment>>();
            var caps = new Dictionary<TileId, List<RoadJunction>>();
            var kerbArcs = new Dictionary<TileId, List<CornerPlanner.KerbArc>>();   // sidewalk corners round a widening (#711)
            var pathEnds = new Dictionary<TileId, List<CornerPlanner.PathEnd>>();   // sidewalk corners beside a path carried to the kerb (#711)
            var paint = new Dictionary<TileId, List<RoadPaint>>();
            var kerbBays = new Dictionary<TileId, List<ParkingBay>>();   // kerbside bays (#2258), under the pieces' keys
            var transitionsOf = new Dictionary<TileId, List<RoadTransition>>();   // the junction planner's transitions (#818)
            var pathsOf = new Dictionary<TileId, List<RoadJunctionPath>>();   // its paths for traffic (#818 phase 5, JPTH)
            var writtenCaps = new HashSet<RoadJunction>(ReferenceEqualityComparer.Instance);   // its cores: no old corners round them
            var coreCorners = new Dictionary<TileId, Dictionary<RoadJunction, List<CornerPlanner.CornerInput>>>();   // ... but their own, given (phase 4)
            var signs = new Dictionary<TileId, List<RoadPointProp>>();
            var motorwaySigns = new Dictionary<TileId, List<MotorwaySign>>();   // #2196
            var exitSigns = new List<ExitSignPending>();   // #2196: the 4.62s, placed once the exit lanes are planned (#2192)
            var signalRecords = new Dictionary<TileId, List<RoadSignal>>();   // traffic lights (#348)
            var approachRecords = new Dictionary<TileId, List<RoadApproach>>();   // their lanes (#353)
            var bikeBridges = new Dictionary<TileId, List<(RoadAreaProp Band, List<Vec2> Ring)>>();   // paths through junctions (#120)
            var catenarySupports = new Dictionary<TileId, List<CatenarySupport>>();   // overhead lines (#1052)
            var catenaryWires = new Dictionary<TileId, List<CatenaryWire>>();
            var switchRecords = new List<RoadSwitch>();   // #2063 phase 4: in the lines' frame, handed out by TileCut
            var stationRecords = new List<RoadStation>();   // #2063 phase 5: likewise
            var platformRecords = new List<RoadPlatform>();
            var platformEnds = new Dictionary<RoadPlatform, (float AX, float AZ, float BX, float BZ)[]>(ReferenceEqualityComparer.Instance);
            var railSignalRecords = new List<RailSignal>();   // #2063 phase 6: likewise
            var streetLines = new List<StreetLine>();   // #2242: the written car streets' final pieces, for the street look

            // the full-res terrain of the block and its halo: the height audit and the walls (#125)
            var grids = inputs.GroundOver(context);

            if (net.Links.Count > 0)
            {
                if (options.Measure)
                {
                    var before = Pipeline.Run(CloneNetwork(net),
                        new PipelineOptions(Smooth: false, BuildJunctions: false));
                    overlapBefore += before.Report.OverlapArea;
                }

                var result = Pipeline.Run(net, new PipelineOptions(
                    Smooth: options.Smooth,
                    BuildJunctions: true,
                    SimplifyTolerance: options.SimplifyTolerance,
                    ChordTolerance: options.ChordTolerance,
                    Analyze: options.Measure,
                    JoinNearEnds: MayJoinNearEnd,
                    TightCorner: (n, node, from, to) => NoRightTurn(n, node, from, to, restrictions, overlay),
                    // (#711, the user's rule) a footpath joining a street connects to its sidewalk: no junction with it; a track too
                    // (#854, the user, Oct 18: near a junction it ends at the carriageway's edge, no arm of it)
                    IsFootpath: l => l.Tag is Source s && s.Segment.Class is RoadClass.Path or RoadClass.Track,
                    IsCarRoad: l => l.Tag is Source s && PriorityPlanner.IsCarRoad(s.Segment.Class),
                    // tracks meeting at a switch run on through it uncut (#1057 trams; #2063 every rail: a junction trimmed them back,
                    // a gap in the track at every switch, under a cap of ballast)
                    ThroughNode: l => l.Tag is Source { Segment.Class: RoadClass.Railway },
                    // OSM's crossroads on a point of both ways (#2835); a 3 m road (OSM service) and paths stay as they were
                    NodeSharedVertices: l => l.Tag is Source s && PriorityPlanner.IsCarRoad(s.Segment.Class) && s.Segment.Class != RoadClass.Lane));
                netStats.Priority.NearEndsJoined += result.NearEndsJoined;
                netStats.Priority.SharedVerticesNoded += result.SharedVerticesNoded;
                netStats.Priority.SharedStretchVertices += result.SharedStretchVertices;
                netStats.Priority.ShortestSharedPiece = Math.Min(netStats.Priority.ShortestSharedPiece, result.ShortestSharedPiece);
                // traffic lights: from OSM where the overlay covers a junction, else where two main
                // roads cross in a dense core (#348)
                var priority = PlanPriority(result, j => Lights(j, result.Network, field, signalSites,
                    block.Contains(Plane.TileAt(j.Centre.X, j.Centre.Y)) ? netStats.Signals : null), netStats.Signals);
                // the crossings weigh the junctions either end of a link (#2567)
                crossingNodes?.Ends(result.Network, priority.Plans.Select(p => (p.Junction, p.Plan.Kind == PriorityPlanner.Kind.Signal)));
                // stops, first to arrive and turns on red under each junction's rules profile (#2231)
                var controls = PlanControl(priority, result, stopSites, restrictions, block, netStats.Priority);
                var bikeLayouts = BikePlanner.StrokeLayouts(result.Network, BikeStrokeKey);   // one path layout per street (#120)
                var trackPaint = new List<(RoadSegment Segment, TileId Tile, bool Start, bool End)>();
                var lanePaint = new List<(RoadSegment Segment, TileId Tile, double Station, bool Start, bool End)>();

                overlapAfter += result.Report.OverlapArea;
                foreach (var (pair, area) in result.Report.TopOverlapPairs ?? [])
                    netStats.OverlapPairs[pair] = netStats.OverlapPairs.GetValueOrDefault(pair) + area;
                carriageway += result.Report.CarriagewayArea;

                var terrain = options.AuditHeights ? grids : null;

                // Final plan of every ribbon, halo included: the halo's divided carriageways are
                // the partners the block's ones take their direction from.
                // the halo's streets the junction planner reads (#818): built as the block's, never written
                var (bandLinks, nearJunctions) = options.NewJunctions && options.WriteJunctions ? Band(priority, result, block, wanted) : ([], []);
                var plans = new List<(Source Source, List<Vec2> Plan, bool Write, int LinkId)>();
                foreach (var ribbon in result.Ribbons)
                {
                    var link = result.Network.Links[ribbon.LinkId];
                    if (link.Tag is not Source source) continue;
                    bool write = source.Line.Write;   // a whole line with a part in the block (#1660)
                    if (ribbon.Stations.Count < 2) { if (write) dropped++; continue; }

                    var plan = ribbon.Stations.Select(s => s.Position).ToList();
                    if (write && terrain is not null && source.Line.IsShifted)
                        shiftAudit.Add(plan, source, terrain);   // moved on purpose: measured, never reverted
                    else if (write && terrain is not null && link.AllowSmoothing)
                    {
                        guarded += ApplyCliffGuard(plan, source, terrain, options.MaxHeightShift);
                        // structures are meant to sit above the ground, so auditing them against
                        // the terrain would measure the bridge, not the smoothing
                        audit.Add(plan, source, terrain);
                    }
                    else if (bandLinks.Contains(link.Id) && terrain is not null && !source.Line.IsShifted && link.AllowSmoothing)
                        ApplyCliffGuard(plan, source, terrain, options.MaxHeightShift);   // as its own block guards it
                    plans.Add((source, plan, write, link.Id));
                }

                var segmentOf = new Dictionary<int, (RoadSegment, TileId, RoadSegment)>();   // turn lanes (#123)
                var paintStation = new Dictionary<int, (double Station, bool Start, bool End)>();   // a street's paint laid again past a transition (#818)
                var capOf = new Dictionary<int, (TileId Home, RoadJunction Cap)>();   // ... and its junction's cap replaced by the core
                // what a sidewalk stops at (#119): every ground-level line of the block and its halo
                BuildProgress.Enter(BuildProgress.Stage.Streets);
                var obstacles = new StreetPlanner.Obstacles();
                for (int k = 0; k < plans.Count; k++)
                {
                    var seg = plans[k].Source.Segment;
                    if ((seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) continue;
                    // a track laid in the street (auf_strasse) is inside the carriageway, not beside it
                    if (seg.Class == RoadClass.Railway && seg.Attributes.Has(RoadAttrFlags.OnStreet)) continue;
                    bool footway = seg.Class is RoadClass.Path or RoadClass.Track;
                    var obstacle = plans[k].Plan;
                    // (#711) a footpath left apart from a street (its end loose, trimmed off the carriageway) joins its sidewalk:
                    // its last metres do not stop the sidewalk, which runs on across it
                    if (footway)
                    {
                        var fl = result.Network.Links[plans[k].LinkId];
                        bool Loose(int node, double trim) => trim > 0 && node >= 0 && result.Network.Nodes[node].Degree == 1;
                        double cutStart = Loose(fl.StartNode, fl.TrimStart) ? FootpathJoinsSidewalk : 0, cutEnd = Loose(fl.EndNode, fl.TrimEnd) ? FootpathJoinsSidewalk : 0;
                        if (cutStart + cutEnd > 0)
                        {
                            if (Polyline.Length(obstacle) <= cutStart + cutEnd + 0.1) continue;
                            obstacle = Polyline.Trim(obstacle, cutStart, cutEnd);
                        }
                    }
                    obstacles.Add(obstacle, plans[k].Source.Line.Width * 0.5, k, StreetPlanner.IsCandidate(seg),
                        footway: footway,
                        carriageway: seg.Class <= RoadClass.Lane || seg.Class == RoadClass.Railway);
                }
                foreach (var (seg, _) in passthrough)
                {
                    if (RoadFormat.IsWall(seg.Class)) obstacles.Add(seg, BlockFrame.Lines, 0.3, -1);
                    else if (RoadFormat.IsWatercourse(seg.Class) && (seg.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == 0)
                        obstacles.Add(seg, BlockFrame.Lines, seg.Width * 0.5, -1);
                }
                // tunnel mouths of the block (#119): their approach roads run between walls as wide as the bore
                var mouths = new List<(Vec2 At, Vec2 Out, double Half)>();
                foreach (var (src, pl, _, _) in plans)
                {
                    var ts = src.Segment;
                    if ((ts.Flags & RoadFlags.Tunnel) == 0 || ts.Class > RoadClass.Square || pl.Count < 2) continue;
                    foreach (bool atStart in new[] { true, false })
                    {
                        var end = atStart ? pl[0] : pl[^1];
                        var inner = end;
                        for (int q = 1; q < pl.Count && inner.DistanceTo(end) < 3; q++) inner = atStart ? pl[q] : pl[pl.Count - 1 - q];
                        var dir = end - inner;
                        if (dir.Length < 1e-6) continue;
                        mouths.Add((end, dir / dir.Length, RoadFormat.TunnelWidth(ts.Class) * 0.5));
                    }
                }
                var streetPieces = new Dictionary<RoadSegment, List<RoadSegment>>(ReferenceEqualityComparer.Instance);
                // #2242: the profile's boulevards
                double boulevard = Plane.Rules(BlockFrame.Lines).Street == StreetLook.Ontario ? OntarioBoulevard : 0;
                var streets = new StreetPlanner(facades, field, obstacles, streetStats,
                    grids is null ? null : (e, n) => SampleGround(grids, e, n)) { Boulevard = boulevard };
                // the band's streets (#818): planned as their own block plans them, uncounted, kept apart from the block's
                var bandOutput = new Dictionary<TileId, List<RoadSegment>>();
                var bandSegmentOf = new Dictionary<int, (RoadSegment, TileId, RoadSegment)>();
                var bandStation = new Dictionary<int, (double Station, bool Start, bool End)>();
                var bandStreets = new StreetPlanner(facades, field, obstacles, new StreetPlanner.Stats(),
                    grids is null ? null : (e, n) => SampleGround(grids, e, n)) { Boulevard = boulevard };
                var bandPaint = new List<RoadPaint>();
                // the block's electrified rail pieces as written, and every rail line (halo too) to keep masts off (#1052)
                var catenaryRails = new List<CatenaryPlanner.Rail>();
                var railTracks = new List<IReadOnlyList<Vec2>>();
                var switchTracks = new List<RailSwitches.Track>();   // #2063 phase 4: the tracks as written, for their switches

                for (int k = 0; k < plans.Count; k++)
                {
                    var (source, plan, write, linkId) = plans[k];
                    // rails inside a carriageway (#124); halo rails too, their track zone may reach into the block
                    var pieces = source.Segment.Class == RoadClass.Railway
                        ? rails.Split(plan, source.SampleHeight, source.Segment, count: write) : null;
                    if (source.Segment.Class == RoadClass.Railway)
                    {
                        railTracks.Add(plan);
                        if (RailTracks.Handles(source.Segment))
                            switchTracks.Add(new RailSwitches.Track(plan, q => source.SampleHeight(q), source.Segment.Flags, source.Segment.Rail?.TrackId ?? 0, write, source.Segment.Rail,
                                source.Key is { } lk ? lk.FromM + source.AlongOf(plan[0]) : null));
                        if (write && CatenaryPlanner.Electrified(source.Segment))
                        {
                            double fromM = source.Key is { } rk ? rk.FromM : 0;
                            foreach (var piece in pieces ?? [new RailRoadOverlap.Piece(plan, plan.Select(source.SampleHeight).ToArray(), false)])
                            {
                                // a street: the track in a carriageway, or in town paving
                                bool inStreet = piece.Embedded || IsTownTram(source.Segment, piece.Plan, field);
                                catenaryRails.Add(new CatenaryPlanner.Rail(piece.Plan, piece.Height, source.Segment.Flags, inStreet, piece.Embedded,
                                    fromM + source.AlongOf(piece.Plan[0]), source.Tile));
                            }
                        }
                    }
                    bool band = !write && bandLinks.Contains(linkId);
                    if (!write && !band) continue;
                    var into = band ? bandOutput : output;
                    // the band's streets under their own name (#1660): planned like the block's, never written
                    var outKey = band ? BlockFrame.Band : source.Tile;
                    if (!into.TryGetValue(outKey, out var list))
                        into[outKey] = list = new List<RoadSegment>();
                    var painted = bandPaint;
                    if (!band && !paint.TryGetValue(source.Tile, out painted)) paint[source.Tile] = painted = new List<RoadPaint>();
                    if (pieces is not null)
                    {
                        foreach (var piece in pieces)
                        {
                            bool bed = !piece.Embedded && IsTownTram(source.Segment, piece.Plan, field);
                            var flags = source.Segment.Attributes.Flags | (piece.Embedded ? RoadAttrFlags.Embedded : 0)
                                | (bed ? RoadAttrFlags.PavedBed : 0);
                            list.Add(ToSegment(piece.Plan, source, source.Segment.Attributes with { Flags = flags }, piece.Height));
                            if (band) continue;
                            written++;
                            if (piece.Embedded) rails.EmitGrooves(piece, source.Segment, source.Tile, painted);
                            else if (bed) rails.EmitGrooves(piece, source.Segment, source.Tile, painted, ownHeight: true);
                        }
                        continue;
                    }
                    if (source.Segment.Class == RoadClass.Railway && IsTownTram(source.Segment, plan, field))
                    {
                        var heights = plan.Select(source.SampleHeight).ToArray();
                        var bedAttributes = source.Segment.Attributes with { Flags = source.Segment.Attributes.Flags | RoadAttrFlags.PavedBed };
                        list.Add(ToSegment(plan, source, bedAttributes, heights));
                        if (band) continue;
                        written++;
                        rails.EmitGrooves(new RailRoadOverlap.Piece(plan, heights, false), source.Segment, source.Tile, painted, ownHeight: true);
                        continue;
                    }

                    // (its bus lanes counted once, for the piece written: #1107, the line's attributes are asked for many times over)
                    var row = overlay is not null && source.Key is { } key
                        ? overlay.Best(key.Uuid, key.Part, key.FromM + source.AlongOf(plan[0]), key.FromM + source.AlongOf(plan[^1])) : null;
                    var attributes = CrossSectionPlanner.Attributes(source.Line, count: row is null && !band);
                    if (row is not null)
                        attributes = CrossSectionPlanner.Finish(OsmOverlayReader.Apply(attributes, row), source.Line, count: !band);

                    attributes = attributes with { Flags = attributes.Flags | priority.FlagsOf(linkId) };   // #121
                    attributes = controls.Apply(attributes, linkId, plan);   // #2231
                    // the official street name (#2771), in the attributes so every cut and copy of the piece keeps it
                    if (inputs.StreetNames is { } official && source.Key is { } nameKey && RoadFormat.CanCarryName(source.Segment.Class)
                        && official.TryGetValue(nameKey.Uuid, out var officialName))
                        attributes = attributes with { Name = officialName };
                    var segment = ToSegment(plan, source, attributes);
                    // kerbside parking (#2258): an urban street with room at its kerbs gets its parking strips as an explicit section,
                    // so its mouths, its TRNS, its paint and its bays come from them (band streets alike, as their own block plans them)
                    if (options.KerbParking && KerbStreet(segment, row ?? source.Line.Osm, band ? bandStreets : streets, source.Tile, k,
                            band ? null : netStats.Kerb, Writes) is { } kerbSegment)
                    {
                        segment = kerbSegment;
                        attributes = segment.Attributes;
                    }
                    // a trolleybus's wires along the written road (#1107): hung from the overhead line's street spans (#1052)
                    if (!band && attributes.Has(RoadAttrFlags2.TrolleyWire) && PriorityPlanner.IsCarRoad(source.Segment.Class))
                        catenaryRails.Add(new CatenaryPlanner.Rail(plan, plan.Select(source.SampleHeight).ToArray(), source.Segment.Flags, Street: true,
                            Embedded: false, source.Key is { } tk ? tk.FromM + source.AlongOf(plan[0]) : 0, source.Tile,
                            CatenaryPlanner.TrolleyOffsets(attributes, attributes.WidthCm > 0 ? attributes.WidthCm / 100f : source.Segment.Width),
                            attributes.OneWay));
                    // sidewalks (#119): the segment is planned here (its paint follows the built-up
                    // rules) but written whole until the turn lanes (#123) have read it; then it is cut
                    // where its cross-section changes. Paint is laid on the whole line, so dashes run on
                    // across the cuts.
                    // separated bike paths (#120): a street that wants one, in its street's layout
                    bool wantsPath = source.Line.BikeWanted || attributes.Left.HasTrack || attributes.Right.HasTrack;
                    var street = (band ? bandStreets : streets).Plan(segment, source.Tile, k, out bool urban, out bool track,
                        new StreetPlanner.BikeRequest(wantsPath ? bikeLayouts.GetValueOrDefault(linkId) : 0, band ? null : netStats.Bikes));
                    if (mouths.Count > 0) street = street.Select(piece => RampShoulders(piece, source.Tile, mouths)).ToList();
                    list.Add(segment);
                    if (street.Count != 1 || !ReferenceEquals(street[0], segment)) streetPieces[segment] = street;
                    if (!band) written += street.Count;

                    var link = result.Network.Links[linkId];
                    bool startsAtJunction = EndsAtJunction(result.Network, link.StartNode), endsAtJunction = EndsAtJunction(result.Network, link.EndNode);
                    var paintAttributes = attributes;
                    if (urban) paintAttributes = paintAttributes with { Flags = paintAttributes.Flags | RoadAttrFlags.Urban };
                    if (track)   // a street that got its paths has no painted lanes
                        paintAttributes = paintAttributes with { Left = NoLane(paintAttributes.Left), Right = NoLane(paintAttributes.Right) };
                    var paintOn = paintAttributes == attributes ? segment : ToSegment(plan, source, paintAttributes);
                    double station = source.Key is { } at ? at.FromM + source.AlongOf(plan[0]) : 0;
                    if (band)
                    {
                        bandSegmentOf[linkId] = (segment, BlockFrame.Band, paintOn);
                        bandStation[linkId] = (station, startsAtJunction, endsAtJunction);
                        continue;
                    }
                    segmentOf[linkId] = (segment, source.Tile, paintOn);   // turn lanes find the lines on paintOn (#325)
                    paintStation[linkId] = (station, startsAtJunction, endsAtJunction);
                    // an explicit cross section (#2113) is painted by its strips once the transitions are laid (WriteExplicitStreets)
                    if (IsExplicit(segment)) continue;
                    PaintEmitter.Emit(paintOn, station, painted, startsAtJunction, endsAtJunction, bikeLanes: false, tile: source.Tile);
                    if (paintAttributes.Left.HasLane || paintAttributes.Right.HasLane)   // on the final pieces (#120)
                        lanePaint.Add((segment, source.Tile, station, startsAtJunction, endsAtJunction));
                    if (track || attributes.Left.HasTrack || attributes.Right.HasTrack)
                        trackPaint.Add((segment, source.Tile, startsAtJunction, endsAtJunction));
                }

                // overhead lines (#1052): masts off every carriageway and junction, spans to the facades
                // switches, crossings and buffer stops (#2063 phase 4) where the written tracks meet
                if (switchTracks.Count > 0)
                {
                    double west = Plane.West(BlockFrame.Lines), north = Plane.North(BlockFrame.Lines);
                    var switchNodes = new List<Vec2>();
                    foreach (var planned in RailSwitches.Plan(switchTracks, inputs.RailNodes,
                                 (q, h) => ((float)(q.X - west), (float)h, (float)(north - q.Y)), netStats.Switches))
                    {
                        if (planned.Write) switchRecords.Add(planned.Switch);
                        if (planned.Switch.Kind != SwitchKind.BufferStop) switchNodes.Add(planned.At);
                    }
                    // stations and their platforms (#2063 phase 5) beside the same tracks
                    var (plannedStations, plannedPlatforms) = RailPlatforms.Plan(switchTracks, inputs.RailStations, inputs.RailPlatforms,
                        (q, h) => ((float)(q.X - west), (float)h, (float)(north - q.Y)), q => block.Contains(Plane.TileAt(q.X, q.Y)), netStats.Platforms);
                    foreach (var ps in plannedStations) if (ps.Write) stationRecords.Add(ps.Station);
                    foreach (var pp in plannedPlatforms)
                        if (pp.Write) { platformRecords.Add(pp.Platform); platformEnds[pp.Platform] = pp.Ends; }
                    // signals (#2063 phase 6): the stations' entry and exit, the open line's blocks, OSM's in their place
                    var signalEdges = new List<RailSignals.Edge>();
                    foreach (var pp in plannedPlatforms)
                        for (int k = 0; k < pp.Platform.Edges.Length && k < pp.Ends.Length; k++)
                        {
                            var (ax, az, bx, bz) = pp.Ends[k];
                            signalEdges.Add(new RailSignals.Edge(pp.Platform.StationId, pp.Platform.Edges[k].TrackId,
                                new Vec2(west + ax, north - az), new Vec2(west + bx, north - bz), pp.Platform.Edges[k].Ref));
                        }
                    foreach (var ps in RailSignals.Plan(switchTracks, switchNodes, signalEdges, inputs.RailSignals,
                                 (q, h) => ((float)(q.X - west), (float)h, (float)(north - q.Y)), q => block.Contains(Plane.TileAt(q.X, q.Y)), netStats.RailSignals))
                        if (ps.Write) railSignalRecords.Add(ps.Signal);
                }
                if (catenaryRails.Count > 0)
                {
                    // off the roads (not the rail lines: a centre mast stands between its tracks) and off every bike path (the user)
                    var roads = result.Ribbons.Where(r => result.Network.Links[r.LinkId].Tag is not Source { Segment.Class: RoadClass.Railway });
                    var off = new PriorityPlanner.Clearance(roads, result.Junctions);
                    var onPath = BikePaths(output, streetPieces, 0.3);
                    CatenaryPlanner.Plan(catenaryRails, railTracks, buildings.Contains, q => off.IsClear(q, 0.3) && !onPath(q), catenarySupports, catenaryWires,
                        netStats.Catenary);
                    // the trolleybus pairs across the junction cores (#1107): the lines' moves, frogs, crossings
                    TrolleyJunctions.Connect(catenaryRails, trolleyRoutes.Count > 0 ? trolleyRoutes : null, catenarySupports, catenaryWires, netStats.Catenary);
                }

                foreach (var junction in result.Junctions)
                {
                    var home = Plane.TileAt(junction.Centre.X, junction.Centre.Y);
                    if (!block.Contains(home) || !wanted.Contains(home)) continue;

                    netStats.TurnLanes.TightCorners += junction.TightCorners.Count;   // #700
                    var record = ToJunction(junction, result.Network, home);
                    if (record is null) continue;

                    if (!caps.TryGetValue(home, out var list)) caps[home] = list = new List<RoadJunction>();
                    list.Add(record);
                    capOf[junction.NodeId] = (home, record);
                    junctionCount++;
                }

                // what the junction planner reads and writes on (#818): the block's streets and the band's
                var layoutSegmentOf = new Dictionary<int, (RoadSegment Segment, TileId Tile, RoadSegment Painted)>(segmentOf);
                foreach (var (link, so) in bandSegmentOf) layoutSegmentOf[link] = so;
                var layoutOutput = new Dictionary<TileId, List<RoadSegment>>(output);
                foreach (var (t, list) in bandOutput) layoutOutput[t] = list;
                var layoutStation = new Dictionary<int, (double Station, bool Start, bool End)>(paintStation);
                foreach (var (link, at) in bandStation) layoutStation[link] = at;

                var bikeBetween = new List<(RoadSegment Segment, bool Right, (double From, double To) Along)>();
                var stripOwners = new Dictionary<RoadAreaProp, RoadSegment>(ReferenceEqualityComparer.Instance);
                // a street side at a link's end as its street was planned (#406: a corner beside a sidewalk or path)
                RoadSide StreetSideAt(int linkId, LinkEnd end, bool right)
                {
                    if (!segmentOf.TryGetValue(linkId, out var so)) return default;
                    var ends = streetPieces.TryGetValue(so.Item1, out var cut) && cut.Count > 0 ? cut : [so.Item1];
                    var piece = end == LinkEnd.Start ? ends[0] : ends[^1];
                    return right ? piece.Attributes.Right : piece.Attributes.Left;
                }
                // ... as the street runs up to the junction (#818: the planner's normal section): past a stub the street planner left at
                // its end (a side cut for today's cap or a line close by), the first piece reaching EndStub out
                RoadSide StreetSideOf(int linkId, LinkEnd end, bool right)
                {
                    if (!layoutSegmentOf.TryGetValue(linkId, out var so)) return default;
                    var ends = streetPieces.TryGetValue(so.Item1, out var cut) && cut.Count > 0 ? cut : [so.Item1];
                    double gone = 0;
                    for (int p = 0; p < ends.Count; p++)
                    {
                        var piece = end == LinkEnd.Start ? ends[p] : ends[^(p + 1)];
                        gone += RoadPaintGeometry.Length(piece.Points);
                        if (gone > EndStub || p == ends.Count - 1) return right ? piece.Attributes.Right : piece.Attributes.Left;
                    }
                    return default;
                }
                // ... as it will reach the mouth (#711): a path stopping within CrossingLookIn of it is carried on to it (PathsToMouth),
                // so a crosswalk laid before that crosses it too
                RoadSide StreetSideToMouth(int linkId, LinkEnd end, bool right)
                {
                    if (!segmentOf.TryGetValue(linkId, out var so)) return default;
                    var ends = streetPieces.TryGetValue(so.Item1, out var cut) && cut.Count > 0 ? cut : [so.Item1];
                    double gap = 0;
                    for (int p = 0; p < ends.Count && gap <= CrossingLookIn; p++)
                    {
                        var piece = end == LinkEnd.Start ? ends[p] : ends[^(p + 1)];
                        var side = right ? piece.Attributes.Right : piece.Attributes.Left;
                        if (side.HasTrack) return p == 0 ? side : side with { ShiftStartCm = 0, ShiftEndCm = 0 };
                        gap += RoadPaintGeometry.Length(piece.Points);
                    }
                    return StreetSideAt(linkId, end, right);
                }
                // ... d metres out from that end along the street (#1879: the junction planner keeps room for its sidewalk all along
                // a transition, not only at the mouth)
                RoadSide StreetSideAlong(int linkId, LinkEnd end, bool right, double d)
                {
                    if (!layoutSegmentOf.TryGetValue(linkId, out var so)) return default;
                    var ends = streetPieces.TryGetValue(so.Item1, out var cut) && cut.Count > 0 ? cut : [so.Item1];
                    double gone = 0;
                    for (int p = 0; p < ends.Count; p++)
                    {
                        var piece = end == LinkEnd.Start ? ends[p] : ends[^(p + 1)];
                        gone += RoadPaintGeometry.Length(piece.Points);
                        if (gone > d || p == ends.Count - 1) return right ? piece.Attributes.Right : piece.Attributes.Left;
                    }
                    return default;
                }
                BuildProgress.Enter(BuildProgress.Stage.Plan);
                var layouts = options.NewJunctions
                    ? PlanAndMerge(priority, result, layoutSegmentOf, layoutOutput, block, wanted, nearJunctions, rings, grids, buildings, StreetSideOf, overlay, restrictions, crossingNodes, netStats.Merge, StreetSideAlong)
                    : null;
                if (layouts is not null && options.KeepPlans) netStats.Layouts.AddRange(layouts.Where(p => !p.Beyond));
                // the junctions the planner writes (#818 phase 3): the old passes lay out the others only
                var writtenNodes = layouts is not null && options.WriteJunctions ? WritableLayouts(layouts, result, layoutSegmentOf, netStats.LayoutWrite) : [];
                var oldPriority = WithoutWritten(priority, writtenNodes);
                // (WHYDBG=1: what the old passes still lay: nodes the planner never plans, under three car roads)
                if (Environment.GetEnvironmentVariable("WHYDBG") is not null)
                    Console.WriteLine("[old passes] " + string.Join(", ", oldPriority.Plans.Where(p => block.Contains(Home(p.Junction)) && wanted.Contains(Home(p.Junction)))
                        .GroupBy(p => $"{p.Plan.Kind} of {p.Plan.Arms.Count(a => InfoOf(result.Network.Links[a.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class))} car arms")
                        .OrderByDescending(g => g.Count()).Select(g => $"{g.Key} {g.Count()}")));
                // the written cores' car paths: no old-layout sign stands on one (#1929)
                var carPaths = layouts is null ? null : new CarPaths(layouts.Where(p => writtenNodes.Contains(p.Node)));
                EmitPriority(oldPriority, result, block, wanted, grids, buildings, paint, signs, netStats.Priority, carPaths);
                EmitPxos(plans, crossingNodes, block, wanted, signs, netStats.Priority);   // #2231
                var openings = new List<PocketOpening>();
                var townArcs = new Dictionary<(int Node, int Arm), CornerArc>();
                var pendingGuides = new List<(TileId Home, RoadPaint Guide, Widening Exit, int Node, int ExitArm)>();   // through guides, drawn past an island only (#711)
                PlanStopBacks(oldPriority, result.Network, StreetSideAt, crossingNodes);   // the cars' stop lines behind crosswalks (#711)
                var pockets = EmitTurnLanes(oldPriority, result, segmentOf, output, block, wanted, grids, buildings, paint, islands, signs,
                    bikeBetween, stripOwners, netStats.TurnLanes, StreetSideAt, openings, townArcs, overlay, restrictions, crossingNodes, pendingGuides);
                // what the pocket layout built, beside each plan (#818: the planner's report compares them)
                foreach (var jp in layouts ?? [])
                    foreach (var a in jp.Arms)
                        if (pockets.TryGetValue((jp.Node, a.Arm), out var placedHere))
                            (a.BuiltLeft, a.BuiltRight) = (placedHere.Left, placedHere.Right);
                var openingsOf = openings.GroupBy(o => o.Segment, ReferenceEqualityComparer.Instance)
                    .ToDictionary(g => (RoadSegment)g.Key!, g => g.ToList(), ReferenceEqualityComparer.Instance);
                // the bike side of a link's end piece (#351): its separated path, else its painted lane
                RoadSide BikeSideAt(int linkId, LinkEnd end, bool right)
                {
                    if (!segmentOf.TryGetValue(linkId, out var so)) return default;
                    var (whole, _, painted) = so;
                    var ends = streetPieces.TryGetValue(whole, out var cut) && cut.Count > 0 ? cut : [whole];
                    var piece = end == LinkEnd.Start ? ends[0] : ends[^1];
                    var side = right ? piece.Attributes.Right : piece.Attributes.Left;
                    if (side.HasTrack) return side;
                    var lane = right ? painted.Attributes.Right : painted.Attributes.Left;
                    return lane.HasLane ? lane : default;
                }
                // the plans settle layout (a) or (b) of each right pocket beside a bike lane (#351) before
                // the pockets' paint and the lane records (#353) read it
                var stopsAt = new Dictionary<(int Link, LinkEnd End), double>();
                var signalPlans = new Dictionary<int, (SignalPlan Plan, int[] PlanArm)>();
                EmitSignals(oldPriority, result, pockets, BikeSideAt, block, wanted, paint, signalRecords, cantons, field, buildings, islands, signs, netStats.Signals,
                    approachRecords, restrictions, netStats.Lanes, stopsAt, signalPlans, StreetSideAt, crossingNodes);
                netStats.Signals.DataCrossings += EmitDataCrossings(oldPriority, result, pockets, crossingNodes, block, wanted, paint, islands, netStats.Signals, StreetSideToMouth);
                // the islands are known now (the lights' and the refuges): a through guide only where it keeps off one (#711, the user's rule)
                // ... and none where a left-turn guide already leads into the same exit (#711, the user's rule)
                foreach (var (home, guide, exit, guideNode, exitArm) in pendingGuides)
                    if (exit.HasIsland && !oldPriority.LeftGuideInto.Contains((guideNode, exitArm))) { Get(paint, home).Add(guide); netStats.TurnLanes.ThroughGuides++; }
                EmitRightLanes(pockets, paint, bikeBetween, netStats.TurnLanes);
                EmitPocketApproaches(oldPriority, result, pockets, approachRecords, restrictions, netStats.Lanes);

                // now the streets are cut into their sidewalk pieces (#119); a side that would stand on
                // a turn lane's widening (#123) moves out past it (#120): its own street's widenings
                // only (#351: at a signalised junction an arm's widening reaches the next arm's corner)
                var finalPieces = new Dictionary<RoadSegment, List<RoadSegment>>(ReferenceEqualityComparer.Instance);
                var stripsOf = new Dictionary<RoadSegment, List<RoadAreaProp>>(ReferenceEqualityComparer.Instance);
                foreach (var (strip, owner) in stripOwners)
                    (stripsOf.TryGetValue(owner, out var owned) ? owned : stripsOf[owner] = new()).Add(strip);
                var linkOfSegment = new Dictionary<RoadSegment, int>(ReferenceEqualityComparer.Instance);
                foreach (var (link, so) in segmentOf) linkOfSegment[so.Item1] = link;
                foreach (var (tileId, list) in output)
                {
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        bool cut = openingsOf.TryGetValue(list[i], out var opened);
                        if (!streetPieces.TryGetValue(list[i], out var pieces) && !cut) continue;
                        pieces ??= [list[i]];
                        var strips = stripsOf.TryGetValue(list[i], out var own) ? own : null;
                        var final = strips is null ? pieces : pieces.SelectMany(x => ShiftOffPavement(x, strips, netStats.Bikes)).ToList();
                        // a gap in the grass where a left-turn pocket opens, for cyclists to reach it (#352)
                        if (cut) final = CutVerges(list[i], tileId, final, opened!, netStats.Bikes);
                        // a path stopped a few metres short of a junction's mouth goes on to it (#700, the user's rule): it reaches
                        // the road it crosses before its crossing starts
                        if (linkOfSegment.TryGetValue(list[i], out var pathLink))
                            final = PathsToMouth(final, EndsAtJunction(result.Network, result.Network.Links[pathLink].StartNode),
                                EndsAtJunction(result.Network, result.Network.Links[pathLink].EndNode));
                        finalPieces[list[i]] = final;
                        list.RemoveAt(i);
                        list.InsertRange(i, final);
                    }
                }
                // ... and the band's, as far as the planner's junctions read them (no pocket of the old layout cuts them here)
                foreach (var (link, so) in bandSegmentOf)
                {
                    var list = bandOutput[so.Item2];
                    int i = list.FindIndex(x => ReferenceEquals(x, so.Item1));
                    if (i < 0 || !streetPieces.TryGetValue(so.Item1, out var final)) continue;
                    final = PathsToMouth(final, EndsAtJunction(result.Network, result.Network.Links[link].StartNode), EndsAtJunction(result.Network, result.Network.Links[link].EndNode));
                    finalPieces[so.Item1] = final;
                    list.RemoveAt(i);
                    list.InsertRange(i, final);
                }
                CollectStreetLines(result.Network, segmentOf, finalPieces, overlay, inputs.Streets, streetLines);   // #2242

                // the junction planner's junctions written (#818 phase 3): cores, trims, transitions and their paint
                BuildProgress.Enter(BuildProgress.Stage.Junctions);
                if (layouts is not null && writtenNodes.Count > 0)
                    WriteLayouts(layouts, writtenNodes, result, layoutSegmentOf, finalPieces, layoutOutput, capOf, caps, writtenCaps, paint, layoutStation,
                        transitionsOf, islands, signs, signalRecords, approachRecords, cantons, netStats.Signals, netStats.LayoutWrite, coreCorners, pathEnds, bikeBridges, pathsOf, t => block.Contains(t) && wanted.Contains(t), buildings,
                        inputs.Gantries);
                // the explicit cross sections' streets (#2113): what the transitions left of them, each piece a section of its own
                var explicitPieces = new List<(TileId Key, RoadTransition T, RoadSegment Piece, ExplicitSection X)>();
                WriteExplicitStreets(output, finalPieces, transitionsOf, paint, netStats.Explicit, explicitPieces);
                ExplicitIslands(explicitPieces, islands, netStats.Explicit);   // their raised medians (#2439)
                // the tram stops' signs beside their tracks (#1057), where the preprocessor found stops (--tram-stops)
                var tramFeet = new List<Vec2>();
                if (tramStops.Count > 0)
                {
                    // their boarding platforms (#2071) clear of every car carriageway and junction core and of buildings
                    var cars = new PriorityPlanner.Clearance(result.Ribbons.Where(r => result.Network.Links[r.LinkId].Tag is Source src && PriorityPlanner.IsCarRoad(src.Segment.Class)),
                        result.Junctions);
                    EmitTramStops(tramStops, new TramNet(result), block, signs, netStats.LayoutWrite, islands, q => cars.IsClear(q, 0.1) && !buildings.Contains(q), tramFeet);
                }
                // the timetabled lines' stops (#2064): their totems, shelters, benches and bins on the sidewalk (#2071), where the
                // preprocessor wrote lines (--transit); the sidewalk read off the street's final piece at the stop
                if (busStops.Count > 0)
                {
                    RoadSide StopSideAt(int linkId, Vec2 at, bool right)
                    {
                        if (!segmentOf.TryGetValue(linkId, out var so) || result.Network.Links[linkId].Tag is not Source src) return default;
                        var pieces = streetPieces.TryGetValue(so.Item1, out var cut) && cut.Count > 0 ? cut : [so.Item1];
                        double along = src.AlongOf(at), gone = 0;
                        foreach (var piece in pieces)
                        {
                            gone += RoadPaintGeometry.Length(piece.Points);
                            if (gone >= along) return right ? piece.Attributes.Right : piece.Attributes.Left;
                        }
                        return right ? pieces[^1].Attributes.Right : pieces[^1].Attributes.Left;
                    }
                    EmitStops(busStops, result, block, signs, StopSideAt, buildings.Contains, paint, netStats.LayoutWrite);
                }
                // the motorway signs round the interchanges (#2196), where the preprocessor found sites (motorway_signs.tsv)
                EmitMotorwaySigns(motorwaySites, result, block, motorwaySigns, cantons, netStats.MotorwaySigns, exitSigns);
                // kerbside parking (#2258): every parking strip of the explicit streets cut into bays, clear of the crosswalks and stops
                // (#2514) clear of what every block plans alike round the strips, never only of what this one wrote
                var kerbClear = KerbClearSites(explicitPieces, layouts, priority, crossingNodes, paint, busStops, result, tramFeet, netStats.Kerb, Writes);
                CutKerbBays(explicitPieces, kerbClear, paint, field, kerbBays, netStats.Kerb, corralSites, Writes);
                // the tram beds the walkers' crossings at lights cross, paved under them (#1179)
                PaveTrackCrossings(output, signalRecords, paint, rails, netStats.LayoutWrite);

                // the paths' paint on their final pieces, and the crossings at the junctions (#120)
                var linkOf = new Dictionary<RoadSegment, int>(ReferenceEqualityComparer.Instance);
                foreach (var (link, so) in segmentOf) linkOf[so.Item1] = link;
                foreach (var (segment, tileId, station, start, end) in lanePaint)
                {
                    var pieces = finalPieces.TryGetValue(segment, out var cut) ? cut : [segment];
                    // layout (b) of a right-turn pocket (#351): along its reach the pocket painted the bike lane
                    var between = bikeBetween.Where(b => ReferenceEquals(b.Segment, segment)).ToList();
                    // at traffic lights the approach's lane stops at the stop line, solid over the
                    // TurnSolid metres before it (#406): (segment metres, right side, stop line, solid from)
                    var stops = new List<(bool Right, double Stop, double Solid)>();
                    double total = pieces.Sum(x => RoadPaintGeometry.Length(x.Points));
                    if (linkOf.TryGetValue(segment, out int linkId))
                    {
                        if (stopsAt.TryGetValue((linkId, LinkEnd.End), out double atEnd)) stops.Add((true, total - atEnd, total - atEnd - TurnSolid));
                        if (stopsAt.TryGetValue((linkId, LinkEnd.Start), out double atStart)) stops.Add((false, atStart, atStart + TurnSolid));
                    }
                    double s = station;
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        double length = RoadPaintGeometry.Length(pieces[i].Points), mid = s - station + length * 0.5;
                        bool Inside(bool right) => between.Any(b => b.Right == right && mid > b.Along.From && mid < b.Along.To);
                        var into = Get(paint, tileId);
                        int before = into.Count;
                        // a transition's piece (#818): its own paint has the bike lanes
                        if (pieces[i].Attributes.Has(RoadAttrFlags.InTransition)) { s += length; continue; }
                        PaintEmitter.BikeLanes(pieces[i], s, into, i == 0 && start, i == pieces.Count - 1 && end,
                            skipLeft: Inside(false), skipRight: Inside(true), tile: tileId);
                        foreach (var (right, stop, solid) in stops)
                            BikeLaneToStop(into, before, pieces[i], right, stop - (s - station), solid - (s - station));
                        // an exit's bike lane starts where the left-turn guides leave it (#711): the left side at a link's end,
                        // the right side at its start
                        if (linkOf.TryGetValue(segment, out int exitLink))
                        {
                            if (_exitBikeFrom?.TryGetValue((exitLink, LinkEnd.End), out double fromEnd) == true)
                                BikeLaneFrom(into, before, pieces[i], right: false, total - fromEnd - (s - station), keepBefore: true);
                            if (_exitBikeFrom?.TryGetValue((exitLink, LinkEnd.Start), out double fromStart) == true)
                                BikeLaneFrom(into, before, pieces[i], right: true, fromStart - (s - station), keepBefore: false);
                        }
                        s += length;
                    }
                }
                // the crossings before the paths' paint: a side carried on to the kerb (#711) cuts back the joining road's side it covers
                var cutBacks = new List<SideCut>();
                _ramps ??= [];
                EmitBikeCrossings(oldPriority, result, segmentOf, finalPieces, pockets, block, wanted, paint, signs, bikeBridges, netStats.Bikes,
                    stopsAt, signalPlans, townArcs, islands, pathEnds, cutBacks);
                foreach (var cutBack in cutBacks) CutBack(cutBack, finalPieces, output, netStats.Bikes);
                // the crossings' kerb ramps (#711), once the pieces are final
                foreach (var ramp in _ramps)
                    if (segmentOf.TryGetValue(ramp.LinkId, out var rampOn))
                        Lower(rampOn.Item1, rampOn.Item2, ramp.Points, ramp.Margin, finalPieces, output, netStats.Bikes);
                _ramps.Clear();
                // the paths' stop lines on their street's final pieces (#711)
                foreach (var (line, linkId, axis, lift) in _pathLines ?? [])
                    if (segmentOf.TryGetValue(linkId, out var lineOn)
                        && PieceHeight(finalPieces.TryGetValue(lineOn.Item1, out var linePieces) && linePieces.Count > 0 ? linePieces : [lineOn.Item1], lineOn.Item2, axis) is float y)
                        for (int k = 1; k < line.Vertices.Length; k += 3) line.Vertices[k] = y + lift;
                _pathLines?.Clear();
                foreach (var (segment, tileId, start, end) in trackPaint)
                    EmitTrackPaint((finalPieces.TryGetValue(segment, out var pieces) ? pieces : [segment]).Where(x => !x.Attributes.Has(RoadAttrFlags.InTransition)).ToList(), start, end, Get(paint, tileId), tileId);
                KerbArcs(oldPriority, townArcs, kerbArcs);
            }

            // car parks (#499): one layout per lot, from the whole polygon, before the tiles are
            // assembled. Needs the final lines (the entrance sits on one) and the ground.
            var parkAreas = new Dictionary<TileId, List<RoadAreaProp>>();
            var parkPoints = new Dictionary<TileId, List<RoadPointProp>>();
            var parkBays = new Dictionary<TileId, List<ParkingBay>>();
            PlanParking(inputs.Parking, block, wanted, output, facades, grids,
                parkAreas, paint, parkPoints, parkBays, parkingStats);

            // (#1660) the block's records in its one frame: whole lines and what lies along them under BlockFrame.Lines, each
            // junction's under its home tile; walls, railings, signs and corners from every line of the block at once, so none
            // of them sees where a tile ends; then cut into the real tiles (TileCut), each in its own frame
            var allSegments = new List<RoadSegment>();
            foreach (var list in output.Values) allSegments.AddRange(list);
            // cableways and watercourses go back exactly as they came in (whole, then cut where they were)
            allSegments.AddRange(passthrough.Where(x => x.Write).Select(x => x.Segment));
            // motorway entrances and exits (#2192): the added lanes, the gores and their lines, on whole lines
            var rampAreas = new List<RoadAreaProp>();
            // ... and the pavement they added, for what stands beside those lines (railings, #2197)
            var exitLanes = new List<RampPlanner.ExitLane>();
            var blockMarkings = MarkingRules.Of(Plane.Rules(BlockFrame.Lines).Markings);   // the block's freeway lines (#2488)
            var rampWidening = RampPlanner.Plan(allSegments, Get(paint, BlockFrame.Lines), rampAreas, paint.Values.ToList(), ramps, exitLanes, blockMarkings);
            PlaceExitSigns(exitSigns, exitLanes, block, motorwaySigns, netStats.MotorwaySigns);   // #2196: 4.62 where the lane starts
            // where a motorway, a branch or a ramp splits in two or two merge, with no lane added: the painted gore (#2244)
            ForkPlanner.Plan(allSegments, Get(paint, BlockFrame.Lines), rampAreas, rampWidening, forks, blockMarkings);
            // (#2451) the added lanes as the carriageway's own pieces, so traffic drives them: after the forks (they read the lanes)
            var laneTransitions = rampWidening.Transitions(allSegments, paint.Values, ramps);
            ramps.PathsMoved += RampLanePaths.Retarget(laneTransitions, allSegments, pathsOf);   // ... and the junction paths onto them
            // ... and where a motorway, expressway or ramp runs on with fewer lanes or more at a plain node, the lane closing or opening
            laneTransitions.AddRange(LaneDrops.Plan(allSegments, Get(paint, BlockFrame.Lines), paint.Values, laneDrops, blockMarkings));
            var allTransitions = Placed(BlockFrame.Lines, transitionsOf.Where(kv => kv.Key != BlockFrame.Band).SelectMany(kv => kv.Value).Concat(laneTransitions).ToList(), allSegments, netStats.LayoutWrite);   // (the band's: planned, never written)
            var allIslands = islands.Values.SelectMany(x => x).ToList();
            var allBridges = bikeBridges.Values.SelectMany(x => x).ToList();
            var allLights = signalRecords.Values.SelectMany(x => x).Select(x => (x.X, x.Z)).ToList();
            foreach (var list in signs.Values) MoveSignsOffPaths(allSegments, list, netStats.Bikes);   // #120
            var walls = new List<RoadLinearProp>();
            if (grids is not null)
            {
                var owners = new List<int>();
                BuildProgress.Enter(BuildProgress.Stage.Corners);
                walls = EmbankmentPlanner.Plan(BlockFrame.Lines, allSegments, (e, n) => SampleGround(grids, e, n), embankments, owners);
                walls.AddRange(RailingPlanner.Plan(BlockFrame.Lines, allSegments, walls, owners, (e, n) => SampleGround(grids, e, n), railings, rampAreas, rampWidening, allTransitions));
            }
            var keyed = new HashSet<TileId> { BlockFrame.Lines };
            foreach (var k in caps.Keys.Concat(paint.Keys).Concat(signs.Keys).Concat(islands.Keys).Concat(signalRecords.Keys).Concat(approachRecords.Keys)
                         .Concat(parkAreas.Keys).Concat(parkPoints.Keys).Concat(parkBays.Keys).Concat(kerbBays.Keys).Concat(pathsOf.Keys).Concat(catenarySupports.Keys)
                         .Concat(catenaryWires.Keys).Concat(bikeBridges.Keys).Concat(coreCorners.Keys).Concat(kerbArcs.Keys).Concat(pathEnds.Keys).Concat(motorwaySigns.Keys))
                if (k != BlockFrame.Band) keyed.Add(k);   // the band's streets and their paint: planned, never written
            var sources = new Dictionary<TileId, RoadTile>();
            foreach (var key in keyed)
            {
                bool lineKey = key == BlockFrame.Lines;
                var junctions = caps.TryGetValue(key, out var j) ? j : new List<RoadJunction>();
                var pointProps = signs.TryGetValue(key, out var sp) ? sp : new List<RoadPointProp>();
                ProfileSigns(pointProps, key);   // #2223: Ontario's STOP for the Swiss yield sign
                PxoMarkings.AddSigns(pointProps);   // #2223: the crossovers' sign assemblies (#2231's props)
                var names = new List<string>();
                if (lineKey) PlaceStreetLook(streetLines, allSegments, junctions, pointProps, names, inputs.Streets, buildings, Plane.Rules(BlockFrame.Lines), netStats.StreetLook);   // #2242
                if (lineKey && Plane.Rules(BlockFrame.Lines).Signs == SignSet.OntarioOtm)
                    PlaceOntarioRampSigns(allSegments, exitLanes, pointProps, names, netStats.StreetLook);   // #2488: ONE WAY, DO NOT ENTER, EXIT, guide signs
                if (parkPoints.TryGetValue(key, out var pp)) pointProps.AddRange(pp);   // boom, kiosk, shelter, P sign (#499)
                var bridges = bikeBridges.TryGetValue(key, out var br) ? br : [];
                var keyPaint = paint.TryGetValue(key, out var kp) ? kp : new List<RoadPaint>();
                rails.ClearTrackZones(keyPaint, BlockFrame.Lines, allLights);
                // the profile's markings (#2223): Ontario's white bike lines and ladder crosswalks; the Swiss tiles unchanged
                PxoMarkings.AddBars(pointProps, keyPaint);   // #2223: the crossovers' ladders, whitened by Finish
                MarkingRules.For(key).Finish(keyPaint);
                PxoMarkings.AddYieldLines(pointProps, keyPaint);   // (their teeth after Finish, which makes junction teeth bars)
                sources[key] = new RoadTile
                {
                    Id = key, Segments = lineKey ? allSegments : [], Junctions = junctions, Names = names,
                    Paint = keyPaint,
                    LinearProps = lineKey ? walls : [],
                    AreaProps = [.. islands.TryGetValue(key, out var isl) ? isl : [],
                        .. Unbridged(key, CornerPlanner.Plan(key, allSegments, junctions, facades, cornerStats, allIslands, kerbArcs.GetValueOrDefault(key), pathEnds.GetValueOrDefault(key), allBridges.Select(x => x.Band), coreCorners.GetValueOrDefault(key), allTransitions, bends: lineKey), allBridges, netStats.Bikes),   // sidewalk corners (#119)
                        .. bridges.Select(x => x.Band),
                        .. lineKey ? rampAreas : [],   // the added lanes and gores (#2192)
                        .. parkAreas.TryGetValue(key, out var pa) ? pa : []],   // car park pad, islands, walks (#499)
                    PointProps = pointProps,
                    Signals = signalRecords.TryGetValue(key, out var sg) ? sg : new List<RoadSignal>(),
                    Approaches = approachRecords.TryGetValue(key, out var ap) ? ap : new List<RoadApproach>(),
                    Parking = [.. parkBays.TryGetValue(key, out var pb) ? pb : [], .. kerbBays.TryGetValue(key, out var kb) ? kb : []],   // #499, #2258
                    Transitions = lineKey ? allTransitions : [],   // #818
                    JunctionPaths = pathsOf.GetValueOrDefault(key) ?? [],   // #818 phase 5: the writer keeps those whose cap the tile holds
                    CatenarySupports = catenarySupports.GetValueOrDefault(key) ?? [],   // #1052
                    CatenaryWires = catenaryWires.GetValueOrDefault(key) ?? [],
                    Switches = lineKey ? switchRecords : [],   // #2063 phase 4
                    Stations = lineKey ? stationRecords : [],   // #2063 phase 5
                    Platforms = lineKey ? platformRecords : [],
                    RailSignals = lineKey ? railSignalRecords : [],   // #2063 phase 6
                    MotorwaySigns = motorwaySigns.GetValueOrDefault(key) ?? [],   // #2196
                };
            }
            BuildProgress.Enter(BuildProgress.Stage.Tiles);
            var finished = TileCut.Cut(sources, frame, Writes, netStats.Cut);
            foreach (var t in finished.Values) KerbBaysLast(t);   // #2258: the lots' bays first, so their slot ordinals never move
            foreach (var t in finished.Values) ResolveSwitchLegs(t);   // #2063 phase 4: each leg's segment in its tile
            foreach (var t in finished.Values) ResolveRailSignals(t);   // #2063 phase 6: each signal's segment, metres along it and facing
            foreach (var (id, t) in finished)   // #2063 phase 5: each platform edge's segment and metres along it in its tile
                ResolvePlatformEdges(t, platformEnds, (float)(frame.West(BlockFrame.Lines) - frame.Real.West(id)), (float)(frame.Real.North(id) - frame.North(BlockFrame.Lines)));
            foreach (var id in block)
            {
                if (!loaded.ContainsKey(id) || !wanted.Contains(id)) continue;
                // a tile read with no roads left in it is still written: the stage's output, empty (as before #1660)
                if (!finished.TryGetValue(id, out var tile)) tile = new RoadTile { Id = id, Segments = [], Flags = RoadTileFlags.Network | RoadTileFlags.Bikes };
                if (inputs.StreetNames is not null) tile.Flags |= RoadTileFlags.StreetNames;   // #2771
                streetStats.Tiles++;
                built.Add(tile);
            }
            return built;
        }

        public Stats Finish(Action<string> log)
        {
            Net.Shifted = shiftAudit.Result();
            log(heightStats.Format());
            log(streetStats.Format());
            log(cornerStats.Format());
            log(embankments.Format());
            log(railings.Format());
            log(ramps.Format().TrimEnd('\n'));
            log(laneDrops.Format());
            log(forks.Format().TrimEnd('\n'));
            log(parkingStats.Format());
            if (inputs.Crossings is { } crossingSpans) log(crossingSpans.SpansReport());
            if (Net.Priority is var sv && (sv.SharedVerticesNoded > 0 || sv.SharedStretchVertices > 0))
                log(string.Create(CultureInfo.InvariantCulture, $"  crossroads on a shared vertex (#2835): {sv.SharedVerticesNoded:N0} cut (blocks and halos count a place more than once), {sv.SharedStretchVertices:N0} vertices on stretches two links share left uncut, shortest piece {sv.ShortestSharedPiece:F1} m"));
            if (_plannerFailures > 0) log($"  junction planner: {_plannerFailures:N0} plans threw on degenerate geometry and fell back (see the [WARN] lines, #1427)");
            return new Stats(tilesRead, TilesWritten, junctionCount, written, dropped,
                overlapBefore, overlapAfter, carriageway, audit.Result(), guarded, Net);
        }
    }

    /// <summary>
    /// The stage's input for one tile: the raw copy if kept, else the chunk dir's tile. A fresh
    /// chunk-dir tile (a region extracted before the raw dir existed) is stashed as raw first, so
    /// the next run has the same input.
    /// </summary>
    internal static (RoadTile? Tile, RawRoads.Key?[]? Keys) LoadInput(string chunkDir, string rawDir, TileId id, bool stash)
    {
        string raw = RawRoads.RoadPath(rawDir, id);
        if (File.Exists(raw))
        {
            RoadTile rawTile;
            using (var stream = File.OpenRead(raw)) rawTile = RoadCodec.Decode(stream);
            return (rawTile, RawRoads.ReadKeys(rawDir, id, rawTile.Segments.Count));
        }

        string path = Path.Combine(chunkDir, RoadFormat.FileName(id));
        if (!File.Exists(path)) return (null, null);
        RoadTile tile;
        using (var stream = File.OpenRead(path)) tile = RoadCodec.Decode(stream);
        if (stash && !RawRoads.IsRewritten(path))
        {
            Directory.CreateDirectory(rawDir);
            File.Copy(path, raw);
        }
        return (tile, null);
    }

    /// <summary>Stations along a piece where a turn lane's widening is measured, metres.</summary>
    private const double WideningStep = 0.5;
    /// <summary>A widening is looked for this far out from the ribbon's edge, in steps of <see cref="WideningProbe"/>.</summary>
    private const double WideningReach = 10.0, WideningProbe = 0.05;
    /// <summary>
    /// The shift may leave the measured widening by this much between two of its breakpoints: more
    /// than a probe step, so the probe's own 5 cm jitter cuts no piece.
    /// </summary>
    private const double WideningTolerance = 0.08;

    /// <summary>
    /// A street piece beside a turn lane's widening (#123's flush <see cref="AreaPropType.Pavement"/>
    /// strips): each side that would stand on it moves out by the widening, its kerb on the strip's
    /// outer edge, instead of being dropped (#120: a bike path, its grass and the sidewalk carry on
    /// round the pocket; #123 used to drop the sidewalk there). The widening is measured every
    /// <see cref="WideningStep"/> out from the ribbon's edge, the piece is cut where it bends (taper
    /// start and end, within <see cref="WideningTolerance"/>), and each part's side carries a linear
    /// shift (<see cref="RoadSide.ShiftStartCm"/>, <see cref="RoadSide.ShiftEndCm"/>).
    /// </summary>
    private static List<RoadSegment> ShiftOffPavement(RoadSegment seg, List<RoadAreaProp> strips, BikePlanner.Stats bikes)
    {
        var a = seg.Attributes;
        static bool Moves(RoadSide s) => s.OuterDm > 0 || s.HasLane;
        if ((!Moves(a.Left) && !Moves(a.Right)) || seg.PointCount < 2) return [seg];
        var p = seg.Points;
        var st = new List<(double S, double X, double Z, double Nx, double Nz)>();
        double travelled = 0, next = 0, lastNx = 0, lastNz = 0;
        for (int i = 0; i + 1 < seg.PointCount; i++)
        {
            double ax = p[i * 3], az = p[i * 3 + 2], dx = p[i * 3 + 3] - ax, dz = p[i * 3 + 5] - az, l = Math.Sqrt(dx * dx + dz * dz);
            if (l < 1e-6) continue;
            double fx = dx / l, fz = dz / l;
            // right of travel, tile-local (x east, z south): (-fz, fx)
            for (; next <= travelled + l + 1e-9; next += WideningStep)
                st.Add((next, ax + fx * (next - travelled), az + fz * (next - travelled), -fz, fx));
            travelled += l;
            (lastNx, lastNz) = (-fz, fx);
        }
        if (st.Count == 0) return [seg];
        if (travelled - st[^1].S > 0.05) st.Add((travelled, p[^3], p[^1], lastNx, lastNz));

        double half = seg.Width * 0.5;
        double[] Widening(bool right)
        {
            var w = new double[st.Count];
            if (!Moves(right ? a.Right : a.Left)) return w;
            double sign = right ? 1 : -1;
            for (int k = 0; k < st.Count; k++)
            {
                var (_, x, z, nx, nz) = st[k];
                // the end stations a hair inside: a strip that ends there would be missed by rounding
                double inward = k == 0 ? WideningProbe : k == st.Count - 1 ? -WideningProbe : 0;
                x += nz * inward; z -= nx * inward;   // forward is (nz, -nx)
                double covered = 0;
                for (double d = WideningProbe; d <= WideningReach; d += WideningProbe)
                {
                    double px = x + nx * sign * (half + d), pz = z + nz * sign * (half + d);
                    if (!strips.Any(strip => InsideArea(strip, px, pz))) break;
                    covered = d;
                }
                // half a probe past the last point found on the strip: its edge lies between
                w[k] = covered > 0 ? covered + WideningProbe * 0.5 : 0;
            }
            return w;
        }
        var left = Widening(false);
        var right = Widening(true);
        if (left.All(w => w == 0) && right.All(w => w == 0)) return [seg];
        if ((left.Any(w => w > 0) && a.Left.HasTrack) || (right.Any(w => w > 0) && a.Right.HasTrack)) bikes.PathsShiftedOffTurnLanes++;

        // breakpoints: where either side's widening stops being a straight ramp
        var keep = new SortedSet<int> { 0, st.Count - 1 };
        void Breaks(double[] w, int i0, int i1)
        {
            int worst = -1;
            double far = WideningTolerance;
            for (int k = i0 + 1; k < i1; k++)
            {
                double t = (st[k].S - st[i0].S) / Math.Max(st[i1].S - st[i0].S, 1e-9);
                double d = Math.Abs(w[k] - (w[i0] + (w[i1] - w[i0]) * t));
                if (d > far) { far = d; worst = k; }
            }
            if (worst < 0) return;
            keep.Add(worst);
            Breaks(w, i0, worst);
            Breaks(w, worst, i1);
        }
        Breaks(left, 0, st.Count - 1);
        Breaks(right, 0, st.Count - 1);

        static ushort Cm(double m) => (ushort)Math.Clamp(Math.Ceiling(m * 100 - 1e-6), 0, ushort.MaxValue);
        RoadSide Shift(RoadSide s, double[] w, int i0, int i1) =>
            !Moves(s) ? s : s with { ShiftStartCm = Cm(w[i0]), ShiftEndCm = Cm(w[i1]) };
        var cuts = keep.ToList();
        var pieces = new List<RoadSegment>(cuts.Count - 1);
        for (int c = 0; c + 1 < cuts.Count; c++)
        {
            int i0 = cuts[c], i1 = cuts[c + 1];
            var points = StreetPlanner.Slice(seg, c == 0 ? 0 : st[i0].S, c + 2 == cuts.Count ? double.PositiveInfinity : st[i1].S);
            if (points.Length < 6) continue;
            // the yield bits belong to the segment's ends (#121)
            var flags = a.Flags;
            if (c > 0) flags &= ~RoadAttrFlags.YieldAtStart;
            if (c + 2 < cuts.Count) flags &= ~RoadAttrFlags.YieldAtEnd;
            pieces.Add(new RoadSegment
            {
                Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = points,
                Attributes = a.Cut(c == 0, c + 2 >= cuts.Count) with { Flags = flags, Left = Shift(a.Left, left, i0, i1), Right = Shift(a.Right, right, i0, i1) },
            });
        }
        return pieces.Count > 0 ? pieces : [seg];
    }

    /// <summary>How long the gap in the grass verge is (#352), along the road, just before the pocket opens.</summary>
    private const double VergeCutM = 4.0;

    /// <summary>
    /// A joining road's side cut back from a junction (#711): <c>Length</c> metres from the segment's end there
    /// (<c>AtEnd</c>) on the drawing's right or left (<c>Right</c>), where a crossing road's side carried on to the kerb covers it.
    /// </summary>
    /// <summary>A street's last piece at most this long (m) is a stub: the planner reads the street's section past it (#818).</summary>
    private const double EndStub = 5.0;

    private sealed record SideCut(RoadSegment Whole, TileId Tile, bool AtEnd, bool Right, double Length, bool Path = false);

    /// <summary>
    /// A crossing's kerb ramp (#711, the user's rule: a walker or rider never meets a vertical kerb): the stretch of an arm's
    /// street between two LV95 points on it whose kerbs are all sloped (<see cref="RoadAttrFlags.LoweredKerbs"/>).
    /// </summary>
    private sealed record KerbRamp(int LinkId, IReadOnlyList<Vec2> Points, double Margin);

    /// <summary>A footpath joining a street's sidewalk does not stop it over this much of its end (m): verge, path and sidewalk (#711).</summary>
    private const double FootpathJoinsSidewalk = 8.0;

    /// <summary>The ramps the crossings ask for while a block is laid out, applied once its pieces are final (#711).</summary>
    [ThreadStatic] private static List<KerbRamp>? _ramps;

    /// <summary>The paths' stop lines laid while a block is laid out: put on their street's final pieces' height (#711).</summary>
    [ThreadStatic] private static List<(RoadPaint Line, int LinkId, Vec2 Axis, float Lift)>? _pathLines;

    /// <summary>The height of a street's final pieces' centreline nearest an LV95 point, null when they have none.</summary>
    private static float? PieceHeight(IReadOnlyList<RoadSegment> pieces, TileId tile, Vec2 p)
    {
        var q = new Vec2(p.X - Plane.West(tile), p.Y - Plane.North(tile));
        double best = double.MaxValue;
        float? y = null;
        foreach (var piece in pieces)
        {
            var v = piece.Points;
            for (int i = 0; i + 1 < piece.PointCount; i++)
            {
                Vec2 a = new(v[i * 3], -v[i * 3 + 2]), b = new(v[i * 3 + 3], -v[i * 3 + 5]);
                var ab = b - a;
                double len2 = ab.Dot(ab), t = len2 < 1e-12 ? 0 : Math.Clamp((q - a).Dot(ab) / len2, 0, 1);
                double d = q.DistanceTo(a + ab * t);
                if (d < best) { best = d; y = v[i * 3 + 1] + (v[i * 3 + 4] - v[i * 3 + 1]) * (float)t; }
            }
        }
        return y;
    }

    /// <summary>
    /// Lowers the kerbs of an arm's street over a ramp's stretch (#711): the final pieces are cut where the stretch starts and
    /// ends (the points projected onto them) and the pieces between get <see cref="RoadAttrFlags.LoweredKerbs"/>; the shift
    /// past a widening and the yield bits carry over, as <see cref="CutBack"/>.
    /// </summary>
    private static void Lower(RoadSegment whole, TileId tile, IReadOnlyList<Vec2> marks, double margin, Dictionary<RoadSegment, List<RoadSegment>> finalPieces,
        Dictionary<TileId, List<RoadSegment>> output, BikePlanner.Stats stats)
    {
        if (!output.TryGetValue(tile, out var tileList)) return;
        var pieces = finalPieces.TryGetValue(whole, out var list) && list.Count > 0 ? list : [whole];
        int first = tileList.IndexOf(pieces[0]);
        if (first < 0 || first + pieces.Count > tileList.Count || !ReferenceEquals(tileList[first + pieces.Count - 1], pieces[^1])) return;
        // where the two points lie along the pieces (tile-local plan, x east, y north)
        double Along(Vec2 p)
        {
            var q = new Vec2(p.X - Plane.West(tile), p.Y - Plane.North(tile));
            double best = double.MaxValue, at = 0, travelled = 0;
            foreach (var piece in pieces)
            {
                var v = piece.Points;
                for (int i = 0; i + 1 < piece.PointCount; i++)
                {
                    Vec2 s = new(v[i * 3], -v[i * 3 + 2]), e = new(v[i * 3 + 3], -v[i * 3 + 5]);
                    var ab = e - s;
                    double len = ab.Length, t = len < 1e-9 ? 0 : Math.Clamp((q - s).Dot(ab) / (len * len), 0, 1);
                    double d = q.DistanceTo(s + ab * t);
                    if (d < best) { best = d; at = travelled + t * len; }
                    travelled += len;
                }
            }
            return best < 25 ? at : double.NaN;
        }
        // the stretch the points project onto, and the margin either side
        var at = marks.Select(Along).Where(x => !double.IsNaN(x)).ToList();
        if (at.Count == 0) return;
        double a0 = at.Min() - margin, a1 = at.Max() + margin;
        var result = new List<RoadSegment>();
        double start = 0;
        bool lowered = false;
        foreach (var piece in pieces)
        {
            double len = RoadPaintGeometry.Length(piece.Points), end = start + len;
            double l0 = Math.Max(0, a0 - start), l1 = Math.Min(len, a1 - start);
            bool sides = piece.Attributes.Left.OuterDm > 0 || piece.Attributes.Right.OuterDm > 0;
            if (l1 - l0 < 0.05 || !sides || piece.Attributes.Has(RoadAttrFlags.LoweredKerbs) || piece.Attributes.Has(RoadAttrFlags.InTransition))
            {
                result.Add(piece);
                start = end;
                continue;
            }
            var parts = new List<(double From, double To, bool Low)>();
            if (l0 > 0.05) parts.Add((0, l0, false));
            parts.Add((l0, len - l1 > 0.05 ? l1 : len, true));
            if (len - l1 > 0.05) parts.Add((l1, len, false));
            for (int k = 0; k < parts.Count; k++)
            {
                var (from, to, low) = parts[k];
                var points = parts.Count == 1 ? piece.Points : StreetPlanner.Slice(piece, from, k + 1 == parts.Count ? double.PositiveInfinity : to);
                if (points.Length < 6) continue;
                var attrs = piece.Attributes;
                var flags = attrs.Flags;
                if (k > 0) flags &= ~RoadAttrFlags.YieldAtStart;
                if (k + 1 < parts.Count) flags &= ~RoadAttrFlags.YieldAtEnd;
                if (low) flags |= RoadAttrFlags.LoweredKerbs;
                // where the walkers cross, the path takes the grass strips' width: the crosswalk cuts through them (#682), and
                // the kerb to the road is the path's sloped one
                RoadSide Part(RoadSide s) => (low && s.HasTrack
                    ? s with { BikeDm = (byte)(s.BikeDm + s.VergeDm + s.BufferDm), VergeDm = 0, BufferDm = 0 } : s) with
                {
                    ShiftStartCm = (ushort)Math.Round(s.ShiftAt(from / len) * 100),
                    ShiftEndCm = (ushort)Math.Round(s.ShiftAt(to / len) * 100),
                };
                result.Add(new RoadSegment
                {
                    Class = piece.Class, Surface = piece.Surface, Flags = piece.Flags, Width = piece.Width, Points = points,
                    Attributes = attrs.Cut(k == 0, k + 1 >= parts.Count) with { Flags = flags, Left = Part(attrs.Left), Right = Part(attrs.Right) },
                });
            }
            lowered = true;
            start = end;
        }
        if (!lowered) return;
        tileList.RemoveRange(first, pieces.Count);
        tileList.InsertRange(first, result);
        finalPieces[whole] = result;
        stats.KerbRamps++;
    }

    /// <summary>
    /// Cuts a joining road's side back (#711, <see cref="SideCut"/>): over its first <c>Length</c> metres from the junction the
    /// side keeps only a painted bike lane (on the carriageway); its grass, path and sidewalk start behind the carried side. The
    /// piece the cut ends in is split there (the shift past a widening and the yield bits carry over, as <see cref="CutVerges"/>).
    /// </summary>
    private static void CutBack(SideCut cut, Dictionary<RoadSegment, List<RoadSegment>> finalPieces, Dictionary<TileId, List<RoadSegment>> output,
        BikePlanner.Stats stats)
    {
        if (!output.TryGetValue(cut.Tile, out var tileList)) return;
        var pieces = finalPieces.TryGetValue(cut.Whole, out var list) && list.Count > 0 ? list : [cut.Whole];
        int first = tileList.IndexOf(pieces[0]);
        if (first < 0 || first + pieces.Count > tileList.Count || !ReferenceEquals(tileList[first + pieces.Count - 1], pieces[^1])) return;
        double total = pieces.Sum(p => RoadPaintGeometry.Length(p.Points));
        double a0 = cut.AtEnd ? total - cut.Length : 0, a1 = cut.AtEnd ? total : cut.Length;
        // what lies on the carriageway stays: a painted bike lane and a bus lane (#1107)
        static RoadSide Bare(RoadSide s) => new RoadSide(Bike: s.HasLane ? s.Bike : BikeKind.None, BikeDm: s.HasLane ? s.BikeDm : (byte)0,
            BusDm: s.HasBusLane ? s.BusDm : (byte)0, BusTravel: s.HasBusLane ? s.BusTravel : (sbyte)0);
        var result = new List<RoadSegment>();
        double start = 0;
        foreach (var piece in pieces)
        {
            double len = RoadPaintGeometry.Length(piece.Points), end = start + len;
            double l0 = Math.Max(0, a0 - start), l1 = Math.Min(len, a1 - start);
            var side = cut.Right ? piece.Attributes.Right : piece.Attributes.Left;
            // a transition's piece (#818) keeps its sides: its TRNS record is drawn, not them
            if (l1 - l0 < 0.05 || side.OuterDm == 0 || piece.Attributes.Has(RoadAttrFlags.InTransition))
            {
                result.Add(piece);
                start = end;
                continue;
            }
            var parts = new List<(double From, double To, bool Cut)>();
            if (l0 > 0.05) parts.Add((0, l0, false));
            parts.Add((l0, len - l1 > 0.05 ? l1 : len, true));
            if (len - l1 > 0.05) parts.Add((l1, len, false));
            for (int k = 0; k < parts.Count; k++)
            {
                var (from, to, isCut) = parts[k];
                var points = parts.Count == 1 ? piece.Points : StreetPlanner.Slice(piece, from, k + 1 == parts.Count ? double.PositiveInfinity : to);
                if (points.Length < 6) continue;
                var a = piece.Attributes;
                var flags = a.Flags;
                if (k > 0) flags &= ~RoadAttrFlags.YieldAtStart;
                if (k + 1 < parts.Count) flags &= ~RoadAttrFlags.YieldAtEnd;
                RoadSide Part(RoadSide s, bool bare) => bare ? Bare(s) : s with
                {
                    ShiftStartCm = (ushort)Math.Round(s.ShiftAt(from / len) * 100),
                    ShiftEndCm = (ushort)Math.Round(s.ShiftAt(to / len) * 100),
                };
                result.Add(new RoadSegment
                {
                    Class = piece.Class, Surface = piece.Surface, Flags = piece.Flags, Width = piece.Width, Points = points,
                    Attributes = a.Cut(k == 0, k + 1 >= parts.Count) with { Flags = flags, Left = Part(a.Left, isCut && !cut.Right), Right = Part(a.Right, isCut && cut.Right) },
                });
            }
            start = end;
        }
        tileList.RemoveRange(first, pieces.Count);
        tileList.InsertRange(first, result);
        finalPieces[cut.Whole] = result;
        stats.SidesCutBack++;
    }

    /// <summary>
    /// Where a left-turn pocket opens beside a separated bike path behind a grass verge (#352; #120
    /// layouts 2, 4, 5), the piece of the approach's right side over the <see cref="VergeCutM"/>
    /// just before that point (upstream) loses its verge: the path takes the verge's width, so the
    /// bands outside stay where they were, and the kerb to the carriageway is the path's sloped
    /// kerb (ASTRA "A") a cyclist rides over to cross into the pocket. Layouts without a verge (1,
    /// 3) have that kerb already. The pieces are consecutive slices of <paramref name="whole"/>;
    /// the shift past a widening (#120) and the yield bits (#121) carry over.
    /// </summary>
    /// <param name="bikes">Null for a halo tile: cut alike, counted by its own block.</param>
    private static List<RoadSegment> CutVerges(RoadSegment whole, TileId tile, List<RoadSegment> pieces, List<PocketOpening> openings, BikePlanner.Stats? bikes)
    {
        double total = RoadPaintGeometry.Length(whole.Points);
        foreach (var opening in openings)
        {
            bool right = opening.AtEnd;   // the approach drives toward the end: its right is the drawing's right
            double d0 = opening.FromMouth, d1 = opening.FromMouth + VergeCutM;
            double a0 = opening.AtEnd ? total - d1 : d0, a1 = opening.AtEnd ? total - d0 : d1;
            if (a0 < 0.5 || a1 > total - 0.5) { if (bikes is not null) bikes.VergeCutsRejected++; continue; }
            var result = new List<RoadSegment>();
            double start = 0;
            bool cut = false;
            foreach (var piece in pieces)
            {
                double len = RoadPaintGeometry.Length(piece.Points), end = start + len;
                var side = right ? piece.Attributes.Right : piece.Attributes.Left;
                double l0 = Math.Max(0, a0 - start), l1 = Math.Min(len, a1 - start);
                // the gap may span two pieces; a sliver where one ends is no overlap
                if (l1 - l0 < 0.5 || !side.HasTrack || side.VergeDm == 0)
                {
                    result.Add(piece);
                    start = end;
                    continue;
                }
                var parts = new List<(double From, double To, bool Cut)>();
                if (l0 > 0.05) parts.Add((0, l0, false));
                parts.Add((l0, l1, true));
                if (len - l1 > 0.05) parts.Add((l1, len, false));
                for (int k = 0; k < parts.Count; k++)
                {
                    var (from, to, isCut) = parts[k];
                    var points = StreetPlanner.Slice(piece, from, k + 1 == parts.Count ? double.PositiveInfinity : to);
                    if (points.Length < 6) continue;
                    var a = piece.Attributes;
                    var flags = a.Flags;
                    if (k > 0) flags &= ~RoadAttrFlags.YieldAtStart;
                    if (k + 1 < parts.Count) flags &= ~RoadAttrFlags.YieldAtEnd;
                    RoadSide Part(RoadSide s, bool open) => s with
                    {
                        ShiftStartCm = (ushort)Math.Round(s.ShiftAt(from / len) * 100),
                        ShiftEndCm = (ushort)Math.Round(s.ShiftAt(to / len) * 100),
                        VergeDm = open ? (byte)0 : s.VergeDm,
                        BikeDm = open ? (byte)Math.Min(255, s.BikeDm + s.VergeDm) : s.BikeDm,
                    };
                    result.Add(new RoadSegment
                    {
                        Class = piece.Class, Surface = piece.Surface, Flags = piece.Flags, Width = piece.Width, Points = points,
                        Attributes = a.Cut(k == 0, k + 1 >= parts.Count) with
                        {
                            Flags = flags,
                            Left = Part(a.Left, isCut && !right),
                            Right = Part(a.Right, isCut && right),
                        },
                    });
                }
                if (!cut && bikes is not null && bikes.VergeCutsAt.Count < 3)
                {
                    var mid = StreetPlanner.Slice(piece, (l0 + l1) * 0.5, (l0 + l1) * 0.5 + 0.01);
                    if (mid.Length >= 3)
                        bikes.VergeCutsAt.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                            $"{Plane.West(tile) + mid[0]:F0},{Plane.North(tile) - mid[2]:F0}"));
                }
                cut = true;
                start = end;
            }
            if (cut && bikes is not null) bikes.VergeCuts++;
            pieces = result;
        }
        return pieces;
    }

    /// <summary>A side without its painted bike lane.</summary>
    private static RoadSide NoLane(RoadSide s) => s.Bike == BikeKind.Lane ? s with { Bike = BikeKind.None, BikeDm = 0 } : s;

    private static bool InsideArea(RoadAreaProp prop, double x, double z)
    {
        var v = prop.Vertices;
        for (int t = 0; t + 2 < prop.Indices.Length; t += 3)
        {
            int i0 = prop.Indices[t] * 3, i1 = prop.Indices[t + 1] * 3, i2 = prop.Indices[t + 2] * 3;
            double d1 = (x - v[i1]) * (v[i0 + 2] - v[i1 + 2]) - (v[i0] - v[i1]) * (z - v[i1 + 2]);
            double d2 = (x - v[i2]) * (v[i1 + 2] - v[i2 + 2]) - (v[i1] - v[i2]) * (z - v[i2 + 2]);
            double d3 = (x - v[i0]) * (v[i2 + 2] - v[i0 + 2]) - (v[i2] - v[i0]) * (z - v[i0 + 2]);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            if (!(neg && pos)) return true;
        }
        return false;
    }

    /// <summary>How far out from a mouth its approach road gets the bore's width.</summary>
    private const double RampShoulderReach = 60.0;

    /// <summary>
    /// A tunnel's approach road (#119): an at-grade piece running out of a mouth along its axis
    /// (within 30 deg, within 1.5 m of the axis, up to <see cref="RampShoulderReach"/>) gets flush
    /// paved shoulders out to the bore's half width (<c>SidewalkDm</c>, no kerb). The road blend
    /// levels the ground across them and the ramp's walls (#125) stand at their edge, in line with
    /// the bore's walls; on a 2.2 m divided carriageway into a 6 m bore they stood inside the mouth.
    /// </summary>
    private static RoadSegment RampShoulders(RoadSegment seg, TileId id, List<(Vec2 At, Vec2 Out, double Half)> mouths)
    {
        if (!RoadEmbankment.IsAtGrade(seg) || seg.Class > RoadClass.Lane || seg.PointCount < 2) return seg;
        var p = seg.Points;
        var a = new Vec2(Plane.West(id) + p[0], Plane.North(id) - p[2]);
        var b = new Vec2(Plane.West(id) + p[^3], Plane.North(id) - p[^1]);
        var heading = b - a;
        if (heading.Length < 1e-6) return seg;
        heading = heading / heading.Length;
        foreach (var (at, dir, half) in mouths)
        {
            if (Math.Abs(heading.Dot(dir)) < 0.866) continue;
            bool on = false;
            foreach (var q in new[] { a, b, (a + b) * 0.5 })
            {
                var d = q - at;
                double along = d.Dot(dir), lateral = Math.Abs(d.Cross(dir));
                if (along >= -1 && along <= RampShoulderReach && lateral <= 1.5) { on = true; break; }
            }
            if (!on) continue;
            byte shoulder = (byte)Math.Clamp(Math.Round((half - seg.Width * 0.5) * 10), 0, 255);
            if (shoulder == 0) return seg;
            var attr = seg.Attributes;
            RoadSide Widen(RoadSide s) => s.SidewalkDm >= shoulder ? s : s with { SidewalkDm = shoulder, KerbCm = 0 };
            return new RoadSegment
            {
                Class = seg.Class, Surface = seg.Surface, Flags = seg.Flags, Width = seg.Width, Points = seg.Points,
                Attributes = attr with { Left = Widen(attr.Left), Right = Widen(attr.Right) },
            };
        }
        return seg;
    }

    /// <summary>
    /// A tram line (at grade) in a town: its track lies in paving, not on ballast (#119). Judged
    /// at the middle of the piece by the urban field the streets are lowered by.
    /// </summary>
    private static bool IsTownTram(RoadSegment rail, List<Vec2> plan, UrbanField field)
    {
        if (rail.Class != RoadClass.Railway || (rail.Flags & RoadFlags.Tramway) == 0 || plan.Count < 2
            || (rail.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0) return false;
        var mid = plan[plan.Count / 2];
        return field.Density(mid.X, mid.Y) >= UrbanField.UrbanAt;
    }

    /// <summary>The carriageways traffic drives and orients (<c>Traffic.IsCarRoad</c>), divided ones only.</summary>
    public static bool IsDividedCarRoad(RoadSegment s) =>
        (s.Flags & RoadFlags.Divided) != 0 && (s.Flags & RoadFlags.Stairs) == 0
        && s.Class is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp or RoadClass.Major
            or RoadClass.Road or RoadClass.Minor or RoadClass.Lane;

    private static byte[] Encode(RoadTile tile)
    {
        using var ms = new MemoryStream();
        RoadCodec.Encode(tile, ms);
        return ms.ToArray();
    }

    private static long DeflatedLength(ReadOnlySpan<byte> bytes)
    {
        using var ms = new MemoryStream();
        using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true)) deflate.Write(bytes);
        return Math.Min(ms.Length, bytes.Length);
    }

    /// <summary>Decodes the tile again: every paint primitive must come back as drawn (geometry within its 0.5 mm rounding).</summary>
    private static void CheckPaint(NetworkStats st, RoadTile tile, byte[] bytes)
    {
        if (tile.Paint.Count == 0) return;
        RoadTile back;
        using (var ms = new MemoryStream(bytes)) back = RoadCodec.Decode(ms);
        var segments = new HashSet<RoadSegment>(tile.Segments, ReferenceEqualityComparer.Instance);
        var paint = RoadCodec.PaintInFileOrder(tile);   // a transition's lines (#818) come back after the rest
        for (int i = 0; i < paint.Count; i++)
        {
            var a = paint[i];
            bool reference = (a.Segment is { } seg && segments.Contains(seg)) || (a.Transition is { } tr && tile.Transitions.Contains(tr));
            if (reference) st.PaintRefs++; else st.PaintGeometry++;
            var b = i < back.Paint.Count ? back.Paint[i] : null;
            bool same = b is not null && b.Type == a.Type && b.Width == a.Width && b.Dash == a.Dash && b.Gap == a.Gap
                && b.Rgba == a.Rgba && b.Vertices.Length == a.Vertices.Length && b.Indices.SequenceEqual(a.Indices)
                && (reference ? b.Vertices.AsSpan().SequenceEqual(a.Vertices)
                    : a.Vertices.Zip(b.Vertices).All(x => Math.Abs(x.First - x.Second) <= 6e-4f));
            if (!same) st.PaintMismatch++;
        }
    }

    /// <summary>Splits the encoded tile at its v3 section boundaries for the per-part table.</summary>
    private static void CountParts(NetworkStats st, RoadTile tile, byte[] bytes)
    {
        void Add(string key, ReadOnlySpan<byte> part)
        {
            st.Parts.TryGetValue(key, out var v);
            st.Parts[key] = (v.Raw + part.Length, v.Deflated + DeflatedLength(part));
        }
        int at = RoadFormat.HeaderSize + tile.Segments.Sum(s => 12 + s.Points.Length * 4)
            + tile.Junctions.Sum(j => 8 + j.Vertices.Length * 4 + j.Indices.Length * 2);
        Add("v2", bytes.AsSpan(0, at));
        uint count = BitConverter.ToUInt32(bytes, at);
        at += 4;
        for (uint i = 0; i < count; i++)
        {
            string tag = System.Text.Encoding.ASCII.GetString(bytes, at, 4);
            int length = BitConverter.ToInt32(bytes, at + 4);
            Add(tag, bytes.AsSpan(at, 8 + length));
            at += 8 + length;
        }
    }

    private static void Count(NetworkStats st, RoadTile tile, byte[] bytes)
    {
        st.Bytes += bytes.Length;
        if (bytes.Length > st.MaxBytes) { st.MaxBytes = bytes.Length; st.MaxBytesTile = $"{tile.Id.E}_{tile.Id.N}"; }
        // what ChunkStreamer sends: deflate, Fastest (AssetStream.TryCompress)
        using (var ms = new MemoryStream())
        {
            using (var deflate = new DeflateStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                deflate.Write(bytes);
            st.DeflatedBytes += Math.Min(ms.Length, bytes.Length);
        }
        CountParts(st, tile, bytes);
        CheckPaint(st, tile, bytes);
        if ((tile.Flags & RoadTileFlags.Osm) != 0) st.OsmTiles++;
        st.Paint.Add(tile);

        foreach (var seg in tile.Segments)
        {
            if (seg.Class > RoadClass.Square) continue;   // roads only: no rail, water, walls, ropeways
            double km = 0;
            for (int i = 3; i < seg.Points.Length; i += 3)
            {
                double dx = seg.Points[i] - seg.Points[i - 3], dz = seg.Points[i + 2] - seg.Points[i - 1];
                km += Math.Sqrt(dx * dx + dz * dz) / 1000;
            }
            var a = seg.Attributes;
            st.Roads++; st.RoadKm += km;
            if (a.OneWay != 0) { st.OneWay++; st.OneWayKm += km; }
            if (IsDividedCarRoad(seg)) { st.Divided++; if (a.OneWay != 0) st.DividedResolved++; }
            if (a.Has(RoadAttrFlags.Urban)) { st.Urban++; st.UrbanKm += km; }
            if (a.Has(RoadAttrFlags.Osm)) { st.Osm++; st.OsmKm += km; }
            if (a.Has(RoadAttrFlags.Roundabout)) st.Roundabout++;
            foreach (var side in (ReadOnlySpan<RoadSide>)[a.Left, a.Right])
            {
                if (side.HasLane) { st.Bikes.LaneSideKm += km; if (a.Has(RoadAttrFlags.Urban)) st.Bikes.UrbanLaneSideKm += km; }
                st.Bikes.TrackSideKm[LayoutOf(side)] += side.HasTrack ? km : 0;
            }
        }
        st.Bikes.Symbols += tile.Paint.Count(p => p.Type == PaintType.BikeSymbol);
    }

    /// <summary>
    /// Puts a vertex back on the original line wherever smoothing moved it across ground steep
    /// enough to matter. Returns how many were reverted.
    ///
    /// <para>
    /// This is the one repair that has to happen here rather than in the geometry engine, and
    /// the reason is that the engine is deliberately terrain-free — it solves everything in plan
    /// view. Only the rewriter holds both the smoothed line and the heightfield at once.
    /// </para>
    ///
    /// <para>
    /// It is worth doing because the risk is extremely concentrated. Across the whole region the
    /// mean height change from smoothing is 8 mm and the 99th percentile is 9 cm, but the worst
    /// case is 12 m: a footpath surveyed on a cliff lip, moved less than half a metre, where
    /// swissALTI3D drops tens of metres between adjacent cells. Reverting exactly those vertices
    /// keeps the smoothing everywhere it is safe and costs nothing anywhere else.
    /// </para>
    /// </summary>
    private static int ApplyCliffGuard(List<Vec2> plan, Source source,
        IGround terrain, double maxShift)
    {
        if (maxShift <= 0) return 0;
        int reverted = 0;

        for (int i = 0; i < plan.Count; i++)
        {
            var q = HeightAuditor.NearestOnOriginal(source, plan[i], out double moved);
            if (moved < 1e-3) continue;

            double here = HeightAuditor.Sample(terrain, plan[i]);
            double there = HeightAuditor.Sample(terrain, q);
            if (double.IsNaN(here) || double.IsNaN(there)) continue;
            if (Math.Abs(here - there) <= maxShift) continue;

            plan[i] = q;    // back onto the surveyed line, where its height is genuinely from
            reverted++;
        }

        return reverted;
    }

    /// <summary>The ground's height above sea level at a plane point, NaN where it has none.</summary>
    private static double SampleGround(IGround ground, double e, double n) => ground.Sample(e, n) ?? double.NaN;

    public static ChunkGrid? LoadGrid(string chunkDir, TileId id)
    {
        string path = Path.Combine(chunkDir, ChunkFormat.ChunkFileName(id));
        if (!File.Exists(path)) return null;
        try
        {
            using var stream = File.OpenRead(path);
            return ChunkCodec.Decode(stream);
        }
        catch (Exception)
        {
            return null;   // a tile that will not decode is the terrain pipeline's problem, not this pass's
        }
    }

    /// <summary>
    /// Accumulates, for every smoothed vertex, how much its height moved relative to what the
    /// original polyline sat at over the same ground.
    /// </summary>
    private sealed class HeightAuditor
    {
        private readonly List<double> _deltas = new();
        private double _worstDelta, _worstDisplacement;
        private string _worstWhere = "";

        /// <summary>
        /// An output vertex at <c>p</c> takes its height from the nearest point <c>q</c> on the
        /// original line. So the error smoothing introduced is precisely how much the ground
        /// differs between where the road now is and where its height came from —
        /// <c>|terrain(p) − terrain(q)|</c>. Nothing else needs to be modelled, and comparing
        /// absolute road-to-ground distances instead is meaningless on a cliff, where the two
        /// points sit on terrain tens of metres apart.
        /// </summary>
        public void Add(List<Vec2> plan, Source source, IGround terrain)
        {
            foreach (var p in plan)
            {
                var q = NearestOnOriginal(source, p, out double displacement);

                double groundHere = Sample(terrain, p);
                double groundThere = Sample(terrain, q);
                if (double.IsNaN(groundHere) || double.IsNaN(groundThere)) continue;

                double introduced = Math.Abs(groundHere - groundThere);
                _deltas.Add(introduced);

                if (introduced > _worstDelta)
                {
                    _worstDelta = introduced;
                    _worstWhere = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"LV95 {p.X:F0}/{p.Y:F0} ({source.Segment.Class}, moved {displacement:F2} m)");
                }
                if (displacement > _worstDisplacement) _worstDisplacement = displacement;
            }
        }

        internal static double Sample(IGround terrain, Vec2 p) => SampleGround(terrain, p.X, p.Y);

        internal static Vec2 NearestOnOriginal(Source source, Vec2 p, out double distance)
        {
            distance = double.MaxValue;
            var best = p;

            for (int i = 1; i < source.Plan.Length; i++)
            {
                var a = source.Plan[i - 1];
                var ab = source.Plan[i] - a;
                double lenSq = ab.LengthSquared;
                double t = lenSq < 1e-18 ? 0 : Math.Clamp((p - a).Dot(ab) / lenSq, 0, 1);
                var projected = a + ab * t;
                double d = p.DistanceTo(projected);
                if (d >= distance) continue;
                distance = d;
                best = projected;
            }

            if (distance == double.MaxValue) distance = 0;
            return best;
        }

        public HeightAudit Result()
        {
            if (_deltas.Count == 0) return HeightAudit.Empty;

            _deltas.Sort();
            double mean = _deltas.Average();
            double p99 = _deltas[Math.Min(_deltas.Count - 1, (int)(_deltas.Count * 0.99))];
            return new HeightAudit(_deltas.Count, _worstDelta, mean, p99, _worstDisplacement, _worstWhere);
        }
    }

    private static void AddSegment(RoadNetwork net, CrossSectionPlanner.Line line, double dividedScale)
    {
        var (id, segment) = (line.Tile, line.Segment);
        if (segment.PointCount < 2) return;

        var height = new float[segment.PointCount];
        for (int i = 0; i < segment.PointCount; i++) height[i] = segment.Points[i * 3 + 1];

        // heights stay the original line's (nearest point), the plan may be the shifted one
        var source = new Source { Tile = id, Segment = segment, Plan = line.Plan, Height = height, Key = line.Key, Line = line };
        var centreline = Polyline.Dedupe(line.Shifted.ToList());
        if (centreline.Count < 2) return;

        bool structure = (segment.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0;
        int layer = (segment.Flags & RoadFlags.Bridge) != 0 ? 1
            : (segment.Flags & RoadFlags.Tunnel) != 0 ? -1 : 0;
        // Rails get their own layers (#124): a level crossing is not a junction. Noding it trimmed
        // both lines back from a road-coloured cap and left the track with a gap there.
        if (segment.Class == RoadClass.Railway) layer += RailLayer;

        net.AddLink(centreline, ProfileFor(segment, line.Width, dividedScale), layer, source, allowSmoothing: !structure);
    }

    /// <summary>Added to a rail link's layer so rails never node with roads (see <see cref="AddSegment"/>).</summary>
    private const int RailLayer = 100;

    private static RoadSegment ToSegment(List<Vec2> plan, Source source, RoadAttributes attributes, float[]? heights = null)
    {
        var id = source.Tile;
        var points = new float[plan.Count * 3];
        for (int i = 0; i < plan.Count; i++)
        {
            points[i * 3] = (float)(plan[i].X - Plane.West(id));
            points[i * 3 + 1] = heights?[i] ?? source.SampleHeight(plan[i]);
            points[i * 3 + 2] = (float)(Plane.North(id) - plan[i].Y);
        }

        return new RoadSegment
        {
            Class = source.Segment.Class,
            Surface = source.Segment.Surface,
            Flags = source.Segment.Flags,
            Width = source.Line.Width,
            Points = points,
            Attributes = attributes,
            Rail = source.Segment.Rail,
        };
    }

    /// <summary>
    /// Converts a junction cap to tile-local geometry, taking each vertex's height from the arms
    /// that meet there by inverse-distance weighting.
    ///
    /// <para>
    /// Weighting by inverse square distance is what makes the seam invisible: a vertex sitting
    /// on an arm end is at distance zero from that arm and so takes its height exactly, while
    /// the fillet points between two arms blend across. Averaging the arms instead would leave
    /// every approach stepping into the junction by half the height difference.
    /// </para>
    /// </summary>
    private static RoadJunction? ToJunction(Junction junction, RoadNetwork net, TileId id)
    {
        if (junction.Vertices.Count < 3 || junction.Triangles.Count < 3) return null;
        if (junction.Vertices.Count > ushort.MaxValue) return null;

        var anchors = CapAnchors(junction, net);
        if (anchors.Count == 0) return null;

        var vertices = new float[junction.Vertices.Count * 3];
        for (int i = 0; i < junction.Vertices.Count; i++)
        {
            var v = junction.Vertices[i];
            vertices[i * 3] = (float)(v.X - Plane.West(id));
            vertices[i * 3 + 1] = HeightAt(anchors, v);
            vertices[i * 3 + 2] = (float)(Plane.North(id) - v.Y);
        }

        var indices = new ushort[junction.Triangles.Count];
        for (int i = 0; i < junction.Triangles.Count; i++)
            indices[i] = (ushort)junction.Triangles[i];

        return new RoadJunction
        {
            Class = CapClass(junction, net),
            Layer = CapLayer(junction),
            Vertices = vertices,
            Indices = indices,
        };
    }

    /// <summary>A cap's class: its arm of the highest priority's (the first of them round the node).</summary>
    private static RoadClass CapClass(Junction junction, RoadNetwork net)
    {
        RoadClass dominant = RoadClass.Unknown;
        int bestPriority = int.MinValue;
        foreach (var arm in junction.Arms)
        {
            var link = net.Links[arm.LinkId];
            if (link.Tag is not Source source) continue;
            if (link.Profile.Priority > bestPriority)
            {
                bestPriority = link.Profile.Priority;
                dominant = source.Segment.Class;
            }
        }
        return dominant;
    }

    /// <summary>A cap's layer as the file keeps it (a rail layer back below zero).</summary>
    private static sbyte CapLayer(Junction junction) => (sbyte)(junction.Layer > RailLayer / 2 ? junction.Layer - RailLayer : junction.Layer);

    /// <summary>Each arm end's middle with its road's height there: what a cap's heights blend (<see cref="HeightAt"/>).</summary>
    private static List<(Vec2 At, float Height)> CapAnchors(Junction junction, RoadNetwork net)
    {
        var anchors = new List<(Vec2 At, float Height)>();
        foreach (var arm in junction.Arms)
            if (net.Links[arm.LinkId].Tag is Source source)
            {
                var mid = (arm.Left + arm.Right) * 0.5;
                anchors.Add((mid, source.SampleHeight(mid)));
            }
        return anchors;
    }

    private static float HeightAt(List<(Vec2 At, float Height)> anchors, Vec2 p)
    {
        double weightSum = 0, valueSum = 0;
        foreach (var (at, height) in anchors)
        {
            double d2 = p.DistanceSquaredTo(at);
            if (d2 < 1e-6) return height;           // exactly on an arm end: take it verbatim
            double w = 1.0 / d2;
            weightSum += w;
            valueSum += w * height;
        }
        return weightSum < 1e-12 ? anchors[0].Height : (float)(valueSum / weightSum);
    }

    private static RoadProfile ProfileFor(RoadSegment segment, float plannedWidth, double dividedScale)
    {
        var profile = segment.Class switch
        {
            RoadClass.Motorway => RoadProfile.Motorway,
            RoadClass.Expressway => RoadProfile.Expressway,
            RoadClass.Ramp => RoadProfile.Ramp,
            RoadClass.Major => RoadProfile.Major,
            RoadClass.Road => RoadProfile.Road,
            RoadClass.Minor => RoadProfile.Minor,
            RoadClass.Lane or RoadClass.Link or RoadClass.Square => RoadProfile.Lane,
            RoadClass.Track => RoadProfile.Track,
            RoadClass.Path => RoadProfile.Path,
            RoadClass.Railway => RoadProfile.Railway,
            _ => RoadProfile.Lane,
        };

        double width = plannedWidth > 0.1 ? plannedWidth : profile.Width;
        if ((segment.Flags & RoadFlags.Divided) != 0) width *= dividedScale;

        return profile with { Width = width };
    }

    /// <summary>
    /// How far beside its line a line's own records reach (#1660: paint offset from it, sidewalks, walls, signs), m: a block
    /// writes every line passing this close to it, and keeps of it what lies in its tiles.
    /// </summary>
    private const double WriteReach = 50;

    /// <summary>
    /// How far a motorway's records reach from the lines they are planned on (#2192): an entrance's or exit's added lane, gore and
    /// lines run up to <c>RampPlanner.SpanReach</c> along the carriageway from the ramp's node, so every block they reach into
    /// plans them from the same carriageways and ramps.
    /// </summary>
    private static double ReachOf(RoadClass c) => c is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp ? RampPlanner.SpanReach : WriteReach;

    /// <summary>Whether a line passes within <paramref name="reach"/> of a tile of the block (sampled every 10 m along it).</summary>
    private static bool Beside(LineJoin.Line line, HashSet<TileId> block, IUnits real, double reach = WriteReach)
    {
        var pts = line.Points;
        bool Near(double x, double y)
        {
            if (block.Contains(real.TileAt(x, y))) return true;
            // the eight points round it at the reach, and halfway for a reach longer than the smallest tile
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (block.Contains(real.TileAt(x + dx * reach, y + dy * reach))
                        || (reach > WriteReach && block.Contains(real.TileAt(x + dx * reach * 0.5, y + dy * reach * 0.5)))) return true;
            return false;
        }
        if (pts.Count > 0 && Near(pts[0].X, pts[0].Y)) return true;
        for (int i = 1; i < pts.Count; i++)
        {
            double ax = pts[i - 1].X, ay = pts[i - 1].Y, bx = pts[i].X, by = pts[i].Y;
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)) / 10));
            for (int k = 1; k <= steps; k++)
                if (Near(ax + (bx - ax) * k / steps, ay + (by - ay) * k / steps)) return true;
        }
        return false;
    }

    /// <summary>Whole lines by their first points, last point and count (#1691: a block's lines in an order no tile decides).</summary>
    private static int LineOrder(LineJoin.Line a, LineJoin.Line b)
    {
        var (p, q) = (a.Points, b.Points);
        int c;
        for (int i = 0; i < Math.Min(2, Math.Min(p.Count, q.Count)); i++)
        {
            if ((c = p[i].X.CompareTo(q[i].X)) != 0 || (c = p[i].Y.CompareTo(q[i].Y)) != 0) return c;
        }
        if ((c = p.Count.CompareTo(q.Count)) != 0) return c;
        if (p.Count > 0 && ((c = p[^1].X.CompareTo(q[^1].X)) != 0 || (c = p[^1].Y.CompareTo(q[^1].Y)) != 0)) return c;
        return ((int)a.Template.Class).CompareTo((int)b.Template.Class);
    }

    /// <summary>The most rounds a block takes to close its lines (#1660): each reads the tiles across their open ends.</summary>
    private const int CloseRounds = 12;

    /// <summary>
    /// The context's raw pieces joined into whole lines (#1660); a line ending on the context's edge (a cut whose other side was
    /// not read) is followed: the tile across that end is read and its pieces of the line joined on, round after round, until
    /// the line ends or <paramref name="most"/> tiles were read. Lines only in those tiles are left out (never the block's).
    /// Only the end of the data leaves a line open.
    /// </summary>
    private static List<LineJoin.Line> Close(List<LineJoin.Piece> pieces, HashSet<TileId> context, IUnits real,
        Func<TileId, (RoadTile? Tile, RawRoads.Key?[]? Keys)> roads, int most, NetworkStats stats)
    {
        var read = new HashSet<TileId>(context);
        var extra = new HashSet<TileId>();
        var lines = LineJoin.Join(pieces, real);
        for (int round = 0; round < CloseRounds; round++)
        {
            var want = new HashSet<TileId>();
            foreach (var line in lines)
            {
                if (line.Parts.All(p => extra.Contains(p.Tile))) continue;
                var pts = line.Points;
                if (pts.Count < 2) continue;
                foreach (bool atEnd in (ReadOnlySpan<bool>)[false, true])
                {
                    if (atEnd ? !line.OpenEnd : !line.OpenStart) continue;
                    var (a, b) = atEnd ? (pts[^2], pts[^1]) : (pts[1], pts[0]);
                    double dx = b.X - a.X, dy = b.Y - a.Y, l = Math.Sqrt(dx * dx + dy * dy);
                    if (l < 1e-9) continue;
                    var across = real.TileAt(b.X + dx / l * 0.05, b.Y + dy / l * 0.05);
                    if (!read.Contains(across)) want.Add(across);
                }
            }
            if (want.Count == 0 || extra.Count >= most) break;
            foreach (var id in want.OrderBy(t => t.E).ThenBy(t => t.N))
            {
                if (extra.Count >= most) break;
                read.Add(id);
                extra.Add(id);
                var (tile, keys) = roads(id);
                if (tile is null) continue;
                for (int si = 0; si < tile.Segments.Count; si++) pieces.Add(new LineJoin.Piece(id, si, tile.Segments[si], keys?[si]));
            }
            lines = LineJoin.Join(pieces, real);
        }
        var kept = lines.Where(l => !l.Parts.All(p => extra.Contains(p.Tile))).ToList();
        stats.PiecesJoined += kept.Sum(l => l.Parts.Count - 1);
        stats.LinesClosed += kept.Count(l => l.Parts.Any(p => extra.Contains(p.Tile)));
        stats.TilesClosed += extra.Count;
        stats.LinesLeftOpen += kept.Count(l => l.OpenStart || l.OpenEnd);
        return kept;
    }

    /// <summary>A shallow copy for the before-measurement, since the pipeline mutates its input.</summary>
    private static RoadNetwork CloneNetwork(RoadNetwork net)
    {
        var copy = new RoadNetwork();
        foreach (var link in net.Links)
            copy.AddLink(new List<Vec2>(link.Centreline), link.Profile, link.Layer,
                link.Tag, link.AllowSmoothing);
        return copy;
    }

    private static HashSet<TileId> WithHalo(HashSet<TileId> block, int halo)
    {
        var result = new HashSet<TileId>(block);
        foreach (var id in block)
            foreach (var near in Plane.Around(id, halo))
                result.Add(near);
        return result;
    }
}
