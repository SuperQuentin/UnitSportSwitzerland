using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design.Osm;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Dual carriageways merged into one road with a median (#2439, the user's London playtest of 2026-12-16; docs/notes/tools/osm-roads.md).
/// OSM maps an arterial with a median as two one-way ways. RoadGen built every crossing of two such roads from four carriageways and
/// made a sprawl of a junction, where in reality two big roads cross. Here, before the network stage sees them:
/// <list type="number">
/// <item><b>Pairs</b>: an ordinary one-way car way (no ring, link, ramp, motorway or expressway class, bus lane or busway) is paired when, at
/// 15 stations evenly spaced over its length, at least half find a one-way of the same <c>highway</c>, <c>name</c> and layer running the
/// other way (within 30°), <see cref="PairMinM"/>-<see cref="PairMaxM"/> m away (the rule the Cities: Skylines London import's merge
/// used: 15 interior samples, half of them matching). Pairs chain into one road (a component); each side's ways become one colour.</item>
/// <item><b>The road</b>: the colour with the longer length is kept. Each of its points moves to the middle between it and the
/// other side; each point of the other side is put on that middle too (so its signals, crossings and turns keep their node), and the
/// other side's ways go. The kept way is two-way: its own traffic forward, the other's backward.</item>
/// <item><b>Its cross section</b> is explicit (#2113, the overlay's <c>profile</c>), per span of the other side's ways: each side's
/// through lanes at the profile's lane width, the median between them (the gap less the carriageways, raised, 1.2 to 12 m),
/// a painted bike lane or a path only where OSM tags one on that carriageway, sidewalks (and an Ontario boulevard) where mapped.
/// Turn lanes stay in the turn columns, so the junction planner builds them as pockets in the median.</item>
/// <item><b>Crossing roads</b>: a car way through a node of either carriageway has that node moved onto the middle; a run of such
/// nodes (a road crossing both carriageways) becomes one point, so the crossing is one junction. A way left with no length (a median
/// crossing, a U-turn link) goes.</item>
/// </list>
/// A pair with a partner that runs beside it for less than half its length stays divided (it would be drawn twice), as does a
/// carriageway with a bus lane (London's BRT is found from its divided carriageways, #2246).
/// </summary>
public static partial class OsmRoads
{
    /// <summary>Centreline to centreline: a dual carriageway's two ways lie this far apart (a few metres to ~30 m, the coordinator's bounds).</summary>
    private const double PairMinM = 2.0, PairMaxM = 30.0;
    /// <summary>Stations tested along a way, evenly spaced inside it; at least half must find the partner.</summary>
    private const int PairSamples = 15;
    private static readonly double PairCos = Math.Cos(30 * Math.PI / 180);
    /// <summary>A point of the other side this near the kept way's end is that end; this near a point of it, that point.</summary>
    private const double EndAliasM = 0.5, VertexAliasM = 0.25;
    /// <summary>The stations at which the other side's ways are read along a merged way.</summary>
    private const double SpanStepM = 5.0;
    /// <summary>
    /// The median's bounds: raised (<c>island</c>) always, since OSM maps a dual carriageway where something parts the directions; at
    /// least 1.2 m (a concrete median's, above VSS 40 241's 1.0 m least island; where the lanes overfill the gap, the gap's lane widths
    /// are the guess that gives), at most 12 m.
    /// </summary>
    private const double MedianMinM = 1.2, MedianMaxM = 12.0;
    private const int SidewalkCm = 150, BoulevardCm = 200, BikeLaneCm = 150, BikePathCm = 200;

    /// <summary>A span of a merged way: from, to (m along it), the other side's way there, the gap between the two (m).</summary>
    public sealed record MergedSpan(double From, double To, Part Backward, double GapM);

    /// <summary>What <see cref="MergeDualCarriageways"/> did, for the report.</summary>
    public sealed class DualStats
    {
        public int Candidates, Paired, Roads, KeptParts, RemovedParts, Moved, Collapsed, Crossings, Inner, InnerTurns, InnerHadLeft, InnerLanes, InnerCarried, InnerSkipped, OneCrossing, Dropped, LeftPartial, LeftOdd, BusLanes, Restrictions, SkippedLinks, OldTotals, SpeedsTaken, GapsFromNeighbours, MedianRuns;
        public double Km;

        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"  dual carriageways (#2439): {Candidates:N0} one-way candidates, {Paired:N0} paired; {Roads:N0} roads with a median merged from "
            + $"{KeptParts:N0} kept and {RemovedParts:N0} removed parts ({Km:F1} km); left divided: {LeftPartial:N0} roads with a partner only partly beside, "
            + $"{LeftOdd:N0} with no two sides, {SkippedLinks:N0} links along a carriageway skipped (one carriageway on both sides), {BusLanes:N0} carriageways with a bus lane; carriageways with the old two-way road's lanes split {OldTotals:N0}, directions with no limit given their partner's {SpeedsTaken:N0}, spans with no stretch beside the other side given a neighbour's gap or their ends' {GapsFromNeighbours:N0} (#2930); crossing roads' nodes moved onto the middle {Moved:N0}, "
            + $"runs across a median made one point {Collapsed:N0} (through a median node joining two ways {MedianRuns:N0}), crossings of two merged roads made one point {Crossings:N0}, ways between a merged road's carriageways made part of it {Inner:N0} (#3022: {InnerTurns:N0} ending at a junction, {InnerHadLeft:N0} of them on a side with a left lane already, {InnerLanes:N0} whose lanes it gained, carried on over {InnerCarried:N0} more parts to the junction, {InnerSkipped:N0} left without one: no junction within 300 m or lanes changing on the way), crossings mapped on both carriageways made one {OneCrossing:N0}, ways left with no length dropped {Dropped:N0}, restrictions on a removed way {Restrictions:N0}\n");
    }

    /// <summary>A one-way that may be one carriageway of a dual carriageway: an ordinary car way, no ring, link, ramp, motorway or expressway.</summary>
    private static bool DualCandidate(Part p) =>
        p.Attr.OneWay != 0 && !p.Attr.Has(RoadAttrFlags.Roundabout) && !p.Attr.Has(RoadAttrFlags.BusOnly)
        && p.Cls <= RoadClass.Lane && p.Cls != RoadClass.Ramp && !RoadCrossSection.IsHighSpeed(p.Cls)
        && p.Tags.GetValueOrDefault("highway") is "trunk" or "primary" or "secondary" or "tertiary" or "unclassified" or "residential";

    private static bool HasBusLane(Part p)
    {
        var (l, r, central) = OsmBusLanes.Sides(p.Tags, p.Attr.OneWay);
        return l != 0 || r != 0 || central;
    }

    /// <summary>The same road: <c>highway</c>, <c>name</c> and layer alike.</summary>
    private static bool SameRoad(Part a, Part b) => SameKind(a, b) && NameOf(a) == NameOf(b);

    /// <summary><c>highway</c> and layer alike, whatever the names.</summary>
    private static bool SameKind(Part a, Part b) =>
        a.Tags.GetValueOrDefault("highway") == b.Tags.GetValueOrDefault("highway")
        && a.Attr.Layer == b.Attr.Layer && (a.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel)) == (b.Flags & (RoadFlags.Bridge | RoadFlags.Tunnel));

    private static string NameOf(Part p) => p.Tags.GetValueOrDefault("name") ?? "";

    /// <summary>
    /// How well <paramref name="o"/> may be <paramref name="p"/>'s other carriageway by name: 0 the same name, 1 one name with a
    /// direction word (<see cref="BaseName"/>, #2900: London's Wellington Road / Wellington Road South, West Springbank Gate
    /// Northbound / Southbound), 2 one of the two has none (#2872: London's Wellington Rd at Grand Ave, its northbound side mapped
    /// with no name), -1 no partner (two streets' names).
    /// </summary>
    private static int NameRank(Part p, Part o)
    {
        if (!SameKind(p, o)) return -1;
        string a = NameOf(p), b = NameOf(o);
        if (a == b) return 0;
        if (a.Length == 0 || b.Length == 0) return 2;
        return BaseName(a) == BaseName(b) ? 1 : -1;
    }

    private static readonly string[] DirectionWords =
        ["North", "South", "East", "West", "Northbound", "Southbound", "Eastbound", "Westbound"];

    /// <summary>
    /// A street name without one trailing direction word (#2900): "Wellington Road South" is "Wellington Road". The street type stays,
    /// so "Medway Park Drive" and "Medway Park Court" are two streets, and so are a couplet's two names.
    /// </summary>
    internal static string BaseName(string name)
    {
        int space = name.LastIndexOf(' ');
        return space > 0 && Array.IndexOf(DirectionWords, name[(space + 1)..]) >= 0 ? name[..space] : name;
    }

    /// <summary>A carriageway's right of its traffic (the kerb side): a sidewalk there, its <c>cycleway</c> value; its traffic against the way's drawing (<see cref="Flow"/>).</summary>
    internal readonly record struct Kerb(bool Walk, string Cycle, sbyte Flow);

    private static Kerb KerbOf(Part p)
    {
        string side = p.Attr.OneWay > 0 ? "right" : "left";
        string walk = TagSide(p.Tags, "sidewalk", side);
        bool mapped = side == "right" ? p.WalkRight : p.WalkLeft;
        string cycle = TagSide(p.Tags, "cycleway", side);
        return new Kerb(walk is "yes" or "separate" || (walk == "" && mapped), cycle, p.Attr.OneWay);
    }

    private static string TagSide(Dictionary<string, string> t, string key, string side)
    {
        if (t.TryGetValue($"{key}:{side}", out var v)) return v;
        if (t.TryGetValue($"{key}:both", out v)) return v;
        if (!t.TryGetValue(key, out v)) return "";
        return key != "sidewalk" ? v : v switch { "both" or "yes" => "yes", "left" or "right" => v == side ? "yes" : "no", "none" => "no", _ => v };
    }

    /// <summary>A one-way's value of a key for its own traffic: the plain key, else the direction's (<c>:forward</c> / <c>:backward</c>).</summary>
    private static string ForTraffic(Dictionary<string, string> t, string key, sbyte flow) =>
        t.TryGetValue(key, out var v) ? v : t.GetValueOrDefault(key + (flow > 0 ? ":forward" : ":backward"), "");

    /// <summary>A carriageway's lanes: OSM's <c>lanes</c>, else two on a trunk, primary or secondary road, one on smaller ones.</summary>
    private static int LaneCount(Dictionary<string, string> t) =>
        OsmClasses.Int(t.GetValueOrDefault("lanes")) is int n and > 0 ? Math.Min(n, 6)
        : t.GetValueOrDefault("highway") is "trunk" or "primary" or "secondary" ? 2 : 1;

    /// <summary>
    /// A carriageway's lanes that run on along it: its lanes less the ones its <c>turn:lanes</c> marks left-only or right-only (those are
    /// pockets, which the junction planner builds from the turn columns), one at least.
    /// </summary>
    private static int ThroughLanes(Dictionary<string, string> t, sbyte flow)
    {
        var (left, right) = TurnOnlyLanes(t, flow);
        return Math.Max(1, LaneCount(t) - left - right);
    }

    /// <summary>
    /// A carriageway's lanes its <c>turn:lanes</c> marks left-only and right-only, where it lists one entry per lane (none otherwise);
    /// never all of them (one runs on).
    /// </summary>
    internal static (int Left, int Right) TurnOnlyLanes(Dictionary<string, string> t, sbyte flow)
    {
        int lanes = LaneCount(t);
        var turns = ForTraffic(t, "turn:lanes", flow).Split('|');
        if (turns.Length != lanes) return (0, 0);
        int left = 0, right = 0;
        foreach (var lane in turns)
        {
            var moves = lane.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (moves.Length == 0) continue;
            if (moves.All(m => m is "left" or "slight_left" or "sharp_left" or "reverse")) left++;
            else if (moves.All(m => m is "right" or "slight_right" or "sharp_right")) right++;
        }
        if (left + right >= lanes) right = Math.Max(0, lanes - 1 - left);
        if (left >= lanes) left = lanes - 1;
        return (left, right);
    }

    /// <summary>A carriageway's lane width: OSM's <c>width</c> shared by its lanes, else the profile's at its limit (3.3 m without one).</summary>
    private static double LaneWidthOf(Dictionary<string, string> t, sbyte flow, RulesProfile rules)
    {
        if (OsmClasses.Metres(t.GetValueOrDefault("width")) is { } w and > 2 and < 30) return Math.Clamp(w / LaneCount(t), 2.75, 4.5);
        int kmh = int.TryParse(OsmSpeed.Kmh(ForTraffic(t, "maxspeed", flow)), NumberStyles.None, CultureInfo.InvariantCulture, out int k) ? k : 50;
        return rules.Lanes is { } widths ? widths.At(kmh) : 3.3;
    }

    /// <summary>
    /// The merged road's cross section over a span (#2113's explicit section, left to right along the drawing, the forward carriageway's
    /// traffic): the backward carriageway's kerb side, its lanes, the median, the forward lanes, the forward kerb side.
    /// </summary>
    internal static ExplicitSection MergedSection(Dictionary<string, string> fwd, Kerb fwdKerb, Dictionary<string, string> bwd, Kerb bwdKerb,
        double gap, RulesProfile rules)
    {
        static int Cm(double m) => (int)Math.Round(m * 100, MidpointRounding.AwayFromZero);
        double wf = LaneWidthOf(fwd, fwdKerb.Flow, rules), wb = LaneWidthOf(bwd, bwdKerb.Flow, rules);
        int nf = ThroughLanes(fwd, fwdKerb.Flow), nb = ThroughLanes(bwd, bwdKerb.Flow);
        // the OSM lines are drawn on each carriageway's middle (its turn lanes too): the median is what the gap leaves
        double median = gap - (LaneCount(fwd) * wf + LaneCount(bwd) * wb) / 2;
        bool boulevard = rules.Street == StreetLook.Ontario;
        var strips = new List<ExplicitSection.Strip>();
        void Bands(Kerb k, bool right)
        {
            var bands = new List<ExplicitSection.Strip>();   // outward from the kerb
            if (boulevard && k.Walk) bands.Add(new(StripKind.Verge, BoulevardCm));
            if (k.Cycle is "track" or "opposite_track") bands.Add(new(StripKind.Path, BikePathCm));
            if (k.Walk) bands.Add(new(StripKind.Sidewalk, SidewalkCm));
            if (!right) bands.Reverse();
            strips.AddRange(bands);
        }
        static bool Lane(Kerb k) => k.Cycle is "lane" or "opposite_lane";
        Bands(bwdKerb, right: false);
        if (Lane(bwdKerb)) strips.Add(new(StripKind.BikeLane, BikeLaneCm, -1));
        for (int i = 0; i < nb; i++) strips.Add(new(StripKind.CarLane, Cm(wb), -1));
        // (#2930) the left-only lanes lie by the median: the island takes their width too, and the junction planner's pocket takes
        // it back out of the island at the mouth (the median giving way to the turn lane), leaving the real median beside it
        double leftLanes = TurnOnlyLanes(fwd, fwdKerb.Flow).Left * wf + TurnOnlyLanes(bwd, bwdKerb.Flow).Left * wb;
        strips.Add(new(StripKind.Island, Cm(Math.Clamp(median, MedianMinM, MedianMaxM) + leftLanes)));
        for (int i = 0; i < nf; i++) strips.Add(new(StripKind.CarLane, Cm(wf), 1));
        if (Lane(fwdKerb)) strips.Add(new(StripKind.BikeLane, BikeLaneCm, 1));
        Bands(fwdKerb, right: true);
        return new ExplicitSection(strips);
    }

    /// <summary>
    /// The merged road's tags over a span: the forward carriageway's, two-way, each direction's lanes, turn lanes, limits, destinations
    /// and kerb side from its own carriageway (OSM's <c>:forward</c> / <c>:backward</c> keys, so <see cref="OsmOverlay.MakeRow"/> reads them
    /// as any two-way way's).
    /// </summary>
    internal static Dictionary<string, string> MergedTags(Dictionary<string, string> fwd, Kerb fwdKerb, Dictionary<string, string> bwd, Kerb bwdKerb)
    {
        string[] perDirection = ["turn:lanes", "maxspeed", "destination", "destination:lanes", "bicycle:lanes"];
        var t = new Dictionary<string, string>(fwd, StringComparer.Ordinal);
        foreach (var key in fwd.Keys.Where(k => k is "oneway" or "lanes" or "width" || k.StartsWith("sidewalk", StringComparison.Ordinal)
                     || k.StartsWith("cycleway", StringComparison.Ordinal) || k.StartsWith("parking", StringComparison.Ordinal)
                     || perDirection.Any(p => k == p || k.StartsWith(p + ":", StringComparison.Ordinal))).ToList())
            t.Remove(key);
        t["oneway"] = "no";
        // a carriageway mapped with no name takes its partner's (#2872)
        if (string.IsNullOrEmpty(t.GetValueOrDefault("name")) && bwd.GetValueOrDefault("name") is { Length: > 0 } name) t["name"] = name;
        int nf = ThroughLanes(fwd, fwdKerb.Flow), nb = ThroughLanes(bwd, bwdKerb.Flow);
        t["lanes"] = (nf + nb).ToString(CultureInfo.InvariantCulture);
        t["lanes:forward"] = nf.ToString(CultureInfo.InvariantCulture);
        t["lanes:backward"] = nb.ToString(CultureInfo.InvariantCulture);
        foreach (var key in perDirection)
        {
            if (ForTraffic(fwd, key, fwdKerb.Flow) is { Length: > 0 } f) t[key + ":forward"] = f;
            if (ForTraffic(bwd, key, bwdKerb.Flow) is { Length: > 0 } b) t[key + ":backward"] = b;
        }
        t["sidewalk:right"] = fwdKerb.Walk ? "yes" : "no";
        t["sidewalk:left"] = bwdKerb.Walk ? "yes" : "no";
        if (fwdKerb.Cycle != "") t["cycleway:right"] = fwdKerb.Cycle;
        if (bwdKerb.Cycle != "") t["cycleway:left"] = bwdKerb.Cycle;
        return t;
    }

    /// <summary>Merges every dual carriageway of <paramref name="region"/> into one road with a median (the class summary).</summary>
    internal static void MergeDualCarriageways(Region region)
    {
        var stats = region.Dual;
        var all = region.Roads.Where(DualCandidate).ToList();
        var cand = new List<Part>(all.Count);
        foreach (var p in all) { if (HasBusLane(p)) stats.BusLanes++; else cand.Add(p); }
        stats.Candidates = cand.Count;
        if (cand.Count == 0) return;

        // the candidates' segments in 50 m cells
        const double Cell = 50;
        var grid = new Dictionary<(long, long), List<(int Way, int Seg)>>();
        for (int w = 0; w < cand.Count; w++)
        {
            var p = cand[w];
            for (int i = 0; i + 1 < p.E.Length; i++)
            {
                double x0 = Math.Min(p.E[i], p.E[i + 1]) - PairMaxM, x1 = Math.Max(p.E[i], p.E[i + 1]) + PairMaxM;
                double y0 = Math.Min(p.N[i], p.N[i + 1]) - PairMaxM, y1 = Math.Max(p.N[i], p.N[i + 1]) + PairMaxM;
                for (long cx = (long)Math.Floor(x0 / Cell); cx <= (long)Math.Floor(x1 / Cell); cx++)
                    for (long cy = (long)Math.Floor(y0 / Cell); cy <= (long)Math.Floor(y1 / Cell); cy++)
                    {
                        if (!grid.TryGetValue((cx, cy), out var list)) grid[(cx, cy)] = list = new();
                        list.Add((w, i));
                    }
            }
        }

        // 1. pairs: 15 stations per way, each the nearest way of the same road running the other way within the bounds; a way of the
        // same name first, then one name with a direction word (#2900), then one where only one of the two has a name (#2872); the
        // looser two count only where each way picked the other
        var paired = new bool[cand.Count];
        var edges = new Dictionary<(int, int), int>();
        var looseSeen = new HashSet<(int From, int To)>();
        for (int w = 0; w < cand.Count; w++)
        {
            var p = cand[w];
            if (p.Length < 1) continue;
            int matches = 0;
            for (int k = 0; k < PairSamples; k++)
            {
                var (e, n, te, tn) = At(p, p.Length * (k + 1) / (PairSamples + 1));
                double se = te * p.Attr.OneWay, sn = tn * p.Attr.OneWay;   // the traffic's direction
                if (!grid.TryGetValue(((long)Math.Floor(e / Cell), (long)Math.Floor(n / Cell)), out var near)) continue;
                int best = -1, bestRank = int.MaxValue;
                double bestD = double.MaxValue;
                foreach (var (ow, seg) in near)
                {
                    if (ow == w) continue;
                    var o = cand[ow];
                    int rank = NameRank(p, o);
                    if (rank < 0 || rank > bestRank) continue;
                    double ae = o.E[seg], an = o.N[seg], de = o.E[seg + 1] - ae, dn = o.N[seg + 1] - an, len = Math.Sqrt(de * de + dn * dn);
                    if (len < 1e-6) continue;
                    double ue = de / len * o.Attr.OneWay, un = dn / len * o.Attr.OneWay;
                    if (se * ue + sn * un > -PairCos) continue;   // not running the other way
                    double t = Math.Clamp(((e - ae) * de + (n - an) * dn) / (len * len), 0, 1);
                    double d = Math.Sqrt(Sq(e - ae - t * de) + Sq(n - an - t * dn));
                    if (d >= PairMinM && d <= PairMaxM && (rank < bestRank || d < bestD)) (best, bestD, bestRank) = (ow, d, rank);
                }
                if (best < 0) continue;
                matches++;
                if (bestRank > 0) looseSeen.Add((w, best));
                var key = (Math.Min(w, best), Math.Max(w, best));
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
            paired[w] = matches * 2 >= PairSamples;
        }
        // a way that picked a way of its own name never pairs with a looser one beside it too (another direction word, or no name): each
        // must have picked the other
        foreach (var key in edges.Keys.ToList())
            if (NameRank(cand[key.Item1], cand[key.Item2]) > 0 && !(looseSeen.Contains(key) && looseSeen.Contains((key.Item2, key.Item1))))
                edges.Remove(key);
        stats.Paired = paired.Count(x => x);

        // 2. roads: the pairs chained (union-find); a partner that is no pair itself (seen at two stations or more) keeps the road divided
        var parent = Enumerable.Range(0, cand.Count).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        var adjacent = new Dictionary<int, List<int>>();
        foreach (var ((a, b), count) in edges)
        {
            if (!paired[a] || !paired[b]) continue;
            parent[Find(a)] = Find(b);
            (adjacent.TryGetValue(a, out var la) ? la : adjacent[a] = new()).Add(b);
            (adjacent.TryGetValue(b, out var lb) ? lb : adjacent[b] = new()).Add(a);
        }
        var partial = new HashSet<int>();
        foreach (var ((a, b), count) in edges)
            if (count >= 2 && paired[a] != paired[b]) partial.Add(Find(paired[a] ? a : b));
        // the two sides of each chain: colours across every pairing; an odd cycle leaves the chain divided
        var colour = new Dictionary<int, int>();
        var oddChains = new HashSet<int>();
        foreach (var chain in Enumerable.Range(0, cand.Count).Where(i => paired[i] && adjacent.ContainsKey(i)).GroupBy(Find))
        {
            int first = chain.OrderBy(i => cand[i].Id).ThenBy(i => cand[i].Index).First();
            colour[first] = 0;
            var queue = new Queue<int>([first]);
            while (queue.TryDequeue(out int x))
                foreach (int y in adjacent[x])
                {
                    if (!colour.TryGetValue(y, out int c)) { colour[y] = 1 - colour[x]; queue.Enqueue(y); }
                    else if (c == colour[x]) oddChains.Add(chain.Key);
                }
        }
        // a road split into pieces (at its junctions) is one road: a piece going straight on (within 45 deg) from the node where another
        // of the same road ends stays on its side, which joins their chains; a link that would put one carriageway on both sides is
        // skipped (where a dual carriageway ends, one side's end is often the other's start, turning back)
        var link = Enumerable.Range(0, cand.Count).ToArray();
        var flip = new int[cand.Count];   // a chain's side against its link parent's
        (int Root, int Flip) Top(int c) { int f = 0; while (link[c] != c) { f ^= flip[c]; c = link[c]; } return (c, f); }
        var starts = new Dictionary<long, List<int>>();
        for (int w = 0; w < cand.Count; w++)
            if (colour.ContainsKey(w)) (starts.TryGetValue(TrafficStart(cand[w]), out var l) ? l : starts[TrafficStart(cand[w])] = new()).Add(w);
        for (int w = 0; w < cand.Count; w++)
        {
            if (!colour.ContainsKey(w) || !starts.TryGetValue(TrafficEnd(cand[w]), out var next)) continue;
            int cw = Find(w);
            if (oddChains.Contains(cw) || partial.Contains(cw)) continue;
            var (ex, ey) = TrafficHeading(cand[w], atEnd: true);
            foreach (int v in next)
            {
                int cv = Find(v);
                if (cv == cw || oddChains.Contains(cv) || partial.Contains(cv) || !SameRoad(cand[w], cand[v])) continue;
                var (sx, sy) = TrafficHeading(cand[v], atEnd: false);
                if (ex * sx + ey * sy < Math.Cos(Math.PI / 4)) continue;
                var (rw, fw) = Top(cw);
                var (rv, fv) = Top(cv);
                int want = colour[w] ^ fw ^ colour[v] ^ fv;   // 0: already on one side
                if (rw == rv) { if (want != 0) stats.SkippedLinks++; continue; }
                link[rv] = rw; flip[rv] = want;
            }
        }
        var components = Enumerable.Range(0, cand.Count).Where(colour.ContainsKey).GroupBy(i => Top(Find(i)).Root).ToList();

        var nodeMap = new Dictionary<long, (double E, double N)>();
        var removed = new HashSet<Part>(ReferenceEqualityComparer.Instance);
        var merged = new HashSet<Part>(ReferenceEqualityComparer.Instance);
        var roadOf = new Dictionary<Part, int>(ReferenceEqualityComparer.Instance);   // which merged road a kept part is (#2472)
        var placedOf = new List<Dictionary<long, (double E, double N)>>();   // where each merged road put every node of its two sides
        var ends = new Dictionary<long, List<Part>>();   // every road by its end nodes, for the carriageways' neighbours (#2899)
        foreach (var r in region.Roads)
            foreach (long id in (long[])[r.Refs[0], r.Refs[^1]]) (ends.TryGetValue(id, out var l) ? l : ends[id] = new()).Add(r);
        foreach (var comp in components.OrderBy(g => g.Min(i => cand[i].Id)))
        {
            if (partial.Contains(comp.Key)) { stats.LeftPartial++; continue; }
            bool odd = oddChains.Contains(comp.Key);
            var members = comp.OrderBy(i => cand[i].Id).ThenBy(i => cand[i].Index).ToList();
            var side = members.ToDictionary(i => i, i => colour[i] ^ Top(Find(i)).Flip);
            if (odd) { stats.LeftOdd++; continue; }
            double len0 = members.Where(i => side[i] == 0).Sum(i => cand[i].Length), len1 = members.Where(i => side[i] == 1).Sum(i => cand[i].Length);
            int keep = len1 > len0 + 1e-6 ? 1 : 0;
            var kept = members.Where(i => side[i] == keep).Select(i => cand[i]).ToList();
            var other = members.Where(i => side[i] != keep).Select(i => cand[i]).ToList();
            foreach (var p in kept.Concat(other)) p.Kerb = KerbOf(p);   // before the drawings turn with their traffic
            foreach (var p in kept.Concat(other)) WithTraffic(p);
            ThinTags(members, side, cand, edges, ends, stats);
            var placed = new Dictionary<long, (double E, double N)>();
            MergeRoad(region, kept, other, nodeMap, stats, placed);
            placedOf.Add(placed);
            foreach (var p in other) removed.Add(p);
            foreach (var p in kept) { merged.Add(p); roadOf[p] = stats.Roads; }
            stats.Roads++;
            stats.KeptParts += kept.Count;
            stats.RemovedParts += other.Count;
            stats.Km += kept.Sum(p => p.Length) / 1000;
        }
        if (removed.Count == 0) return;
        region.Roads.RemoveAll(removed.Contains);

        // 2b. two merged roads crossing (#2472): the nodes they share, one point where their middles cross
        CrossMergedRoads(region, region.Roads.Where(merged.Contains).ToList(), roadOf, placedOf, nodeMap, stats);

        // 2c. a car way between one merged road's two carriageways all along (#2629): part of that road
        var middles = new Middles(region.Roads.Where(merged.Contains));
        AbsorbInnerWays(region, middles, merged, removed, nodeMap, stats);

        // 3a. a crossing road drawn as two ways that meet in the median (#3261): its run across the median, through that node, one point
        JoinMedianRuns(region, middles, merged, nodeMap, stats);

        // 3. the crossing roads: their nodes on either carriageway onto the middle, a run of them (across the median) one point
        foreach (var p in region.Roads)
        {
            if (merged.Contains(p) || p.Cls > RoadClass.Lane || !p.Refs.Any(nodeMap.ContainsKey)) continue;
            var e = new List<double>();
            var n = new List<double>();
            var ids = new List<long>();
            for (int i = 0; i < p.Refs.Length;)
            {
                if (!nodeMap.ContainsKey(p.Refs[i])) { e.Add(p.E[i]); n.Add(p.N[i]); ids.Add(p.Refs[i]); i++; continue; }
                int j = i;
                double se = 0, sn = 0;
                for (; j < p.Refs.Length && nodeMap.TryGetValue(p.Refs[j], out var q); j++) { se += q.E; sn += q.N; }
                e.Add(se / (j - i)); n.Add(sn / (j - i)); ids.Add(p.Refs[i]);
                stats.Moved += j - i;
                if (j - i > 1) stats.Collapsed++;
                i = j;
            }
            SetPlan(region, p, e.ToArray(), n.ToArray(), ids.ToArray());
        }
        stats.Dropped = region.Roads.RemoveAll(p => p.E.Length < 2 || p.Length < 1.0);
        foreach (var (id, q) in nodeMap) region.Nodes[id] = q;
        var movedFrom = new Dictionary<long, (double E, double N)>();
        for (int i = 0; i < region.Points.Count; i++)
            if (nodeMap.TryGetValue(region.Points[i].Id, out var q))
            {
                movedFrom[region.Points[i].Id] = (region.Points[i].E, region.Points[i].N);
                region.Points[i] = region.Points[i] with { E = q.E, N = q.N };
            }
        // 4. a crossing mapped on both carriageways: one crosswalk on the middle (#2629)
        OneCrossingAcross(region, middles, movedFrom, stats);
        var still = region.Roads.Select(p => p.Id).ToHashSet();
        var gone = removed.Select(p => p.Id).Where(id => !still.Contains(id)).ToHashSet();
        stats.Restrictions = region.Relations.Count(r => r.Members.Any(m => m.Type == PbfReader.MemberType.Way && gone.Contains(m.Ref)));
    }

    /// <summary>
    /// A carriageway's tags that OSM left thin where a road was twinned (#2899; London's Wellington Rd at Grand Ave, twinned on
    /// 2026-12-08: the new carriageway mapped with no tags, the old way's copied onto the other).
    /// <list type="bullet">
    /// <item><b>Lanes</b>: a carriageway whose <c>lanes</c> is that of the two-way way of its name it splits from, at one of its ends,
    /// while no partner of its has <c>lanes</c>, carries the old road's total (Wellington's 5 = 2 + 2 and a centre lane). It and its
    /// partners take the lanes of the one-way of its name it continues on its other end, else half the total. One with its own
    /// <c>turn:lanes</c> or <c>lanes:forward</c>/<c>backward</c> is left as mapped.</item>
    /// <item><b>Speed</b>: a carriageway with no limit takes its partner's (the one beside it longest); with none on either the
    /// class default stays.</item>
    /// </list>
    /// Decided on the tags as OSM gives them, then applied, so no carriageway's new value feeds another's rule.
    /// </summary>
    private static void ThinTags(List<int> members, Dictionary<int, int> side, List<Part> cand, Dictionary<(int, int), int> edges,
        Dictionary<long, List<Part>> ends, DualStats stats)
    {
        var lanes = new Dictionary<Part, string>(ReferenceEqualityComparer.Instance);
        var speed = new Dictionary<Part, string>(ReferenceEqualityComparer.Instance);
        foreach (int i in members)
        {
            var x = cand[i];
            var partners = members.Where(j => side[j] != side[i] && (edges.ContainsKey((i, j)) || edges.ContainsKey((j, i))))
                .OrderByDescending(j => edges.GetValueOrDefault((i, j)) + edges.GetValueOrDefault((j, i))).Select(j => cand[j]).ToList();
            if (partners.Count == 0) continue;
            if (ForTraffic(x.Tags, "maxspeed", x.Kerb!.Value.Flow) == ""
                && partners.Select(q => ForTraffic(q.Tags, "maxspeed", q.Kerb!.Value.Flow)).FirstOrDefault(v => v != "") is { } limit)
                speed[x] = limit;
            if (OsmClasses.Int(x.Tags.GetValueOrDefault("lanes")) is not (int total and > 1) || partners.Any(q => q.Tags.ContainsKey("lanes"))
                || x.Tags.Keys.Any(k => k.StartsWith("turn:lanes", StringComparison.Ordinal) || k is "lanes:forward" or "lanes:backward")) continue;
            // the two-way way it splits from (its drawing runs with its traffic now: Refs[0] is where traffic enters it)
            long? split = null;
            foreach (long end in (long[])[x.Refs[0], x.Refs[^1]])
                if (ends.GetValueOrDefault(end)?.Exists(r => r != x && r.Attr.OneWay == 0 && SameKind(r, x) && NameOf(r) == NameOf(x)
                        && r.Tags.GetValueOrDefault("lanes") == x.Tags["lanes"]) == true) { split = end; break; }
            if (split is not { } at) continue;
            long far = at == x.Refs[0] ? x.Refs[^1] : x.Refs[0];
            bool leaves = far == x.Refs[^1];
            var next = ends.GetValueOrDefault(far)?.FirstOrDefault(r => r != x && r.Attr.OneWay != 0 && NameOf(r) == NameOf(x)
                && (leaves ? TrafficStart(r) : TrafficEnd(r)) == far && OsmClasses.Int(r.Tags.GetValueOrDefault("lanes")) is > 0);
            int each = next is { } c ? OsmClasses.Int(c.Tags["lanes"])!.Value : Math.Max(1, total / 2);
            if (each == total) continue;
            string v = each.ToString(CultureInfo.InvariantCulture);
            lanes[x] = v;
            stats.OldTotals++;
            foreach (var q in partners) lanes[q] = v;
        }
        foreach (var (p, v) in lanes) { p.Tags = new Dictionary<string, string>(p.Tags, StringComparer.Ordinal) { ["lanes"] = v }; }
        foreach (var (p, v) in speed) { p.Tags = new Dictionary<string, string>(p.Tags, StringComparer.Ordinal) { ["maxspeed"] = v }; stats.SpeedsTaken++; }
    }

    /// <summary>The node a one-way's traffic enters it at, and the one it leaves it at.</summary>
    private static long TrafficStart(Part p) => p.Attr.OneWay > 0 ? p.Refs[0] : p.Refs[^1];
    private static long TrafficEnd(Part p) => p.Attr.OneWay > 0 ? p.Refs[^1] : p.Refs[0];

    /// <summary>The unit heading of a one-way's traffic where it leaves (<paramref name="atEnd"/>) or enters it.</summary>
    private static (double X, double Y) TrafficHeading(Part p, bool atEnd)
    {
        int n = p.E.Length;
        // the last (or first) piece in traffic order, from a to b
        var (a, b) = (atEnd, p.Attr.OneWay > 0) switch
        {
            (true, true) => (n - 2, n - 1),
            (true, false) => (1, 0),
            (false, true) => (0, 1),
            _ => (n - 1, n - 2),
        };
        double dx = p.E[b] - p.E[a], dy = p.N[b] - p.N[a], len = Math.Sqrt(dx * dx + dy * dy);
        return len > 0 ? (dx / len, dy / len) : (0, 0);
    }

    /// <summary>Turns a one-way drawn against its traffic round (its points, nodes and mapped sidewalk sides), so it runs with it.</summary>
    private static void WithTraffic(Part p)
    {
        if (p.Attr.OneWay > 0) return;
        p.E = p.E.Reverse().ToArray();
        p.N = p.N.Reverse().ToArray();
        p.Lat = p.Lat.Reverse().ToArray();
        p.Lon = p.Lon.Reverse().ToArray();
        p.Refs = p.Refs.Reverse().ToArray();
        (p.WalkLeft, p.WalkRight) = (p.WalkRight, p.WalkLeft);
        p.Attr = p.Attr with { OneWay = 1 };
    }

    /// <summary>A part's new plan on the region's plane: its latitudes and longitudes and its length follow.</summary>
    private static void SetPlan(Region region, Part p, double[] e, double[] n, long[] refs)
    {
        var lat = new double[e.Length];
        var lon = new double[e.Length];
        for (int i = 0; i < e.Length; i++) (lat[i], lon[i]) = region.Plane.ToLatLon(e[i], n[i]);
        (p.E, p.N, p.Lat, p.Lon, p.Refs) = (e, n, lat, lon, refs);
        p.Length = Length(e, n);
    }

    /// <summary>One segment of a side, for the nearest-point searches.</summary>
    private readonly record struct Seg(int Part, double Ae, double An, double De, double Dn, double Len2);

    private static List<Seg> Segments(List<Part> parts)
    {
        var segs = new List<Seg>();
        for (int k = 0; k < parts.Count; k++)
            for (int i = 0; i + 1 < parts[k].E.Length; i++)
            {
                double de = parts[k].E[i + 1] - parts[k].E[i], dn = parts[k].N[i + 1] - parts[k].N[i];
                if (de * de + dn * dn > 1e-12) segs.Add(new Seg(k, parts[k].E[i], parts[k].N[i], de, dn, de * de + dn * dn));
            }
        return segs;
    }

    /// <summary>The ends of a side's ways that no other way of that side continues from (by node).</summary>
    private static HashSet<(double E, double N)> OpenEnds(List<Part> parts)
    {
        var count = new Dictionary<long, int>();
        foreach (var o in parts)
            foreach (long r in (ReadOnlySpan<long>)[o.Refs[0], o.Refs[^1]]) count[r] = count.GetValueOrDefault(r) + 1;
        var open = new HashSet<(double, double)>();
        foreach (var o in parts)
        {
            if (count[o.Refs[0]] == 1) open.Add((o.E[0], o.N[0]));
            if (count[o.Refs[^1]] == 1) open.Add((o.E[^1], o.N[^1]));
        }
        return open;
    }

    /// <summary>
    /// Whether the nearest point <paramref name="q"/> of the other side is one of its ways' open ends, off which the point lies along
    /// the way rather than beside it (#2930): no gap is read there.
    /// </summary>
    private static bool OffOpenEnd(List<Seg> segs, HashSet<(double E, double N)> openEnds, double e, double n, (double E, double N, double D, int Part) q)
    {
        if (q.Part < 0 || q.D < 1e-6 || !openEnds.Contains((q.E, q.N))) return false;
        foreach (var s in segs)
        {
            if (s.Part != q.Part) continue;
            bool atStart = s.Ae == q.E && s.An == q.N, atEnd = s.Ae + s.De == q.E && s.An + s.Dn == q.N;
            if (!atStart && !atEnd) continue;
            // the point lies past the end along the way: the line to it within 60 degrees of the way's direction there
            double cos = ((e - q.E) * s.De + (n - q.N) * s.Dn) / (q.D * Math.Sqrt(s.Len2));
            return Math.Abs(cos) > 0.5;
        }
        return false;
    }

    /// <summary>The gap of the nearest span of the same way with one (#2930).</summary>
    private static double? NeighbourGap(List<MergedSpan> spans, int i)
    {
        for (int d = 1; d < spans.Count; d++)
            foreach (int j in (ReadOnlySpan<int>)[i - d, i + d])
                if (j >= 0 && j < spans.Count && !double.IsNaN(spans[j].GapM)) return spans[j].GapM;
        return null;
    }

    /// <summary>The gap a kept way of the same road meeting this one's start (or end) reads at that node (#2930).</summary>
    private static double? MeetingGap(List<Part> kept, int k, bool atStart)
    {
        long node = atStart ? kept[k].Refs[0] : kept[k].Refs[^1];
        for (int j = 0; j < kept.Count; j++)
        {
            if (j == k || kept[j].Merged is not { Count: > 0 } spans) continue;
            if (kept[j].Refs[0] == node && !double.IsNaN(spans[0].GapM)) return spans[0].GapM;
            if (kept[j].Refs[^1] == node && !double.IsNaN(spans[^1].GapM)) return spans[^1].GapM;
        }
        return null;
    }

    /// <summary>
    /// The distance between the two sides' centre lines (as OSM draws them) at a span's ends, the nearer (#2930: a short piece with no
    /// neighbour, the coordinator's rule); at least <see cref="PairMinM"/>.
    /// </summary>
    private static double EndsGap(Part p, MergedSpan span, List<Seg> keptSegs, List<Seg> otherSegs)
    {
        double best = double.MaxValue;
        foreach (double s in (ReadOnlySpan<double>)[span.From, span.To])
        {
            var (ce, cn, _, _) = At(p, s);
            var own = Nearest(keptSegs, ce, cn);
            var far = Nearest(otherSegs, ce, cn);
            if (own.Part >= 0 && far.Part >= 0) best = Math.Min(best, Math.Sqrt(Sq(own.E - far.E) + Sq(own.N - far.N)));
        }
        return best == double.MaxValue ? PairMinM : Math.Max(PairMinM, best);
    }

    private static (double E, double N, double D, int Part) Nearest(List<Seg> segs, double e, double n)
    {
        (double, double, double, int) best = (e, n, double.MaxValue, -1);
        foreach (var s in segs)
        {
            double t = Math.Clamp(((e - s.Ae) * s.De + (n - s.An) * s.Dn) / s.Len2, 0, 1);
            double qe = s.Ae + t * s.De, qn = s.An + t * s.Dn, d = Math.Sqrt(Sq(qe - e) + Sq(qn - n));
            if (d < best.Item3) best = (qe, qn, d, s.Part);
        }
        return best;
    }

    /// <summary>The point of a polyline nearest a point: its metres along it and the point.</summary>
    private static (double S, double E, double N) Project(double[] pe, double[] pn, double e, double n)
    {
        double best = double.MaxValue, bs = 0, be = pe[0], bn = pn[0], along = 0;
        for (int i = 0; i + 1 < pe.Length; i++)
        {
            double de = pe[i + 1] - pe[i], dn = pn[i + 1] - pn[i], l2 = de * de + dn * dn, len = Math.Sqrt(l2);
            double t = l2 > 1e-12 ? Math.Clamp(((e - pe[i]) * de + (n - pn[i]) * dn) / l2, 0, 1) : 0;
            double qe = pe[i] + t * de, qn = pn[i] + t * dn, d = Sq(qe - e) + Sq(qn - n);
            if (d < best) (best, bs, be, bn) = (d, along + t * len, qe, qn);
            along += len;
        }
        return (bs, be, bn);
    }

    /// <summary>
    /// One road: every kept way's points moved to the middle, the other side's points put on it, the spans of the other side's ways
    /// read along it, the kept ways made two-way with their explicit sections' widths. <paramref name="nodeMap"/> learns where every node
    /// of both sides went.
    /// </summary>
    private static void MergeRoad(Region region, List<Part> kept, List<Part> other, Dictionary<long, (double E, double N)> nodeMap, DualStats stats,
        Dictionary<long, (double E, double N)> placed)
    {
        var otherSegs = Segments(other);
        var keptSegs = Segments(kept);
        var openEnds = OpenEnds(other);
        var mids = new (double[] E, double[] N)[kept.Count];
        for (int k = 0; k < kept.Count; k++)
        {
            var p = kept[k];
            var e = new double[p.E.Length];
            var n = new double[p.E.Length];
            for (int i = 0; i < e.Length; i++)
            {
                var q = Nearest(otherSegs, p.E[i], p.N[i]);
                (e[i], n[i]) = q.D <= PairMaxM * 1.5 ? ((p.E[i] + q.E) / 2, (p.N[i] + q.N) / 2) : (p.E[i], p.N[i]);
                nodeMap.TryAdd(p.Refs[i], (e[i], n[i]));
                placed[p.Refs[i]] = (e[i], n[i]);
            }
            mids[k] = (e, n);
        }
        // the other side's points, each on the middle of the kept way nearest it
        var inserts = Enumerable.Range(0, kept.Count).Select(_ => new List<(double S, double E, double N, long Id)>()).ToArray();
        foreach (var o in other)
            for (int j = 0; j < o.E.Length; j++)
            {
                var a = Nearest(keptSegs, o.E[j], o.N[j]);
                if (a.Part < 0) continue;
                var (me, mn) = mids[a.Part];
                var (s, pe, pn) = Project(me, mn, (o.E[j] + a.E) / 2, (o.N[j] + a.N) / 2);
                double total = Length(me, mn);
                if (s < EndAliasM) (pe, pn) = (me[0], mn[0]);
                else if (s > total - EndAliasM) (pe, pn) = (me[^1], mn[^1]);
                else inserts[a.Part].Add((s, pe, pn, o.Refs[j]));
                nodeMap.TryAdd(o.Refs[j], (pe, pn));
                placed[o.Refs[j]] = (pe, pn);
            }

        for (int k = 0; k < kept.Count; k++)
        {
            var p = kept[k];
            var (me, mn) = mids[k];
            // the kept points and the inserted ones by their metres along the middle; an inserted one on a kept point is that point
            var points = new List<(double S, double E, double N, long Id, bool Own)>();
            double along = 0;
            for (int i = 0; i < me.Length; i++)
            {
                if (i > 0) along += Math.Sqrt(Sq(me[i] - me[i - 1]) + Sq(mn[i] - mn[i - 1]));
                points.Add((along, me[i], mn[i], p.Refs[i], true));
            }
            foreach (var x in inserts[k]) points.Add((x.S, x.E, x.N, x.Id, false));
            points.Sort((a, b) => a.S != b.S ? a.S.CompareTo(b.S) : b.Own.CompareTo(a.Own));
            var e = new List<double>();
            var n = new List<double>();
            var ids = new List<long>();
            for (int i = 0; i < points.Count; i++)
            {
                var x = points[i];
                if (e.Count > 0 && Math.Sqrt(Sq(x.E - e[^1]) + Sq(x.N - n[^1])) < (x.Own ? 1e-3 : VertexAliasM))
                {
                    nodeMap[x.Id] = placed[x.Id] = (e[^1], n[^1]);   // the same place as the point before
                    continue;
                }
                if (!x.Own && i + 1 < points.Count && points[i + 1].Own && Math.Sqrt(Sq(x.E - points[i + 1].E) + Sq(x.N - points[i + 1].N)) < VertexAliasM)
                {
                    nodeMap[x.Id] = placed[x.Id] = (points[i + 1].E, points[i + 1].N);
                    continue;
                }
                e.Add(x.E); n.Add(x.N); ids.Add(x.Id);
            }
            SetPlan(region, p, e.ToArray(), n.ToArray(), ids.ToArray());

            // the other side's ways along it, every 5 m: runs of the same way are its spans; the gap is twice the middle's distance to it,
            // read only where the other side runs alongside (#2930: off a way's open end, a junction's short piece read the gap to where
            // the other side's way began round the corner, Catherine St's 9 m median where OSM's two lines lie 8 m apart)
            var samples = new List<(double S, int Part, double Gap)>();
            for (double s = 0; ; s += SpanStepM)
            {
                s = Math.Min(s, p.Length);
                var (ce, cn, _, _) = At(p, s);
                var q = Nearest(otherSegs, ce, cn);
                samples.Add((s, q.Part, OffOpenEnd(otherSegs, openEnds, ce, cn, q) ? double.NaN : 2 * q.D));
                if (s >= p.Length) break;
            }
            var spans = new List<MergedSpan>();
            int start = 0;
            for (int i = 1; i <= samples.Count; i++)
            {
                if (i < samples.Count && samples[i].Part == samples[start].Part) continue;
                double from = start == 0 ? 0 : (samples[start - 1].S + samples[start].S) / 2;
                double to = i == samples.Count ? p.Length : (samples[i - 1].S + samples[i].S) / 2;
                var gaps = samples.Skip(start).Take(i - start).Select(x => x.Gap).Where(g => !double.IsNaN(g)).Order().ToList();
                if (samples[start].Part >= 0 && to - from > 1e-3)
                    spans.Add(new MergedSpan(from, to, other[samples[start].Part], gaps.Count > 0 ? gaps[gaps.Count / 2] : double.NaN));
                start = i;
            }
            if (spans.Count == 0) spans.Add(new MergedSpan(0, p.Length, other[0], PairMinM));
            p.Merged = spans;
        }
        // a span with no sample alongside the other side: its neighbour's gap on the same road (the way's own spans, then a kept way
        // meeting it), else the two centre lines' distance at its ends, the nearer (#2930)
        for (int k = 0; k < kept.Count; k++)
        {
            var spans = kept[k].Merged!;
            for (int i = 0; i < spans.Count; i++)
                if (double.IsNaN(spans[i].GapM))
                {
                    stats.GapsFromNeighbours++;
                    double gap = NeighbourGap(spans, i) ?? MeetingGap(kept, k, i == 0) ?? EndsGap(kept[k], spans[i], keptSegs, otherSegs);
                    spans[i] = spans[i] with { GapM = gap };
                }
        }
        for (int k = 0; k < kept.Count; k++)
        {
            var p = kept[k];
            var spans = p.Merged!;
            p.OwnTags = p.Tags;
            var main = spans.MaxBy(s => s.To - s.From)!;
            var x0 = MergedSection(p.OwnTags, p.Kerb!.Value, main.Backward.Tags, main.Backward.Kerb!.Value, main.GapM, region.Rules);
            p.Tags = MergedTags(p.OwnTags, p.Kerb!.Value, main.Backward.Tags, main.Backward.Kerb!.Value);
            p.Width = x0.CarriagewayWidth;
            p.Attr = p.Attr with { OneWay = 0, WidthCm = (ushort)Math.Round(x0.CarriagewayWidth * 100) };
        }
    }

    /// <summary>Nodes two merged roads share this near one another are one crossing of the two.</summary>
    private const double CrossingClusterM = 2 * PairMaxM;

    /// <summary>
    /// Two merged roads crossing (#2472). Each crossing of two dual carriageways is four nodes, one per pair of carriageways, and each
    /// road's merge put them on its own middle: the two roads kept the nodes' ids, each at its own places (two points ~12 m apart on
    /// each road), and crossed between them with no node in common, so RoadGen built the junction from four short pieces and their
    /// arms' heights did not meet its cap. Here the nodes each pair of merged roads shares, near one another, go to the one point where
    /// the two middles cross (the middle of their places where they do not), under the least of their ids (a node of the other side put
    /// on a kept point counts as on that road: <paramref name="placedOf"/>); on every merged way through
    /// them the run from the first to the last becomes that point (a way left with no length goes, as after step 3), and its spans follow
    /// its new drawing. Step 3 then moves an unmerged way's nodes there through <paramref name="nodeMap"/>.
    /// </summary>
    private static void CrossMergedRoads(Region region, List<Part> merged, Dictionary<Part, int> roadOf,
        List<Dictionary<long, (double E, double N)>> placedOf, Dictionary<long, (double E, double N)> nodeMap, DualStats stats)
    {
        // where each node lies on each merged road: on its drawing, or put on a point of it (the other side's)
        var at = new Dictionary<long, List<(int Road, double E, double N)>>();
        for (int r = 0; r < placedOf.Count; r++)
            foreach (var (id, q) in placedOf[r])
            {
                if (!at.TryGetValue(id, out var l)) at[id] = l = new();
                l.Add((r, q.E, q.N));
            }
        var byPair = new SortedDictionary<(int A, int B), List<long>>();
        foreach (var (id, l) in at)
            for (int a = 0; a < l.Count; a++)
                for (int b = a + 1; b < l.Count; b++)
                {
                    var key = l[a].Road < l[b].Road ? (l[a].Road, l[b].Road) : (l[b].Road, l[a].Road);
                    if (!byPair.TryGetValue(key, out var ids)) byPair[key] = ids = new();
                    ids.Add(id);
                }
        if (byPair.Count == 0) return;

        var place = new Dictionary<long, (double E, double N)>();
        var canon = new Dictionary<long, long>();
        foreach (var ((ra, rb), ids) in byPair)
        {
            ids.Sort();
            var roadA = merged.Where(p => roadOf[p] == ra).ToList();
            var roadB = merged.Where(p => roadOf[p] == rb).ToList();
            (double E, double N) On(long id, int road) { var x = at[id].First(q => q.Road == road); return (x.E, x.N); }
            // the shared nodes, clustered by their places on the first road
            var left = new List<long>(ids);
            while (left.Count > 0)
            {
                var cluster = new List<long> { left[0] };
                left.RemoveAt(0);
                for (bool grew = true; grew;)
                {
                    grew = false;
                    for (int i = left.Count - 1; i >= 0; i--)
                    {
                        var (e, n) = On(left[i], ra);
                        if (!cluster.Exists(c => { var (ce, cn) = On(c, ra); return Sq(ce - e) + Sq(cn - n) <= Sq(CrossingClusterM); })) continue;
                        cluster.Add(left[i]);
                        left.RemoveAt(i);
                        grew = true;
                    }
                }
                if (cluster.Exists(place.ContainsKey)) continue;   // a node three merged roads share: the first pair's crossing holds
                double me = 0, mn = 0;
                foreach (var c in cluster) { var (ae, an) = On(c, ra); var (be, bn) = On(c, rb); me += ae + be; mn += an + bn; }
                (me, mn) = (me / (2 * cluster.Count), mn / (2 * cluster.Count));
                var point = Crossing(roadA, roadB, me, mn) ?? (me, mn);
                long first = cluster.Min();
                foreach (var c in cluster) { place[c] = point; canon[c] = first; }
                stats.Crossings++;
            }
        }
        if (place.Count == 0) return;

        foreach (var p in merged)
        {
            if (!p.Refs.Any(place.ContainsKey)) continue;
            var (oe, on) = (p.E, p.N);
            var e = new List<double>();
            var n = new List<double>();
            var refs = new List<long>();
            for (int i = 0; i < p.Refs.Length;)
            {
                if (!place.TryGetValue(p.Refs[i], out var q)) { e.Add(p.E[i]); n.Add(p.N[i]); refs.Add(p.Refs[i]); i++; continue; }
                long c = canon[p.Refs[i]];
                int last = i;
                for (int j = i + 1; j < p.Refs.Length; j++)
                    if (canon.TryGetValue(p.Refs[j], out var cj) && cj == c) last = j;
                for (int j = i; j <= last; j++) nodeMap[p.Refs[j]] = q;   // the run's other points (a signal, a crossing) go with it
                e.Add(q.E); n.Add(q.N); refs.Add(c);
                i = last + 1;
            }
            SetPlan(region, p, e.ToArray(), n.ToArray(), refs.ToArray());
            if (p.Merged is { } spans)
                p.Merged = spans.Select(s => s with { From = Remap(oe, on, s.From, p), To = Remap(oe, on, s.To, p) }).Where(s => s.To - s.From > 1e-3).ToList();
        }
        foreach (var (id, q) in place) nodeMap[id] = q;
    }

    /// <summary>What a turn link absorbed in the median did to its carriageway (<see cref="TurnLinkLane"/>).</summary>
    private enum TurnLink { None, HadLeft, Gained, Skipped }

    /// <summary>
    /// (#3022) A turn mapped as its own one-way link in the median, from a node of one carriageway to the crossing on the other (London's
    /// trunk link 1409941527 at Huron St x Veterans Memorial Pkwy, the northbound left turn), carries a lane the carriageway does not map:
    /// absorbed, the lane went with it, and the arm lost its left pocket. The carriageway part it leaves from, running on from that node
    /// its way, gains it as a turn lane on its near side (the link's own <c>turn:lanes</c>, else <c>left</c>), unless it maps a left
    /// lane already; the junction planner builds it as a pocket, as one tagged on the carriageway. Returns what it did. The
    /// carriageway's other per-lane tags gain an empty entry on their left per lane added, so they still count its lanes.
    /// </summary>
    private static TurnLink TurnLinkLane(Part link, Dictionary<long, List<Part>> sides, HashSet<Part> merged, Dictionary<long, HashSet<string>> namesAt,
        ref int carried)
    {
        const TurnLink no = TurnLink.None;
        if (link.Attr.OneWay == 0 || link.Refs.Length < 2 || link.Tags.GetValueOrDefault("highway") is "service" or "track") return no;
        bool fwd = link.Attr.OneWay > 0;
        long from = fwd ? link.Refs[0] : link.Refs[^1], to = fwd ? link.Refs[^1] : link.Refs[0];
        if (!sides.ContainsKey(from) || !sides.ContainsKey(to)) return no;
        // the link's way out of its first node
        int a = fwd ? 0 : link.E.Length - 1, b = fwd ? 1 : link.E.Length - 2;
        double le = link.E[b] - link.E[a], ln = link.N[b] - link.N[a];
        Part? side = null;
        foreach (var c in sides[from])
        {
            int k = Array.IndexOf(c.Refs, from);
            if (k < 0 || k + 1 >= c.Refs.Length) continue;   // its traffic ends there (drawn with it since the merge)
            double ce = c.E[k + 1] - c.E[k], cn = c.N[k + 1] - c.N[k];
            if (ce * le + cn * ln > 0) { side = c; break; }
        }
        if (side?.Kerb is not { } kerb) return no;
        var tags = merged.Contains(side) ? side.OwnTags : side.Tags;
        if (tags is null) return no;
        // it ends at a junction: a road of another name meets it there (a cross street, or a merged road crossing)
        // the road's names: its carriageways' at the node the link leaves from (one may be mapped with none)
        var own = sides[from].Select(c => BaseName((merged.Contains(c) ? c.OwnTags : c.Tags)?.GetValueOrDefault("name") ?? "")).ToHashSet();
        // it starts off its own road between junctions, and ends at a junction: a road of another name meets it there (a cross street,
        // or a merged road crossing); a link out of a junction, or across the median and back, is no lane of the approach
        if (namesAt[from].Any(n => n != "" && !own.Contains(n)) || !namesAt[to].Any(n => !own.Contains(n))) return no;
        // (#3022, Huron St: the link left its carriageway 90 m out, on a part before the one at the junction, whose own lanes the
        // planner read) the lane runs on with the carriageway from where the link leaves to the junction: each part on, the next one
        // starting where it ends, of the same road and flow, up to the one with the junction's node on it (a road of another name
        // there). None within 300 m: no lane at all, as one ending at a plain node is worse than none
        bool Junction(long node) => namesAt.TryGetValue(node, out var at) && at.Any(nm => !own.Contains(nm));
        var chain = new List<Part> { side };
        double along = 0;
        bool reaches = false;
        int start = Array.IndexOf(side.Refs, from);
        while (true)
        {
            var cur = chain[^1];
            int k0 = cur == side ? start + 1 : 1;
            for (int q = Math.Max(1, k0 == 0 ? 1 : k0); q < cur.Refs.Length && !reaches; q++)
            {
                along += Math.Sqrt(Math.Pow(cur.E[q] - cur.E[q - 1], 2) + Math.Pow(cur.N[q] - cur.N[q - 1], 2));
                if (along > CarryMostM) break;
                reaches = Junction(cur.Refs[q]);
            }
            if (reaches || along > CarryMostM || kerb.Flow <= 0 || chain.Count >= 8 || !sides.TryGetValue(cur.Refs[^1], out var atEnd)) break;
            var next = atEnd.FirstOrDefault(c => !chain.Contains(c) && c.Refs.Length > 1 && c.Refs[0] == cur.Refs[^1] && c.Kerb is { Flow: > 0 }
                && own.Contains(BaseName((merged.Contains(c) ? c.OwnTags : c.Tags)?.GetValueOrDefault("name") ?? "")));
            if (next is null) break;
            chain.Add(next);
        }
        string Describe() => string.Join(" + ", chain.Select(q => $"w{q.Id} {(TagsOf(q, merged) is { } t ? $"{LaneCount(t)} lanes '{ForTraffic(t, "turn:lanes", q.Kerb!.Value.Flow)}'" : "no tags")}"));
        void Log(string what) => Console.Error.WriteLine(FormattableString.Invariant($"  (#3022) turn link w{link.Id}: {what}; {chain.Count} part(s) {Describe()}, {along:F0} m, {(reaches ? "meets the junction" : "no junction")}"));
        if (!reaches) { Log("no lane: no junction within 300 m on its carriageway"); return TurnLink.Skipped; }
        if (chain.Select(q => TagsOf(q, merged) is { } t ? LaneCount(t) : -1).Distinct().Count() > 1) { Log("no lane: the lane count changes on the way"); return TurnLink.Skipped; }
        static Dictionary<string, string>? TagsOf(Part q, HashSet<Part> merged) => merged.Contains(q) ? q.OwnTags : q.Tags;
        // a left lane already there (mapped, or another turn link's) on any of them: the road shows the turn, none is added twice
        static bool HasLeft(Dictionary<string, string> t, sbyte flow) => ForTraffic(t, "turn:lanes", flow).Split('|')
            .Any(l => l.Split(';').Any(m => m.Trim() is "left" or "slight_left" or "sharp_left" or "reverse"));
        if (chain.Any(q => TagsOf(q, merged) is { } t && HasLeft(t, q.Kerb!.Value.Flow))) { Log("no lane: a left lane there already"); return TurnLink.HadLeft; }
        string before = Describe();
        // the link's own lanes (a dual left is two), its turn:lanes where it lists one per lane
        int n = Math.Clamp(OsmClasses.Int(link.Tags.GetValueOrDefault("lanes")) ?? 1, 1, 3);
        var mine = ForTraffic(link.Tags, "turn:lanes", link.Attr.OneWay).Split('|');
        var add = mine.Length == n && mine.All(m => m.Length > 0) ? mine : Enumerable.Repeat("left", n).ToArray();
        foreach (var q in chain)
        {
            if (TagsOf(q, merged) is not { } qt) continue;
            var turns = ForTraffic(qt, "turn:lanes", q.Kerb!.Value.Flow);
            int lanes = LaneCount(qt);
            var each = turns.Split('|') is { } t && t.Length == lanes && turns.Length > 0 ? t : Enumerable.Repeat("", lanes).ToArray();
            foreach (var key in (string[])["turn:lanes", "turn:lanes:forward", "turn:lanes:backward", "lanes:forward", "lanes:backward"]) qt.Remove(key);
            qt["turn:lanes"] = string.Join("|", add.Concat(each));
            qt["lanes"] = (lanes + n).ToString(CultureInfo.InvariantCulture);
            // the other per-lane tags (bicycle:lanes, destination:lanes, change:lanes, ...) listed for the old lanes: an empty entry
            // on their left per lane added (a merged carriageway has no bus lane: those stay apart, HasBusLane)
            foreach (var key in qt.Keys.Where(k => k.Contains(":lanes", StringComparison.Ordinal) && !k.StartsWith("turn:lanes", StringComparison.Ordinal)).ToList())
                if (qt[key].Split('|') is { } parts && parts.Length == lanes)
                    qt[key] = string.Join("|", Enumerable.Repeat("", n).Concat(parts));
            // the merged road's own tags, made in step 2 from the carriageways', follow (the overlay's rows read the carriageways' again)
            foreach (var k in merged)
                if (k.Merged is { Count: > 0 } spans && k.OwnTags is not null && (k == q || spans.Any(sp => sp.Backward == q)))
                {
                    var main = spans.MaxBy(sp => sp.To - sp.From)!;
                    k.Tags = MergedTags(k.OwnTags, k.Kerb!.Value, main.Backward.Tags, main.Backward.Kerb!.Value);
                }
        }
        carried += chain.Count - 1;
        Log($"lane added (before: {before})");
        return TurnLink.Gained;
    }

    /// <summary>Two nodes of a crossing road this near (m) are one run across the median for <see cref="JoinMedianRuns"/>.</summary>
    private const double MedianRunM = 20.0;
    /// <summary>A step of a way within 30 degrees of the middle's direction runs along it, not across (<see cref="JoinMedianRuns"/>).</summary>
    private const double AlongCos = 0.866;

    /// <summary>
    /// A crossing road drawn as two ways that meet at a node in the median (#3261; London's Jalna Blvd and Dundalk Dr across
    /// Southdale Rd E): step 3 makes a run of carriageway nodes one point only within one way, so the two carriageway nodes and
    /// the median node between them stayed three points 1.5 to 3.5 m apart, and the junction core bent round them. Here the
    /// crossing roads' nodes that lie between a merged road's carriageways (<see cref="Middles.Between"/>) are joined, along each
    /// way, to the carriageway nodes and to each other where they follow one another within <see cref="MedianRunM"/>; each group
    /// with a carriageway node becomes one point, the average of its carriageway nodes' places on the middle, so both ways end
    /// on it and step 3 leaves one junction.
    /// </summary>
    private static void JoinMedianRuns(Region region, Middles middles, HashSet<Part> merged, Dictionary<long, (double E, double N)> nodeMap, DualStats stats)
    {
        if (middles.Empty || nodeMap.Count == 0) return;
        var parent = new Dictionary<long, long>();
        var namesAt = new Dictionary<long, HashSet<string>>();   // each node's crossing roads, for the log
        long Find(long x) { while (parent.TryGetValue(x, out var y) && y != x) x = y; return x; }
        var groups = new List<(HashSet<long> Members, (double E, double N) Q)>();
        var inMedian = new Dictionary<long, bool>();
        bool InMedian(Part p, int i) => inMedian.TryGetValue(p.Refs[i], out var b) ? b : inMedian[p.Refs[i]] = middles.Between(p.E[i], p.N[i]) is not null;
        bool In(Part p, int i) => nodeMap.ContainsKey(p.Refs[i]) || InMedian(p, i);
        // a step along the middle is no run across it: the merged road's own way carrying on undivided past the median's end
        // (London's Richmond St, a 16 m piece with its turn lanes) was pulled into one point and dropped, and the
        // stretch before it took the lanes of the ways beyond (#3289, kind 2)
        bool Along(double e0, double n0, double e1, double n1, double len)
        {
            if (len < 1e-6) return false;
            var at = middles.Between((e0 + e1) / 2, (n0 + n1) / 2) ?? middles.Between(e0, n0) ?? middles.Between(e1, n1);
            return at is { } m && Math.Abs(((e1 - e0) * m.Te + (n1 - n0) * m.Tn) / len) > AlongCos;
        }
        foreach (var p in region.Roads)
        {
            // a roundabout's ring, or any closed way, is no road across the median: its nodes next to a divided road's entry lie
            // between the carriageways, and the first London build pulled 15 rings' pieces into one point (Beaverbrook Ave's,
            // 17 nodes 37 m across, #3261)
            if (merged.Contains(p) || p.Cls > RoadClass.Lane || !p.Refs.Any(nodeMap.ContainsKey) || p.Attr.Has(RoadAttrFlags.Roundabout)
                || p.Refs.Length > 2 && p.Refs[0] == p.Refs[^1]) continue;
            for (int i = 0; i + 1 < p.Refs.Length; i++)
            {
                double len = Math.Sqrt(Sq(p.E[i + 1] - p.E[i]) + Sq(p.N[i + 1] - p.N[i]));
                if (!In(p, i) || !In(p, i + 1) || len > MedianRunM || Along(p.E[i], p.N[i], p.E[i + 1], p.N[i + 1], len)) continue;
                foreach (long id in (long[])[p.Refs[i], p.Refs[i + 1]])
                    (namesAt.TryGetValue(id, out var ns) ? ns : namesAt[id] = new()).Add($"w{p.Id} {p.Tags.GetValueOrDefault("name", "(no name)")}");
                long a = Find(p.Refs[i]), b = Find(p.Refs[i + 1]);
                if (a != b) parent[a] = b;
            }
        }
        foreach (var group in parent.Keys.Concat(parent.Values).Distinct().GroupBy(Find))
        {
            var ids = group.ToList();
            var onCarriageway = ids.Where(nodeMap.ContainsKey).ToList();
            if (onCarriageway.Count == 0 || onCarriageway.Count == ids.Count && onCarriageway.Select(id => nodeMap[id]).Distinct().Count() == 1) continue;
            var q = (E: onCarriageway.Average(id => nodeMap[id].E), N: onCarriageway.Average(id => nodeMap[id].N));
            double across = 0;
            foreach (long x in ids)
                foreach (long y in ids)
                    if (region.Nodes.TryGetValue(x, out var px) && region.Nodes.TryGetValue(y, out var py))
                        across = Math.Max(across, Math.Sqrt(Sq(px.E - py.E) + Sq(px.N - py.N)));
            var (lat, lon) = region.Plane.ToLatLon(q.E, q.N);
            var names = ids.SelectMany(id => namesAt.GetValueOrDefault(id) ?? []).Distinct().Order(StringComparer.Ordinal);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"[median-run] {lat:F6},{lon:F6}: {ids.Count} points ({onCarriageway.Count} on a carriageway), {across:F1} m across; {string.Join(" | ", names)}"));
            foreach (long id in ids) nodeMap[id] = q;
            stats.MedianRuns++;
            groups.Add((ids.ToHashSet(), q));
        }
        // the merged roads take each group's point too, as one vertex in place of the group's carriageway nodes: they stayed where
        // the merge put them, apart along the middle (London's Springbank Dr across Wonderland Rd S: 1603870645 and 4703653379, 5 m
        // apart, the joined point between them), so the junction the crossing roads made at the point was no point of the road and
        // the stretch to the next junction took the lanes of the ways beyond it (#3289: southbound 5 where OSM has 2)
        foreach (var p in merged)
            foreach (var (members, q) in groups)
            {
                int first = Array.FindIndex(p.Refs, members.Contains);
                if (first < 0) continue;
                int last = Array.FindLastIndex(p.Refs, members.Contains);
                // the part's end node stays its id (the next part shares it), else the first of the group
                long keep = last == p.Refs.Length - 1 ? p.Refs[last] : p.Refs[first];
                var e = new List<double>();
                var n = new List<double>();
                var refs = new List<long>();
                for (int i = 0; i < p.Refs.Length; i++)
                {
                    if (i > first && i <= last) continue;
                    bool at = i == first;
                    e.Add(at ? q.E : p.E[i]); n.Add(at ? q.N : p.N[i]); refs.Add(at ? keep : p.Refs[i]);
                }
                // the other side's spans (metres along the part) follow: unchanged before the group, closed up after it
                double sFirst = Length(p.E[..(first + 1)], p.N[..(first + 1)]), sLast = Length(p.E[..(last + 1)], p.N[..(last + 1)]), old = p.Length;
                SetPlan(region, p, e.ToArray(), n.ToArray(), refs.ToArray());
                double shift = old - p.Length;
                double At(double s) => s <= sFirst ? s : s >= sLast ? Math.Max(sFirst, s - shift) : sFirst;
                if (p.Merged is { } spans)
                    p.Merged = spans.Select(sp => sp with { From = Math.Min(At(sp.From), p.Length), To = Math.Min(At(sp.To), p.Length) })
                        .Where(sp => sp.To - sp.From > 1e-6).ToList();
            }
    }

    /// <summary>A point this much beyond a carriageway's centreline (m), on the median's side or out, is still between the two.</summary>
    private const double InnerSlackM = 1.0;
    /// <summary>How far a turn link's lane is carried on along its carriageway to the junction (#3022), at most.</summary>
    private const double CarryMostM = 300.0;
    /// <summary>A way is read for <see cref="AbsorbInnerWays"/> at its points and at least every this many metres between them.</summary>
    private const double InnerStepM = 5.0;
    /// <summary>A point this far from a merged road's middle (m) lay on one side of its median.</summary>
    private const double SideM = 1.0;

    /// <summary>
    /// The merged ways' middles in 50 m cells (#2629), for what lies between a merged road's two carriageways: within half the gap
    /// of a merged way's middle (its span there; past a span's end, the last metres to a crossing where the other side's ways part,
    /// within its gap, that span) and <see cref="InnerSlackM"/>; where two merged roads cross, the nearer middle.
    /// </summary>
    private sealed class Middles
    {
        private const double Cell = 50;
        private readonly Dictionary<(int, int), List<Part>> _grid = new();

        public Middles(IEnumerable<Part> merged)
        {
            foreach (var q in merged)
            {
                if (q.Merged is not { Count: > 0 }) continue;
                int x0 = (int)Math.Floor((q.E.Min() - PairMaxM) / Cell), x1 = (int)Math.Floor((q.E.Max() + PairMaxM) / Cell);
                int y0 = (int)Math.Floor((q.N.Min() - PairMaxM) / Cell), y1 = (int)Math.Floor((q.N.Max() + PairMaxM) / Cell);
                for (int x = x0; x <= x1; x++)
                    for (int y = y0; y <= y1; y++)
                        (_grid.TryGetValue((x, y), out var l) ? l : _grid[(x, y)] = new()).Add(q);
            }
        }

        public bool Empty => _grid.Count == 0;

        /// <summary>The middle a point lies on, its way and span there, and the middle's direction; null where between no carriageways.</summary>
        public (double E, double N, Part Way, MergedSpan Span, double Te, double Tn)? Between(double e, double n)
        {
            if (!_grid.TryGetValue(((int)Math.Floor(e / Cell), (int)Math.Floor(n / Cell)), out var near)) return null;
            (double, double, Part, MergedSpan, double, double)? best = null;
            double bestD = double.MaxValue;
            foreach (var q in near)
            {
                var (s, qe, qn) = Project(q.E, q.N, e, n);
                double d = Math.Sqrt(Sq(qe - e) + Sq(qn - n));
                if (d >= bestD || SpanAt(q, s) is not { } span || d > span.GapM * 0.5 + InnerSlackM) continue;
                var (te, tn) = Direction(q, s);
                (bestD, best) = (d, (qe, qn, q, span, te, tn));
            }
            return best;
        }

        private static MergedSpan? SpanAt(Part q, double s) =>
            q.Merged!.FirstOrDefault(x => x.From - 1e-6 <= s && s <= x.To + 1e-6)
            ?? q.Merged!.Where(x => Math.Max(x.From - s, s - x.To) <= x.GapM).OrderBy(x => Math.Max(x.From - s, s - x.To)).FirstOrDefault();

        /// <summary>The unit direction of a way's drawing <paramref name="s"/> metres along it.</summary>
        private static (double E, double N) Direction(Part q, double s)
        {
            double along = 0;
            for (int i = 0; i + 1 < q.E.Length; i++)
            {
                double de = q.E[i + 1] - q.E[i], dn = q.N[i + 1] - q.N[i], len = Math.Sqrt(de * de + dn * dn);
                if (len > 1e-9 && (along + len >= s || i + 2 == q.E.Length)) return (de / len, dn / len);
                along += len;
            }
            return (1, 0);
        }
    }

    /// <summary>
    /// A car way lying between one merged road's two carriageways all along (#2629) is part of that road: OSM maps a turn lane in the
    /// median as its own link (London's left turns, from one carriageway across the other into the crossing road), which the merge left
    /// as a second road beside the merged one: an arm of its own 5 degrees off the road's, with its own crosswalk, and where its two ends
    /// went to the same crossing, a loop. Here such a way goes, its nodes put on the middle (a crossing or signal on it keeps its node,
    /// and a way joining it is moved there in step 3), and the junction planner builds its lane as a pocket, as one tagged on the
    /// carriageway. Between (<see cref="Middles"/>): at every point and every <see cref="InnerStepM"/> m. A side street, a slip lane
    /// outside a carriageway, a road across the junction reach out and stay; a busway or a structure stays whatever it lies beside.
    /// </summary>
    private static void AbsorbInnerWays(Region region, Middles middles, HashSet<Part> merged, HashSet<Part> removed,
        Dictionary<long, (double E, double N)> nodeMap, DualStats stats)
    {
        if (middles.Empty) return;
        var inner = new List<Part>();
        foreach (var p in region.Roads)
        {
            // (#3022) a roundabout's ring is never a turn lane in a median: two pieces of London's ring at Trafalgar St x Hale St lie
            // between merged roads' carriageway nodes, and went with them once those nodes counted as between
            if (merged.Contains(p) || p.Cls > RoadClass.Lane || p.IsStructure || p.Attr.Has(RoadAttrFlags.BusOnly) || p.Attr.Has(RoadAttrFlags.Roundabout)
                || p.E.Length < 2) continue;
            bool all = true;
            for (int i = 0; all && i < p.E.Length; i++)
            {
                // (#3022) a node of a carriageway is the road's, wherever its spans end: London's left-turn link 1409941527 at Huron
                // St x Veterans Memorial Pkwy lay between all along but for its last node, the crossing on the far carriageway, past
                // the spans there; kept, it lay on the merged road, a second street with both ends and the length in common
                if (!nodeMap.ContainsKey(p.Refs[i]) && middles.Between(p.E[i], p.N[i]) is null) { all = false; break; }
                if (i + 1 == p.E.Length) break;
                double len = Math.Sqrt(Sq(p.E[i + 1] - p.E[i]) + Sq(p.N[i + 1] - p.N[i]));
                int steps = (int)Math.Ceiling(len / InnerStepM);
                for (int k = 1; all && k < steps; k++)
                {
                    double t = (double)k / steps;
                    all = middles.Between(p.E[i] + t * (p.E[i + 1] - p.E[i]), p.N[i] + t * (p.N[i + 1] - p.N[i])) is not null;
                }
            }
            if (all) inner.Add(p);
        }
        // (#3022) the carriageways' parts by node, for the turn links' lanes
        var sides = new Dictionary<long, List<Part>>();
        foreach (var c in merged.Concat(removed))
            if (c.Kerb is not null)
                foreach (long id in c.Refs) (sides.TryGetValue(id, out var l) ? l : sides[id] = new()).Add(c);
        // the names of the other roads at each inner way's ends: a turn ends at a junction, a U-turn across the median does not
        var namesAt = new Dictionary<long, HashSet<string>>();
        foreach (var p in inner) { namesAt.TryAdd(p.Refs[0], new()); namesAt.TryAdd(p.Refs[^1], new()); }
        // (and at every carriageway node: where the lane carried on along one meets its junction)
        foreach (long id in sides.Keys) namesAt.TryAdd(id, new());
        var innerSet = inner.ToHashSet(ReferenceEqualityComparer.Instance);
        // (the carriageways with their own nodes: a merged road crossing has its nodes made one in step 2b; and a cross street's piece
        // across the median, an inner way too but named and no turn link: Pine Valley Blvd at Southdale Rd, London, #3333)
        foreach (var q in region.Roads.Concat(removed).Distinct())
            if ((!innerSet.Contains(q) || q.Tags.GetValueOrDefault("name") is { Length: > 0 } && q.Tags.GetValueOrDefault("highway")?.EndsWith("_link") != true)
                && q.Cls <= RoadClass.Lane && q.Tags.GetValueOrDefault("highway") is not ("service" or "track"))
                foreach (long id in q.Refs)
                    if (namesAt.TryGetValue(id, out var set)) set.Add(BaseName(q.OwnTags?.GetValueOrDefault("name") ?? q.Tags.GetValueOrDefault("name") ?? ""));
        foreach (var p in inner)
        {
            for (int i = 0; i < p.Refs.Length; i++)
                if (!nodeMap.ContainsKey(p.Refs[i]) && middles.Between(p.E[i], p.N[i]) is { } on) nodeMap[p.Refs[i]] = (on.E, on.N);
            switch (TurnLinkLane(p, sides, merged, namesAt, ref stats.InnerCarried))
            {
                case TurnLink.HadLeft: stats.InnerTurns++; stats.InnerHadLeft++; break;
                case TurnLink.Gained: stats.InnerTurns++; stats.InnerLanes++; break;
                case TurnLink.Skipped: stats.InnerTurns++; stats.InnerSkipped++; break;
            }
            removed.Add(p);
            stats.Inner++;
        }
        if (inner.Count > 0) { var gone = inner.ToHashSet(ReferenceEqualityComparer.Instance); region.Roads.RemoveAll(gone.Contains); }
    }

    /// <summary>
    /// One crosswalk across a merged road (#2629): OSM maps a crossing of a dual carriageway as a node on each carriageway (and on a
    /// turn link between them), and the merge put each on the middle where it was, metres apart where the crossing runs at a slant
    /// (London's Wellington Rd: three nodes over 10 m), so each junction reaching one drew a crosswalk of its own. Crossing nodes the
    /// merge moved onto one merged way's middle from opposite sides of its median (or from between), of one <c>crossing</c> kind and
    /// within the road's gap of one another, are one crossing: all go to their middle. Two crossings never both lie on one side, so a
    /// junction's crosswalks on either side of it stay two.
    /// </summary>
    private static void OneCrossingAcross(Region region, Middles middles, Dictionary<long, (double E, double N)> from, DualStats stats)
    {
        if (middles.Empty) return;
        var at = new List<(int Index, double E, double N, Part Way, double Gap, int Side, string Kind)>();
        for (int i = 0; i < region.Points.Count; i++)
        {
            var q = region.Points[i];
            if (!OsmNodes.IsCrossing(q.Tags) || !from.TryGetValue(q.Id, out var was) || middles.Between(q.E, q.N) is not { } on) continue;
            double offset = on.Te * (was.N - on.N) - on.Tn * (was.E - on.E);   // left of the middle's direction, positive
            at.Add((i, q.E, q.N, on.Way, on.Span.GapM, Math.Abs(offset) <= SideM ? 0 : Math.Sign(offset), q.Tags.GetValueOrDefault("crossing", "")));
        }
        var root = Enumerable.Range(0, at.Count).ToArray();
        int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }
        for (int a = 0; a < at.Count; a++)
            for (int b = a + 1; b < at.Count; b++)
            {
                var (x, y) = (at[a], at[b]);
                if (x.Way != y.Way || x.Kind != y.Kind || x.Side * y.Side > 0
                    || Math.Sqrt(Sq(x.E - y.E) + Sq(x.N - y.N)) > Math.Min(x.Gap, y.Gap)) continue;
                root[Find(a)] = Find(b);
            }
        foreach (var group in Enumerable.Range(0, at.Count).GroupBy(Find).Where(g => g.Count() > 1))
        {
            double e = group.Average(k => at[k].E), n = group.Average(k => at[k].N);
            foreach (int k in group) region.Points[at[k].Index] = region.Points[at[k].Index] with { E = e, N = n };
            stats.OneCrossing++;
        }
    }

    /// <summary>Metres <paramref name="s"/> along an old drawing (<paramref name="oe"/>, <paramref name="on"/>), as metres along <paramref name="p"/>'s new one.</summary>
    private static double Remap(double[] oe, double[] on, double s, Part p)
    {
        double along = 0;
        for (int i = 0; i + 1 < oe.Length; i++)
        {
            double len = Math.Sqrt(Sq(oe[i + 1] - oe[i]) + Sq(on[i + 1] - on[i]));
            if (along + len >= s || i + 2 == oe.Length)
            {
                double t = len > 1e-9 ? Math.Clamp((s - along) / len, 0, 1) : 0;
                return Project(p.E, p.N, oe[i] + t * (oe[i + 1] - oe[i]), on[i] + t * (on[i + 1] - on[i])).S;
            }
            along += len;
        }
        return 0;
    }

    /// <summary>Where a way of <paramref name="a"/> crosses a way of <paramref name="b"/> nearest (e, n), within <see cref="CrossingClusterM"/>.</summary>
    private static (double E, double N)? Crossing(List<Part> a, List<Part> b, double e, double n)
    {
        (double E, double N)? best = null;
        double bestD = Sq(CrossingClusterM);
        foreach (var p in a)
            for (int i = 0; i + 1 < p.E.Length; i++)
                foreach (var q in b)
                    for (int j = 0; j + 1 < q.E.Length; j++)
                    {
                        double rx = p.E[i + 1] - p.E[i], ry = p.N[i + 1] - p.N[i], sx = q.E[j + 1] - q.E[j], sy = q.N[j + 1] - q.N[j];
                        double den = rx * sy - ry * sx;
                        if (Math.Abs(den) < 1e-9) continue;
                        double qx = q.E[j] - p.E[i], qy = q.N[j] - p.N[i];
                        double t = (qx * sy - qy * sx) / den, u = (qx * ry - qy * rx) / den;
                        if (t < 0 || t > 1 || u < 0 || u > 1) continue;
                        double x = p.E[i] + t * rx, y = p.N[i] + t * ry, d = Sq(x - e) + Sq(y - n);
                        if (d < bestD) (bestD, best) = (d, (x, y));
                    }
        return best;
    }
}
