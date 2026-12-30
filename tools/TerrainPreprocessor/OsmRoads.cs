using System.Diagnostics;
using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design.Osm;
using DesignWay = UnitSport.Tools.RoadGen.Design.Osm.OsmWay;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// OpenStreetMap as the road source of a region with no swissTLM3D (#2217, Ontario P2; docs/notes/tools/osm-roads.md):
/// every OSM way is both the geometry and its attribute row, so there is no conflation. Read once per run over the
/// region's leaves (<see cref="Load"/>), it gives
/// <list type="bullet">
/// <item>each work frame's raw lines (<see cref="Lines"/>) for <see cref="RoadExtractor"/>: the class from
/// <see cref="OsmClasses"/> (shared with the design import), one-way, the Ontario lane widths, layer, surface; bridges
/// and tunnels at heights taken from the ground at their open ends (the deck or bore straight between them); keyed
/// <c>w&lt;way id&gt;</c>, the part, the metres along it, as a TLM line is;</item>
/// <item>the region's files beside them (<see cref="WriteFiles"/>): <c>osm_overlay.tsv</c> (one row per way part over its
/// whole length, <see cref="OsmOverlay.MakeRow"/>'s columns), <c>osm_nodes.tsv</c> (signals, crossings, bike boxes, stops,
/// give-ways and turn restrictions, conditional ones too, snapped by <see cref="OsmNodes.Snap"/> with the ways as their own
/// lines), <c>osm_rail.tsv</c> and <c>osm_rail_nodes.tsv</c>; positions on the region's own transverse Mercator, named by
/// the header's <c>crs=</c>.</item>
/// </list>
/// </summary>
public static partial class OsmRoads
{
    /// <summary>Metres above the ground a structure's open end is set at, the drape's offset (<c>RoadExtractor.DrapeOffset</c>).</summary>
    private const double EndLift = 0.35;

    /// <summary>A one-way way is one carriageway of a divided road when the other runs the other way this close (as the design import's, #2090).</summary>
    private const double DualMinM = 2.0, DualMaxM = 40.0;

    // Lane widths where OSM gives no width come from the region's rules profile (RulesProfile.Lanes: Ontario's from the
    // City of Toronto's Lane Widths Guideline, cited there; none for Switzerland, whose class widths stay).

    /// <summary>A part of an OSM way inside the region: its key, plan on the region's plane, node ids, tags and what it is.</summary>
    public sealed class Part
    {
        public required long Id { get; init; }
        public required int Index { get; init; }
        public string Uuid => "w" + Id.ToString(CultureInfo.InvariantCulture);
        public required double[] Lat { get; set; }
        public required double[] Lon { get; set; }
        public required double[] E { get; set; }
        public required double[] N { get; set; }
        public required long[] Refs { get; set; }
        public required Dictionary<string, string> Tags { get; set; }
        public bool Rail { get; init; }
        public RoadClass Cls { get; set; }
        public RoadSurface Surface { get; set; }
        public RoadFlags Flags { get; set; }
        public float Width { get; set; }
        public RoadAttributes Attr { get; set; }
        /// <summary>For a bridge or tunnel: at each end, the open ends of its structure (their lat/lon) and the metres along the structure to them.</summary>
        public (double Lat, double Lon, double M)[][]? Ends { get; set; }
        public double Length { get; set; }
        public bool IsStructure => (Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) != 0;
        /// <summary>A sidewalk mapped as its own <c>footway=sidewalk</c> way along the left / right of the drawing (<see cref="Sidewalks"/>).</summary>
        public bool WalkLeft { get; set; }
        public bool WalkRight { get; set; }
        /// <summary>
        /// A dual carriageway merged into this part (#2439, <see cref="MergeDualCarriageways"/>): its spans in metres along it, each
        /// with the carriageway that ran the other way there; the part's own traffic is the forward one. Null for every other part.
        /// </summary>
        public List<MergedSpan>? Merged { get; set; }
        /// <summary>For a merged part, its own carriageway's tags as OSM had them (<see cref="Tags"/> are the two-way road's).</summary>
        public Dictionary<string, string>? OwnTags { get; set; }
        /// <summary>A merged road's carriageway (#2439): its kerb side, read before its drawing turned with its traffic.</summary>
        internal Kerb? Kerb { get; set; }
    }

    /// <summary>What <see cref="Load"/> read: the region's plane, the road and rail parts, the tagged nodes and the restrictions.</summary>
    public sealed class Region
    {
        public required string Pbf { get; init; }
        public required string Crs { get; init; }
        public required ISourceProjection Plane { get; init; }
        public required (double S, double W, double N, double E) Box { get; init; }
        public required List<Part> Roads { get; init; }
        public required List<Part> Rails { get; init; }
        public required List<OsmRail.Way> Platforms { get; init; }
        public required List<OsmNodes.Point> Points { get; init; }
        public required List<OsmRail.Point> RailPoints { get; init; }
        public required List<PbfReader.Relation> Relations { get; init; }
        public required Dictionary<long, (double E, double N)> Nodes { get; init; }
        /// <summary>The region's rules (#2216): its lane widths (<see cref="RulesProfile.Lanes"/>) and its unposted limits.</summary>
        public required RulesProfile Rules { get; init; }
        /// <summary>#2242: bus-stop poles and bollards mapped as nodes (<see cref="FurnitureOf"/>), on the plane.</summary>
        public List<(string Kind, long Id, double E, double N)> Furniture { get; } = [];
        public readonly SortedDictionary<string, int> Skipped = new(StringComparer.Ordinal);
        public int Divided, Bridges, Tunnels;
        /// <summary>What <see cref="MergeDualCarriageways"/> did (#2439).</summary>
        public DualStats Dual { get; } = new();
        public TurnLaneStats TurnLanes { get; } = new();
        /// <summary>The stretches of streets mapped twice (#3213, <see cref="DropWaysOnTop"/>): the way kept, the way dropped, metres.</summary>
        public List<(long Kept, long Dropped, double M)> OnTop { get; } = [];
        /// <summary>
        /// The lidar's surface model (#3514): its height above the frames' sea level at a latitude and longitude, NaN outside it.
        /// Null (the default) lays every bridge from the ground at its ends.
        /// </summary>
        public Func<double, double, double>? Surface { get; set; }
        /// <summary>What <see cref="Surface"/> says of each bridge, looked at once a run.</summary>
        internal System.Collections.Concurrent.ConcurrentDictionary<string, LidarBridge> LidarBridges { get; } = new();
        internal System.Collections.Concurrent.ConcurrentDictionary<(long Id, int Part, int End), DeckEndChange> DeckEndChanges { get; } = new();
        internal System.Collections.Concurrent.ConcurrentDictionary<(long Id, int Part, long Low, int LowPart), DeckCrossing> DeckCrossings { get; } = new();
    }

    private static readonly HashSet<string> ExtraWayKeys =
    [
        "bridge", "tunnel", "layer", "surface", "motorroad", "service", "footway", "access", "motor_vehicle", "maxspeed:type",
        "bicycle", "embedded", "name", "covered",
        // a two-way left-turn lane (#2516)
        "lanes:both_ways", "turn:lanes:both_ways", "centre_turn_lane", "center_turn_lane",
    ];

