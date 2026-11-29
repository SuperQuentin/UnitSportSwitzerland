using System.Diagnostics;
using System.Globalization;
using System.Text;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Optional OpenStreetMap overlay (#118): conflates OSM ways onto swissTLM3D road lines and
/// writes the attributes TLM does not record (one-way, lanes, width, sidewalks, cycleways,
/// turn lanes, roundabouts, trams) to <c>&lt;temp&gt;/osm_overlay.tsv</c>, keyed by TLM uuid, part
/// and along-line interval. Geometry is never taken from OSM. The road network stage (#115) joins
/// it. Signal nodes, bike boxes and turn restrictions go to <c>osm_nodes.tsv</c> beside it
/// (<see cref="OsmNodes"/>, #347). Format and key: docs/notes/tools/osm-overlay.md.
/// </summary>
public static class OsmOverlay
{
    public const string FileName = "osm_overlay.tsv";
    public const string ReportName = "osm_overlay_report.txt";

    /// <summary>Metres between the stations each TLM line is sampled at.</summary>
    private const double StepM = 5.0;
    /// <summary>Corridor = half the TLM carriageway width plus this, in metres.</summary>
    private const double ToleranceM = 5.0;
    /// <summary>Largest angle between the TLM line and an OSM segment that still counts as parallel.</summary>
    private const double MaxAngleDeg = 30.0;
    /// <summary>A run of one OSM way is kept if it is this long, or covers MinOverlapFraction of the line.</summary>
    private const double MinRunM = 15.0;
    private const double MinOverlapFraction = 0.5;
    /// <summary>A TLM line counts as matched when kept runs cover this share of it.</summary>
    private const double MatchedShare = 0.5;
    /// <summary>How far to look for the partner carriageway of a divided line.</summary>
    private const double PartnerSearchM = 40.0;

    private static readonly HashSet<string> TagKeys =
    [
        "highway", "railway", "area", "oneway", "junction", "lanes", "lanes:forward", "lanes:backward", "width",
        "sidewalk", "sidewalk:left", "sidewalk:right", "sidewalk:both",
        "cycleway", "cycleway:left", "cycleway:right", "cycleway:both",
        "turn:lanes", "turn:lanes:forward", "turn:lanes:backward",
        "maxspeed", "maxspeed:forward", "maxspeed:backward",
        "bicycle:lanes", "bicycle:lanes:forward", "bicycle:lanes:backward",
        // the signs' destinations (#1110): where the way leads, per lane
        "destination", "destination:forward", "destination:backward",
        "destination:lanes", "destination:lanes:forward", "destination:lanes:backward",
        // bus lanes (#1107): every scheme OsmBusLanes reads
        .. OsmBusLanes.Keys,
        // trolleybus wires (#1107 phase 3)
        "trolley_wire", "trolley_wire:forward", "trolley_wire:backward",
    ];

    /// <summary>
    /// The trolleybus wires over a way (#1107 phase 3), bit 1 for travel in the way's own direction, bit 2 against it: the way's
    /// <c>trolley_wire=yes</c> (both), <c>trolley_wire:forward</c> / <c>:backward</c>; else its membership of a
    /// <c>route=trolleybus</c> relation (<paramref name="routes"/>, by its role); <c>trolley_wire=no</c> none (a battery stretch).
    /// </summary>
    public static byte TrolleyBits(OsmWay w, IReadOnlyDictionary<long, byte> routes)
    {
        var t = w.Tags;
        if (t.GetValueOrDefault("trolley_wire") == "no") return 0;
        byte bits = (byte)((t.GetValueOrDefault("trolley_wire") == "yes" ? 3 : 0)
            | (t.GetValueOrDefault("trolley_wire:forward") == "yes" ? 1 : 0) | (t.GetValueOrDefault("trolley_wire:backward") == "yes" ? 2 : 0));
        return bits != 0 ? bits : routes.GetValueOrDefault(w.Id);
    }

    /// <summary>The ways of the <c>route=trolleybus</c> relations: forward (1), backward (2) or both (3) by their role.</summary>
    public static Dictionary<long, byte> TrolleyRoutes(IEnumerable<PbfReader.Relation> relations)
    {
        var ways = new Dictionary<long, byte>();
        foreach (var rel in relations.Where(r => r.Tags.GetValueOrDefault("type") == "route" && r.Tags.GetValueOrDefault("route") == "trolleybus"))
            foreach (var m in rel.Members.Where(m => m.Type == PbfReader.MemberType.Way))
                ways[m.Ref] = (byte)(ways.GetValueOrDefault(m.Ref) | (m.Role == "forward" ? 1 : m.Role == "backward" ? 2 : 3));
        return ways;
    }

    /// <summary>The tag a way's trolleybus bits ride on through the conflation (never an OSM key).</summary>
    private const string TrolleyTag = "~trolley";

    /// <summary>A trolley column (#1107): bits in TLM's drawing order as <c>+</c> (with it), <c>-</c> (against), <c>+-</c> both.</summary>
    public static string TrolleyColumn(byte wayBits, bool same)
    {
        bool with = (wayBits & (same ? 1 : 2)) != 0, against = (wayBits & (same ? 2 : 1)) != 0;
        return (with ? "+" : "") + (against ? "-" : "");
    }

    private static readonly HashSet<string> IgnoredHighways =
        ["proposed", "construction", "platform", "bus_stop", "elevator", "corridor", "abandoned", "razed", "no"];

    /// <summary>A TLM road line part; <see cref="Z"/> its surveyed heights (LHN95), read for the bus routes (#2064).</summary>
    public sealed record TlmLine(string Uuid, int Part, string Objektart, bool Divided, double[] E, double[] N, double HalfWidth, double[]? Z = null);

    /// <summary>An OSM way, or the piece of one inside the region; <see cref="Refs"/> are its node ids, one per vertex.</summary>
    public sealed record OsmWay(long Id, double[] E, double[] N, Dictionary<string, string> Tags, long[]? Refs = null)
    {
        public bool IsTram => Tags.GetValueOrDefault("railway") == "tram";
    }

    /// <summary>One output row: OSM attributes on [From, To] metres of a TLM line, in TLM's drawing direction.</summary>
    public sealed record Row(string Uuid, int Part, double From, double To, long Way, bool SameDir, string Highway,
        string OneWay, string Lanes, string LanesFwd, string LanesBwd, string Width,
        string SidewalkLeft, string SidewalkRight, string CyclewayLeft, string CyclewayRight,
        string TurnFwd, string TurnBwd, bool Roundabout, bool Tram, string MaxSpeedFwd = "", string MaxSpeedBwd = "",
        string BikeFwd = "", string BikeBwd = "", string DestFwd = "", string DestBwd = "", string DestLanesFwd = "", string DestLanesBwd = "",
        string BusLeft = "", string BusRight = "", string Trolley = "");

    public sealed record Conflict(string Uuid, int Part, double From, double To, long Way, double E, double N, string Reason);

    public sealed record Result(List<Row> Rows, List<Conflict> Conflicts, Dictionary<string, (int Lines, int Matched, double Len, double MatchedLen)> PerClass);

    // ---- stage entry point -------------------------------------------------------------------

    public static int Run(string pbfPath, string tlmGpkg, string tempDir, IReadOnlyCollection<TileId> tiles, int jobs, string? chunkDir = null, GeoInput? geo = null)
    {
        if (!File.Exists(pbfPath)) { Console.Error.WriteLine($"--osm-overlay: {pbfPath} not found"); return 2; }
        if (tiles.Count == 0) { Console.Error.WriteLine("--osm-overlay: no tiles"); return 2; }
        var clock = Stopwatch.StartNew();
        double minE = tiles.Min(t => t.MinE), maxE = tiles.Max(t => t.MinE) + ChunkFormat.TileSizeM;
        double minN = tiles.Min(t => t.MinN), maxN = tiles.Max(t => t.MinN) + ChunkFormat.TileSizeM;
        // Lines and OSM nodes one tile around the built ones, not the whole box (#678): a divided
        // road's partner carriageway, or the far node of a long OSM segment, may touch no built tile.
        var near = new TileRegion(tiles, TileRegion.RingM);

        // Said as it goes: the TLM read was most of the run (103 of 114 s on a 94 x 55 km box), and
        // minutes of silence look like a hang.
        Console.WriteLine($"OSM overlay: {tiles.Count:N0} tiles, E {minE / 1000:F0}..{maxE / 1000:F0}, N {minN / 1000:F0}..{maxN / 1000:F0} km; "
            + "reading their swissTLM3D road lines...");
        var tlm = LoadTlm(tlmGpkg, near);
        double tlmSec = clock.Elapsed.TotalSeconds;
        Console.WriteLine($"  {tlm.Count:N0} TLM line parts in {tlmSec:F0} s; reading {Path.GetFileName(pbfPath)} "
            + $"({new FileInfo(pbfPath).Length / 1e6:N0} MB)...");
        var (osm, points, relations, position) = LoadOsm(pbfPath, minE - 200, minN - 200, maxE + 200, maxN + 200, near, jobs, geo ?? GeoInput.Over(chunkDir));
        double osmSec = clock.Elapsed.TotalSeconds - tlmSec;
        Console.WriteLine($"  {osm.Count:N0} OSM way pieces in {osmSec:F0} s; matching them to the TLM lines, then signals and turn restrictions...");
        var result = Conflate(tlm, osm);
        // signals, bike boxes and via nodes inside the region box only (the 200 m margin is for the ways)
        bool Inside(double e, double n) => e >= minE && e <= maxE && n >= minN && n <= maxN;
        var (nodeRows, nodeStats) = OsmNodes.Snap(tlm, osm, result.Rows, points.Where(p => Inside(p.E, p.N) && OsmNodes.IsRowNode(p.Tags)).ToList(),
            relations.Where(r => OsmNodes.KeepRelation(r.Tags)).ToList(),
            id => position(id) is { } q && Inside(q.E, q.N) ? q : null);
        double total = clock.Elapsed.TotalSeconds;

        Directory.CreateDirectory(tempDir);
        string outPath = Path.Combine(tempDir, FileName);
        string pbfName = Path.GetFileName(pbfPath), tlmName = Path.GetFileName(tlmGpkg);
        File.WriteAllText(outPath, Format(result.Rows, pbfName, tlmName, minE, minN, maxE, maxN));
        File.WriteAllText(Path.Combine(tempDir, OsmNodes.FileName), OsmNodes.Format(nodeRows, pbfName, tlmName, minE, minN, maxE, maxN));
        // the tram stops (#1057): RoadGen merges them with swissTLM3D's (TramStopStage), OSM's position first
        var tramStops = points.Where(p => Inside(p.E, p.N) && OsmNodes.IsTramStop(p.Tags)).OrderBy(p => p.E).ThenBy(p => p.N).ToList();
        File.WriteAllText(Path.Combine(tempDir, TramStopStage.OsmFileName), "# (c) OpenStreetMap contributors, ODbL\nname\te\tn\n" + string.Concat(tramStops.Select(p =>
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{p.Tags.GetValueOrDefault("name", "Stop").Replace('\t', ' ')}\t{p.E:F2}\t{p.N:F2}\n"))));
        long peak = Process.GetCurrentProcess().PeakWorkingSet64;
        string report = Report(result, tlm.Count, osm.Count)
            + OsmNodes.Report(nodeRows, nodeStats, Lines(result, x => x.TurnFwd != "" || x.TurnBwd != "")) + MedianProbe(tlm, osm)
            + $"\ntiming: TLM {tlmSec:F1} s, OSM read {osmSec:F1} s, conflation {total - tlmSec - osmSec:F1} s, "
            + $"total {total:F1} s; peak working set {peak / 1048576.0:F0} MB\n";
        File.WriteAllText(Path.Combine(tempDir, ReportName), report);
        Console.WriteLine(report.Length > 6000 ? report[..6000] + "\n... (full report in " + ReportName + ")" : report);
        Console.WriteLine($"OSM overlay: {result.Rows.Count} intervals -> {outPath}, {nodeRows.Count} node rows -> {OsmNodes.FileName}, {tramStops.Count} tram stops -> {TramStopStage.OsmFileName}");
        return 0;
    }

    internal static List<TlmLine> LoadTlm(string gpkg, TileRegion region)
    {
        var lines = new List<TlmLine>();
        using var conn = GeoPackageReader.Open(gpkg);
        var clock = Stopwatch.StartNew();
        double nextSay = 10;
        foreach (var r in GeoPackageReader.TileRows(conn, "tlm_strassen_strasse", "geom",
                     ["uuid", "objektart", "richtungsgetrennt"], region))
        {
            if (clock.Elapsed.TotalSeconds >= nextSay)
            {
                Console.WriteLine($"  {lines.Count:N0} TLM line parts so far ({clock.Elapsed.TotalSeconds:F0} s)");
                nextSay += 10;
            }
            if (r.IsDBNull(0) || r.IsDBNull(3)) continue;
            string uuid = r.GetString(0);
            string objektart = r.IsDBNull(1) ? "" : r.GetString(1);
            if (RoadFormat.IsNotDrivableSurface(objektart)) continue;
            var flags = RoadFormat.ParseFlags(null, null, null, r.IsDBNull(2) ? null : r.GetString(2));
            double half = RoadFormat.WidthFor(RoadFormat.ParseClass(objektart), flags) / 2;
            var parts = GeoPackageReader.ParseLines((byte[])r.GetValue(3));
            for (int p = 0; p < parts.Count; p++)
                if (parts[p].Count >= 2)
                    lines.Add(new TlmLine(uuid, p, objektart, (flags & RoadFlags.Divided) != 0, parts[p].E, parts[p].N, half, parts[p].Z));
        }
        return lines;
    }

    /// <summary>
    /// Ways (cut to the box), the signal and bike-box nodes in LV95, restriction relations, and a
    /// position lookup for any node inside the box (a restriction's via node).
    /// </summary>
    private static (List<OsmWay> Ways, List<OsmNodes.Point> Points, List<PbfReader.Relation> Relations,
        Func<long, (double E, double N)?> Position) LoadOsm(string pbf, double minE, double minN, double maxE, double maxN,
            TileRegion near, int jobs, GeoInput geo)
    {
        // a lat/lon box around the LV95 box; LV95 is not aligned with meridians, so take all four corners
        var corners = new[] { (minE, minN), (minE, maxN), (maxE, minN), (maxE, maxN) }
            .Select(c => GeoInput.ToLatLon(c.Item1, c.Item2)).ToList();
        double la0 = corners.Min(c => c.Lat), la1 = corners.Max(c => c.Lat);
        double lo0 = corners.Min(c => c.Lon), lo1 = corners.Max(c => c.Lon);

        // ponytail: every node near a built tile is held in one dictionary; fine for a region, about
        // 2 GB for the whole country. Two passes (ways first, then only their nodes) if that matters.
        bool Near(double lat, double lon)
        {
            // a filter with a tile's margin: the Plateau's height will do (the positions below take the ground)
            var (e, n) = SwissGeodesy.ToLv95(lat, lon);
            return near.Touches(e, n);
        }
        var data = PbfReader.Read(pbf, jobs, new PbfReader.Filter
        {
            // the lat/lon box first: it turns away most of the country before any projection
            KeepNode = (lat, lon) => lat >= la0 && lat <= la1 && lon >= lo0 && lon <= lo1 && Near(lat, lon),
            KeepWay = tags => tags.GetValueOrDefault("area") != "yes"
                              && ((tags.TryGetValue("highway", out var h) && !IgnoredHighways.Contains(h))
                                  || tags.GetValueOrDefault("railway") == "tram"),
            WayTags = TagKeys,
            KeepTaggedNode = OsmNodes.KeepNode,
            NodeTags = OsmNodes.ReadNodeTags,
            // turn restrictions (OsmNodes) and the trolleybus routes (#1107)
            KeepRelation = t => OsmNodes.KeepRelation(t) || t.GetValueOrDefault("route") == "trolleybus",
            RelationTags = new HashSet<string>([.. OsmNodes.RelationTagKeys, "route"]),
        });
        var nodes = data.Nodes;

        var result = new List<OsmWay>();
        foreach (var w in data.Ways)
        {
            // a way leaving the box keeps each run of nodes that is inside it
            var e = new List<double>();
            var n = new List<double>();
            var ids = new List<long>();
            void Flush()
            {
                if (e.Count >= 2) result.Add(new OsmWay(w.Id, e.ToArray(), n.ToArray(), w.Tags, ids.ToArray()));
                e.Clear(); n.Clear(); ids.Clear();
            }
            foreach (long id in w.Refs)
            {
                if (!nodes.TryGetValue(id, out var ll)) { Flush(); continue; }
                var (pe, pn) = geo.ToLv95(ll.Lat, ll.Lon);
                e.Add(pe); n.Add(pn); ids.Add(id);
            }
            Flush();
        }
        // the trolleybus wires over each way (#1107), from its tags and its routes, as a tag of our own MakeRow reads
        var routes = TrolleyRoutes(data.Relations);
        foreach (var w in result)
            if (TrolleyBits(w, routes) is var bits and not 0) w.Tags[TrolleyTag] = bits.ToString(CultureInfo.InvariantCulture);
        var points = data.TaggedNodes.Select(t =>
        {
            var (pe, pn) = geo.ToLv95(t.Lat, t.Lon);
            return new OsmNodes.Point(t.Id, pe, pn, t.Tags);
        }).ToList();
        (double E, double N)? Position(long id) => nodes.TryGetValue(id, out var ll) ? geo.ToLv95(ll.Lat, ll.Lon) : null;
        return (result, points, data.Relations, Position);
    }

    // ---- conflation (pure, what --osm-check exercises) ----------------------------------------

    public static Result Conflate(IReadOnlyList<TlmLine> tlm, IReadOnlyList<OsmWay> osm)
    {
        var roadGrid = new SegmentGrid();
        var tramGrid = new SegmentGrid();
        for (int i = 0; i < osm.Count; i++) (osm[i].IsTram ? tramGrid : roadGrid).Add(i, osm[i].E, osm[i].N);
        var dividedGrid = new SegmentGrid();
        for (int i = 0; i < tlm.Count; i++) if (tlm[i].Divided) dividedGrid.Add(i, tlm[i].E, tlm[i].N);

        double cosMax = Math.Cos(MaxAngleDeg * Math.PI / 180);
        var perLine = new (List<Row> Rows, List<Conflict> Conflicts, double Matched)[tlm.Count];
        Parallel.For(0, tlm.Count, li =>
        {
            var line = tlm[li];
            var cum = Cumulative(line.E, line.N);
            double length = cum[^1];
            int count = Math.Max(1, (int)Math.Ceiling(length / StepM));
            double radius = line.HalfWidth + ToleranceM;

            // each station: the nearest parallel OSM way (and its direction), and whether a tram runs there
            var way = new int[count];
            var same = new bool[count];
            var tram = new bool[count];
            // a split approach (#1760): the other branch, a one-way the other way on the line's other side; -1 if none
            var pair = new int[count];
            var pairSame = new bool[count];
            for (int k = 0; k < count; k++)
            {
                double s = Math.Min(length, (k + 0.5) * StepM);
                var (pe, pn, te, tn) = At(line.E, line.N, cum, s);
                (way[k], same[k]) = roadGrid.Nearest(pe, pn, te, tn, radius, cosMax);
                tram[k] = tramGrid.Nearest(pe, pn, te, tn, radius, cosMax).Index >= 0;
                pair[k] = line.Divided ? -1 : SplitBranch(osm, roadGrid, pe, pn, te, tn, radius, cosMax, way[k], same[k], out pairSame[k]);
            }
            // a split pair counts as one way for the runs, whichever branch is the nearer at each station
            var key = new long[count];
            for (int k = 0; k < count; k++) key[k] = pair[k] < 0 ? way[k] : -2 - Math.Min(way[k], pair[k]);

            // runs of one way in one direction; short ones at junctions are noise
            var rows = new List<Row>();
            var conflicts = new List<Conflict>();
            int expected = line.Divided ? PartnerDirection(tlm, dividedGrid, li, cum) : 0;
            double matched = 0;
            for (int a = 0; a < count;)
            {
                int b = a;
                while (b + 1 < count && key[b + 1] == key[a] && (pair[a] >= 0 || same[b + 1] == same[a])) b++;
                double from = a * StepM, to = Math.Min(length, (b + 1) * StepM);
                if (way[a] >= 0 && (to - from >= MinRunM || to - from >= MinOverlapFraction * length))
                {
                    var row = MakeRow(line, osm[way[a]], same[a], from, to, tram.AsSpan(a, b - a + 1));
                    var (me, mn, _, _) = At(line.E, line.N, cum, (from + to) / 2);
                    if (pair[a] >= 0)
                    {
                        // one TLM line where OSM draws the two directions apart (a splitter island before a roundabout, a
                        // flared approach): the line carries both, each direction's attributes from the branch that carries it
                        var other = MakeRow(line, osm[pair[a]], pairSame[a], from, to, tram.AsSpan(a, b - a + 1));
                        row = row.OneWay == "1" ? MergeSplit(row, other) : MergeSplit(other, row);
                        conflicts.Add(new Conflict(line.Uuid, line.Part, from, to, row.Way, me, mn,
                            "OSM splits the two directions either side of one TLM line (opposite one-way branches); merged two-way"));
                    }
                    else if (expected != 0 && row.OneWay is "1" or "-1" && int.Parse(row.OneWay) != expected)
                    {
                        conflicts.Add(new Conflict(line.Uuid, line.Part, from, to, row.Way, me, mn,
                            "OSM one-way points against the divided-carriageway direction (partner side, right-hand traffic); oneway dropped"));
                        row = row with { OneWay = "" };
                    }
                    else if (line.Divided && row.OneWay == "0")
                    {
                        conflicts.Add(new Conflict(line.Uuid, line.Part, from, to, row.Way, me, mn,
                            "OSM two-way on a TLM divided carriageway (OSM maps one way for both); oneway dropped"));
                        row = row with { OneWay = "" };
                    }
                    rows.Add(row);
                    matched += to - from;
                }
                a = b + 1;
            }
            perLine[li] = (rows, conflicts, matched);
        });

        var allRows = new List<Row>();
        var allConflicts = new List<Conflict>();
        var perClass = new Dictionary<string, (int, int, double, double)>();
        for (int i = 0; i < tlm.Count; i++)
        {
            allRows.AddRange(perLine[i].Rows);
            allConflicts.AddRange(perLine[i].Conflicts);
            double len = Cumulative(tlm[i].E, tlm[i].N)[^1];
            var (l, m, tl, tm) = perClass.GetValueOrDefault(tlm[i].Objektart);
            perClass[tlm[i].Objektart] = (l + 1, m + (perLine[i].Matched >= MatchedShare * len ? 1 : 0), tl + len, tm + perLine[i].Matched);
        }
        allRows.Sort((x, y) => (string.CompareOrdinal(x.Uuid, y.Uuid), x.Part.CompareTo(y.Part), x.From.CompareTo(y.From)) switch
        {
            (not 0 and var c, _, _) => c,
            (_, not 0 and var c, _) => c,
            (_, _, var c) => c,
        });
        allConflicts.Sort((x, y) => string.CompareOrdinal(x.Uuid, y.Uuid) is var c and not 0 ? c : x.From.CompareTo(y.From));
        return new Result(allRows, allConflicts, perClass);
    }

    /// <summary>
    /// Traffic direction of a divided carriageway inferred from its partner, the way LaneGraph does
    /// at runtime: with right-hand traffic the opposite carriageway lies to the left. +1 = drawing
    /// direction, -1 = against it, 0 = no parallel partner found.
    /// </summary>
    private static int PartnerDirection(IReadOnlyList<TlmLine> tlm, SegmentGrid grid, int self, double[] cum)
    {
        var line = tlm[self];
        var (pe, pn, te, tn) = At(line.E, line.N, cum, cum[^1] / 2);
        var (other, (qe, qn)) = grid.NearestPoint(pe, pn, te, tn, PartnerSearchM, 0.9, self);
        if (other < 0) return 0;
        double cross = te * (qn - pn) - tn * (qe - pe);
        return cross > 0 ? 1 : -1;
    }

    /// <summary>
    /// The OSM way's one-way in its own direction: +1, -1, 0 (two-way), null (reversible or unknown); a roundabout and a
    /// motorway are one-way unless tagged otherwise.
    /// </summary>
    private static int? OsmDirection(Dictionary<string, string> t)
    {
        bool roundabout = t.GetValueOrDefault("junction") is "roundabout" or "circular";
        return t.GetValueOrDefault("oneway") switch
        {
            "yes" or "true" or "1" => 1,
            "-1" or "reverse" => -1,
            "no" or "false" or "0" => 0,
            null => roundabout || t.GetValueOrDefault("highway") == "motorway" ? 1 : 0,
            _ => null,
        };
    }

    /// <summary>Least distance each branch of a split approach lies off the TLM line, to the side (metres).</summary>
    private const double SplitSideM = 0.5;

    /// <summary>
    /// #1760: where OSM draws a street's two directions as two one-way ways (the in and out branches round a splitter
    /// island before a roundabout, a flared approach) and TLM one line between them, the station's nearest way is only one
    /// branch: its one-way would make the line one-way and cut the other direction off (Versoix's roundabout: no exit
    /// toward Nyon). The other branch: a one-way way parallel within the corridor whose traffic runs against the nearest
    /// way's, the two on opposite sides of the line; -1 when there is none (or the nearest way is not one-way).
    /// </summary>
    private static int SplitBranch(IReadOnlyList<OsmWay> osm, SegmentGrid grid, double pe, double pn, double te, double tn,
        double radius, double cosMax, int nearest, bool nearSame, out bool otherSame)
    {
        otherSame = false;
        if (nearest < 0 || osm[nearest].IsTram || OsmDirection(osm[nearest].Tags) is not { } nd || nd == 0) return -1;
        var (_, _, qa) = grid.Search(pe, pn, te, tn, radius, cosMax, -1);
        var (other, same, qb) = grid.Search(pe, pn, te, tn, radius, cosMax, nearest);
        if (other < 0 || OsmDirection(osm[other].Tags) is not { } od || od == 0) return -1;
        if (nd * (nearSame ? 1 : -1) != -od * (same ? 1 : -1)) return -1;   // their traffic runs the same way
        double sa = te * (qa.Item2 - pn) - tn * (qa.Item1 - pe), sb = te * (qb.Item2 - pn) - tn * (qb.Item1 - pe);
        if (Math.Abs(sa) < SplitSideM || Math.Abs(sb) < SplitSideM || Math.Sign(sa) == Math.Sign(sb)) return -1;
        otherSame = same;
        return other;
    }

    /// <summary>
    /// One two-way row from a split approach's branches (#1760): <paramref name="fwd"/> carries the traffic in TLM's drawing
    /// order (its row says one-way 1), <paramref name="bwd"/> against it. Each direction's lanes, turns, speed, bike lanes
    /// and destinations from its own branch, each side's sidewalk and cycleway from the branch on that side (right-hand
    /// traffic: the forward branch on the right); no width (each branch is one carriageway, TLM's width is the road's).
    /// </summary>
    private static Row MergeSplit(Row fwd, Row bwd) => fwd with
    {
        OneWay = "0",
        Lanes = "",
        LanesFwd = fwd.LanesFwd != "" ? fwd.LanesFwd : fwd.Lanes,
        LanesBwd = bwd.LanesBwd != "" ? bwd.LanesBwd : bwd.Lanes,
        Width = "",
        SidewalkLeft = bwd.SidewalkLeft, CyclewayLeft = bwd.CyclewayLeft, BusLeft = bwd.BusLeft,
        // each branch's wire for its own traffic (#1107)
        Trolley = (fwd.Trolley.Contains('+') ? "+" : "") + (bwd.Trolley.Contains('-') ? "-" : ""),
        TurnBwd = bwd.TurnBwd, MaxSpeedBwd = bwd.MaxSpeedBwd, BikeBwd = bwd.BikeBwd, DestBwd = bwd.DestBwd, DestLanesBwd = bwd.DestLanesBwd,
        Roundabout = fwd.Roundabout && bwd.Roundabout,
    };

    private static Row MakeRow(TlmLine line, OsmWay w, bool same, double from, double to, ReadOnlySpan<bool> tram)
    {
        var t = w.Tags;
        string hw = t.GetValueOrDefault("highway", "");
        bool roundabout = t.GetValueOrDefault("junction") is "roundabout" or "circular";

        // oneway in the OSM way's own direction: +1, -1, 0 (two-way), "" (reversible/unknown)
        int? osmDir = OsmDirection(t);
        string oneway = osmDir is { } d ? (same ? d : -d).ToString(CultureInfo.InvariantCulture) : "";

        string Side(string key, string side)
        {
            if (t.TryGetValue($"{key}:{side}", out var v)) return v;
            if (t.TryGetValue($"{key}:both", out v)) return v;
            if (key == "sidewalk" && t.TryGetValue("sidewalk", out v))
                return v switch { "both" => "yes", "left" or "right" => v == side ? "yes" : "no", "none" => "no", _ => v };
            return key == "cycleway" && t.TryGetValue("cycleway", out v) ? v : "";
        }

        string fwdLanes = t.GetValueOrDefault("lanes:forward", ""), bwdLanes = t.GetValueOrDefault("lanes:backward", "");
        string fwdTurn = t.GetValueOrDefault("turn:lanes:forward", ""), bwdTurn = t.GetValueOrDefault("turn:lanes:backward", "");
        if (fwdTurn == "" && osmDir == 1) fwdTurn = t.GetValueOrDefault("turn:lanes", "");
        if (bwdTurn == "" && osmDir == -1) bwdTurn = t.GetValueOrDefault("turn:lanes", "");
        // which lane is the bike lane (#854: one between the through lane and a right pocket), read as turn:lanes is
        string fwdBike = t.GetValueOrDefault("bicycle:lanes:forward", ""), bwdBike = t.GetValueOrDefault("bicycle:lanes:backward", "");
        if (fwdBike == "" && osmDir == 1) fwdBike = t.GetValueOrDefault("bicycle:lanes", "");
        if (bwdBike == "" && osmDir == -1) bwdBike = t.GetValueOrDefault("bicycle:lanes", "");

        // the destinations (#1110), read as turn:lanes is: the plain key for the way's one direction of traffic
        string fwdDest = t.GetValueOrDefault("destination:forward", ""), bwdDest = t.GetValueOrDefault("destination:backward", "");
        if (fwdDest == "" && osmDir != -1) fwdDest = t.GetValueOrDefault("destination", "");
        if (bwdDest == "" && osmDir == -1) bwdDest = t.GetValueOrDefault("destination", "");
        string fwdDestLanes = t.GetValueOrDefault("destination:lanes:forward", ""), bwdDestLanes = t.GetValueOrDefault("destination:lanes:backward", "");
        if (fwdDestLanes == "" && osmDir == 1) fwdDestLanes = t.GetValueOrDefault("destination:lanes", "");
        if (bwdDestLanes == "" && osmDir == -1) bwdDestLanes = t.GetValueOrDefault("destination:lanes", "");

        string sl = Side("sidewalk", "left"), sr = Side("sidewalk", "right");
        // bus lanes (#1107) in the way's frame; against TLM's drawing the sides swap and their travel turns round
        var (busL, busR, _) = OsmBusLanes.Sides(t, osmDir ?? 0);
        string bl = OsmBusLanes.Column((sbyte)(same ? busL : -busR)), br = OsmBusLanes.Column((sbyte)(same ? busR : -busL));
        string cl = Side("cycleway", "left"), cr = Side("cycleway", "right");
        int tramCount = 0;
        foreach (bool b in tram) if (b) tramCount++;

        return new Row(line.Uuid, line.Part, Math.Round(from, 1), Math.Round(to, 1), w.Id, same, hw, oneway,
            Int(t.GetValueOrDefault("lanes")),
            Int(same ? fwdLanes : bwdLanes), Int(same ? bwdLanes : fwdLanes),
            Metres(t.GetValueOrDefault("width")),
            same ? sl : sr, same ? sr : sl, same ? cl : cr, same ? cr : cl,
            same ? fwdTurn : bwdTurn, same ? bwdTurn : fwdTurn,
            roundabout, tramCount * 2 >= tram.Length,
            // the speed limit per direction (#711): maxspeed:forward/backward where OSM splits it, else maxspeed
            OsmSpeed.Kmh(t.GetValueOrDefault(same ? "maxspeed:forward" : "maxspeed:backward") ?? t.GetValueOrDefault("maxspeed")),
            OsmSpeed.Kmh(t.GetValueOrDefault(same ? "maxspeed:backward" : "maxspeed:forward") ?? t.GetValueOrDefault("maxspeed")),
            same ? fwdBike : bwdBike, same ? bwdBike : fwdBike,
            same ? fwdDest : bwdDest, same ? bwdDest : fwdDest, same ? fwdDestLanes : bwdDestLanes, same ? bwdDestLanes : fwdDestLanes,
            bl, br,
            // trolleybus wires (#1107), in TLM's drawing order
            t.TryGetValue(TrolleyTag, out var tb) ? TrolleyColumn(byte.Parse(tb, CultureInfo.InvariantCulture), same) : "");
    }

    private static string Int(string? v) => int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n.ToString(CultureInfo.InvariantCulture) : "";

    private static string Metres(string? v)
    {
        v = v?.Trim();
        if (v != null && v.EndsWith('m')) v = v[..^1].Trim();
        return double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double m) && m > 0 && m < 100
            ? m.ToString("0.0#", CultureInfo.InvariantCulture) : "";
    }

    // ---- output --------------------------------------------------------------------------------

    public const string Header = "uuid\tpart\tfrom_m\tto_m\tosm_way\tdir\thighway\toneway\tlanes\tlanes_fwd\tlanes_bwd\twidth"
        + "\tsidewalk_left\tsidewalk_right\tcycleway_left\tcycleway_right\tturn_lanes_fwd\tturn_lanes_bwd\troundabout\ttram\tmaxspeed_fwd\tmaxspeed_bwd\tbicycle_lanes_fwd\tbicycle_lanes_bwd"
        + "\tdestination_fwd\tdestination_bwd\tdestination_lanes_fwd\tdestination_lanes_bwd\tbus_left\tbus_right\ttrolley";

    public static string Format(List<Row> rows, string pbfName, string tlmName, double minE, double minN, double maxE, double maxN)
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"# osm_overlay v5 osm={pbfName} tlm={tlmName} bbox={minE:F0},{minN:F0},{maxE:F0},{maxN:F0} (c) OpenStreetMap contributors, ODbL\n");
        sb.Append(Header).Append('\n');
        foreach (var r in rows)
            sb.Append(CultureInfo.InvariantCulture,
                $"{r.Uuid}\t{r.Part}\t{r.From:F1}\t{r.To:F1}\t{r.Way}\t{(r.SameDir ? '+' : '-')}\t{Clean(r.Highway)}\t{r.OneWay}\t{r.Lanes}\t{r.LanesFwd}\t{r.LanesBwd}\t{r.Width}"
                + $"\t{Clean(r.SidewalkLeft)}\t{Clean(r.SidewalkRight)}\t{Clean(r.CyclewayLeft)}\t{Clean(r.CyclewayRight)}"
                + $"\t{Clean(r.TurnFwd)}\t{Clean(r.TurnBwd)}\t{(r.Roundabout ? 1 : 0)}\t{(r.Tram ? 1 : 0)}\t{r.MaxSpeedFwd}\t{r.MaxSpeedBwd}\t{Clean(r.BikeFwd)}\t{Clean(r.BikeBwd)}"
                + $"\t{Clean(r.DestFwd)}\t{Clean(r.DestBwd)}\t{Clean(r.DestLanesFwd)}\t{Clean(r.DestLanesBwd)}\t{r.BusLeft}\t{r.BusRight}\t{r.Trolley}\n");
        return sb.ToString();
    }

    private static string Clean(string v) => v.Replace('\t', ' ').Replace('\n', ' ');

    public static string Report(Result r, int tlmLines, int osmWays)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;
        sb.Append(inv, $"OSM overlay match report: {tlmLines} TLM line parts, {osmWays} OSM way pieces, {r.Rows.Count} intervals\n");
        sb.Append("class                 lines  matched  lines%  length%\n");
        foreach (var (cls, (lines, matched, len, mlen)) in r.PerClass.OrderByDescending(kv => kv.Value.Lines).ThenBy(kv => kv.Key, StringComparer.Ordinal))
            sb.Append(inv, $"{cls,-20} {lines,6} {matched,8} {100.0 * matched / lines,6:F1}% {100.0 * mlen / Math.Max(1, len),7:F1}%\n");

        var oneWay = r.Rows.Where(x => x.OneWay is "1" or "-1").ToList();
        sb.Append(inv, $"one-way intervals: {oneWay.Count} on {oneWay.Select(x => (x.Uuid, x.Part)).Distinct().Count()} TLM lines "
            + $"({oneWay.Where(x => x.Roundabout).Select(x => x.Uuid).Distinct().Count()} roundabout lines, "
            + $"{oneWay.Where(x => x.Highway is "motorway" or "trunk").Select(x => x.Uuid).Distinct().Count()} motorway/trunk lines)\n");
        sb.Append(inv, $"lines with: lanes {Lines(r, x => x.Lanes != "" || x.LanesFwd != "")}, width {Lines(r, x => x.Width != "")}, "
            + $"sidewalk {Lines(r, x => x.SidewalkLeft is not ("" or "no") || x.SidewalkRight is not ("" or "no"))}, "
            + $"cycleway {Lines(r, x => x.CyclewayLeft is not ("" or "no") || x.CyclewayRight is not ("" or "no"))}, "
            + $"highway=cycleway {Lines(r, x => x.Highway == "cycleway")}, turn:lanes {Lines(r, x => x.TurnFwd != "" || x.TurnBwd != "")}, "
            + $"tram {Lines(r, x => x.Tram)}\n");
        sb.Append(inv, $"conflicts: {r.Conflicts.Count}\n");
        foreach (var c in r.Conflicts)
            sb.Append(inv, $"  {c.Uuid}/{c.Part} {c.From:F0}-{c.To:F0} m way {c.Way} at {c.E:F0},{c.N:F0}: {c.Reason}\n");
        return sb.ToString();
    }

    /// <summary>
    /// Motorway median measurement (#117): along every TLM Autobahn line, every 5 m, the distance
    /// to its partner carriageway and the signed offset of the OSM motorway way running the same
    /// direction (positive = away from the partner). OSM carriageways are traced on orthophotos
    /// at the middle of the lanes, so the offset says where the real carriageway lies relative to
    /// TLM's line. Report only; nothing is written from it.
    /// </summary>
    public static string MedianProbe(IReadOnlyList<TlmLine> tlm, IReadOnlyList<OsmWay> osm) =>
        "carriageway median probe (5 m stations; offset > 0 = OSM way lies away from the partner):\n"
        + MedianProbe(tlm, osm, "Autobahn", ["motorway"])
        + MedianProbe(tlm, osm, "Autostrasse", ["motorway", "trunk"])
        + MedianProbe(tlm, osm, "Einfahrt", ["motorway_link", "trunk_link"]);

    private static string MedianProbe(IReadOnlyList<TlmLine> tlm, IReadOnlyList<OsmWay> osm, string objektart, string[] highways)
    {
        var ways = new SegmentGrid();
        for (int i = 0; i < osm.Count; i++)
            if (highways.Contains(osm[i].Tags.GetValueOrDefault("highway"))) ways.Add(i, osm[i].E, osm[i].N);
        var partners = new SegmentGrid();
        for (int i = 0; i < tlm.Count; i++) if (tlm[i].Divided) partners.Add(i, tlm[i].E, tlm[i].N);

        var sep = new List<double>();
        var offset = new List<double>();
        var osmSep = new List<double>();
        for (int li = 0; li < tlm.Count; li++)
        {
            if (tlm[li].Objektart != objektart) continue;
            var line = tlm[li];
            var cum = Cumulative(line.E, line.N);
            for (double s = StepM / 2; s < cum[^1]; s += StepM)
            {
                var (pe, pn, te, tn) = At(line.E, line.N, cum, s);
                var (p, _, (qe, qn)) = partners.Search(pe, pn, te, tn, 25, 0.95, li);
                if (p < 0) continue;
                // beside it, not the next piece of the same carriageway just ahead
                if (Math.Abs(te * (qe - pe) + tn * (qn - pn)) > 1) continue;
                double left = te * (qn - pn) - tn * (qe - pe);   // > 0: partner on the left
                double d = Math.Abs(left);
                sep.Add(d);
                // right-hand traffic: partner on the left means traffic runs in drawing order
                bool forward = left > 0;
                var (w, same, (we, wn)) = ways.Search(pe, pn, te, tn, 10, 0.95, -1);
                if (w < 0 || same != forward || Math.Abs(te * (we - pe) + tn * (wn - pn)) > 1) continue;
                double wLeft = te * (wn - pn) - tn * (we - pe);
                double outward = forward ? -wLeft : wLeft;
                offset.Add(outward);
                osmSep.Add(d + 2 * outward);
            }
        }

        static string Q(List<double> v)
        {
            if (v.Count == 0) return "none";
            v.Sort();
            double At(double f) => v[Math.Min(v.Count - 1, (int)(f * v.Count))];
            return string.Create(CultureInfo.InvariantCulture,
                $"p10 {At(0.1):F1}  p25 {At(0.25):F1}  median {At(0.5):F1}  p75 {At(0.75):F1}  p90 {At(0.9):F1} m ({v.Count} stations)");
        }
        return $"  {objektart}\n"
            + $"    TLM partner distance         {Q(sep)}\n"
            + $"    OSM way offset, outward      {Q(offset)}\n"
            + $"    OSM carriageway separation   {Q(osmSep)}\n";
    }

    private static int Lines(Result r, Func<Row, bool> pick) => r.Rows.Where(pick).Select(x => (x.Uuid, x.Part)).Distinct().Count();

    // ---- geometry -------------------------------------------------------------------------------

    internal static double[] Cumulative(double[] e, double[] n)
    {
        var cum = new double[e.Length];
        for (int i = 1; i < e.Length; i++) cum[i] = cum[i - 1] + Math.Sqrt(Sq(e[i] - e[i - 1]) + Sq(n[i] - n[i - 1]));
        return cum;
    }

    /// <summary>Position and unit tangent at distance s along a polyline.</summary>
    private static (double E, double N, double Te, double Tn) At(double[] e, double[] n, double[] cum, double s)
    {
        int i = Array.BinarySearch(cum, s);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, e.Length - 1);
        while (i < e.Length - 1 && cum[i] - cum[i - 1] < 1e-9) i++;
        double len = Math.Max(1e-9, cum[i] - cum[i - 1]);
        double f = Math.Clamp((s - cum[i - 1]) / len, 0, 1);
        return (e[i - 1] + f * (e[i] - e[i - 1]), n[i - 1] + f * (n[i] - n[i - 1]), (e[i] - e[i - 1]) / len, (n[i] - n[i - 1]) / len);
    }

    private static double Sq(double v) => v * v;

    /// <summary>Uniform grid of polyline segments, for "nearest parallel segment within r".</summary>
    internal sealed class SegmentGrid
    {
        private const double Cell = 50.0;
        private readonly Dictionary<(long, long), List<(int Line, int Seg)>> _cells = new();
        private readonly List<(double[] E, double[] N)> _lines = new();
        private readonly Dictionary<int, int> _slot = new();

        public void Add(int id, double[] e, double[] n)
        {
            _slot[id] = _lines.Count;
            _lines.Add((e, n));
            for (int s = 0; s + 1 < e.Length; s++)
            {
                long c0 = (long)Math.Floor(Math.Min(e[s], e[s + 1]) / Cell), c1 = (long)Math.Floor(Math.Max(e[s], e[s + 1]) / Cell);
                long r0 = (long)Math.Floor(Math.Min(n[s], n[s + 1]) / Cell), r1 = (long)Math.Floor(Math.Max(n[s], n[s + 1]) / Cell);
                for (long c = c0; c <= c1; c++)
                    for (long r = r0; r <= r1; r++)
                    {
                        if (!_cells.TryGetValue((c, r), out var list)) _cells[(c, r)] = list = new();
                        list.Add((id, s));
                    }
            }
        }

        /// <summary>Nearest parallel segment's line id and whether it runs the same way; -1 if none.</summary>
        public (int Index, bool Same) Nearest(double pe, double pn, double te, double tn,
            double radius, double cosMax, int exclude = -1)
        {
            var (id, same, _) = Search(pe, pn, te, tn, radius, cosMax, exclude);
            return (id, same);
        }

        public (int Index, (double E, double N) Point) NearestPoint(double pe, double pn, double te, double tn,
            double radius, double cosMax, int exclude)
        {
            var (id, _, q) = Search(pe, pn, te, tn, radius, cosMax, exclude);
            return (id, q);
        }

        public (int, bool, (double, double)) Search(double pe, double pn, double te, double tn, double radius, double cosMax, int exclude)
        {
            int best = -1;
            bool bestSame = false;
            (double, double) bestQ = default;
            double bestD = double.MaxValue;
            long c0 = (long)Math.Floor((pe - radius) / Cell), c1 = (long)Math.Floor((pe + radius) / Cell);
            long r0 = (long)Math.Floor((pn - radius) / Cell), r1 = (long)Math.Floor((pn + radius) / Cell);
            for (long c = c0; c <= c1; c++)
                for (long r = r0; r <= r1; r++)
                {
                    if (!_cells.TryGetValue((c, r), out var list)) continue;
                    foreach (var (id, s) in list)
                    {
                        if (id == exclude) continue;
                        var (e, n) = _lines[_slot[id]];
                        double de = e[s + 1] - e[s], dn = n[s + 1] - n[s];
                        double len = Math.Sqrt(de * de + dn * dn);
                        if (len < 1e-6) continue;
                        double cos = (de * te + dn * tn) / len;
                        if (Math.Abs(cos) < cosMax) continue;
                        double f = Math.Clamp(((pe - e[s]) * de + (pn - n[s]) * dn) / (len * len), 0, 1);
                        double qe = e[s] + f * de, qn = n[s] + f * dn;
                        double d = Math.Sqrt(Sq(pe - qe) + Sq(pn - qn));
                        // ties (two ways meeting at a node) go to the lower id, so reruns agree
                        if (d > radius || d > bestD || (d == bestD && id > best)) continue;
                        (best, bestSame, bestQ, bestD) = (id, cos > 0, (qe, qn), d);
                    }
                }
            return (best, bestSame, bestQ);
        }
    }

    // ---- self-check -----------------------------------------------------------------------------

    /// <summary>
    /// --osm-check: synthetic TLM lines and OSM ways with known answers. Fails (exit 1) if the
    /// conflation's matching, direction handling or conflict rule breaks.
    /// </summary>
    public static int SelfCheck()
    {
        var tlm = new List<TlmLine>
        {
            // a 6 m street drawn west -> east
            new("street", 0, "6m Strasse", false, [0, 50, 100], [0, 0, 0], 3),
            // a divided pair: "south" drawn west -> east with its partner to the north (its left),
            // so traffic flows with the drawing; "north" drawn east -> west
            new("south", 0, "Autobahn", true, [0, 200], [100, 100], 3),
            new("north", 0, "Autobahn", true, [200, 0], [110, 110], 3),
        };
        var osm = new List<OsmWay>
        {
            // the street mapped east -> west, 1 m off, one-way in OSM's direction
            new(7, [100, 0], [1, 1], new()
            {
                ["highway"] = "secondary", ["oneway"] = "yes", ["lanes"] = "2", ["lanes:forward"] = "2",
                ["sidewalk"] = "left", ["cycleway:right"] = "lane", ["turn:lanes"] = "left|through", ["width"] = "7.5 m",
                ["bicycle:lanes"] = "no|designated|no",
            }),
            // a perpendicular path across the street: must never match it
            new(9, [50, 50], [-50, 50], new() { ["highway"] = "footway" }),
            // the southern carriageway mapped against its traffic: a conflict, oneway dropped
            new(8, [200, 0], [100, 100], new() { ["highway"] = "motorway" }),
        };
        // #1760: a 4 m street drawn south -> north into a roundabout, OSM's two branches either side of it round a
        // splitter island: the in branch (north-bound) 2.5 m east, the out branch (south-bound) 2.5 m west
        tlm.Add(new("flare", 0, "4m Strasse", false, [500, 500], [0, 40], 3));
        osm.Add(new(20, [502.5, 502.5], [0, 40], new() { ["highway"] = "secondary", ["oneway"] = "yes", ["lanes"] = "1", ["turn:lanes"] = "right" }));
        osm.Add(new(21, [497.5, 497.5], [40, 0], new() { ["highway"] = "secondary", ["oneway"] = "yes", ["lanes"] = "2", ["sidewalk"] = "right" }));
        // a plain one-way street beside a parallel one-way the other way, both on the same side: stays one-way
        tlm.Add(new("couplet", 0, "4m Strasse", false, [700, 700], [0, 40], 3));
        osm.Add(new(30, [700.3, 700.3], [0, 40], new() { ["highway"] = "residential", ["oneway"] = "yes" }));
        osm.Add(new(31, [706, 706], [40, 0], new() { ["highway"] = "residential", ["oneway"] = "yes" }));
        var r = Conflate(tlm, osm);
        var fails = new List<string>();
        void Check(bool ok, string what) { if (!ok) fails.Add(what); }

        var street = r.Rows.Where(x => x.Uuid == "street").ToList();
        Check(street.Count == 1, $"street: one interval, got {street.Count}");
        if (street.Count == 1)
        {
            var s = street[0];
            Check(s.From == 0 && s.To == 100, $"street interval 0-100, got {s.From}-{s.To}");
            Check(s.Way == 7 && !s.SameDir, "street matched way 7, reversed");
            Check(s.OneWay == "-1", $"one-way against the TLM drawing, got '{s.OneWay}'");
            Check(s.LanesFwd == "" && s.LanesBwd == "2", $"lanes:forward lands on TLM backward, got {s.LanesFwd}/{s.LanesBwd}");
            Check(s.SidewalkLeft == "no" && s.SidewalkRight == "yes", $"OSM left sidewalk is TLM right, got {s.SidewalkLeft}/{s.SidewalkRight}");
            Check(s.CyclewayLeft == "lane" && s.CyclewayRight == "", $"OSM right cycleway is TLM left, got {s.CyclewayLeft}/{s.CyclewayRight}");
            Check(s.TurnBwd == "left|through" && s.TurnFwd == "", $"turn:lanes follows the one-way, got {s.TurnFwd}/{s.TurnBwd}");
            Check(s.BikeBwd == "no|designated|no" && s.BikeFwd == "", $"bicycle:lanes follows the one-way, got {s.BikeFwd}/{s.BikeBwd}");
            Check(s.Width == "7.5", $"width 7.5, got '{s.Width}'");
        }
        var south = r.Rows.Where(x => x.Uuid == "south").ToList();
        Check(south.Count == 1 && south[0].OneWay == "", "south: OSM direction conflicts with the partner rule, so oneway is dropped");
        Check(r.Conflicts.Count(c => c.Uuid == "south") == 1, "south: one conflict logged");
        Check(!r.Rows.Any(x => x.Uuid == "north"), "north: nothing within its corridor");
        var flare = r.Rows.Where(x => x.Uuid == "flare").ToList();
        Check(flare.Count == 1 && flare[0].OneWay == "0", $"flare: the split approach is two-way, got {string.Join(",", flare.Select(x => $"'{x.OneWay}' {x.From}-{x.To}"))}");
        if (flare.Count == 1)
        {
            var f = flare[0];
            Check(f.LanesFwd == "1" && f.LanesBwd == "2", $"flare: each direction's lanes from its branch, got {f.LanesFwd}/{f.LanesBwd}");
            Check(f.TurnFwd == "right" && f.TurnBwd == "", $"flare: the in branch's turn lanes forward, got {f.TurnFwd}/{f.TurnBwd}");
            Check(f.SidewalkLeft == "yes", $"flare: the west (left) branch's sidewalk on the left, got '{f.SidewalkLeft}'");
        }
        Check(r.Conflicts.Count(c => c.Uuid == "flare") == 1, "flare: one conflict logged");
        var couplet = r.Rows.Where(x => x.Uuid == "couplet").ToList();
        Check(couplet.Count == 1 && couplet[0].OneWay == "1", $"couplet: a one-way street with a parallel one on the same side stays one-way, got {string.Join(",", couplet.Select(x => $"'{x.OneWay}'"))}");
        Check(r.PerClass["6m Strasse"] == (1, 1, 100, 100), "per-class stats for the street");

        // same input, same bytes
        Check(Format(r.Rows, "a", "b", 0, 0, 1, 1) == Format(Conflate(tlm, osm).Rows, "a", "b", 0, 0, 1, 1), "deterministic output");

        // signals, bike boxes and turn restrictions (#347)
        fails.AddRange(OsmNodes.SelfCheck());

        foreach (var f in fails) Console.Error.WriteLine("FAIL " + f);
        Console.WriteLine(fails.Count == 0 ? "osm-check: OK" : $"osm-check: {fails.Count} failure(s)");
        return fails.Count == 0 ? 0 : 1;
    }
}
