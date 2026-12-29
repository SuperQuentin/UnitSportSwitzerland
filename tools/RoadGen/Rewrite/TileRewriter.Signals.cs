namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Meshing;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Traffic lights (#348): which junctions have them (<see cref="Lights"/>: OSM's data, else the inference rule), and what the planner's
/// writing of them (<c>TileRewriter.ExteriorWrite</c>) shares with the rest: a signalised junction of several nodes, setbacks, poles,
/// the cantons' heads. Rules and numbers: docs/notes/tools/traffic-signals.md.
/// </summary>
public static partial class TileRewriter
{

    /// <summary>
    /// The stop line at traffic lights lies this far back from the junction's mouth: behind a red
    /// bike crossing there (#120, about 2 m) with a metre to spare. #292 moves it back behind a
    /// pedestrian crossing.
    /// </summary>
    private const double SignalStopSetback = 3.6;

    /// <summary>
    /// Signal poles (#350) stand at the kerb plus <see cref="PoleClear"/>, stepping out by <see cref="PoleStep"/> up to <see cref="PoleTries"/>
    /// times until clear of every carriageway, widening and building. With the stop line
    /// <see cref="SignalStopSetback"/> back that leaves the 4 m a driver needs to see a roadside
    /// head (Kanton Bern Handbuch Markierung).
    /// </summary>
    private const double PoleClear = 0.5, PoleStep = 0.4;

    private const int PoleTries = 6;

    /// <summary>Where no spot beside the kerb is clear, the pole is tried this much further out along its arm, up to four times (#711).</summary>
    private const double PoleBackStep = 1.5;

    /// <summary>A priority sign on a signal pole (#350) has its plate's top this high: below the heads' 2.35 m (SSV Art. 71).</summary>
    private const float SignOnPoleTop = 2.25f;

    /// <summary>Whether a sign was moved onto a signal pole (#350): later passes leave it there (#711).</summary>
    private static bool OnSignalPole(RoadPointProp sign) => (sign.Flags & PropFlags.OnSignalPole) != 0;

    /// <summary>
    /// The top of a pole's car heads (#350): their lower edge (2.35 m, 3.35 m above a pedestrian head), three lenses
    /// and the plate's margin, as <c>SignalBuilder</c> lays them.
    /// </summary>
    private const float CarHeadsTop = 2.35f + 3 * 0.3f + 0.1f, CarHeadsTopAbovePedestrian = 3.35f + 3 * 0.3f + 0.1f;

    /// <summary>A priority sign above the heads (#711) stands this far clear of them.</summary>
    private const float SignAboveHeads = 0.15f;

    /// <summary>
    /// A link this short between two signalised junction nodes is inside one junction (a large
    /// junction is several TLM nodes, e.g. round tram tracks or a divided road's carriageways):
    /// no stop line on it, and it is not an approach (#348).
    /// </summary>
    private const double InternalLinkM = 30.0;

    /// <summary>Whether a link is one: from a junction that may be merged from several nodes (#818).</summary>
    private static bool Internal(RoadLink link, Junction j, HashSet<int> signalNodes)
    {
        int other = j.Holds(link.StartNode) ? link.EndNode : link.StartNode;
        if (j.Holds(other) || !signalNodes.Contains(other)) return false;
        return LinkLength(link) < InternalLinkM;
    }

    private static double LinkLength(RoadLink link)
    {
        double length = 0;
        for (int i = 1; i < link.Centreline.Count; i++) length += link.Centreline[i].DistanceTo(link.Centreline[i - 1]);
        return length;
    }

    /// <summary>
    /// Whether OSM maps a crossing (marked or unmarked) on any arm of the lights junction <paramref name="j"/> is part of: it and the
    /// signal nodes linked to it by links inside the junction (#711). Its crosswalks then follow the data.
    /// </summary>
    private static bool CrossingsMapped(Junction j, RoadNetwork net, HashSet<int> signalNodes, Dictionary<int, Junction> signalJunctions, CrossingNodes? crossings)
    {
        if (crossings is null) return false;
        var seen = new HashSet<int> { j.NodeId };
        var todo = new Stack<Junction>();
        todo.Push(j);
        while (todo.TryPop(out var node))
            for (int i = 0; i < node.Arms.Count; i++)
            {
                if (crossings.OnArm(node, i, net, unmarked: true) is not null) return true;
                var link = net.Links[node.Arms[i].LinkId];
                int other = node.Holds(link.StartNode) ? link.EndNode : link.StartNode;
                if (Internal(link, node, signalNodes) && seen.Add(other) && signalJunctions.TryGetValue(other, out var next)) todo.Push(next);
            }
        return false;
    }

    /// <summary>
    /// How much further out than its middle a skewed mouth reaches along the arm: a stop line
    /// square to the road stands that much further back, so none of it lies in the junction (#348).
    /// </summary>
    private static double MouthSkew(Junction j, JunctionArm arm)
    {
        var u = Vec2.FromHeading(arm.OutwardHeading);
        double mid = ((arm.Left + arm.Right) * 0.5 - j.Centre).Dot(u);
        return Math.Max(0, Math.Max((arm.Left - j.Centre).Dot(u), (arm.Right - j.Centre).Dot(u)) - mid);
    }

    public sealed class SignalStats
    {
        public int Junctions, Poles, PolesRejected, SignsOnPoles, Crossings, PathStopLines, Refuges;
        /// <summary>Where OSM decides, what the inference rule would have said: both, rule only, OSM only (#348 tuning).</summary>
        public int RuleAndOsm, RuleOnly, OsmOnly;
        /// <summary>Pedestrian crossings drawn from OSM crossing nodes (#700) at nodes no plan writes.</summary>
        public int DataCrossings;
        /// <summary>Twin crossings (#3313): the farther of two drawn on one street under <see cref="TwinCrossingM"/> apart, or of one
        /// tagged crossing drawn twice, taken out; pairs left both because the farther one is a planned junction's (its stop line and
        /// poles stand behind it); the first few taken out, where.</summary>
        public int TwinsRemoved, TwinsKeptPlanned;
        public readonly List<string> TwinsListed = new();


        public string Format()
        {
            var c = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append(c, $"    traffic lights (#348): {Junctions:N0} junctions; where OSM decides, the inference rule agrees on {RuleAndOsm:N0}, adds {RuleOnly:N0} OSM does not have, misses {OsmOnly:N0}; ");
            sb.Append(c, $"poles (#350) {Poles:N0}, rejected (no clear spot) {PolesRejected:N0}, priority signs moved onto a pole {SignsOnPoles:N0}; crossings {Crossings:N0} ({DataCrossings:N0} from OSM nodes where no junction is planned, #700), {PathStopLines:N0} stop lines across their paths, {Refuges:N0} refuges");
            sb.Append(c, $"; twin crossings (#3313): {TwinsRemoved:N0} taken out, {TwinsKeptPlanned:N0} left both (the farther a planned junction's)");
            foreach (var t in TwinsListed) sb.Append(c, $"; {t}");
            sb.AppendLine();
            return sb.ToString();
        }
    }

    /// <summary>
    /// Where a junction gets traffic lights (#348). Data first: where most of its car arms were
    /// matched to OSM ways (the overlay covers it) and the overlay's signal file exists, it has
    /// lights only if OSM has <c>highway=traffic_signals</c> at it (#347: on the junction's node, or
    /// on an approach of one of its arms' TLM lines, anchored at that line's end), on any junction
    /// shape that can carry them (a T too). Elsewhere the inference rule
    /// (<see cref="PriorityPlanner.InferSignal"/>).
    /// </summary>
    private static bool Lights(Junction j, RoadNetwork net, UrbanField field, SignalSites? sites, SignalStats? stats = null)
    {
        var car = j.Arms.Select(a => net.Links[a.LinkId].Tag as Source)
            .Where(s => s is not null && PriorityPlanner.IsCarRoad(s.Segment.Class)).ToList();
        bool covered = sites is not null && car.Count > 0 && car.Count(s => s!.Line.Osm is not null) * 2 >= car.Count;
        bool rule = PriorityPlanner.InferSignal(j, net, InfoOf, field.Density(j.Centre.X, j.Centre.Y));
        if (!covered) return rule;
        var uuids = car.Select(s => s!.Key?.Uuid).Where(u => u is not null).ToHashSet();
        bool osm = sites!.At(j.Centre, uuids!) && PriorityPlanner.SignalShape(j, net, InfoOf, 3, ramps: true) is not null;
        if (stats is not null)
        {
            if (rule && osm) stats.RuleAndOsm++;
            else if (rule) stats.RuleOnly++;
            else if (osm) stats.OsmOnly++;
        }
        return osm;
    }

    /// <summary>
    /// OSM junction signals (#347, <c>osm_nodes.tsv</c>), by where they anchor: a signal on an
    /// approach at its TLM line's end (the junction it stands before), one on a junction node at
    /// itself. Pedestrian-only signals (<c>crossing=traffic_signals</c>) do not make a junction.
    /// </summary>
    internal sealed class SignalSites
    {
        /// <summary>A line end or node this close to a junction's centre is that junction's.</summary>
        private const double Reach = 12.0, Cell = 50.0;
        private readonly Dictionary<(long, long), List<(Vec2 At, string Uuid, bool Node)>> _grid = new();
        public int Count { get; private set; }

        public static SignalSites? From(OsmNodesReader? nodes)
        {
            if (nodes is null) return null;
            var sites = new SignalSites();
            foreach (var e in nodes.All)
            {
                if (e.Kind != OsmNodesReader.NodeKind.Signal || e.PedestrianOnly) continue;
                bool node = e.Junction == OsmNodesReader.JunctionKind.Node;
                if (!node && (e.Junction != OsmNodesReader.JunctionKind.Approach || e.LineEnd == OsmNodesReader.End.None)) continue;
                var at = node ? new Vec2(e.E, e.N) : new Vec2(e.EndE, e.EndN);
                var key = ((long)Math.Floor(at.X / Cell), (long)Math.Floor(at.Y / Cell));
                if (!sites._grid.TryGetValue(key, out var list)) sites._grid[key] = list = new();
                list.Add((at, e.Uuid, node));
                sites.Count++;
            }
            return sites;
        }

        public bool At(Vec2 centre, HashSet<string> armLines)
        {
            long cx = (long)Math.Floor(centre.X / Cell), cy = (long)Math.Floor(centre.Y / Cell);
            for (long x = cx - 1; x <= cx + 1; x++)
            for (long y = cy - 1; y <= cy + 1; y++)
                if (_grid.TryGetValue((x, y), out var list))
                    foreach (var (at, uuid, node) in list)
                        if (at.DistanceTo(centre) <= Reach && (node || armLines.Contains(uuid))) return true;
            return false;
        }
    }

    private static PriorityResult PlanPriority(RoadGenResult result, Func<Junction, bool> lights)
    {
        var r = new PriorityResult();
        foreach (var junction in result.Junctions)
        {
            var plan = PriorityPlanner.Decide(junction, result.Network, InfoOf, lights(junction));
            r.Plans.Add((junction, plan));
            foreach (var arm in plan.Arms)
                if (arm.Role == PriorityPlanner.Role.Yield && arm.Approach)
                    r.Yield[arm.LinkId] = r.FlagsOf(arm.LinkId)
                        | (arm.End == LinkEnd.Start ? RoadAttrFlags.YieldAtStart : RoadAttrFlags.YieldAtEnd);
        }
        return r;
    }

    /// <summary>Radians about +Y, 0 facing -Z (north), facing along a plan-view direction (as the signs).</summary>
    private static float Heading(Vec2 facing) => (float)Math.Atan2(-facing.X, facing.Y);

    /// <summary><see cref="Heading(Vec2)"/> of a plane direction at <paramref name="at"/>, in tile <paramref name="home"/>'s axes (#1507).</summary>
    private static float Heading(TileId home, Vec2 at, Vec2 facing) => Heading(Plane.DirectionToTile(home, at, facing));

    /// <summary>Whether a point stands on a widening strip (#123/#348) of its tile.</summary>
    private static bool OnPavement(Vec2 p, Dictionary<TileId, List<RoadAreaProp>> areas)
    {
        // every strip of the block, whoever owns it (#1660: one frame for the block; a strip is keyed by its owner, not by where it lies)
        foreach (var (tile, list) in areas)
        {
        double x = p.X - Plane.West(tile), z = Plane.North(tile) - p.Y;
        foreach (var a in list)
        {
            if (a.Type != AreaPropType.Pavement) continue;
            var v = a.Vertices;
            for (int t = 0; t + 2 < a.Indices.Length; t += 3)
            {
                int i0 = a.Indices[t] * 3, i1 = a.Indices[t + 1] * 3, i2 = a.Indices[t + 2] * 3;
                if (InTriangle2(x, z, v[i0], v[i0 + 2], v[i1], v[i1 + 2], v[i2], v[i2 + 2])) return true;
            }
        }
        }
        return false;
    }

    private static bool InTriangle2(double px, double pz, double ax, double az, double bx, double bz, double cx, double cz)
    {
        double d1 = (px - bx) * (az - bz) - (ax - bx) * (pz - bz);
        double d2 = (px - cx) * (bz - cz) - (bx - cx) * (pz - cz);
        double d3 = (px - ax) * (cz - az) - (cx - ax) * (pz - az);
        bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(neg && pos);
    }

    /// <summary>
    /// Pedestrian heads depend on the canton: Geneva's have two lenses (green, then red), Vaud's
    /// three (with a yellow). Cantons not checked yet keep three (#350 records the table).
    /// </summary>
    private static bool PedestrianAmber(string? canton) => canton != "GE";

    /// <summary>
    /// Whether the canton's white plates run on below the car and bike heads with their arrows on
    /// them, its bike heads on one too (<see cref="SignalPlan.ArrowPlates"/>): Vaud does, Geneva
    /// does not (#759, the user, 2026-10-10). Cantons not checked yet do not; add a canton's code
    /// here once it is known.
    /// </summary>
    private static bool ArrowPlates(string? canton) => canton == "VD";

    /// <summary>
    /// Whether the canton's trams have the Romandy T head (#1057, the user: "in Romandy (Geneva, VD, etc) it's all in one head"):
    /// Geneva, Vaud, Neuchâtel, Jura and Fribourg (mostly French-speaking; its German-speaking east is not told apart), Valais west
    /// of the language border at Sierre (LV95 E 2 612 000, a straight cut). <paramref name="e"/>: the junction's E.
    /// </summary>
    public static bool RomandyTramHead(string? canton, double e) =>
        canton is "GE" or "VD" or "NE" or "JU" or "FR" || canton == "VS" && e < 2_612_000;

    /// <summary>
    /// The canton's colour for its signal poles and overhead structures (#1037, <see cref="SignalPlan.PoleColour"/>):
    /// Basel-Landschaft's anthracite (ATS LSA Aussenanlagen 2024), Bern's RAL 7042 (the city's Handbuch LSA 2025, taken for the
    /// canton); the others not checked keep RAL 7001. Add a canton here once it is known.
    /// </summary>
    private static SignalPoleColour PoleColour(string? canton) => canton switch
    {
        "BL" => SignalPoleColour.Anthracite,
        "BE" => SignalPoleColour.TrafficGrey,
        _ => SignalPoleColour.SilverGrey,
    };

    /// <summary>
    /// The canton of each kilometre tile, from MapSetup's committed <c>switzerland.bin</c>
    /// (<c>tools/MapSetup/CountryData.cs</c> writes it; this reads only the canton lattice and names),
    /// or a test world's own zones (<see cref="Of"/>).
    /// </summary>
    public sealed class Cantons
    {
        private const int MinE = 2480, MinN = 1070, Width = 360, Height = 230;
        private readonly byte[] _ids;
        private readonly List<string> _codes;
        private readonly IReadOnlyDictionary<(int E, int N), string>? _tiles;

        private Cantons(byte[] ids, List<string> codes) { _ids = ids; _codes = codes; }

        private Cantons(IReadOnlyDictionary<(int E, int N), string> tiles) { _ids = []; _codes = []; _tiles = tiles; }

        /// <summary>A plane point to LV95, where the lattice is (#1507: a work frame's plane); null on LV95.</summary>
        private Func<double, double, (double E, double N)>? _toLv95;

        /// <summary>The same cantons asked on another plane (#1507): each point taken to LV95 first.</summary>
        public Cantons On(Func<double, double, (double E, double N)> toLv95) =>
            new(_ids, _codes, _tiles) { _toLv95 = toLv95, Source = Source };

        private Cantons(byte[] ids, List<string> codes, IReadOnlyDictionary<(int E, int N), string>? tiles) { _ids = ids; _codes = codes; _tiles = tiles; }

        /// <summary>A test world's cantons (#1038): the code of each kilometre tile listed, none elsewhere (the default zone).</summary>
        public static Cantons Of(IReadOnlyDictionary<(int E, int N), string> tiles) => new(tiles);

        public string? CodeAt(double e, double n)
        {
            if (_toLv95 is { } f) (e, n) = f(e, n);
            int te = (int)Math.Floor(e / 1000), tn = (int)Math.Floor(n / 1000);
            if (_tiles is not null) return _tiles.GetValueOrDefault((te, tn));
            if (te < MinE || tn < MinN || te >= MinE + Width || tn >= MinN + Height) return null;
            int id = _ids[(tn - MinN) * Width + (te - MinE)];
            return id == 0 || id > _codes.Count ? null : _codes[id - 1];
        }

        /// <summary>Where these cantons were read: a file's path, the copy built into the tool, or a test world's zones.</summary>
        public string Source { get; private init; } = "a test world's zones";

        /// <summary>
        /// The repository's country file, looked for upward from the tool and the working directory, else the copy built into
        /// the tool (#1794: a published tool on the NAS has no repository around it, and without cantons every junction would
        /// keep the default heads with no word); null only when neither reads.
        /// </summary>
        public static Cantons? Find()
        {
            foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
                for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
                {
                    // (it moved to MapCore with #515: looked for in both, #1057 found the rewrite missed it)
                    foreach (string project in (ReadOnlySpan<string>)["MapCore", "MapSetup"])
                        if (Path.Combine(dir.FullName, "tools", project, "switzerland.bin") is var path && File.Exists(path)) return Load(path);
                }
            return Embedded();
        }

        /// <summary>The feature switch a trimmed host turns off to leave the built-in cantons out (#2088).</summary>
        public const string EmbeddedSwitch = "UnitSport.Tools.RoadGen.EmbeddedCantons.IsSupported";

        /// <summary>The country file built into this assembly (RoadGen.csproj embeds tools/MapCore/switzerland.bin); null when absent.</summary>
        public static Cantons? Embedded()
        {
            // #2088: a trimmed host (the browser's) leaves the file out (ILLink.Substitutions.xml)
            if (AppContext.TryGetSwitch(EmbeddedSwitch, out bool on) && !on) return null;
            using var stream = typeof(Cantons).Assembly.GetManifestResourceStream("switzerland.bin");
            return stream is null ? null : Load(stream, "the copy built into the tool");
        }

        public static Cantons? Load(string path)
        {
            try
            {
                using var file = File.OpenRead(path);
                return Load(file, path);
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static Cantons? Load(Stream file, string source)
        {
            try
            {
                using var z = new GZipStream(file, CompressionMode.Decompress);
                using var r = new BinaryReader(z, Encoding.UTF8);
                if (r.ReadString() != "CHMAP1") return null;
                r.ReadInt64();                          // baked at
                r.ReadBytes(Width * Height * 4);        // zip sizes
                r.ReadBytes(Width * Height);            // survey years
                var ids = r.ReadBytes(Width * Height);  // cantons
                r.ReadBytes(Width * Height * 2);        // max elevations
                var codes = new List<string>();
                for (int i = r.ReadInt32(); i > 0; i--)
                {
                    r.ReadByte();
                    codes.Add(r.ReadString());
                    r.ReadString();
                }
                return new Cantons(ids, codes) { Source = source };
            }
            catch (Exception e) when (e is IOException or InvalidDataException or EndOfStreamException)
            {
                return null;
            }
        }
    }
}