    /// <summary>
    /// Reads the PBF over a latitude and longitude box (the region's leaves and a margin): its highways, tracks and platforms
    /// (each way's runs of nodes inside the box are its parts), signal, crossing, stop and rail nodes, and turn restrictions;
    /// every point on a transverse Mercator centred on the box (scale 1 there: true metres within 2 ppm over 20 km).
    /// </summary>
    public static Region Load(string pbf, (double S, double W, double N, double E) box, RulesProfile rules, int jobs)
    {
        var clock = Stopwatch.StartNew();
        var inv = CultureInfo.InvariantCulture;
        double lat0 = Math.Round((box.S + box.N) / 2, 3), lon0 = Math.Round((box.W + box.E) / 2, 3);
        string crs = string.Create(inv, $"tm:{lat0},{lon0},1,0,0:wgs84");
        var plane = SourceCrs.Parse(crs);
        Console.WriteLine(string.Create(inv, $"OSM roads: reading {Path.GetFileName(pbf)} ({new FileInfo(pbf).Length / 1e6:N0} MB) over {box.S:F4}..{box.N:F4} N, {box.W:F4}..{box.E:F4} E..."));
        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            KeepNode = (lat, lon) => lat >= box.S && lat <= box.N && lon >= box.W && lon <= box.E,
            KeepWay = t => t.GetValueOrDefault("area") != "yes"
                           && (t.ContainsKey("highway")
                               || (t.TryGetValue("railway", out var r) && (OsmRail.Tracks.Contains(r) || r is "platform" or "platform_edge"))
                               || t.GetValueOrDefault("public_transport") == "platform"),
            WayTags = new HashSet<string>([.. OsmOverlay.TagKeys, .. OsmRail.WayKeys, .. ExtraWayKeys]),
            KeepTaggedNode = t => OsmNodes.IsRowNode(t) || OsmNodes.IsControl(t) || t.ContainsKey("railway")
                                  || t.GetValueOrDefault("public_transport") == "stop_position" || FurnitureOf(t) is not null,
            NodeTags = new HashSet<string>([.. OsmNodes.ReadNodeTags, .. OsmNodes.ControlTagKeys, .. OsmNodes.CrossingControlTagKeys, .. OsmRail.NodeKeys,
                "highway", "barrier"]),
            KeepRelation = OsmNodes.KeepRelation,
            RelationTags = OsmNodes.ControlRelationTagKeys,
        });
        double readSec = clock.Elapsed.TotalSeconds;

        var nodes = new Dictionary<long, (double E, double N)>(data.Nodes.Count);
        foreach (var (id, ll) in data.Nodes) nodes[id] = plane.FromLatLon(ll.Lat, ll.Lon);
        var region = new Region
        {
            Pbf = pbf, Crs = crs, Plane = plane, Box = box, Roads = [], Rails = [], Platforms = [], Nodes = nodes,
            Points = [], RailPoints = [], Relations = data.Relations, Rules = rules,
        };
        foreach (var w in data.Ways)
        {
            bool rail = w.Tags.TryGetValue("railway", out var rv) && OsmRail.Tracks.Contains(rv);
            bool platform = !rail && !w.Tags.ContainsKey("highway");
            int index = 0;
            var lat = new List<double>();
            var lon = new List<double>();
            var ids = new List<long>();
            void Flush()
            {
                if (lat.Count >= 2)
                {
                    var e = new double[lat.Count];
                    var n = new double[lat.Count];
                    for (int i = 0; i < e.Length; i++) (e[i], n[i]) = nodes[ids[i]];
                    if (platform) region.Platforms.Add(new OsmRail.Way(w.Id, e, n, ids.ToArray(), w.Tags));
                    else
                    {
                        var part = new Part { Id = w.Id, Index = index++, Lat = lat.ToArray(), Lon = lon.ToArray(), E = e, N = n, Refs = ids.ToArray(), Tags = w.Tags, Rail = rail };
                        part.Length = Length(e, n);
                        (rail ? region.Rails : region.Roads).Add(part);
                    }
                }
                lat.Clear(); lon.Clear(); ids.Clear();
            }
            foreach (long id in w.Refs)
            {
                if (!data.Nodes.TryGetValue(id, out var ll)) { Flush(); continue; }
                lat.Add(ll.Lat); lon.Add(ll.Lon); ids.Add(id);
            }
            Flush();
        }
        foreach (var t in data.TaggedNodes)
        {
            var (e, n) = plane.FromLatLon(t.Lat, t.Lon);
            if (t.Tags.ContainsKey("railway") || t.Tags.GetValueOrDefault("public_transport") == "stop_position")
                region.RailPoints.Add(new OsmRail.Point(t.Id, e, n, t.Tags));
            if (OsmNodes.IsRowNode(t.Tags) || OsmNodes.IsControl(t.Tags)) region.Points.Add(new OsmNodes.Point(t.Id, e, n, t.Tags));
            if (FurnitureOf(t.Tags) is { } kind) region.Furniture.Add((kind, t.Id, e, n));
        }

        Prepare(region);
        Console.WriteLine($"  {region.Roads.Count:N0} road and {region.Rails.Count:N0} track parts ({region.Divided:N0} divided carriageways, "
            + $"{region.Bridges:N0} bridge and {region.Tunnels:N0} tunnel parts), {region.Platforms.Count:N0} platforms, {region.Points.Count:N0} road nodes, "
            + $"{region.Relations.Count:N0} restrictions; read {readSec:F0} s, total {clock.Elapsed.TotalSeconds:F0} s");
        return region;
    }

    // ---- what a way is -------------------------------------------------------------------------

    /// <summary>What each road is, its mapped sidewalks, which one-ways are one carriageway of two, then the structures' heights.</summary>
    private static void Prepare(Region region)
    {
        var sidewalks = region.Roads.Where(p => p.Tags.GetValueOrDefault("footway") == "sidewalk").ToList();
        region.Roads.RemoveAll(p => !Classify(p, region.Rules.Lanes, region.Skipped));
        DropWaysOnTop(region);           // #3213: before the sidewalks, which then lie along the way that stays
        Sidewalks(region.Roads, sidewalks);
        foreach (var p in region.Rails) ClassifyRail(p);
        MergeDualCarriageways(region);   // #2439: before the divided marks, so a merged road is one two-way road
        MarkDivided(region);
        Structures(region, region.Roads);
        Structures(region, region.Rails);
    }

    /// <summary>A road part's class, surface, flags, width and attributes; false (counted) when it is no road of the network.</summary>
    internal static bool Classify(Part p, LaneWidths? lanes, SortedDictionary<string, int>? skipped = null)
    {
        var t = p.Tags;
        var way = new DesignWay(p.Id, p.Refs, t);
        // the design import is flat and skips tunnels; here they are bores
        if (OsmClasses.SkipReason(way, paths: true, busways: true) is { } why && !why.StartsWith("a tunnel", StringComparison.Ordinal))
        {
            if (skipped != null) skipped[why] = skipped.GetValueOrDefault(why) + 1;
            return false;
        }
        if (OsmClasses.Of(way) is not { } tlm) return false;
        var cls = RoadFormat.ParseClass(tlm.Class);
        if (cls == RoadClass.Unknown) return false;
        string highway = t.GetValueOrDefault("highway", "");

        var flags = StructureFlags(t);
        if (highway == "steps") flags |= RoadFlags.Stairs;
        if (highway == "cycleway" || t.GetValueOrDefault("bicycle") == "designated") flags |= RoadFlags.Cycle;
        if (t.GetValueOrDefault("access") is "private" or "no" || t.GetValueOrDefault("motor_vehicle") is "private" or "no")
            flags |= RoadFlags.Restricted;

        // one-way in the way's own drawing: the traffic's direction is known exactly, as BD TOPO's sens_de_circulation is
        bool roundabout = t.GetValueOrDefault("junction") is "roundabout" or "circular";
        sbyte oneWay = t.GetValueOrDefault("oneway") switch
        {
            "yes" or "true" or "1" => 1,
            "-1" or "reverse" => -1,
            "no" or "false" or "0" => 0,
            null when roundabout || highway == "motorway" => 1,
            _ => 0,
        };

        var attrFlags = RoadFormat.ParseAttrFlags(roundabout ? "Wahr" : null, tlm.Owner);
        // a bus-only road (#2317), as the Swiss overlay reads one (#1107): no car is routed onto it, buses map onto it
        if (highway == "busway") attrFlags |= RoadAttrFlags.BusOnly;
        p.Cls = cls;
        p.Surface = Surface(t, cls);
        p.Flags = flags;
        p.Width = RoadFormat.WidthFor(cls, flags);
        p.Attr = new RoadAttributes(
            Flags: attrFlags,
            OneWay: oneWay,
            Layer: RoadFormat.LayerFor(t.GetValueOrDefault("layer"), flags),
            Priority: RoadFormat.PriorityFor(cls, tlm.Importance),
            WidthCm: WidthCm(t, cls, oneWay, lanes));
        return true;
    }

    /// <summary>Bridge and tunnel from <c>bridge</c> / <c>tunnel</c>: a building passage or an avalanche gallery is neither.</summary>
    private static RoadFlags StructureFlags(Dictionary<string, string> t)
    {
        var flags = RoadFlags.None;
        if (t.TryGetValue("bridge", out var b) && b is not ("no" or "abandoned" or "proposed")) flags |= RoadFlags.Bridge;
        else if (t.TryGetValue("tunnel", out var u) && u is not ("no" or "building_passage" or "avalanche_protector")) flags |= RoadFlags.Tunnel;
        return flags;
    }

    private static RoadSurface Surface(Dictionary<string, string> t, RoadClass cls) => t.GetValueOrDefault("surface") switch
    {
        "asphalt" or "concrete" or "concrete:plates" or "concrete:lanes" or "paved" or "paving_stones" or "sett" or "cobblestone"
            or "chipseal" or "brick" or "metal" or "wood" => RoadSurface.Paved,
        "unpaved" or "gravel" or "fine_gravel" or "compacted" or "dirt" or "earth" or "ground" or "grass" or "sand" or "mud"
            or "pebblestone" or "woodchips" or "rock" => RoadSurface.Natural,
        _ => cls <= RoadClass.Lane ? RoadSurface.Paved : RoadSurface.Unknown,
    };

    /// <summary>
    /// The carriageway's width (cm) the network stage starts from (#2217): OSM's <c>width</c>, else with a profile's lane widths
    /// (<see cref="RulesProfile.Lanes"/>) an ordinary car road's lanes × its lane width (its OSM <c>lanes</c>, else one each way, one on a one-way);
    /// 0 (the class width) otherwise. Motorways, expressways and ramps are sized from their lanes by the network stage.
    /// </summary>
    internal static ushort WidthCm(Dictionary<string, string> t, RoadClass cls, sbyte oneWay, LaneWidths? lanes)
    {
        if (OsmClasses.Metres(t.GetValueOrDefault("width")) is { } w and > 1 and < 40) return (ushort)Math.Round(w * 100);
        if (lanes is not { } widths || cls > RoadClass.Lane || RoadCrossSection.IsHighSpeed(cls)) return 0;
        int count = OsmClasses.Int(t.GetValueOrDefault("lanes")) ?? 0;
        if (count <= 0) count = oneWay != 0 ? 1 : 2;
        int kmh = int.TryParse(OsmSpeed.Kmh(t.GetValueOrDefault("maxspeed")), NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 50;
        return (ushort)Math.Round((Math.Min(count, 8) * widths.At(kmh) + BikeLanes(t, oneWay) * BikeLaneM) * 100);
    }

    /// <summary>(#3263) A painted bike lane's width (m) beside the car lanes, as the network stage lays it.</summary>
    internal const double BikeLaneM = 1.5;

    /// <summary>
    /// (#3263) The bike lanes OSM tags on the carriageway (<c>cycleway</c>, <c>cycleway:both|left|right</c> = <c>lane</c>): OSM's
    /// <c>lanes</c> does not count them, so without them the car lanes were squeezed to 2.3 m (Pond Mills Rd, Sandford St) and
    /// lost their arrows. A plain <c>cycleway=lane</c> is one each side, on a one-way the one on its right.
    /// </summary>
    internal static int BikeLanes(Dictionary<string, string> t, sbyte oneWay)
    {
        static bool Lane(string? v) => v is "lane";
        if (Lane(t.GetValueOrDefault("cycleway:both"))) return 2;
        int sides = (Lane(t.GetValueOrDefault("cycleway:left")) ? 1 : 0) + (Lane(t.GetValueOrDefault("cycleway:right")) ? 1 : 0);
        if (sides > 0) return sides;
        return Lane(t.GetValueOrDefault("cycleway")) ? (oneWay != 0 ? 1 : 2) : 0;
    }

    /// <summary>A track: its gauge, tram, siding and street running, as the TLM extractor flags a rail row (#2063).</summary>
    private static void ClassifyRail(Part p)
    {
        var t = p.Tags;
        var flags = StructureFlags(t);
        if (t.GetValueOrDefault("railway") is "narrow_gauge" || (OsmClasses.Int(t.GetValueOrDefault("gauge")) is int g && g < 1400)) flags |= RoadFlags.NarrowGauge;
        if (t.GetValueOrDefault("railway") is "tram" or "light_rail" or "subway") flags |= RoadFlags.Tramway;
        if (t.GetValueOrDefault("railway") == "funicular") flags |= RoadFlags.Funicular;
        var attrFlags = t.GetValueOrDefault("embedded") is "yes" or "partial" ? RoadAttrFlags.OnStreet : RoadAttrFlags.None;
        var more = t.GetValueOrDefault("service") is "siding" or "yard" or "spur" ? RoadAttrFlags2.RailSiding : RoadAttrFlags2.None;
        p.Cls = RoadClass.Railway;
        p.Surface = RoadSurface.Unknown;
        p.Flags = flags;
        p.Width = (flags & RoadFlags.NarrowGauge) != 0 ? 3.6f : 4.6f;
        p.Attr = new RoadAttributes(Flags: attrFlags, Layer: RoadFormat.LayerFor(t.GetValueOrDefault("layer"), flags), More: more);
    }

    /// <summary>
    /// One-way car ways with another one-way of their highway family 2-40 m away running the other way over half their
    /// length are one carriageway of a divided road (<see cref="RoadFlags.Divided"/>, as a TLM <c>richtungsgetrennt</c> line),
    /// every motorway carriageway too; links and rings never. Their width: their lanes × the lane width, as #2153 sizes an
    /// imported design's (the network stage leaves a divided ordinary road at its segment's width).
    /// </summary>
    private static void MarkDivided(Region region)
    {
        var lanes = region.Rules.Lanes;
        // service roads' one-way pairs are drive-through loops and lot lanes, not carriageways
        static string Family(string h) => h.EndsWith("_link", StringComparison.Ordinal) || h is "service" or "track" ? "" : h is "trunk" or "motorway" ? "fast" : h;
        var candidates = region.Roads.Where(p => p.Attr.OneWay != 0 && !p.Attr.Has(RoadAttrFlags.Roundabout) && p.Cls <= RoadClass.Lane
            && Family(p.Tags.GetValueOrDefault("highway", "")) != "").ToList();
        // the candidates' segments in 50 m cells, each with its traffic's direction
        const double Cell = 50;
        var grid = new Dictionary<(long, long), List<(int Way, int Seg)>>();
        for (int w = 0; w < candidates.Count; w++)
        {
            var p = candidates[w];
            for (int i = 0; i + 1 < p.E.Length; i++)
            {
                double x0 = Math.Min(p.E[i], p.E[i + 1]) - DualMaxM, x1 = Math.Max(p.E[i], p.E[i + 1]) + DualMaxM;
                double y0 = Math.Min(p.N[i], p.N[i + 1]) - DualMaxM, y1 = Math.Max(p.N[i], p.N[i + 1]) + DualMaxM;
                for (long cx = (long)Math.Floor(x0 / Cell); cx <= (long)Math.Floor(x1 / Cell); cx++)
                    for (long cy = (long)Math.Floor(y0 / Cell); cy <= (long)Math.Floor(y1 / Cell); cy++)
                    {
                        if (!grid.TryGetValue((cx, cy), out var list)) grid[(cx, cy)] = list = new();
                        list.Add((w, i));
                    }
            }
        }
        for (int w = 0; w < candidates.Count; w++)
        {
            var p = candidates[w];
            bool divided = p.Tags.GetValueOrDefault("highway") == "motorway";
            if (!divided)
            {
                string family = Family(p.Tags.GetValueOrDefault("highway", ""));
                int samples = 0, paired = 0;
                for (double s = 2.5; s < p.Length; s += 10)
                {
                    var (e, n, te, tn) = At(p, s);
                    double se = te * p.Attr.OneWay, sn = tn * p.Attr.OneWay;   // the traffic's direction
                    samples++;
                    if (!grid.TryGetValue(((long)Math.Floor(e / Cell), (long)Math.Floor(n / Cell)), out var near)) continue;
                    foreach (var (ow, seg) in near)
                    {
                        if (ow == w) continue;
                        var o = candidates[ow];
                        if (Family(o.Tags.GetValueOrDefault("highway", "")) != family) continue;
                        double ae = o.E[seg], an = o.N[seg], de = o.E[seg + 1] - ae, dn = o.N[seg + 1] - an, len = Math.Sqrt(de * de + dn * dn);
                        if (len < 1e-6) continue;
                        double ue = de / len * o.Attr.OneWay, un = dn / len * o.Attr.OneWay;
                        if (se * ue + sn * un > -Math.Cos(30 * Math.PI / 180)) continue;   // not running the other way
                        double t = Math.Clamp(((e - ae) * de + (n - an) * dn) / (len * len), 0, 1);
                        double d = Math.Sqrt(Sq(e - ae - t * de) + Sq(n - an - t * dn));
                        if (d >= DualMinM && d <= DualMaxM) { paired++; break; }
                    }
                }
                divided = samples > 0 && paired * 2 >= samples;
            }
            if (!divided) continue;
            p.Flags |= RoadFlags.Divided;
            region.Divided++;
            float width = RoadFormat.WidthFor(p.Cls, p.Flags);
            if (lanes is { } widths && !RoadCrossSection.IsHighSpeed(p.Cls) && OsmClasses.Metres(p.Tags.GetValueOrDefault("width")) is null)
            {
                int count = OsmClasses.Int(p.Tags.GetValueOrDefault("lanes")) ?? 0;
                if (count <= 0) count = 2;
                int kmh = int.TryParse(OsmSpeed.Kmh(p.Tags.GetValueOrDefault("maxspeed")), NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 50;
                width = (float)Math.Max(width, Math.Min(count, 6) * widths.At(kmh));
            }
            p.Width = width;
        }
    }

    /// <summary>How far beside a road's centreline a sidewalk way may run and still be its own (kerb to path, with a boulevard).</summary>
    private const double WalkMinM = 2.0, WalkMaxM = 22.0;

    /// <summary>
    /// The sides of a car road with a sidewalk mapped as a way of its own (#2217): London maps nearly every sidewalk as
    /// <c>footway=sidewalk</c> beside a street that carries no <c>sidewalk</c> tag. A side has one where such a way runs parallel
    /// (within 25°) 2-22 m off the centreline at 40 % of the road's stations, every 10 m. The footways themselves are not
    /// imported (the design import's rule), so the road draws its own.
    /// </summary>
    internal static void Sidewalks(List<Part> roads, List<Part> walks)
    {
        const double Cell = 50;
        var grid = new Dictionary<(long, long), List<(int Walk, int Seg)>>();
        for (int w = 0; w < walks.Count; w++)
        {
            var p = walks[w];
            for (int i = 0; i + 1 < p.E.Length; i++)
                for (long cx = (long)Math.Floor((Math.Min(p.E[i], p.E[i + 1]) - WalkMaxM) / Cell); cx <= (long)Math.Floor((Math.Max(p.E[i], p.E[i + 1]) + WalkMaxM) / Cell); cx++)
                    for (long cy = (long)Math.Floor((Math.Min(p.N[i], p.N[i + 1]) - WalkMaxM) / Cell); cy <= (long)Math.Floor((Math.Max(p.N[i], p.N[i + 1]) + WalkMaxM) / Cell); cy++)
                    {
                        if (!grid.TryGetValue((cx, cy), out var list)) grid[(cx, cy)] = list = new();
                        list.Add((w, i));
                    }
        }
        double cosMax = Math.Cos(25 * Math.PI / 180);
        foreach (var r in roads)
        {
            if (r.Cls > RoadClass.Lane || RoadCrossSection.IsHighSpeed(r.Cls) || r.Cls == RoadClass.Ramp) continue;
            int samples = 0, left = 0, right = 0;
            for (double s = 5; s < r.Length - 2; s += 10)
            {
                var (e, n, te, tn) = At(r, s);
                samples++;
                if (!grid.TryGetValue(((long)Math.Floor(e / Cell), (long)Math.Floor(n / Cell)), out var near)) continue;
                bool l = false, rt = false;
                foreach (var (w, seg) in near)
                {
                    var o = walks[w];
                    double ae = o.E[seg], an = o.N[seg], de = o.E[seg + 1] - ae, dn = o.N[seg + 1] - an, len = Math.Sqrt(de * de + dn * dn);
                    if (len < 1e-6 || Math.Abs((te * de + tn * dn) / len) < cosMax) continue;
                    double t = ((e - ae) * de + (n - an) * dn) / (len * len);
                    if (t < 0 || t > 1) continue;
                    double qe = ae + t * de - e, qn = an + t * dn - n, d = Math.Sqrt(qe * qe + qn * qn);
                    if (d < WalkMinM || d > WalkMaxM) continue;
                    if (te * qn - tn * qe > 0) l = true; else rt = true;   // left of the drawing: the cross product's sign
                }
                if (l) left++;
                if (rt) right++;
            }
            if (samples == 0) continue;
            r.WalkLeft = left * 5 >= samples * 2;
            r.WalkRight = right * 5 >= samples * 2;
        }
    }

    /// <summary>
    /// Each bridge's and tunnel's open ends (#2217): OSM splits a structure from its approaches, so a structure part's end is
    /// open where no other part of the same kind of structure ends there. Every structure end learns the open ends of its
    /// structure nearest along it (at most two), so its height is the ground's there, straight between them (BD TOPO's
    /// lines are draped whole; the bare-earth DTM has no deck, and the ground under a deck is the river).
    /// </summary>
    private static void Structures(Region region, List<Part> parts)
    {
        var structures = parts.Where(p => p.IsStructure).ToList();
        if (structures.Count == 0) return;
        foreach (var p in structures) { if ((p.Flags & RoadFlags.Bridge) != 0) region.Bridges++; else region.Tunnels++; }
        // ends per node and kind: (part, end 0 or 1)
        var at = new Dictionary<(long Node, bool Bridge), List<(int Part, int End)>>();
        for (int i = 0; i < structures.Count; i++)
        {
            bool bridge = (structures[i].Flags & RoadFlags.Bridge) != 0;
            foreach (int end in (int[])[0, 1])
            {
                var key = (end == 0 ? structures[i].Refs[0] : structures[i].Refs[^1], bridge);
                if (!at.TryGetValue(key, out var list)) at[key] = list = new();
                list.Add((i, end));
            }
        }
        // Dijkstra along the structure graph from every open end (ends a few hundred: a short search each)
        var open = at.Where(kv => kv.Value.Count == 1).Select(kv => kv.Key).ToList();
        var reach = new Dictionary<(int Part, int End), List<(double Lat, double Lon, double M)>>();
        foreach (var start in open)
        {
            var (sp, se) = at[start][0];
            var s = structures[sp];
            var origin = se == 0 ? (s.Lat[0], s.Lon[0]) : (s.Lat[^1], s.Lon[^1]);
            var dist = new Dictionary<(long, bool), double> { [start] = 0 };
            var queue = new PriorityQueue<(long Node, bool Bridge), double>();
            queue.Enqueue(start, 0);
            while (queue.TryDequeue(out var node, out double d))
            {
                if (d > dist[node] || d > 5000) continue;
                foreach (var (pi, end) in at[node])
                {
                    Add(reach, (pi, end), (origin.Item1, origin.Item2, d));
                    var q = structures[pi];
                    var other = (end == 0 ? q.Refs[^1] : q.Refs[0], node.Bridge);
                    double nd = d + q.Length;
                    if (!dist.TryGetValue(other, out double old) || nd < old - 1e-9)
                    {
                        dist[other] = nd;
                        queue.Enqueue(other, nd);
                    }
                }
            }
        }
        for (int i = 0; i < structures.Count; i++)
            structures[i].Ends = [Nearest(reach, (i, 0)), Nearest(reach, (i, 1))];

        static void Add(Dictionary<(int, int), List<(double, double, double)>> r, (int, int) key, (double, double, double) v)
        {
            if (!r.TryGetValue(key, out var list)) r[key] = list = new();
            list.Add(v);
        }
        static (double Lat, double Lon, double M)[] Nearest(Dictionary<(int, int), List<(double Lat, double Lon, double M)>> r, (int, int) key) =>
            r.TryGetValue(key, out var list) ? list.OrderBy(x => x.M).Take(2).ToArray() : [];
    }

    // ---- per frame -----------------------------------------------------------------------------

    /// <summary>
    /// The region's parts on a frame's plane, each one <see cref="RoadExtractor.SourceLine"/> (the extractor drapes, densifies,
    /// cuts and keys them as TLM's). A structure's points carry their height: the ground at its open ends (plus the drape's
    /// lift), straight between them by the metres along it; where the frame has no ground at either, it is draped.
    /// </summary>
    public static List<RoadExtractor.SourceLine> Lines<TTile>(Region region, IRoadSpace<TTile> space) where TTile : struct, IEquatable<TTile>
    {
        var planar = new List<Planar>(region.Roads.Count + region.Rails.Count);
        foreach (var p in region.Roads.Concat(region.Rails))
        {
            var x = new double[p.Lat.Length];
            var y = new double[p.Lat.Length];
            var along = new double[p.Lat.Length];
            for (int i = 0; i < x.Length; i++)
            {
                (x[i], y[i]) = space.FromLatLon(p.Lat[i], p.Lon[i]);
                if (i > 0) along[i] = along[i - 1] + Math.Sqrt(Sq(x[i] - x[i - 1]) + Sq(y[i] - y[i - 1]));
            }
            planar.Add(new Planar(p, x, y, new double[x.Length], along, false));
        }
        bool ontario = region.Rules.Id == RulesProfileId.Ontario;
        // a bridge end over a lower line (#3381): the ground beyond that line, and its approach raised across it
        // the lidar's surface model (#3514): the decks it shows clear, and the ends it confirms
        var decks = ontario && region.Surface != null ? LidarDecks(region, planar, space) : null;
        var ends = ontario ? DeckEnds(planar, space, decks) : default;
        var was = decks is { Count: > 0 } ? new List<Planar>(planar) : null;   // the bridges as without it, for the log
        Lay(planar, ends.Ground, decks);
        // a deck the DTM keeps (#3309, Ontario's HRDEM): the line under it is lowered to its own ground outside the deck
        var kept = ontario ? KeptDecks(planar, space) : null;
        if (was != null)
        {
            var plain = DeckEnds(was, space, quiet: true);
            Lay(was, plain.Ground, null);
            LogDecks(region, decks!, was, planar, KeptDecks(was, space, quiet: true), kept!, plain.Raised, ends.Raised, space);
        }

        void Lay(List<Planar> on, Dictionary<(double Lat, double Lon), double>? beyond, Dictionary<int, LidarBridge>? fitted)
        {
            for (int k = 0; k < on.Count; k++)
            {
                var (p, x, _, _, along, _) = on[k];
                if (!p.IsStructure) continue;
                if (fitted != null && fitted.TryGetValue(k, out var bridge) && bridge.Rule == 1)
                {
                    on[k] = OnDeck(on[k], bridge.Heights[(p.Id, p.Index)]);
                    continue;
                }
                double? h0 = EndHeight(p.Ends![0], space, beyond), h1 = EndHeight(p.Ends![1], space, beyond);
                if (h0 is null && h1 is null) continue;   // no ground at any open end in this frame's reach: draped
                double a = h0 ?? h1!.Value, b = h1 ?? h0!.Value;
                double total = Math.Max(along[^1], 1e-6);
                var z = new double[x.Length];
                for (int i = 0; i < x.Length; i++) z[i] = a + (b - a) * (along[i] / total);
                on[k] = on[k] with { Z = z, Structure = true };
            }
        }

        var lines = new List<RoadExtractor.SourceLine>(planar.Count);
        for (int k = 0; k < planar.Count; k++)
        {
            var (p, x, y, z, _, structure) = planar[k];
            var flags = structure ? p.Flags : p.Flags & ~(RoadFlags.Bridge | RoadFlags.Tunnel);
            List<RoadExtractor.Notch>? windows = null;
            if (kept != null && kept.TryGetValue(k, out var n)) (windows ??= new()).AddRange(n);
            if (ends.Raised != null && ends.Raised.TryGetValue(k, out var r)) (windows ??= new()).AddRange(r);
            lines.Add(new RoadExtractor.SourceLine(new GeoPackageReader.Polyline(x, y, z), p.Cls, p.Surface, flags, p.Width,
                p.Attr, p.Uuid, p.Index) { Notches = windows?.ToArray() });
        }
        return lines;
    }

    /// <summary>
    /// A structure end's height: the ground at the open ends it reaches, weighted by the metres to each, plus the drape's lift.
    /// An open end over a lower line takes the ground beyond it instead (<paramref name="beyond"/>, #3381).
    /// </summary>
    private static double? EndHeight<TTile>((double Lat, double Lon, double M)[] ends, IRoadSpace<TTile> space,
        Dictionary<(double Lat, double Lon), double>? beyond) where TTile : struct, IEquatable<TTile>
    {
        double sum = 0, weights = 0;
        foreach (var (lat, lon, m) in ends)
        {
            var (x, y) = space.FromLatLon(lat, lon);
            double? at = beyond != null && beyond.TryGetValue((lat, lon), out double b) ? b : space.Ground.Sample(x, y);
            if (at is not { } g) continue;
            if (m < 0.01) return g + EndLift;   // the end itself is open
            sum += (g + EndLift) / m;
            weights += 1 / m;
        }
        return weights > 0 ? sum / weights : null;
    }

    // ---- the region's files --------------------------------------------------------------------

    /// <summary>The street names file (#2242): each named way's key and its <c>name</c>, for RoadGen's name blades.</summary>
    public const string NamesFileName = "osm_names.tsv";

    /// <summary>The street furniture file (#2242): mapped bus stops and bollards, for RoadGen's furniture pass.</summary>
    public const string FurnitureFileName = "osm_furniture.tsv";

    /// <summary>
    /// What a node is as street furniture (#2242): <c>bus_stop</c> (<c>highway=bus_stop</c>), <c>bollard</c>
    /// (<c>barrier=bollard</c>); null otherwise. Poles, lights and hydrants are placed by rule: London maps few of them.
    /// </summary>
    public static string? FurnitureOf(IReadOnlyDictionary<string, string> t) =>
        t.GetValueOrDefault("highway") == "bus_stop" ? "bus_stop" : t.GetValueOrDefault("barrier") == "bollard" ? "bollard" : null;

    /// <summary>
    /// <c>osm_overlay.tsv</c>, <c>osm_nodes.tsv</c>, <c>osm_rail.tsv</c>, <c>osm_rail_nodes.tsv</c> and a report into
    /// <paramref name="dir"/>, every position on the region's plane (the header's <c>crs=</c>); the same input gives the same
    /// bytes (rows sorted as the Swiss overlay's).
    /// </summary>
    public static void WriteFiles(Region region, string dir)
    {
        var inv = CultureInfo.InvariantCulture;
        Directory.CreateDirectory(dir);
        var (minE, minN) = region.Plane.FromLatLon(region.Box.S, region.Box.W);
        var (maxE, maxN) = region.Plane.FromLatLon(region.Box.N, region.Box.E);
        string pbfName = Path.GetFileName(region.Pbf);
        // the "TLM lines" the overlay's and the nodes' code expect are the ways themselves
        var lines = region.Roads.Select(p => new OsmOverlay.TlmLine(p.Uuid, p.Index, p.Tags.GetValueOrDefault("highway", ""),
            (p.Flags & RoadFlags.Divided) != 0, p.E, p.N, p.Width / 2)).ToList();
        var ways = region.Roads.Select(p => new OsmOverlay.OsmWay(p.Id, p.E, p.N, p.Tags, p.Refs)).ToList();
        var rows = new List<OsmOverlay.Row>(lines.Count);
        for (int i = 0; i < lines.Count; i++)
        {
            string fallback0 = OsmSpeed.Default(region.Rules, ways[i].Tags.GetValueOrDefault("maxspeed:type"), ways[i].Tags.GetValueOrDefault("highway"));
            if (region.Roads[i] is { Merged: { } spans } merged)
            {
                // a merged dual carriageway (#2439): a row per span of the other side's ways, its explicit section in the profile column
                foreach (var span in spans)
                {
                    var (fk, bk) = (merged.Kerb!.Value, span.Backward.Kerb!.Value);
                    var tags = MergedTags(merged.OwnTags!, fk, span.Backward.Tags, bk);
                    var x = MergedSection(merged.OwnTags!, fk, span.Backward.Tags, bk, span.GapM, region.Rules);
                    var m = OsmOverlay.MakeRow(lines[i], ways[i] with { Tags = tags }, true, span.From, span.To, [false]) with { Profile = x.Text };
                    if (m.MaxSpeedFwd == "") m = m with { MaxSpeedFwd = fallback0 };
                    if (m.MaxSpeedBwd == "") m = m with { MaxSpeedBwd = fallback0 };
                    rows.Add(m);
                }
                continue;
            }
            var row = OsmOverlay.MakeRow(lines[i], ways[i], true, 0, region.Roads[i].Length, [false]);
            // a sidewalk mapped as its own footway (London maps nearly all of them so): the footway is not imported
            // (footway=sidewalk is skipped), so the road draws it, as the design import does (#2090)
            if (row.SidewalkLeft == "separate" || (row.SidewalkLeft == "" && region.Roads[i].WalkLeft)) row = row with { SidewalkLeft = "yes" };
            if (row.SidewalkRight == "separate" || (row.SidewalkRight == "" && region.Roads[i].WalkRight)) row = row with { SidewalkRight = "yes" };
            // a limit OSM gives as a type alone, or a motorway with none: the profile's (OsmSpeed.Default)
            string fallback = OsmSpeed.Default(region.Rules, ways[i].Tags.GetValueOrDefault("maxspeed:type"), ways[i].Tags.GetValueOrDefault("highway"));
            if (row.MaxSpeedFwd == "") row = row with { MaxSpeedFwd = fallback };
            if (row.MaxSpeedBwd == "") row = row with { MaxSpeedBwd = fallback };
            // a two-way left-turn lane down the middle (#2516, Ontario): its explicit section in the profile column
            if (TurnLaneSection(region.Roads[i], region.Rules) is { } turn)
            {
                row = row with { Profile = turn.Text };
                region.TurnLanes.Ways++;
                region.TurnLanes.Metres += region.Roads[i].Length;
            }
            rows.Add(row);
        }
        rows.Sort((a, b) => { int c = string.CompareOrdinal(a.Uuid, b.Uuid); return c != 0 ? c : a.Part != b.Part ? a.Part.CompareTo(b.Part) : a.From.CompareTo(b.From); });
        // the overlay's and the nodes' headers name the plane after the TLM file they would name: "tlm=none crs=..."
        string crsName = $"none crs={region.Crs}";
        string overlay = OsmOverlay.Format(rows, pbfName, crsName, minE, minN, maxE, maxN);
        File.WriteAllText(Path.Combine(dir, OsmOverlay.FileName), overlay);

        var (nodeRows, stats) = OsmNodes.Snap(lines, ways, rows, region.Points, region.Relations,
            id => region.Nodes.TryGetValue(id, out var q) ? q : null, controls: true);
        File.WriteAllText(Path.Combine(dir, OsmNodes.FileName), OsmNodes.Format(nodeRows, pbfName, crsName, minE, minN, maxE, maxN));

        // rail: each track its own row over its length, its nodes snapped onto the tracks
        var rails = region.Rails.Select(p => new OsmRail.TlmRail(p.Uuid, p.Index, "Zug", p.E, p.N)).ToList();
        var railWays = region.Rails.Select(p => new OsmRail.Way(p.Id, p.E, p.N, p.Refs, p.Tags)).ToList();
        var railRows = region.Rails.Select(p => new OsmRail.Row(p.Uuid, p.Index, 0, Math.Round(p.Length, 1), p.Id, true, p.Tags))
            .OrderBy(r => r.Uuid, StringComparer.Ordinal).ThenBy(r => r.Part).ToList();
        var railNodes = OsmRail.Nodes(rails, railWays, region.RailPoints, region.Platforms);
        string head = string.Create(inv, $"osm={pbfName} tlm={crsName} bbox={minE:F0},{minN:F0},{maxE:F0},{maxN:F0}");
        File.WriteAllText(Path.Combine(dir, OsmRail.FileName), OsmRail.Format(railRows, head));
        File.WriteAllText(Path.Combine(dir, OsmRail.NodesFileName), OsmRail.FormatNodes(railNodes, head));

        // #2242: the ways' names and the mapped furniture, sorted, for RoadGen's street look
        var names = new System.Text.StringBuilder("# osm_names v1 (c) OpenStreetMap contributors, ODbL\nuuid\tname\n");
        foreach (var (uuid, name) in region.Roads.Where(p => !string.IsNullOrWhiteSpace(p.Tags.GetValueOrDefault("name")))
                     .Select(p => (p.Uuid, Name: p.Tags["name"].Replace('\t', ' ').Trim())).Distinct().OrderBy(x => x.Uuid, StringComparer.Ordinal))
            names.Append(uuid).Append('\t').Append(name).Append('\n');
        File.WriteAllText(Path.Combine(dir, NamesFileName), names.ToString());
        var furniture = new System.Text.StringBuilder(string.Create(inv, $"# osm_furniture v1 crs={region.Crs} (c) OpenStreetMap contributors, ODbL\nkind\tid\te\tn\n"));
        foreach (var (kind, id, e, n) in region.Furniture.OrderBy(f => f.Id))
            furniture.Append(string.Create(inv, $"{kind}\t{id}\t{e:F2}\t{n:F2}\n"));
        File.WriteAllText(Path.Combine(dir, FurnitureFileName), furniture.ToString());

        string report = Report(region, rows, nodeRows, stats, railRows, railNodes);
        File.WriteAllText(Path.Combine(dir, "osm_roads_report.txt"), report);
        Console.Write(report);
    }

    private static string Report(Region region, List<OsmOverlay.Row> rows, List<OsmNodes.NodeRow> nodes, OsmNodes.Stats stats,
        List<OsmRail.Row> railRows, List<OsmRail.NodeRow> railNodes)
    {
        var sb = new System.Text.StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append(inv, $"OSM roads (#2217) from {Path.GetFileName(region.Pbf)}, crs={region.Crs}\n");
        sb.Append(inv, $"  road parts {region.Roads.Count:N0}, {region.Roads.Sum(p => p.Length) / 1000:N1} km; by class: ")
            .Append(string.Join(", ", region.Roads.GroupBy(p => p.Cls).OrderBy(g => g.Key).Select(g => string.Create(inv, $"{g.Key} {g.Count()} ({g.Sum(p => p.Length) / 1000:N1} km)"))))
            .Append('\n');
        sb.Append(CultureInfo.InvariantCulture, $"  streets mapped twice (#3213): {region.OnTop.Count:N0} stretches dropped ({region.OnTop.Sum(t => t.M):F0} m)\n");
        sb.Append(region.Dual.Format());
        sb.Append(region.TurnLanes.Format());
        sb.Append("  divided by highway: ").Append(string.Join(", ", region.Roads.Where(p => (p.Flags & RoadFlags.Divided) != 0)
            .GroupBy(p => p.Tags.GetValueOrDefault("highway", "")).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"))).Append('\n');
        sb.Append(inv, $"  divided carriageways {region.Divided:N0}, bridges {region.Bridges:N0}, tunnels {region.Tunnels:N0}; one-way parts {region.Roads.Count(p => p.Attr.OneWay != 0):N0}\n");
        sb.Append(inv, $"  rows with lanes {rows.Count(r => r.Lanes != "" || r.LanesFwd != "" || r.LanesBwd != ""):N0}, turn:lanes {rows.Count(r => r.TurnFwd != "" || r.TurnBwd != ""):N0}, ")
            .Append(inv, $"maxspeed {rows.Count(r => r.MaxSpeedFwd != "" || r.MaxSpeedBwd != ""):N0}, sidewalks {rows.Count(r => r.SidewalkLeft is "yes" || r.SidewalkRight is "yes"):N0}, ")
            .Append(inv, $"cycleways {rows.Count(r => r.CyclewayLeft is "lane" or "track" || r.CyclewayRight is "lane" or "track"):N0}, bus lanes {rows.Count(r => r.BusLeft != "" || r.BusRight != ""):N0}\n");
        sb.Append("  skipped ways: ").Append(string.Join(", ", region.Skipped.Select(kv => $"{kv.Key} {kv.Value}"))).Append('\n');
        sb.Append(inv, $"  nodes: signals {stats.Signals:N0} ({stats.SignalsHighway:N0} highway=traffic_signals, {stats.SignalsUnmatched:N0} on no road), ")
            .Append(inv, $"crossings {stats.Crossings:N0} ({stats.CrossingsUnmatched:N0} on no road), stop/give-way {stats.Controls:N0} ({stats.ControlsUnmatched:N0} on no road)\n");
        sb.Append("  node rows: ").Append(string.Join(", ", nodes.GroupBy(r => r.Kind + (r.Kind == "stop" && r.Value == "all" ? " (all-way)" : "") + "/" + r.Junction)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"))).Append('\n');
        sb.Append(inv, $"  restrictions: {stats.Restrictions:N0} read, {stats.RestrictionsMapped:N0} mapped ({nodes.Count(r => r.Kind == "restriction" && r.Tags.Contains("conditional=", StringComparison.Ordinal)):N0} conditional), ")
            .Append(inv, $"{stats.RestrictionsViaWay:N0} via a way, {stats.RestrictionsUnmatched:N0} unmatched, {stats.RestrictionsOther:N0} other values\n");
        sb.Append(inv, $"  rail: {railRows.Count:N0} track parts, {region.Rails.Sum(p => p.Length) / 1000:N1} km; nodes ")
            .Append(string.Join(", ", railNodes.GroupBy(n => n.Kind).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}"))).Append('\n');
        return sb.ToString();
    }

    // ---- geometry ------------------------------------------------------------------------------

    private static double Sq(double v) => v * v;

    private static double Length(double[] e, double[] n)
    {
        double s = 0;
        for (int i = 1; i < e.Length; i++) s += Math.Sqrt(Sq(e[i] - e[i - 1]) + Sq(n[i] - n[i - 1]));
        return s;
    }

    /// <summary>The point <paramref name="s"/> metres along a part and the unit direction of its drawing there.</summary>
    private static (double E, double N, double Te, double Tn) At(Part p, double s)
    {
        for (int i = 0; i + 1 < p.E.Length; i++)
        {
            double de = p.E[i + 1] - p.E[i], dn = p.N[i + 1] - p.N[i], len = Math.Sqrt(de * de + dn * dn);
            if (s <= len || i + 2 == p.E.Length)
            {
                double t = len > 0 ? Math.Clamp(s / len, 0, 1) : 0;
                return (p.E[i] + t * de, p.N[i] + t * dn, len > 0 ? de / len : 1, len > 0 ? dn / len : 0);
            }
            s -= len;
        }
        return (p.E[0], p.N[0], 1, 0);
    }
    // ---- self-check (--osm-check) ----------------------------------------------------------------

    /// <summary>
    /// A synthetic crossroads on a transverse Mercator at 43° N: an all-way stop, a conditional left-turn ban, a sidewalk
    /// mapped as its own way, a divided pair, a bridge of two parts between two approaches; written and read back
    /// through the readers. Prints what fails; 0 when all hold.
    /// </summary>
    public static int SelfCheck()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what) { if (!ok) fails.Add(what); }
        var plane = SourceCrs.Parse("tm:43,-81,1,0,0:wgs84");
        var nodes = new Dictionary<long, (double E, double N)>();
        var roads = new List<Part>();
        Part Way(long id, Dictionary<string, string> tags, params (long Id, double E, double N)[] pts)
        {
            foreach (var q in pts) nodes[q.Id] = (q.E, q.N);
            var ll = pts.Select(q => plane.ToLatLon(q.E, q.N)).ToArray();
            var e = pts.Select(q => q.E).ToArray();
            var n = pts.Select(q => q.N).ToArray();
            var part = new Part { Id = id, Index = 0, Lat = ll.Select(x => x.LatDeg).ToArray(), Lon = ll.Select(x => x.LonDeg).ToArray(), E = e, N = n, Refs = pts.Select(q => q.Id).ToArray(), Tags = tags, Length = Length(e, n) };
            roads.Add(part);
            return part;
        }
        Dictionary<string, string> T(params string[] kv) => Enumerable.Range(0, kv.Length / 2).ToDictionary(i => kv[2 * i], i => kv[2 * i + 1]);
        var west = Way(1, T("highway", "residential"), (1, 0, 0), (2, 100, 0));
        Way(10, T("highway", "residential"), (2, 100, 0), (3, 200, 0));
        var south = Way(2, T("highway", "residential"), (4, 100, -100), (2, 100, 0));
        Way(3, T("highway", "footway", "footway", "sidewalk"), (20, 0, 8), (21, 200, 8));
        var east = Way(4, T("highway", "secondary", "oneway", "yes", "lanes", "2", "sidewalk", "right"), (30, 0, 300), (6001, 100, 300), (34, 150, 300), (5001, 225, 300), (31, 300, 300));
        var westbound = Way(5, T("highway", "secondary", "oneway", "yes", "lanes", "3", "turn:lanes", "left||", "cycleway:right", "lane"),
            (32, 300, 315), (5002, 225, 315), (35, 150, 315), (6002, 108, 315), (33, 0, 315));
        // a two-way street across both carriageways (#2439): its two nodes on them become one on the merged road's middle
        var across = Way(12, T("highway", "residential"), (50, 150, 250), (34, 150, 300), (35, 150, 315), (51, 150, 380));
        // #3261: a street across both drawn as two ways that meet at a node in the median (London's Jalna Blvd and Dundalk Dr)
        var jalna = Way(41, T("highway", "residential", "name", "Jalna"), (5003, 225, 260), (5001, 225, 300), (5004, 226, 306));
        var dundalk = Way(42, T("highway", "residential", "name", "Dundalk"), (5004, 226, 306), (5002, 225, 315), (5005, 225, 360));
        // ... and one at a slant (London's Springbank Dr across Wonderland Rd S): its carriageway nodes land 8 m apart on the middle,
        // and the merged road takes the joined point as one of its own, in place of both (#3289)
        var spring1 = Way(44, T("highway", "secondary", "name", "Spring"), (6003, 100, 260), (6001, 100, 300), (6004, 104, 307));
        var spring2 = Way(45, T("highway", "secondary", "name", "Spring"), (6004, 104, 307), (6002, 108, 315), (6005, 108, 360));
        // ... but the road's own way carrying on two-way past the median's end, its first step along the middle, is no run across it
        // (#3289, kind 2: London's Richmond St, a 16 m piece with its turn lanes pulled into one point and dropped; its next point
        // lies 7 m on, still between the carriageways' ends)
        var carryOn = Way(46, T("highway", "secondary", "lanes", "4"), (31, 300, 300), (6011, 306, 303), (6012, 330, 307), (6013, 400, 307));
        // ... but a roundabout's ring in the median keeps its points (#3261: London's Beaverbrook Ave ring, pulled into one)
        var ring = Way(43, T("highway", "residential", "junction", "roundabout"), (34, 150, 300), (5021, 160, 305), (5022, 150, 310), (5023, 140, 305), (34, 150, 300));
        // a one-way pair of different names is no dual carriageway
        var couplet1 = Way(13, T("highway", "tertiary", "oneway", "yes", "name", "King"), (60, 0, 600), (61, 300, 600));
        var couplet2 = Way(14, T("highway", "tertiary", "oneway", "yes", "name", "Queens"), (62, 300, 612), (63, 0, 612));
        Way(6, T("highway", "tertiary"), (40, 500, 0), (41, 550, 0));
        var deck1 = Way(7, T("highway", "tertiary", "bridge", "yes", "layer", "1"), (41, 550, 0), (42, 600, 0));
        var deck2 = Way(8, T("highway", "tertiary", "bridge", "yes", "layer", "1"), (42, 600, 0), (43, 650, 0));
        Way(9, T("highway", "tertiary"), (43, 650, 0), (44, 700, 0));
        var busway = Way(11, T("highway", "busway", "lanes", "2"), (44, 700, 0), (45, 700, 200));
        var stop = new OsmNodes.Point(2, 100, 0, T("highway", "stop", "stop", "all"));
        var ban = new PbfReader.Relation(100, [new(PbfReader.MemberType.Way, 2, "from"), new(PbfReader.MemberType.Node, 2, "via"), new(PbfReader.MemberType.Way, 1, "to")],
            T("type", "restriction", "restriction:conditional", "no_left_turn @ (Mo-Fr 07:00-09:00)"));
        var noRed = new PbfReader.Relation(101, [new(PbfReader.MemberType.Way, 2, "from"), new(PbfReader.MemberType.Node, 2, "via"), new(PbfReader.MemberType.Way, 1, "to")],
            T("type", "restriction", "restriction", "no_right_turn_on_red"));
        var (lat0, lon0) = plane.ToLatLon(-50, -150);
        // two dual carriageways crossing (#2472), 14 m apart each way, sharing the four nodes where the carriageways cross
        var dualTags = (string name) => T("highway", "secondary", "oneway", "yes", "lanes", "2", "name", name);
        Way(15, dualTags("Wonder"), (710, 800, 993), (755, 830, 993), (752, 850, 993), (753, 855, 993), (750, 900, 993), (701, 993, 993), (702, 1007, 993), (740, 1030, 993), (711, 1200, 993));
        Way(16, dualTags("Wonder"), (712, 1200, 1007), (704, 1007, 1007), (703, 993, 1007), (751, 906, 1007), (754, 830, 1007), (713, 800, 1007));
        Way(17, T("highway", "secondary", "oneway", "yes", "lanes", "2", "name", "South", "destination:lanes", "London|Hamilton"), (720, 993, 800), (724, 993, 900), (729, 993, 950));
        // (#3022, Huron St) the carriageway mapped as two ways, the link leaving the first one: its lane runs on over the second to the crossing
        Way(38, dualTags("South"), (729, 993, 950), (701, 993, 993), (703, 993, 1007), (721, 993, 1200));
        Way(18, dualTags("South"), (722, 1007, 1200), (730, 1007, 1100), (704, 1007, 1007), (702, 1007, 993), (723, 1007, 800));
        // (#2629) a left turn from South's southbound carriageway into Wonder's eastbound one, mapped as its own links in South's median
        // (London's Wellington Rd at Exeter Rd), with a crossing on it: part of South, its crossing on South's middle
        var innerTurn = Way(23, T("highway", "secondary_link", "oneway", "yes"), (730, 1007, 1100), (731, 1004, 1080), (732, 1003, 1040), (736, 1003, 1020), (704, 1007, 1007));
        var innerOn = Way(24, T("highway", "secondary_link", "oneway", "yes"), (704, 1007, 1007), (737, 1010, 999), (740, 1030, 993));
        // (#3022) South's northbound left turn mapped as its own link (London's trunk link at Huron St x Veterans Memorial Pkwy): off its
        // carriageway at 724, in the median, on to the crossing on the far carriageway; its lane is South's northbound left pocket, as the
        // southbound one's is its turn's (way 23)
        var turnLink = Way(36, T("highway", "secondary_link", "oneway", "yes", "lanes", "1"), (724, 993, 900), (725, 998, 930), (726, 1000, 960), (727, 1000, 985), (704, 1007, 1007));
        // a U-turn across Wonder's median, two carriageway nodes and no junction: no lane
        var uTurn = Way(37, T("highway", "secondary_link", "oneway", "yes"), (754, 830, 1007), (755, 830, 993));
        var innerCrossing = new OsmNodes.Point(736, 1003, 1020, T("highway", "crossing", "crossing", "traffic_signals"));
        // (#2629) a crosswalk across Wonder at a slant, a node on each carriageway 6 m apart, and two on one carriageway 5 m apart
        var slant = new[] { new OsmNodes.Point(750, 900, 993, T("highway", "crossing", "crossing", "marked")), new OsmNodes.Point(751, 906, 1007, T("highway", "crossing", "crossing", "marked")) };
        var oneSide = new[] { new OsmNodes.Point(752, 850, 993, T("highway", "crossing", "crossing", "marked")), new OsmNodes.Point(753, 855, 993, T("highway", "crossing", "crossing", "marked")) };
        // two-way left-turn lanes (#2516): one tagged with its split, one tagged with lanes alone, none untagged on five lanes or four
        Way(19, T("highway", "secondary", "lanes", "5", "lanes:both_ways", "1", "sidewalk", "both"), (801, 1500, 0), (802, 1700, 0));
        Way(20, T("highway", "secondary", "lanes", "6", "lanes:forward", "2", "lanes:backward", "3", "turn:lanes:both_ways", "left"), (803, 1500, 100), (804, 1700, 100));
        Way(21, T("highway", "secondary", "lanes", "4"), (805, 1500, 200), (806, 1700, 200));
        Way(22, T("highway", "secondary", "lanes", "5"), (807, 1500, 300), (808, 1700, 300));
        // #2872: a one-way with no name beside a named one running the other way is its other carriageway; the merged road keeps the
        // name (the unnamed side is the longer one, so it is the way kept)
        var mainEast = Way(25, T("highway", "secondary", "oneway", "yes", "lanes", "2", "name", "Main"), (901, 1400, 500), (902, 1700, 500));
        var mainWest = Way(26, T("highway", "secondary", "oneway", "yes"), (903, 1710, 514), (904, 1390, 514));
        // ... but a named one-way that has its own name's partner keeps it, and the unnamed one beside it stays a road of its own
        Way(27, T("highway", "tertiary", "oneway", "yes", "name", "Pine"), (911, 1400, 800), (912, 1700, 800));
        Way(28, T("highway", "tertiary", "oneway", "yes", "name", "Pine"), (913, 1700, 812), (914, 1400, 812));
        var pineThird = Way(29, T("highway", "tertiary", "oneway", "yes"), (915, 1700, 788), (916, 1400, 788));
        // #2899: a road twinned the way London's Wellington Rd was: the two-way road (lanes=5), a westbound carriageway into it with
        // its tags copied (lanes=5, 50 km/h), continuing a 2-lane one-way, and an eastbound one mapped with no tags at all
        Way(33, T("highway", "secondary", "name", "Well", "lanes", "5", "maxspeed", "50"), (941, 1300, 1257), (942, 1400, 1257));
        Way(34, T("highway", "secondary", "oneway", "yes", "name", "Well", "lanes", "2", "maxspeed", "50"), (946, 1790, 1264), (943, 1700, 1264));
        Way(35, T("highway", "secondary", "oneway", "yes", "name", "Well", "lanes", "5", "maxspeed", "50"), (943, 1700, 1264), (947, 1450, 1264), (942, 1400, 1257));
        var wellEast = Way(36, T("highway", "secondary", "oneway", "yes"), (942, 1400, 1257), (948, 1450, 1250), (949, 1700, 1250));
        // #2900: one name with a direction word is one road (London's Wellington Road / Wellington Road South), merged under the kept
        // (longer) side's name; two streets' names with a direction word each stay apart (a couplet, as Riverside Drive / Queens Avenue)
        var oakSouth = Way(37, T("highway", "secondary", "oneway", "yes", "name", "Oak Road South"), (961, 1390, 1100), (962, 1710, 1100));
        var oak = Way(38, T("highway", "secondary", "oneway", "yes", "name", "Oak Road"), (963, 1700, 1114), (964, 1400, 1114));
        var laneEast = Way(39, T("highway", "tertiary", "oneway", "yes", "name", "Elm Lane East"), (965, 1400, 1170), (966, 1700, 1170));
        var streetWest = Way(40, T("highway", "tertiary", "oneway", "yes", "name", "Elm Street West"), (967, 1700, 1182), (968, 1400, 1182));
        var (lat1, lon1) = plane.ToLatLon(1800, 1300);
        var region = new Region
        {
            Pbf = "selfcheck.osm.pbf", Crs = "tm:43,-81,1,0,0:wgs84", Plane = plane, Box = (lat0, lon0, lat1, lon1), Roads = roads, Rails = [],
            Platforms = [], Points = [stop, innerCrossing, .. slant, .. oneSide], RailPoints = [], Relations = [ban, noRed], Nodes = nodes,
            Rules = RulesProfile.Ontario,
        };
        Prepare(region);

        Expect(region.Roads.All(p => p.Tags.GetValueOrDefault("footway") != "sidewalk"), "the sidewalk way is left out");
        Expect(west.WalkLeft && !west.WalkRight, $"the west street's mapped sidewalk is on its left (left {west.WalkLeft}, right {west.WalkRight})");
        // #2439: the pair 15 m apart is one road with a median, kept as the eastbound way (the longer side; a tie keeps the first)
        Expect(region.Roads.Contains(east) && !region.Roads.Contains(westbound), "the dual carriageway is merged into the eastbound way");
        Expect(east.Attr.OneWay == 0 && (east.Flags & RoadFlags.Divided) == 0 && east.Merged is { Count: 1 }, "the merged road is two-way, not divided, one span");
        Expect(east.N.All(y => Math.Abs(y - 307.5) < 0.01), $"the merged road runs on the middle ({string.Join(", ", east.N)})");
        Expect(nodes[35] == (150, 307.5) && nodes[32] == (300, 307.5), $"the other side's nodes are on the merged road ({nodes[35]}, {nodes[32]})");
        // 2 lanes east, 2 through lanes west (the left-turn lane is a pocket), a 1.5 m bike lane west, a 15 m gap less 2 x 3.3 and 3 x 3.3 halved,
        // and the island holds the left-turn lane's 3.3 m, which the pocket takes back at the mouth (#2930)
        var x = MergedSection(east.OwnTags!, east.Kerb!.Value, westbound.Tags, westbound.Kerb!.Value, east.Merged![0].GapM, RulesProfile.Ontario);
        Expect(x.Text == "bike:150:-|car:330:-|car:330:-|island:1005|car:330:+|car:330:+|verge:200|walk:150",
            $"the merged road's section ({x.Text})");
        Expect(Math.Abs(east.Width - x.CarriagewayWidth) < 0.01, $"the merged road is its section's width ({east.Width})");
        Expect(across.Refs.Length == 3 && Math.Abs(across.N[1] - 307.5) < 0.01 && Math.Abs(across.E[1] - 150) < 0.01,
            $"the street across crosses the middle at one point ({string.Join(" ", across.E.Zip(across.N))})");
        Expect(jalna.Refs.Length == 2 && dundalk.Refs.Length == 2 && Math.Abs(jalna.E[^1] - 225) < 0.01 && Math.Abs(jalna.N[^1] - 307.5) < 0.01
            && jalna.E[^1] == dundalk.E[0] && jalna.N[^1] == dundalk.N[0] && region.Dual.MedianRuns == 2
            && ring.E.Zip(ring.N).Distinct().Count() >= 4,
            $"a street across drawn as two ways meeting in the median crosses the middle at one point (#3261: {string.Join(" ", jalna.E.Zip(jalna.N))} | {string.Join(" ", dundalk.E.Zip(dundalk.N))}, {region.Dual.MedianRuns} joined; the ring {ring.E.Zip(ring.N).Distinct().Count()} points)");
        int springAt = Enumerable.Range(0, east.E.Length).Count(i => Math.Abs(east.E[i] - 104) < 0.01 && Math.Abs(east.N[i] - 307.5) < 0.01);
        Expect(springAt == 1 && !east.E.Any(e => Math.Abs(e - 100) < 0.01 || Math.Abs(e - 108) < 0.01)
            && Math.Abs(spring1.E[^1] - 104) < 0.01 && Math.Abs(spring1.N[^1] - 307.5) < 0.01 && spring2.E[0] == spring1.E[^1] && spring2.N[0] == spring1.N[^1],
            $"a slanted street across, its carriageway nodes 8 m apart on the middle: the merged road has the joined point as one vertex, where both ways meet it (#3289: {string.Join(" ", east.E.Zip(east.N))} | {string.Join(" ", spring1.E.Zip(spring1.N))} | {string.Join(" ", spring2.E.Zip(spring2.N))})");
        double carryStep = carryOn.E.Length < 2 ? 0 : Math.Sqrt(Sq(carryOn.E[1] - carryOn.E[0]) + Sq(carryOn.N[1] - carryOn.N[0]));
        Expect(region.Roads.Contains(carryOn) && carryOn.E.Length >= 4 && carryStep > 5,
            $"the road carrying on past the median's end keeps its points: a step along the middle is no run across it (#3289: {string.Join(" ", carryOn.E.Zip(carryOn.N))})");
        Expect(region.Roads.Contains(couplet1) && region.Roads.Contains(couplet2) && couplet1.Attr.OneWay == 1, "one-ways of two names stay apart");
        Expect(region.Dual.Roads == 7, $"seven dual carriageways merged ({region.Dual.Roads})");
        Expect(region.Roads.Contains(oakSouth) && !region.Roads.Contains(oak) && oakSouth.Attr.OneWay == 0
            && oakSouth.Tags.GetValueOrDefault("name") == "Oak Road South",
            $"one name with a direction word is one road, named as its kept side (#2900: {oakSouth.Tags.GetValueOrDefault("name")})");
        Expect(region.Roads.Contains(laneEast) && region.Roads.Contains(streetWest) && laneEast.Merged is null && streetWest.Merged is null,
            "two streets' names with a direction word each stay apart (#2900)");
        Expect(OsmRoads.BaseName("Wellington Road South") == "Wellington Road" && OsmRoads.BaseName("West Springbank Gate Northbound") == "West Springbank Gate"
            && OsmRoads.BaseName("South") == "South" && OsmRoads.BaseName("Medway Park Court") == "Medway Park Court",
            "a name's base drops one trailing direction word and nothing else (#2900)");
        // the westbound side is kept (its continuation chains on, so it is the longer), merged with the untagged eastbound one
        var well = region.Roads.Single(p => p.Merged is not null && p.Refs.Contains(947L));
        Expect(!region.Roads.Contains(wellEast) && well.Tags.GetValueOrDefault("lanes") == "4"
            && well.Tags.GetValueOrDefault("lanes:forward") == "2" && well.Tags.GetValueOrDefault("lanes:backward") == "2",
            $"a carriageway with the old two-way road's lanes takes the lanes it continues, and its untagged partner the same (#2899: lanes {well.Tags.GetValueOrDefault("lanes")}, "
            + $"{well.Tags.GetValueOrDefault("lanes:forward")} + {well.Tags.GetValueOrDefault("lanes:backward")})");
        Expect(well.Tags.GetValueOrDefault("maxspeed:forward") == "50" && well.Tags.GetValueOrDefault("maxspeed:backward") == "50",
            $"a carriageway with no limit takes its partner's (#2899: {well.Tags.GetValueOrDefault("maxspeed:forward")} / {well.Tags.GetValueOrDefault("maxspeed:backward")})");
        Expect(!east.Tags.Keys.Any(k => k.StartsWith("maxspeed", StringComparison.Ordinal)) && east.Tags.GetValueOrDefault("lanes") == "4",
            $"with no limit on either side none is made up, and lanes mapped on both sides stay (#2899: lanes {east.Tags.GetValueOrDefault("lanes")})");
        Expect(region.Roads.Contains(mainWest) && !region.Roads.Contains(mainEast) && mainWest.Attr.OneWay == 0 && mainWest.Tags.GetValueOrDefault("name") == "Main",
            $"a carriageway with no name is merged with its named partner and the road takes the name (#2872: {mainWest.Tags.GetValueOrDefault("name")})");
        Expect(region.Roads.Contains(pineThird) && pineThird.Attr.OneWay != 0 && pineThird.Merged is null
            && region.Roads.Count(q => q.Tags.GetValueOrDefault("name") == "Pine") == 1,
            "a named pair stays one road and the unnamed one-way beside it a road of its own (#2872)");
        // #2472: the two merged roads cross at one node, where their middles cross, and nowhere else near it
        var wonder = region.Roads.Where(p => p.Merged is not null && p.Tags.GetValueOrDefault("name") == "Wonder").ToList();
        var southRd = region.Roads.Where(p => p.Merged is not null && p.Tags.GetValueOrDefault("name") == "South").ToList();
        static List<(long Id, double E, double N)> Near(List<Part> ways) => ways.SelectMany(p => p.Refs.Select((id, i) => (id, p.E[i], p.N[i])))
            .Where(q => Math.Abs(q.Item2 - 1000) < 20 && Math.Abs(q.Item3 - 1000) < 20).Distinct().ToList();
        var wNear = Near(wonder);
        var sNear = Near(southRd);
        Expect(wNear.Count == 1 && sNear.Count == 1 && wNear[0] == sNear[0] && Math.Abs(wNear[0].E - 1000) < 0.01 && Math.Abs(wNear[0].N - 1000) < 0.01,
            $"two merged roads cross at one shared node on both middles (Wonder {string.Join(" ", wNear)}; South {string.Join(" ", sNear)})");
        Expect(region.Dual.Crossings == 1, $"one crossing of two merged roads ({region.Dual.Crossings})");
        Expect(wonder.Concat(southRd).All(p => p.Length >= 1 && p.Merged!.All(s => s.From >= -1e-6 && s.To <= p.Length + 1e-6)),
            "the crossing roads' ways keep their length and their spans inside them");
        Expect(new long[] { 701, 702, 703, 704 }.All(id => region.Nodes[id] == (1000, 1000)), "the four carriageway crossings' nodes are on the crossing");
        Expect(!region.Roads.Contains(innerTurn) && !region.Roads.Contains(innerOn),
            "a turn mapped as links between a merged road's carriageways is part of that road (#2629): no arm of its own, no loop at the crossing");
        Expect(!region.Roads.Contains(turnLink) && !region.Roads.Any(q => q.Refs.Contains(725L) || q.Refs.Contains(727L)),
            "a turn link between the carriageways up to the crossing on the far one is part of the road (#3022)");
        var northbound = southRd.SelectMany(q => q.Merged!.Select(sp => sp.Backward).Prepend(q)).First(q => Array.IndexOf(q.Refs, 724L) is var k && k >= 0 && k + 1 < q.Refs.Length);
        var nbTags = southRd.Contains(northbound) ? northbound.OwnTags! : northbound.Tags;
        var atCrossing = southRd.SelectMany(q => q.Merged!.Select(sp => sp.Backward).Prepend(q)).First(q => Array.IndexOf(q.Refs, 701L) is var k && k >= 0 && k + 1 < q.Refs.Length && q.Refs.Contains(729L));
        var acTags = southRd.Contains(atCrossing) ? atCrossing.OwnTags! : atCrossing.Tags;
        Expect(acTags.GetValueOrDefault("turn:lanes") == "left||" && acTags.GetValueOrDefault("lanes") == "3" && region.Dual.InnerCarried >= 1,
            $"the lane runs on with the carriageway to the crossing, over the next way (#3022 Huron: {acTags.GetValueOrDefault("turn:lanes")} on {acTags.GetValueOrDefault("lanes")}, carried over {region.Dual.InnerCarried})");
        Expect(nbTags.GetValueOrDefault("destination:lanes") == "|London|Hamilton",
            $"its other per-lane tags still count its lanes, the new one empty on the left (#3022: {nbTags.GetValueOrDefault("destination:lanes")})");
        Expect(nbTags.GetValueOrDefault("turn:lanes") == "left||" && nbTags.GetValueOrDefault("lanes") == "3",
            $"its lane is the northbound carriageway's left turn lane, a pocket at the crossing (#3022: {nbTags.GetValueOrDefault("turn:lanes")} on {nbTags.GetValueOrDefault("lanes")})");
        Expect(!region.Roads.Contains(uTurn) && region.Dual.InnerLanes == 2,
            $"a U-turn across a median is part of the road and adds no lane (#3022: {region.Dual.InnerLanes} lanes added, the two turns'; {region.Dual.InnerTurns} at a junction, {region.Dual.InnerHadLeft} with a left)");
        Expect(region.Points.First(q => q.Id == 736) is var ic && Math.Abs(ic.E - 1000) < 0.01 && Math.Abs(ic.N - 1020) < 0.5,
            $"its crossing is on the merged road's middle ({region.Points.First(q => q.Id == 736).E:F2}, {region.Points.First(q => q.Id == 736).N:F2})");
        (double E, double N) PointAt(long id) { var q = region.Points.First(x => x.Id == id); return (q.E, q.N); }
        Expect(PointAt(750) == PointAt(751) && Math.Abs(PointAt(750).E - 903) < 0.01 && Math.Abs(PointAt(750).N - 1000) < 0.01,
            $"a crossing mapped on both carriageways is one crosswalk on the middle (#2629: {PointAt(750)}, {PointAt(751)})");
        Expect(Math.Abs(PointAt(753).E - PointAt(752).E - 5) < 0.01, $"two crossings on one carriageway stay two ({PointAt(752)}, {PointAt(753)})");
        Expect((south.Flags & RoadFlags.Divided) == 0, "a two-way street is not divided");
        Expect(west.Attr.WidthCm == 660, $"a two-way residential street is 2 x 3.3 m ({west.Attr.WidthCm} cm)");
        // (#3263) OSM's lanes leave the bike lanes out: Pond Mills Rd, 3 lanes and cycleway=lane, is 3 x 3.3 + 2 x 1.5 m
        var ontarioLanes = new LaneWidths(SlowM: 3.3, FastM: 3.5, FastFromKmh: 60);
        ushort Width(sbyte oneWay, params string[] kv) =>
            WidthCm(Enumerable.Range(0, kv.Length / 2).ToDictionary(i => kv[2 * i], i => kv[2 * i + 1]), RoadClass.Major, oneWay, ontarioLanes);
        Expect(Width(0, "lanes", "3", "cycleway", "lane") == 1290, $"cycleway=lane adds a bike lane each side ({Width(0, "lanes", "3", "cycleway", "lane")} cm)");
        Expect(Width(0, "lanes", "3", "cycleway:left", "lane", "cycleway:right", "lane") == 1290, "cycleway:left and :right add one each");
        Expect(Width(1, "lanes", "2", "cycleway", "lane") == 810, "a one-way's cycleway=lane is one bike lane");
        Expect(Width(0, "lanes", "2", "cycleway", "shared_lane") == 660, "a shared lane adds no width");
        Expect(Width(0, "lanes", "3", "cycleway", "lane", "width", "11") == 1100, "a mapped width stays as mapped");
        Expect(couplet2.Attr.OneWay == 1, "a one-way keeps its direction");
        Expect(deck1.Ends is { Length: 2 } && deck1.Ends[0].Length == 2 && deck1.Ends[0][0].M < 0.01 && Math.Abs(deck1.Ends[0][1].M - 100) < 0.01,
            "the first deck's west end is open, the bridge's far end 100 m away");
        Expect(deck1.Ends is { Length: 2 } && deck1.Ends[1].Length == 2 && deck1.Ends[1].All(x => Math.Abs(x.M - 50) < 0.01), "the decks' join lies 50 m from both open ends");
        Expect(deck2.Attr.Layer == 1, "the deck's layer");
        Expect(region.Roads.Contains(busway) && busway.Attr.Has(RoadAttrFlags.BusOnly) && busway.Attr.OneWay == 0,
            "a highway=busway is kept as a two-way bus-only road (#2317)");

        string dir = Path.Combine(Path.GetTempPath(), "osm_roads_check_" + Environment.ProcessId);
        try
        {
            var quiet = Console.Out;
            Console.SetOut(TextWriter.Null);
            try { WriteFiles(region, dir); } finally { Console.SetOut(quiet); }
            var read = UnitSport.Tools.RoadGen.Import.OsmNodesReader.TryLoad(Path.Combine(dir, OsmNodes.FileName))!;
            Expect(read.Crs == region.Crs, $"the nodes file names its plane ({read.Crs})");
            var stops = read.All.Where(e => e.Kind == UnitSport.Tools.RoadGen.Import.OsmNodesReader.NodeKind.Stop).ToList();
            Expect(stops.Count >= 1 && stops.All(e => e.Value == "all" && e.Junction == UnitSport.Tools.RoadGen.Import.OsmNodesReader.JunctionKind.Node), $"an all-way stop on the junction node ({stops.Count})");
            var restrictions = read.All.Where(e => e.Kind == UnitSport.Tools.RoadGen.Import.OsmNodesReader.NodeKind.Restriction).ToList();
            var bans = restrictions.Where(e => e.Conditional).ToList();
            Expect(restrictions.Count(e => e.Value == "no_right_turn_on_red" && !e.Conditional && e.Uuid == "w2") == 1,
                "no right turn on red kept as its from-way's row (#2231)");
            Expect(bans.Count == 1 && bans[0].Conditional && bans[0].Value == "no_left_turn" && bans[0].Uuid == "w2" && bans[0].ToUuid == "w1"
                && bans[0].Tags.GetValueOrDefault("conditional") == "Mo-Fr 07:00-09:00", "the conditional ban, its condition kept");
            var overlay = UnitSport.Tools.RoadGen.Import.OsmOverlayReader.TryLoad(Path.Combine(dir, OsmOverlay.FileName))!;
            Expect(overlay.Best("w1", 0, 0, 100)?.SidewalkLeft == "yes", "the overlay draws the mapped sidewalk");
            Expect(overlay.Best("w13", 0, 0, 300)?.OneWay == "1", "the overlay's one-way");
            var mergedRow = overlay.Best("w4", 0, 0, 300);
            Expect(mergedRow?.OneWay == "0" && mergedRow.Explicit?.Text == x.Text && mergedRow.TurnLanesBwd.Length == 3 && mergedRow.TurnLanesFwd.Length == 0,
                $"the merged road's overlay row: two-way, its section, the westbound turn lanes backward ({mergedRow?.OneWay} {mergedRow?.Explicit} {mergedRow?.TurnLanesBwd.Length})");
            Expect(overlay.Best("w11", 0, 0, 200)?.Busway == true, "the overlay's busway row, read as bus-only (#2317)");
            static string Turn(UnitSport.Tools.RoadGen.Import.OsmOverlayReader.Row? r) => r?.Explicit is { } e
                ? $"{e.LanesBackward}|{e.Strips.Count(k => k.Kind == StripKind.TurnLane)}|{e.LanesForward}" : "none";
            var (inferred, tagged, four, residential) = (overlay.Best("w19", 0, 0, 200), overlay.Best("w20", 0, 0, 200), overlay.Best("w21", 0, 0, 200), overlay.Best("w22", 0, 0, 200));
            Expect(Turn(inferred) == "2|1|2" && inferred!.Explicit!.Strips.Any(k => k.Kind == StripKind.Sidewalk),
                $"lanes:both_ways=1 on five lanes, no split: two each way and the centre lane, the sidewalks kept (#2516; {Turn(inferred)} {inferred?.Explicit})");
            Expect(Turn(tagged) == "3|1|2", $"turn:lanes:both_ways=left: the tagged split around the centre lane ({Turn(tagged)})");
            Expect(Turn(four) == "none" && Turn(residential) == "none", $"no centre lane where OSM tags none, on four lanes or five ({Turn(four)}, {Turn(residential)})");
            Expect(region.TurnLanes.Ways == 2, $"two tagged ways ({region.TurnLanes.Ways})");
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

        fails.AddRange(DeckEndChecks());
        fails.AddRange(LidarDeckChecks());
        foreach (var f in fails) Console.Error.WriteLine("  OSM roads check FAILED: " + f);
        Console.WriteLine(fails.Count == 0 ? "OSM roads check: all passed" : $"OSM roads check: {fails.Count} failed");
        return fails.Count == 0 ? 0 : 1;
    }
}
