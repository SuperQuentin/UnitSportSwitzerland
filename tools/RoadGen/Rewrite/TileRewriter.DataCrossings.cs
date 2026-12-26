namespace UnitSport.Tools.RoadGen.Rewrite;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Import;
using UnitSport.Tools.RoadGen.Junctions;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Pedestrian crossings from OSM (#700 phase 3, part of #292): a marked <c>highway=crossing</c> node on a junction
/// arm's TLM line within 30 m of the junction gets a yellow zebra across that arm (SSV 6.17; the bars of
/// <see cref="EmitCrossing"/>), at the kerb ends when the node is near the mouth (diagonal beside a tight corner),
/// else square where the node is. At traffic lights the #682 crosswalk is drawn where OSM has one even without a
/// sidewalk, and where OSM maps any crossing round the lights only there (#711). Kerb ramps, islands and traffic
/// yielding to pedestrians stay with #292.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>
    /// A crossing node this close to a junction's mouth (along the arm's line) belongs to that arm. From the mouth, not the node (#2567):
    /// where two merged dual carriageways cross, the node is the middle of their median (#2492), well inside the junction.
    /// </summary>
    private const double CrossingReach = 30.0;
    /// <summary>A crossing whose node lies within this of the mouth is drawn at the kerb ends; further out, where the node is.</summary>
    private const double CrossingAtKerb = 6.0;

    /// <summary>OSM's pedestrian crossings by TLM line (#700).</summary>
    internal sealed class CrossingNodes
    {
        private readonly Dictionary<(string Uuid, int Part), List<OsmNodesReader.Entry>> _byLine = new();

        /// <summary>A junction's end of a link, as a crossing's owner sees it (#2567): where its mouth is, whether it has lights.</summary>
        private readonly record struct LinkEndAt(double Mouth, bool Lights, bool Through = false);

        /// <summary>Each block network's link ends (<see cref="Ends"/>): one region's crossings serve every block, built side by side.</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadNetwork, Dictionary<(int Link, LinkEnd End), LinkEndAt>> _ends = new();

        /// <summary>
        /// The junctions of a block's network (#2567), for <see cref="OnArm"/> to weigh a crossing between two of them: each link end's
        /// mouth (its arm's trim; none where the trim hit the builder's ceiling, two roads at a shallow angle left merged, no kerb
        /// line there) and whether that junction has lights.
        /// </summary>
        public void Ends(RoadNetwork net, IEnumerable<(Junction Junction, bool Lights)> junctions)
        {
            var map = new Dictionary<(int Link, LinkEnd End), LinkEndAt>();
            var lit = new List<Junction>();
            foreach (var (j, lights) in junctions)
            {
                // a junction where only paths and tracks join one road (two car arms): for the cars, that road runs on through it
                bool through = j.Arms.Count(x => InfoOf(net.Links[x.LinkId]) is { } i && PriorityPlanner.IsCarRoad(i.Class)) == 2;
                foreach (var a in j.Arms)
                    map[(a.LinkId, PriorityPlanner.EndAt(net, j, a))] = new LinkEndAt(Mouth(a), lights, through);
                if (lights) lit.Add(j);
            }
            _ends.AddOrUpdate(net, map);
            _lit.AddOrUpdate(net, lit);
            _litPast.Remove(net);
        }

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadNetwork, List<Junction>> _lit = new();

        /// <summary>
        /// The signalled crossings a lit arm takes past the junction at its street's far end, where only paths and tracks join the road
        /// (#2910): each with the junction node and arm that draw it. That junction's own arm on past it reads the crossing too, and
        /// without the lights behind it would draw it a second time.
        /// </summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadNetwork, Dictionary<long, (int Node, int Arm)>> _litPast = new();

        private Dictionary<long, (int Node, int Arm)> LitPast(RoadNetwork net)
        {
            if (_litPast.TryGetValue(net, out var claims)) return claims;
            claims = new Dictionary<long, (int Node, int Arm)>();
            if (_lit.TryGetValue(net, out var lit))
                foreach (var j in lit)
                    for (int i = 0; i < j.Arms.Count; i++)
                        if (Claim(j, i, net, false, null) is { Past: true, Entry: { } e })
                            claims.TryAdd(e.OsmId, (j.NodeId, i));
            _litPast.AddOrUpdate(net, claims);
            return claims;
        }

        /// <summary>Past the street's far junction node by more than this (m), a crossing lies on one of that junction's other links.</summary>
        private const double PastFarNode = 0.5;

        /// <summary>Where a crossing lies on the cut between two links of one line, within this (m), it is the cut's (#2725).</summary>
        private const double CutTolerance = 0.01;
        private int _sharedLines, _holes;

        /// <summary>The lines read under several links (<see cref="SpanOf"/>), and the stretches of them under none (#2725), for the log.</summary>
        public string SpansReport() => $"  OSM crossings along their lines (#2725): {_sharedLines:N0} lines shared out among several links, {_holes:N0} stretches of them under no link (holes or ends over {LineSpans.GapM:F0} m)"
            + string.Concat(_longestHoles.Select(h => $"; {h.Length:F0} m on {h.Uuid} from {h.From:F0} to {h.To:F0} m, mid at {h.Mid.X:F1},{h.Mid.Y:F1}"));

        private readonly List<(double Length, string Uuid, double From, double To, Vec2 Mid)> _longestHoles = new();

        /// <summary>The point <paramref name="along"/> m along a polyline (for the log).</summary>
        private static Vec2 PointAlong(Vec2[] plan, double along)
        {
            for (int i = 1; i < plan.Length; i++)
            {
                double len = Math.Sqrt((plan[i] - plan[i - 1]).LengthSquared);
                if (along <= len && len > 1e-9) return plan[i - 1] + (plan[i] - plan[i - 1]) * (along / len);
                along -= len;
            }
            return plan[^1];
        }

        /// <summary>Each block network's links' stretches of their source lines (<see cref="SpanOf"/>).</summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<RoadNetwork, Dictionary<int, (double Lo, double Hi, bool Forward)>> _spans = new();

        /// <summary>
        /// Link <paramref name="linkId"/>'s stretch of its source line (#2725), as distances along it, and whether the link runs the
        /// line's way. The line's links share it end to end: the first from the line's start, the last to its end, each cut between
        /// two in the middle of the gap their ends leave (a junction's nodes lie a few metres apart), where it is at most
        /// <see cref="LineSpans.GapM"/>; across a longer hole, or a line's end further off, the link's own end. A line under one link is
        /// its whole.
        /// </summary>
        private (double Lo, double Hi, bool Forward) SpanOf(RoadNetwork net, int linkId, Source source, double lineEnd)
        {
            var spans = _spans.GetValue(net, n =>
            {
                var map = new Dictionary<int, (double, double, bool)>();
                foreach (var group in Enumerable.Range(0, n.Links.Count).Where(i => n.Links[i].Tag is Source).GroupBy(i => (Source)n.Links[i].Tag!))
                {
                    var src = group.Key;
                    double end = src.AlongOf(src.Plan[^1]);
                    var spans = LineSpans.Of(end, group.Select(i => (i, src.AlongOf(n.Links[i].Centreline[0]), src.AlongOf(n.Links[i].Centreline[^1])))).ToList();
                    foreach (var (id, span) in spans) map[id] = span;
                    if (spans.Count < 2) continue;
                    Interlocked.Increment(ref _sharedLines);
                    var ordered = spans.Select(x => x.Span).OrderBy(x => x.Lo).ToList();
                    var holes = new List<(double From, double To)>();
                    if (ordered[0].Lo > 0) holes.Add((0, ordered[0].Lo));
                    for (int k = 1; k < ordered.Count; k++) if (ordered[k].Lo > ordered[k - 1].Hi) holes.Add((ordered[k - 1].Hi, ordered[k].Lo));
                    if (ordered[^1].Hi < end) holes.Add((ordered[^1].Hi, end));
                    if (holes.Count == 0) continue;
                    Interlocked.Add(ref _holes, holes.Count);
                    lock (_longestHoles)
                        foreach (var (from, to) in holes)
                        {
                            _longestHoles.Add((to - from, src.Key?.Uuid ?? "?", from, to, PointAlong(src.Plan, (from + to) * 0.5)));
                            _longestHoles.Sort((x, y) => y.Length.CompareTo(x.Length));
                            if (_longestHoles.Count > 3) _longestHoles.RemoveAt(3);
                        }
                }
                return map;
            });
            return spans.TryGetValue(linkId, out var span) ? span : (0, lineEnd, true);
        }

        private static double Mouth(JunctionArm a) => a.TrimWasClamped ? 0 : a.Trim;
        public int Count { get; private set; }
        /// <summary>The pedestrian crossovers (#2231, <c>crossing_ref=pxo*</c>): their rows and types, wherever they lie on a line.</summary>
        public readonly List<(OsmNodesReader.Entry Row, byte Variant)> Pxos = new();

        public static CrossingNodes? From(OsmNodesReader? nodes)
        {
            if (nodes is null) return null;
            var r = new CrossingNodes();
            foreach (var e in nodes.All)
            {
                if (e.Kind == OsmNodesReader.NodeKind.Crossing && PxoVariant.FromOsm(e.Tags.GetValueOrDefault("crossing_ref")) is { } pxo)
                {
                    r.Pxos.Add((e, pxo));
                    continue;   // its ladder, teeth and signs are the crossover's (#2223, PxoMarkings), not a zebra's
                }
                // marked ones are drawn; an unmarked one (no paint, no signals) is kept as data only: at the lights it tells the
                // arm was mapped and has no crosswalk (#711). crossing=no is on no highway=crossing node, so never read
                if (e.Kind != OsmNodesReader.NodeKind.Crossing || !(Marked(e) || e.Value == "unmarked")) continue;
                if (!r._byLine.TryGetValue((e.Uuid, e.Part), out var list)) r._byLine[(e.Uuid, e.Part)] = list = new();
                list.Add(e);
                if (Marked(e)) r.Count++;
            }
            return r;
        }

        private static bool Marked(OsmNodesReader.Entry e) => e.Value is "zebra" or "marked" or "uncontrolled" or "traffic_signals";

        /// <summary>
        /// The nearest marked crossing on arm <paramref name="arm"/> of a junction: its distance from the mouth along the arm
        /// (negative inside it), null where none lies within <see cref="CrossingReach"/> of the mouth on that arm.
        /// <paramref name="unmarked"/>: an unmarked one counts too (whether OSM maps any crossing there, #711).
        /// </summary>
        public double? OnArm(Junction j, int arm, RoadNetwork net, bool unmarked = false)
        {
            var claims = _ends.TryGetValue(net, out _) ? LitPast(net) : null;
            if (Claim(j, arm, net, unmarked, claims) is not { } c) return null;
            return c.D - j.Arms[arm].Trim;
        }

        /// <summary>
        /// <see cref="OnArm"/>'s reading, measured from the junction node: the crossing, and whether it lies past the street's far
        /// junction node. <paramref name="claims"/>: crossings that a lit arm elsewhere draws (<see cref="LitPast"/>), skipped here.
        /// </summary>
        private (double D, OsmNodesReader.Entry? Entry, bool Past)? Claim(Junction j, int arm, RoadNetwork net, bool unmarked,
            Dictionary<long, (int Node, int Arm)>? claims)
        {
            var a = j.Arms[arm];
            var link = net.Links[a.LinkId];
            if (link.Tag is not Source { Plan.Length: >= 2 }) return null;
            var nearEnd = PriorityPlanner.EndAt(net, j, a);
            // where each end's junction stops the road, read the same from both ends so that their tests mirror each other; a
            // network nobody described (Ends) falls back on the link's trims, no lights known
            var ends = _ends.TryGetValue(net, out var map) ? map : null;
            var near = ends?.GetValueOrDefault((a.LinkId, nearEnd)) ?? new LinkEndAt(Mouth(a), false);
            // the arm's street (#2876): its link, then on through the plain nodes where only two links meet (an OSM way split where
            // nothing joins: a way's end, a tag changing) to the next junction. London's signals spread over several nodes left an
            // arm a link of a few metres, and its crossing lay on the next one, which no junction read
            var street = Street(net, a.LinkId, nearEnd, near.Mouth + CrossingReach);
            double total = street[^1].Offset + LinkLength(net.Links[street[^1].LinkId]);
            var (lastId, lastNear, _) = street[^1];
            var lastFar = lastNear == LinkEnd.End ? LinkEnd.Start : LinkEnd.End;
            int farNode = lastFar == LinkEnd.End ? net.Links[lastId].EndNode : net.Links[lastId].StartNode;
            // the street's far end: the next junction's mouth on it; none within reach (the street runs on through plain nodes, or
            // stops) leaves the crossings on it to this arm
            bool open = farNode >= 0 && farNode < net.Nodes.Count && net.Nodes[farNode].Degree == 2;
            var lastLink = net.Links[lastId];
            var far = open ? new LinkEndAt(double.NegativeInfinity, false)
                : ends is null ? new LinkEndAt(lastFar == LinkEnd.Start ? lastLink.TrimStart : lastLink.TrimEnd, false) : ends.GetValueOrDefault((lastId, lastFar));
            var found = new List<(OsmNodesReader.Entry E, double D)>();
            foreach (var (id, end, offset) in street) Read(net, j, a, id, end, offset, id == a.LinkId, found);
            // the crossing a lit end draws: its first marked one; one further out stays with the plain rule, or nobody would draw it
            // (#2567: Geneva, a signalled crossing beside an unlit square went to the lights, whose arm had its own at the mouth)
            // past the far junction's node a crossing lies on one of that junction's other links, and is theirs (#2910), save for a
            // signalled one that lights take across a junction where only paths and tracks join (London: Frontenac Road's lights, the
            // crossing just past the cycle tracks' junction 15 m out, which drew it too)
            bool Past(double d) => !open && d > total + PastFarNode;
            bool litAcross = near.Lights && !far.Lights && far.Through;
            double litFirst = double.MaxValue;
            if (near.Lights != far.Lights)
                foreach (var (e, d) in found)
                    if (Marked(e) && (!Past(d) || litAcross) && (near.Lights ? d : total - d) is var o && o >= -1) litFirst = Math.Min(litFirst, o);
            bool inside = near.Lights != far.Lights && total < InternalLinkM;
            double? best = null;
            OsmNodesReader.Entry? bestEntry = null;
            foreach (var (e, d) in found)
            {
                if (Past(d) && !(litAcross && e.Value == "traffic_signals")) continue;
                if (claims is not null && claims.TryGetValue(e.OsmId, out var by) && by != (j.NodeId, arm)) continue;
                // from either mouth (#2567); a node belongs to the nearer one: on a short street, to one junction, never both
                double here = d - near.Mouth, there = total - d - far.Mouth;
                bool mine = here <= there;
                // a crossing belongs to the lights where one end has them, reaches it and draws it first (#2567), if it is signalled
                // (London's lit arms lost theirs to an unlit neighbour a metre nearer) or on a street inside the lights, where only the
                // lights draw (#348; Geneva, a zebra at the far end of a 17 m street went to the unlit end, which may not draw it)
                if (near.Lights != far.Lights && (near.Lights ? here : there) <= CrossingReach && (near.Lights ? d : total - d) <= litFirst + 0.01
                    && (e.Value == "traffic_signals" || inside && Marked(e))) mine = near.Lights;
                if (here > CrossingReach || !mine || !unmarked && !Marked(e)) continue;
                if (best is null || d < best) (best, bestEntry) = (d, e);
            }
            // a merged junction (#818 phase 5c): a crossing on a street between two of its members lies under its core, and goes to
            // its arm that leaves the core on that crossing's line nearest to it, where the arm has none of its own (#2876, London: Thompson Road's crossing at the lit
            // member went with the street between it and the unlit one, and the merged junction's arm on past it lost its walk)
            if (best is not null) return (best.Value, bestEntry, Past(best.Value));
            if (Inner(j, a, net, unmarked) is { } inner) return (inner, null, false);
            return null;
        }

        /// <summary>
        /// A street out from a junction along its link <paramref name="linkId"/> (#2876): each link with the end nearer the junction and
        /// how far along the street that end lies, on through every plain node (two links) until a junction, a link nobody imported
        /// or <paramref name="reach"/> m.
        /// </summary>
        private static List<(int LinkId, LinkEnd Near, double Offset)> Street(RoadNetwork net, int linkId, LinkEnd nearEnd, double reach)
        {
            var street = new List<(int, LinkEnd, double)> { (linkId, nearEnd, 0) };
            var seen = new HashSet<int> { linkId };
            double offset = 0;
            int id = linkId;
            var end = nearEnd;
            while (true)
            {
                var link = net.Links[id];
                offset += LinkLength(link);
                if (offset > reach) break;
                int node = end == LinkEnd.Start ? link.EndNode : link.StartNode;
                if (node < 0 || node >= net.Nodes.Count || net.Nodes[node].Degree != 2) break;
                var next = net.Nodes[node].Approaches.FirstOrDefault(x => x.LinkId != id);
                if (!seen.Add(next.LinkId) || net.Links[next.LinkId].Tag is not Source { Plan.Length: >= 2 }) break;
                id = next.LinkId;
                end = next.End;
                street.Add((id, end, offset));
            }
            return street;
        }

        /// <summary>
        /// The crossings on link <paramref name="id"/>'s own stretch of its line (#2725), with their distance out along the street from
        /// the junction node, its near end <paramref name="nearEnd"/> lying <paramref name="offset"/> m out. Measured along the line
        /// over the link's own stretch of it: an OSM way runs on through its junctions, one line under several links, and read from
        /// the line's ends every inner junction took the crossings by the way's ends. A line under one link (TLM's end at their
        /// junctions) is that link's whole, read as before. Either way round: a link may be drawn against its line.
        /// </summary>
        private void Read(RoadNetwork net, Junction j, JunctionArm a, int id, LinkEnd nearEnd, double offset, bool first, List<(OsmNodesReader.Entry, double)> found)
        {
            if (net.Links[id].Tag is not Source { Key: { } key } source || source.Plan.Length < 2
                || !_byLine.TryGetValue((key.Uuid, key.Part), out var list)) return;
            bool atEnd = nearEnd == LinkEnd.End;
            double lineEnd = source.AlongOf(source.Plan[^1]);
            var (lo, hi, forward) = SpanOf(net, id, source, lineEnd);
            double nearS = atEnd == forward ? hi : lo, farS = atEnd == forward ? lo : hi, sign = farS >= nearS ? 1 : -1;
            double m = key.FromM + nearS;
            // where the line goes on behind the link's near end, what lies behind it is the other link's: a crossing on the cut itself
            // (within a centimetre) goes to the link running on from it along the line: one arm, never both, never neither
            bool behindIsLine = nearS > 0 && nearS < lineEnd;
            // a link further out reads its own stretch only: what lies past it is the next link's
            double length = hi - lo;
            foreach (var e in list)
            {
                double d = (e.Along - m) * sign;
                if (!behindIsLine ? d < -1 : sign > 0 ? d < -CutTolerance : d <= CutTolerance) continue;
                if (!first && d > length + CutTolerance) continue;
                found.Add((e, d + offset));
            }
        }

        /// <summary>
        /// For a merged junction (<see cref="Junction.Members"/>, not a ring), the nearest marked crossing (or any, with
        /// <paramref name="unmarked"/>) on a street between two members on arm <paramref name="a"/>'s line, where that arm is the
        /// junction's arm on the line nearest it: its distance out from the arm's node along the arm (negative: inside the core).
        /// </summary>
        private double? Inner(Junction j, JunctionArm a, RoadNetwork net, bool unmarked)
        {
            if (j.Members is null || j.Ring is not null || net.Links[a.LinkId].Tag is not Source { Key: { } key } source
                || source.Plan.Length < 2 || !_byLine.TryGetValue((key.Uuid, key.Part), out var list)) return null;
            double lineEnd = source.AlongOf(source.Plan[^1]);
            // the stretches of the line under streets between two members
            var inner = new List<(double Lo, double Hi)>();
            foreach (int node in j.Members)
            {
                if (node < 0 || node >= net.Nodes.Count) continue;
                foreach (var x in net.Nodes[node].Approaches)
                {
                    var l = net.Links[x.LinkId];
                    if (!j.Holds(l.StartNode) || !j.Holds(l.EndNode) || l.Tag is not Source { Key: { } k } s || k != key) continue;
                    var (lo, hi, _) = SpanOf(net, x.LinkId, s, lineEnd);
                    inner.Add((lo, hi));
                }
            }
            if (inner.Count == 0) return null;
            // where each of the junction's arms on this line leaves it: its link's end at the junction, as a distance along the line
            double NodeAt(JunctionArm b)
            {
                var (lo, hi, forward) = SpanOf(net, b.LinkId, source, lineEnd);
                return (PriorityPlanner.EndAt(net, j, b) == LinkEnd.End) == forward ? hi : lo;
            }
            // a crossing is another arm's when that arm's mouth is nearer than this share of the distance to this arm's mouth
            const double FarSideRatio = 0.6;
            // where an arm's ribbon ends at the core: the middle of its trimmed end
            static Vec2 MouthOf(JunctionArm b) => (b.Left + b.Right) * 0.5;
            static double Dist(Vec2 p, Vec2 q) => Math.Sqrt((p - q).LengthSquared);
            var arms = j.Arms.Where(b => net.Links[b.LinkId].Tag is Source { Key: { } k } && k == key).Select(b => (Arm: b, At: NodeAt(b))).ToList();
            double mine = NodeAt(a);
            var (alo, _, _) = SpanOf(net, a.LinkId, source, lineEnd);
            // out along the arm is toward the far end of its own stretch
            double sign = (mine == alo) ? 1 : -1;
            double? best = null;
            foreach (var e in list)
            {
                if (!unmarked && !Marked(e)) continue;
                double x = e.Along - key.FromM;
                if (!inner.Any(s => x >= s.Lo - CutTolerance && x <= s.Hi + CutTolerance)) continue;
                double gap = Math.Abs(x - mine);
                if (arms.Any(b => b.Arm != a && Math.Abs(x - b.At) < gap)) continue;
                // and not far nearer another arm's mouth of the junction, on whichever line: a crossing at the far side of a large core,
                // where the junction's arm on its line leaves at the other side, is the arm's there (London, Western Road at Wharncliffe
                // Road: the signalled crossing by the south arms went to the north-east arm, drawn mid-core; its mouth 29.4 m off, a
                // south arm's 14.3 m). A crossing at the edge of a merged core stays its line's arm's even with a mouth a little nearer
                // (Grand Avenue's south-west arm: 17.7 m, another's 12.2 m)
                var at = PointAlong(source.Plan, x);
                double own = Dist(at, MouthOf(a));
                if (j.Arms.Any(b => b != a && Dist(at, MouthOf(b)) < own * FarSideRatio)) continue;
                double d = (x - mine) * sign;
                if (best is null || d > best) best = d;
            }
            return best;
        }
    }

    /// <summary>
    /// Where the junctions the old layout draws (<see cref="EmitDataCrossings"/>, <see cref="EmitSignals"/>) would lay their
    /// crosswalks, for every junction in <paramref name="priority"/>, whichever block writes it (#2514: the kerb's clear sites): an arm
    /// with an OSM crossing at the node (at the kerb ends near the mouth), every car arm of a junction with lights behind its stop
    /// line. The middle and the reach of the bars (the carriageway, a metre more each side for a widening or a path).
    /// </summary>
    private static IEnumerable<(Vec2 At, double Reach)> JunctionCrossingSites(PriorityResult priority, RoadNetwork net, CrossingNodes? crossings)
    {
        foreach (var (junction, plan) in priority.Plans)
        {
            bool lights = JunctionRules.Of(plan.Kind).Has(JunctionRule.StopLine);
            if (!lights && crossings is null) continue;
            for (int i = 0; i < junction.Arms.Count; i++)
            {
                var arm = junction.Arms[i];
                var link = net.Links[arm.LinkId];
                if (link.Tag is not Source || InfoOf(link) is not { } info || !PriorityPlanner.IsCarRoad(info.Class)) continue;
                double s;
                if (lights) s = MouthSkew(junction, arm) + SignalStopSetback - ZebraClear - ZebraDepth * 0.5;
                else if (crossings!.OnArm(junction, i, net) is { } at)
                    s = (at <= CrossingAtKerb ? 0.5 + ZebraDepth + ZebraClear : at + ZebraDepth * 0.5 + ZebraClear) - ZebraClear - ZebraDepth * 0.5;
                else continue;
                var mid = (arm.Left + arm.Right) * 0.5;
                double width = 2 * arm.HalfWidth + 2;
                yield return (mid + Vec2.FromHeading(arm.OutwardHeading) * s, 0.5 * Math.Sqrt(ZebraDepth * ZebraDepth + width * width));
            }
        }
    }

    /// <summary>
    /// Zebras from OSM at junctions without lights (#700): every car-road arm with a marked crossing node near the
    /// junction. Returns how many it drew.
    /// </summary>
    private static int EmitDataCrossings(PriorityResult priority, RoadGenResult result, Dictionary<(int Node, int Arm), ArmLanes> pockets,
        CrossingNodes? crossings, HashSet<TileId> block, HashSet<TileId> wanted, Dictionary<TileId, List<RoadPaint>> paint,
        Dictionary<TileId, List<RoadAreaProp>> areas, SignalStats stats, Func<int, LinkEnd, bool, RoadSide> streetSideAt)
    {
        if (crossings is null) return 0;
        var net = result.Network;
        int drawn = 0;
        foreach (var (junction, plan) in priority.Plans)
        {
            if (JunctionRules.Of(plan.Kind).Has(JunctionRule.StopLine)) continue;   // the lights draw theirs with the stop line (#682)
            var home = Plane.TileAt(junction.Centre.X, junction.Centre.Y);
            if (!block.Contains(home) || !wanted.Contains(home)) continue;
            for (int i = 0; i < junction.Arms.Count; i++)
            {
                var arm = junction.Arms[i];
                var link = net.Links[arm.LinkId];
                if (link.Tag is not Source source || InfoOf(link) is not { } info || !PriorityPlanner.IsCarRoad(info.Class)) continue;
                if (crossings.OnArm(junction, i, net) is not { } at || !source.Line.Write) continue;
                var u = Vec2.FromHeading(arm.OutwardHeading);
                var right = u.Perp;   // the approaching driver's right
                var mid = (arm.Left + arm.Right) * 0.5;
                var lanes = pockets.GetValueOrDefault((junction.NodeId, i));
                double half = arm.HalfWidth;
                double lo = -(half + (lanes?.ExitWidening ?? 0)), hi = lanes?.Approach is { } layout ? half + layout.EdgeOut : half;
                var end = PriorityPlanner.EndAt(net, junction, arm);
                bool drawnRight = end == LinkEnd.End;
                var streetRight = streetSideAt(arm.LinkId, end, drawnRight);
                var streetLeft = streetSideAt(arm.LinkId, end, !drawnRight);
                // near the mouth: at the kerb ends, 0.5 m out (diagonal where a tight corner pulled one in); further out: where the node is
                bool atKerb = at <= CrossingAtKerb;
                double far = atKerb ? 0.5 + ZebraDepth + ZebraClear : at + ZebraDepth * 0.5 + ZebraClear;
                // over an exit hatch wide enough for a refuge: the zebra moves out along the arm until both islands stand on it,
                // none in the junction, where cars turn into the arm (#700, the user's review of Sion)
                var exitWayHere = lanes is { ExitWay: { } ew, ExitFar: false } ? ew : null;
                double? shift = exitWayHere?.RefugeShift(far - ZebraClear - ZebraDepth, far - ZebraClear);
                if (shift is > 0) { far += shift.Value; atKerb = false; }
                // no bars over the refuge (the user's rule); the exit lies on the approaching driver's left (negative across)
                var span = shift is null ? null : exitWayHere!.RefugeSpan(far - ZebraClear - ZebraDepth, far - ZebraClear);
                // (#711) the carriageway's edges where the zebra stands, measured: the widening the arm records is the one at its
                // mouth, which a shrunk exit or a taper does not keep out here (Sion: the bars ran 1.5 m on over the path)
                var station = mid + u * (far - ZebraClear - ZebraDepth * 0.5);
                if (!atKerb && CarriagewayAcross(source, station, right, areas.GetValueOrDefault(source.Tile)) is { } edges)
                {
                    if (CornerPlanner.Debug is { } dbg && junction.Centre.DistanceTo(new Vec2(dbg.E, dbg.N)) < 15)
                        Console.WriteLine($"[zebra] arm {i}: across {lo:F2}..{hi:F2} from the mouth, {edges.Lo:F2}..{edges.Hi:F2} measured; hatch at mouth {exitWayHere?.HatchAtMouth:F2}, at 3/6/9 m {exitWayHere?.HatchAt(3):F2}/{exitWayHere?.HatchAt(6):F2}/{exitWayHere?.HatchAt(9):F2}");
                    (lo, hi) = edges;
                }
                int before = stats.Crossings;
                EmitCrossing(paint, source, mid, u, right, far, lo, hi, streetRight, streetLeft, areas, stats,
                    insetLeft: atKerb ? junction.KerbInset.GetValueOrDefault((i, false)) : 0,
                    insetRight: atKerb ? junction.KerbInset.GetValueOrDefault((i, true)) : 0,
                    gap: span is { } sp ? (-sp.Far, -sp.Near) : null, linkId: arm.LinkId);
                if (stats.Crossings > before)
                {
                    drawn++;
                    // over an exit hatch: its stripes stop at the crosswalk, and where it is wide enough a refuge carries the
                    // walkers across in two goes (#700, the user's review: the zebra ran over the stripes)
                    if (exitWayHere is { } exitWay)
                    {
                        double zebraTo = far - ZebraClear, zebraFrom = zebraTo - ZebraDepth;
                        bool refuge = shift is not null && exitWay.Refuge(Get(areas, exitWay.Tile), zebraFrom, zebraTo);
                        if (refuge) { stats.Refuges++; exitWay.HasIsland = true; }   // (#711: the through guide passes it)
                        // the hatch starts behind the crosswalk: none of it, stripes or lines, between the mouth and the crosswalk
                        // (the user's rules), and it does not close there
                        exitWay.ClearHatch(Get(paint, exitWay.Tile), double.NegativeInfinity, zebraTo + (refuge ? 2.3 : 0.3));
                        exitWay.OpenAtCrosswalk(Get(paint, exitWay.Tile), double.NegativeInfinity, zebraTo + 0.1, refuge);
                    }
                }
            }
        }
        return drawn;
    }

    /// <summary>
    /// The carriageway across an arm at <paramref name="at"/> (LV95), as offsets along <paramref name="right"/> (negative to the
    /// left), 5 cm steps out from the line: on the road's own ribbon (the line's half width) or on a turn lane's widening in
    /// the line's tile (<paramref name="pavement"/>, tile-local). Null where the line is not there.
    /// </summary>
    private static (double Lo, double Hi)? CarriagewayAcross(Source source, Vec2 at, Vec2 right, List<RoadAreaProp>? pavement)
    {
        double half = source.Segment.Width * 0.5;
        var tile = source.Tile;
        var strips = (pavement ?? []).Where(a => a.Type == AreaPropType.Pavement && a.Vertices.Length >= 9).ToList();
        double DistanceToLine(Vec2 p)
        {
            double best = double.MaxValue;
            for (int k = 1; k < source.Plan.Length; k++) best = Math.Min(best, DistanceToSegment(p, source.Plan[k - 1], source.Plan[k]));
            return best;
        }
        bool OnStrip(Vec2 p)
        {
            double x = p.X - Plane.West(tile), z = Plane.North(tile) - p.Y;
            foreach (var a in strips)
            {
                var v = a.Vertices;
                for (int t = 0; t + 2 < a.Indices.Length; t += 3)
                {
                    int i0 = a.Indices[t] * 3, i1 = a.Indices[t + 1] * 3, i2 = a.Indices[t + 2] * 3;
                    double d1 = (x - v[i1]) * (v[i0 + 2] - v[i1 + 2]) - (v[i0] - v[i1]) * (z - v[i1 + 2]);
                    double d2 = (x - v[i2]) * (v[i1 + 2] - v[i2 + 2]) - (v[i1] - v[i2]) * (z - v[i2 + 2]);
                    double d3 = (x - v[i0]) * (v[i2 + 2] - v[i0 + 2]) - (v[i2] - v[i0]) * (z - v[i0 + 2]);
                    bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
                    if (!(neg && pos)) return true;
                }
            }
            return false;
        }
        bool OnRoad(Vec2 p) => DistanceToLine(p) < half - 0.01 || OnStrip(p);
        if (!OnRoad(at)) return null;
        double Edge(double sign)
        {
            double l = 0;
            while (l < half + 12 && OnRoad(at + right * (sign * (l + 0.05)))) l += 0.05;
            return l;
        }
        return (-Edge(-1), Edge(1));
    }
}
