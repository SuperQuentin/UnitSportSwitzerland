namespace UnitSport.Tools.RoadGen.TestRegion;

using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Design;

/// <summary>
/// The test region's traffic (#1134, the user): generators and destinations on every lit junction's arms, written beside the tiles
/// (<see cref="TrafficEndpointsFile"/>) so the world comes with them. Cars and riders on each arm, their rates and their shares to
/// the other arms from what each movement's lights and lanes can pass (<see cref="SignalCapacity"/>); walkers at each corner from
/// the crossings' greens; trams at the ends of the tram tracks. One endpoint per arm and direction: a stretch between two lights
/// has its endpoints at its middle (each junction's own, each taking the other's traffic), two lights closer than
/// <see cref="ClusterReach"/> are one junction for the traffic (no endpoint between them, the cars carry on through both).
/// Docs: docs/notes/world/traffic-generators.md.
/// </summary>
public static partial class SignalTestRegion
{
    /// <summary>An arm's endpoint stands at most this far out (m): cars from it reach the lights in ~20 s.</summary>
    public const double ArmReach = 250;
    /// <summary>Lights closer than this along a road are one junction for the traffic (J5a/J5b, the staggered J9).</summary>
    public const double ClusterReach = 150;
    /// <summary>
    /// Lights further apart that are still one junction for the traffic (#2381): the parclo's two terminals, the street between
    /// them over the motorway (the user: "the cars disappear when they reach the bridge", the stretch's endpoints at its middle).
    /// </summary>
    // (#2488: the Ontario zone's 400-series interchange, its parclo's and its diamond's terminals likewise)
    private static readonly (string A, string B)[] TrafficPairs =
        [("J25", "J26"), ("ON-J-parclo-south", "ON-J-parclo-north"), ("ON-J-diamond-south", "ON-J-diamond-north")];

    private static bool Paired(Lights a, Lights b) =>
        TrafficPairs.Any(p => a.Name.StartsWith(p.A, StringComparison.Ordinal) && b.Name.StartsWith(p.B, StringComparison.Ordinal)
            || a.Name.StartsWith(p.B, StringComparison.Ordinal) && b.Name.StartsWith(p.A, StringComparison.Ordinal));
    /// <summary>A corner's walkers start and end this far out along the arm (m), on its sidewalk.</summary>
    public const double CornerOut = 40;
    /// <summary>A tram endpoint stands this far in from its track's end (m): room behind it for the whole tram.</summary>
    public const double TramIn = 60;
    /// <summary>A tram every this many minutes each way along each tram line (#1134, a believable headway).</summary>
    public const float TramHeadwayMinutes = 6f;

    /// <summary>A lit junction as built: its centre (LV95), plan, approaches by arm, and name (the design's, else its place).</summary>
    /// <remarks><paramref name="StopsAt"/>: each approach's stop line middle (LV95), to tell which node of a junction of several
    /// (a divided road's carriageways, #1161) an arm leaves from.</remarks>
    public sealed record Lights(string Name, double E, double N, SignalPlan Plan, Dictionary<int, RoadApproach> Approaches,
        IReadOnlyDictionary<int, (double E, double N)>? StopsAt = null);

    /// <summary>A junction's nodes lie this close to its centre (m): a divided road's two carriageways crossing a road (#1161).</summary>
    public const double MemberReach = 15;

    /// <summary>Where an arm's road leads: its endpoint (if any), or the lights it joins (a cluster).</summary>
    private sealed record ArmEnd(Lights Lights, int Arm, (double E, double N) At, float HeadingIn, (Lights Lights, int Arm)? Joins, double Width)
    {
        /// <summary>One-way car roads leaving the arm's road between the lights and its endpoint (#2381: a parclo's loops and right
        /// turns, free, before the lights): those cars coming in take (In), those going out take (Out), each a destination's id.</summary>
        public List<int> FreeIn { get; } = [];
        public List<int> FreeOut { get; } = [];
    }

    /// <summary>
    /// The share of the cars passing a free turn (a one-way road leaving the arm's road at an unlit junction short of the lights:
    /// a parclo's loop or right turn onto the motorway, #2381) that take it. No lights there to size it by; a third, so the ramps
    /// carry cars (the user: "noone takes this loop ramp nor the right turn ramps").
    /// </summary>
    public const float FreeTurnShare = 0.3f;
    /// <summary>A free turn's destination stands at least this far along it (m), clear of the road it leaves.</summary>
    private const double FreeTurnOut = 80;
    /// <summary>An endpoint stands this far past the last interchange node its road went through (m, #2381: outside the interchange).</summary>
    private const double InterchangeClear = 150;

    /// <summary>Every lit junction in the chunk directory's road tiles.</summary>
    public static List<Lights> ReadLights(string chunkDir, IReadOnlyList<Junction> junctions)
    {
        var tiles = new List<RoadTile>();
        foreach (string path in Directory.EnumerateFiles(chunkDir, "roads_*.road").Order(StringComparer.Ordinal))
            using (var fs = File.OpenRead(path)) tiles.Add(RoadCodec.Decode(fs));
        return ReadLights(tiles, junctions);
    }

    /// <summary>
    /// Every lit junction in <paramref name="tiles"/>, in the order given (the files' order, by name: E then N, as
    /// <see cref="DesignBuild.RoadTiles"/> hands them too).
    /// </summary>
    public static List<Lights> ReadLights(IEnumerable<RoadTile> tiles, IReadOnlyList<Junction> junctions)
    {
        var list = new List<Lights>();
        foreach (var tile in tiles)
        {
            for (int k = 0; k < tile.Signals.Count; k++)
            {
                var s = tile.Signals[k];
                double e = tile.Id.MinE + s.X, n = tile.Id.MaxN - s.Z;
                var named = junctions.Where(j => Math.Abs(j.E - e) < 20 && Math.Abs(j.N - n) < 20).MinBy(j => Math.Abs(j.E - e) + Math.Abs(j.N - n));
                var approaches = new Dictionary<int, RoadApproach>();
                foreach (var a in tile.Approaches.Where(a => a.Signal == k)) approaches[a.SignalArm] = a;
                var stops = approaches.ToDictionary(x => x.Key, x => (E: tile.Id.MinE + (double)x.Value.X, N: tile.Id.MaxN - (double)x.Value.Z));
                list.Add(new Lights(named?.Name ?? string.Create(CultureInfo.InvariantCulture, $"L{e:F0},{n:F0}"), e, n, s.Plan, approaches, stops));
            }
        }
        return list;
    }

    // ---- the roads as drawn: a graph of the design's lines ------------------------------------------

    private static long NodeKey((double E, double N) p) => ((long)Math.Round(p.E * 2) << 32) ^ (uint)Math.Round(p.N * 2);

    /// <summary>The design's lines as a graph: each node's segments out (to the next point, which line).</summary>
    private sealed class LineGraph
    {
        public readonly Dictionary<long, (double E, double N)> At = new();
        public readonly Dictionary<long, List<long>> Next = new();

        public LineGraph(IEnumerable<(double E, double N)[]> lines)
        {
            foreach (var pts in lines)
                for (int i = 0; i + 1 < pts.Length; i++)
                {
                    long a = NodeKey(pts[i]), b = NodeKey(pts[i + 1]);
                    if (a == b) continue;
                    At[a] = pts[i];
                    At[b] = pts[i + 1];
                    Add(a, b);
                    Add(b, a);
                }
        }

        private void Add(long a, long b)
        {
            if (!Next.TryGetValue(a, out var l)) Next[a] = l = new List<long>();
            if (!l.Contains(b)) l.Add(b);
        }

        public long? Nearest((double E, double N) p, double within)
        {
            long? best = null;
            double bd = within;
            foreach (var (k, q) in At)
            {
                double d = Dist(p, q);
                if (d < bd) (bd, best) = (d, k);
            }
            return best;
        }

        public int Degree(long k) => Next.TryGetValue(k, out var l) ? l.Count : 0;

        /// <summary>
        /// From <paramref name="from"/> along the segment leaving at <paramref name="heading"/> (within 35°), on through nodes with two
        /// segments, until <paramref name="stop"/> says so at a node, a node of another degree, or <paramref name="reach"/> m: the
        /// polyline walked and the node it stopped at (null at the reach).
        /// </summary>
        public (List<(double E, double N)> Path, long? StopAt) Walk(long from, double heading, double reach, Func<long, bool> stop, bool through = false,
            List<(long Node, double Along, double Heading)>? passed = null, double clearPast = 0, double maxReach = double.MaxValue,
            Func<long, bool>? onRamp = null)
        {
            var path = new List<(double E, double N)> { At[from] };
            if (!Next.TryGetValue(from, out var outs)) return (path, from);
            long? next = null;
            double bestTurn = 35 * Math.PI / 180;
            foreach (long o in outs)
            {
                double h = Math.Atan2(At[o].N - At[from].N, At[o].E - At[from].E);
                double turn = Math.Abs(Math.IEEERemainder(h - heading, 2 * Math.PI));
                if (turn < bestTurn) (bestTurn, next) = (turn, o);
            }
            if (next is null) return (path, from);
            long prev = from, at = next.Value;
            double length = Dist(At[from], At[at]), lastPassed = double.NegativeInfinity;
            path.Add(At[at]);
            for (int guard = 0; guard < 10000; guard++)
            {
                if (stop(at) || Degree(at) < 2 || Degree(at) > 2 && !through) return (path, at);
                // (past a junction it went through: on until clearPast beyond the last, #2381: endpoints outside the interchange)
                // (and on along a ramp to the road it leads to or comes from: an exit's generator on the motorway, not on the exit)
                if (length >= Math.Max(reach, lastPassed + clearPast) && !(onRamp?.Invoke(at) ?? false) || length >= maxReach) return (path, null);
                long on = Next[at][0] == prev ? Next[at][1] : Next[at][0];
                if (Degree(at) > 2)
                {
                    // through an unlit junction (#2381): straight on, the branch within 20 degrees of the way in
                    double inH = Math.Atan2(At[at].N - At[prev].N, At[at].E - At[prev].E), best = 20 * Math.PI / 180;
                    long? straight = null;
                    foreach (long o in Next[at])
                    {
                        if (o == prev) continue;
                        double turn = Math.Abs(Math.IEEERemainder(Math.Atan2(At[o].N - At[at].N, At[o].E - At[at].E) - inH, 2 * Math.PI));
                        if (turn < best) (best, straight) = (turn, o);
                    }
                    if (straight is null) return (path, at);
                    on = straight.Value;
                    passed?.Add((at, length, inH));
                    lastPassed = length;
                }
                length += Dist(At[at], At[on]);
                (prev, at) = (at, on);
                path.Add(At[at]);
            }
            return (path, at);
        }
    }

    /// <summary>The point <paramref name="along"/> m along a polyline, and the heading there (radians).</summary>
    private static ((double E, double N) At, double Heading) Along(List<(double E, double N)> path, double along)
    {
        for (int i = 0; i + 1 < path.Count; i++)
        {
            double len = Dist(path[i], path[i + 1]);
            double h = Math.Atan2(path[i + 1].N - path[i].N, path[i + 1].E - path[i].E);
            if (along <= len || i + 2 == path.Count)
            {
                double t = len > 0 ? Math.Clamp(along / len, 0, 1) : 0;
                return ((path[i].E + (path[i + 1].E - path[i].E) * t, path[i].N + (path[i + 1].N - path[i].N) * t), h);
            }
            along -= len;
        }
        return (path[^1], 0);
    }

    /// <summary>An arm's name: where it points, and "in" or "out" where a divided road's other carriageway points the same way (#1161).</summary>
    private static string ArmName(SignalPlan plan, int arm)
    {
        string name = Compass(plan.Arms[arm].Heading);
        bool twin = Enumerable.Range(0, plan.Arms.Count).Any(k => k != arm && Compass(plan.Arms[k].Heading) == name);
        return twin ? name + (plan.Arms[arm].In ? " in" : " out") : name;
    }

    /// <summary>How far <paramref name="p"/> lies from a polyline (m).</summary>
    private static double DistToPath(List<(double E, double N)> path, (double E, double N) p)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < path.Count; i++)
        {
            var (a, b) = (path[i], path[i + 1]);
            double dx = b.E - a.E, dn = b.N - a.N, len2 = dx * dx + dn * dn;
            double t = len2 < 1e-9 ? 0 : Math.Clamp(((p.E - a.E) * dx + (p.N - a.N) * dn) / len2, 0, 1);
            best = Math.Min(best, Dist((a.E + dx * t, a.N + dn * t), p));
        }
        return best;
    }

    private static double PathLength(List<(double E, double N)> path)
    {
        double s = 0;
        for (int i = 0; i + 1 < path.Count; i++) s += Dist(path[i], path[i + 1]);
        return s;
    }

    // ---- the endpoints ------------------------------------------------------------------------------

    /// <summary>
    /// The region's endpoints (#1134) for the lit junctions <paramref name="lights"/> on the design's roads: per arm a car and a bike
    /// endpoint (generator where cars and riders come in, destination where they go out), per corner a walkers' one, per tram track
    /// end a tram's. Rates and shares from <see cref="SignalCapacity"/>.
    /// </summary>
    public static List<RegionEndpoint> Endpoints(IReadOnlyList<Lights> lights, Action<string>? log = null) => Endpoints(lights, Compiled().Roads, log);

    /// <summary>
    /// A design built in memory's endpoints (#2085, #2069's <see cref="DesignBuild"/>): the same generators and destinations the
    /// file build writes beside its tiles (<see cref="WriteTraffic"/>), from the built tiles' lights and the design's own roads; and
    /// buses (#2181, the web app only: the game's file has none) on every arm whose approach has a bus lane.
    /// </summary>
    public static List<RegionEndpoint> Endpoints(DesignBuild built, Action<string>? log = null) =>
        Endpoints(ReadLights(built.RoadTiles, JunctionsOf(built.Compiled.Design)), built.Compiled.Roads, log, buses: true);

    /// <summary>A bus every 2.5 minutes from each arm with a bus lane (#2181: a busy urban line's headway, both ways).</summary>
    private const float BusPerMinute = 0.4f;

    private static List<RegionEndpoint> Endpoints(IReadOnlyList<Lights> lights, List<CompiledRoad> lines, Action<string>? log, bool buses = false)
    {
        var roads = new LineGraph(lines.Where(l => !l.IsTrack).Select(l => l.Points));
        var centres = new Dictionary<long, Lights>();   // (filled below, read by Stops)
        // an interchange's nodes (#2381, the user: "only put destinations and generator outside of the interchange"): where motorway
        // carriageways and ramps (one-way, high-speed) meet each other or leave one two-way road (a parclo's free turns off the
        // street). Walks go on through them, and the endpoints stand InterchangeClear past the last
        static bool Ramplike(CompiledRoad l) => l.Road.OneWay == "1" && RoadCrossSection.IsHighSpeed(l.Template.Class);
        var touching = new Dictionary<long, HashSet<CompiledRoad>>();
        foreach (var l in lines.Where(l => !l.IsTrack))
            foreach (var p in l.Points)
                (touching.TryGetValue(NodeKey(p), out var set) ? set : touching[NodeKey(p)] = []).Add(l);
        // (one two-way road at most, perhaps drawn as two lines meeting there)
        bool InterchangeNode(long k) => roads.Degree(k) >= 3 && touching.TryGetValue(k, out var at)
            && at.Count(l => !Ramplike(l)) <= 2 && at.Any(Ramplike) && at.All(l => Ramplike(l) || l.Road.OneWay is null or "" or "0");
        bool OnRamp(long k) => touching.TryGetValue(k, out var at) && at.Any(l => l.Template.Class == RoadClass.Ramp);
        // the ramps and carriageways starting at a node (drawn in their traffic's direction): free turns off the road walked there
        var oneWayFrom = lines.Where(l => !l.IsTrack && Ramplike(l) && l.Points.Length >= 2)
            .GroupBy(l => NodeKey(l.Points[0])).ToDictionary(g => g.Key, g => g.ToList());
        bool Stops(long k) => centres.ContainsKey(k) || roads.Degree(k) > 2 && !InterchangeNode(k);
        var passedOf = new Dictionary<(Lights, int), List<(long Node, double Along, double Heading)>>();
        var pathOf = new Dictionary<(Lights, int), HashSet<long>>();
        var list = new List<RegionEndpoint>();
        // each junction's nodes: its node, or a junction of several (#1161: a divided road's carriageways, merged into one core,
        // its centre between them) every road node within MemberReach of its centre where three roads or more meet
        var members = new Dictionary<Lights, List<long>>();
        foreach (var l in lights)
        {
            var near = roads.At.Where(x => Dist(x.Value, (l.E, l.N)) < MemberReach && roads.Degree(x.Key) >= 3).Select(x => x.Key).ToList();
            if (roads.Nearest((l.E, l.N), 6) is { } k && (near.Count < 2 || roads.Degree(k) >= 3 && Dist(roads.At[k], (l.E, l.N)) < 1)) near = [k];
            if (near.Count == 0) { log?.Invoke($"[testregion] traffic: {l.Name} is on no designed road node, no endpoints"); continue; }
            members[l] = near;
            foreach (long m in near) centres[m] = l;
        }

        // where each arm leads
        var ends = new Dictionary<(Lights, int), ArmEnd>();
        foreach (var (l, nodes) in members)
        {
            // (which node an arm leaves from where there are several: the one whose road passes its stop line, the arriving arms first;
            // a leaving one by a road no arriving arm took)
            var taken = new HashSet<(long, long)>();
            foreach (int arm in Enumerable.Range(0, l.Plan.Arms.Count).OrderBy(k => l.StopsAt?.ContainsKey(k) == true ? 0 : 1))
            {
                var a = l.Plan.Arms[arm];
                if (!a.In && !a.Out) continue;
                List<(double E, double N)> path = [];
                List<(long Node, double Along, double Heading)> passed = [];
                long? stopAt = null;
                double bestFit = double.MaxValue;
                foreach (long node in nodes)
                {
                    var here = new List<(long Node, double Along, double Heading)>();
                    // (on through free turns: the endpoint beyond them, so the cars coming in pass them, #2381)
                    var walk = roads.Walk(node, a.Heading, ArmReach, Stops, through: true, passed: here, clearPast: InterchangeClear, maxReach: 4 * ArmReach, onRamp: OnRamp);
                    // paired lights (#2381): the road on to the partner, through the unlit junctions between them
                    // (also where the walk ran out at its reach past free turns, #2381: the bridge's endpoints came back, cars vanished there)
                    if ((walk.StopAt is not { } mid || !centres.ContainsKey(mid)) && TrafficPairs.Any(p => l.Name.StartsWith(p.A, StringComparison.Ordinal) || l.Name.StartsWith(p.B, StringComparison.Ordinal))
                        && roads.Walk(node, a.Heading, 4 * ArmReach, k => centres.ContainsKey(k), through: true, passed: here = []) is { StopAt: { } far } on && centres.TryGetValue(far, out var partner) && Paired(l, partner))
                        walk = on;
                    if (walk.Path.Count < 2 || walk.StopAt is { } st && nodes.Contains(st)) continue;
                    var first = (node, NodeKey(walk.Path[1]));
                    if (nodes.Count > 1 && taken.Contains(first)) continue;
                    double fit = l.StopsAt?.TryGetValue(arm, out var stop) == true ? DistToPath(walk.Path, stop) : Dist(roads.At[node], (l.E, l.N));
                    if (fit < bestFit) (bestFit, path, stopAt, passed) = (fit, walk.Path, walk.StopAt, here);
                }
                if (path.Count >= 2) taken.Add((NodeKey(path[0]), NodeKey(path[1])));
                double length = PathLength(path);
                if (path.Count < 2) { log?.Invoke($"[testregion] traffic: {l.Name} arm {Compass(a.Heading)} follows no designed road"); continue; }
                double width = l.Approaches.TryGetValue(arm, out var ap) ? 3.5 * ap.Lanes.Count(x => x.Kind == ApproachLaneKind.Car) + 4 : 8;
                (Lights, int)? joins = null;
                double at;
                if (stopAt is { } s && centres.TryGetValue(s, out var other))
                {
                    if (length < ClusterReach || Paired(l, other))
                    {
                        // the arm of the other lights pointing back along this road
                        var (_, back) = Along(path, length - 0.1);
                        double headingBack = back + Math.PI;
                        int best = -1;
                        double bd = 40 * Math.PI / 180;
                        for (int k = 0; k < other.Plan.Arms.Count; k++)
                        {
                            double d = Math.Abs(Math.IEEERemainder(other.Plan.Arms[k].Heading - headingBack, 2 * Math.PI));
                            if (d < bd) (bd, best) = (d, k);
                        }
                        joins = best >= 0 ? (other, best) : null;
                        at = length / 2;
                    }
                    else at = Math.Min(ArmReach, length / 2 - 10);
                }
                // (at the walk's end where it went on past an interchange's nodes: outside it)
                else at = stopAt is null ? (passed.Count > 0 ? length : ArmReach) : Math.Min(ArmReach, Math.Max(length / 2, length - 15));
                var (p, h) = Along(path, at);
                ends[(l, arm)] = new ArmEnd(l, arm, p, (float)Math.IEEERemainder(h + Math.PI, 2 * Math.PI), joins, width);
                passedOf[(l, arm)] = joins is null ? passed.Where(x => x.Along < at).ToList() : passed;
                pathOf[(l, arm)] = path.Select(NodeKey).ToHashSet();
            }
        }

        int nextId = 1;
        var carIds = new Dictionary<(Lights, int), int>();
        var bikeIds = new Dictionary<(Lights, int), int>();
        var carFlows = lights.ToDictionary(l => l, l => SignalCapacity.Cars(l.Plan, k => l.Approaches.TryGetValue(k, out var a) ? a.Lanes : null));
        var bikeFlows = lights.ToDictionary(l => l, l => SignalCapacity.Bikes(l.Plan, k => l.Approaches.TryGetValue(k, out var a) ? a.Lanes : null));
        var ordered = ends.Values.Where(x => x.Joins is null).OrderBy(x => x.Lights.N).ThenBy(x => x.Lights.E).ThenBy(x => x.Arm).ToList();
        foreach (var x in ordered) carIds[(x.Lights, x.Arm)] = nextId++;
        foreach (var x in ordered) bikeIds[(x.Lights, x.Arm)] = nextId++;
        // the free turns' destinations (cars only: they lead onto the motorway): one per one-way road leaving a node an arm passes,
        // for the cars coming in (it heads on toward the lights) or going out (it heads on away from them)
        var freeEnds = new Dictionary<CompiledRoad, int>();
        foreach (var (key, end) in ends.OrderBy(x => x.Key.Item1.N).ThenBy(x => x.Key.Item1.E).ThenBy(x => x.Key.Item2))
            foreach (var (node, _, walkHeading) in passedOf.GetValueOrDefault(key) ?? [])
                foreach (var turn in oneWayFrom.GetValueOrDefault(node) ?? [])
                {
                    var t0 = turn.Points[0];
                    var t1 = turn.Points[1];
                    if (pathOf[key].Contains(NodeKey(t1))) continue;   // the road the walk itself took (an exit walked up)
                    double th = Math.Atan2(t1.N - t0.N, t1.E - t0.E);
                    if (!freeEnds.TryGetValue(turn, out int fid))
                    {
                        freeEnds[turn] = fid = nextId++;
                        // (along it and on through the interchange's merges to InterchangeClear past the last)
                        var on = roads.Walk(node, th, FreeTurnOut, Stops, through: true, passed: [], clearPast: InterchangeClear, maxReach: 4 * ArmReach, onRamp: OnRamp);
                        double len = PathLength(on.Path);
                        var (fp, fh) = Along(on.Path, on.StopAt is null ? len : Math.Max(len / 2, len - 15));
                        list.Add(new RegionEndpoint(fid, EndpointMode.Car, fp.E, fp.N, (float)Math.IEEERemainder(fh + Math.PI, 2 * Math.PI), false, true,
                            0f, [], end.Lights.Name, "free turn " + turn.Road.Id));
                    }
                    // (the walk heads out from the lights: a turn heading against it serves the cars coming in)
                    (Math.Cos(th - walkHeading) < 0 ? end.FreeIn : end.FreeOut).Add(fid);
                }

        // a movement's flow to the destinations it reaches: an arm with its own endpoint, else (a cluster) through the next lights by
        // their shares from the arm it arrives on
        void Spread(Dictionary<Lights, List<SignalCapacity.Flow>> flows, Dictionary<(Lights, int), int> ids, Lights l, int to, float weight,
            Dictionary<int, float> into, int depth)
        {
            // (cars going out along the arm pass its free turns first: FreeTurnShare of them takes each, cars only)
            if (ids == carIds && ends.TryGetValue((l, to), out var passing))
                foreach (int free in passing.FreeOut)
                {
                    into[free] = into.GetValueOrDefault(free) + weight * FreeTurnShare;
                    weight *= 1 - FreeTurnShare;
                }
            if (ids.TryGetValue((l, to), out int id)) { into[id] = into.GetValueOrDefault(id) + weight; return; }
            if (depth > 3 || !ends.TryGetValue((l, to), out var end) || end.Joins is not var (next, arm)) return;
            var onward = flows[next].Where(f => f.From == arm).ToList();
            float sum = onward.Sum(f => f.PerMinute);
            if (sum <= 0) return;
            // (the short stretch between them passes no more than the next lights let out of it: everything fed into it from these
            // lights, every arm's movements into it together, capped at that, SignalCapacity.StretchShare)
            float inflow = flows[l].Where(f => f.To == to).Sum(f => f.PerMinute);
            weight *= SignalCapacity.StretchShare(inflow, sum);
            foreach (var f in onward) Spread(flows, ids, next, f.To, weight * f.PerMinute / sum, into, depth + 1);
        }

        foreach (var (mode, flows, ids) in new[] { (EndpointMode.Car, carFlows, carIds), (EndpointMode.Bike, bikeFlows, bikeIds) })
            foreach (var x in ordered)
            {
                var arm = x.Lights.Plan.Arms[x.Arm];
                var into = new Dictionary<int, float>();
                foreach (var f in flows[x.Lights].Where(f => f.From == x.Arm))
                    Spread(flows, ids, x.Lights, f.To, f.PerMinute, into, 0);
                // (cars coming in that take a free turn short of the lights: FreeTurnShare of all those passing it, on top of the
                // lights' demand)
                if (mode == EndpointMode.Car)
                {
                    float toLights = into.Values.Sum();
                    foreach (int free in x.FreeIn)
                    {
                        float more = toLights * FreeTurnShare / (1 - FreeTurnShare);
                        into[free] = into.GetValueOrDefault(free) + more;
                        toLights += more;
                    }
                }
                var shares = into.Where(s => s.Value > 1e-4f).OrderBy(s => s.Key).Select(s => (s.Key, s.Value)).ToArray();
                // (its rate: the demand that has a destination to go to; a movement into an arm with none, e.g. past lights too close
                // by to have their own on the stretch and no way on found, is left out)
                float rate = shares.Sum(s => s.Item2);
                bool generates = rate > 1e-3f;
                if (!generates && !arm.Out) continue;
                list.Add(new RegionEndpoint(ids[(x.Lights, x.Arm)], mode, x.At.E, x.At.N, x.HeadingIn, generates, arm.Out,
                    generates ? rate : 0f, generates ? shares : [], x.Lights.Name, ArmName(x.Lights.Plan, x.Arm)));
            }
        // ids of endpoints not written (an arm with nothing in or out) are simply unused

        nextId = Corners(lights, ends, list, nextId);
        nextId = Trams(lines, list, nextId);
        if (buses) Buses(ordered, list, nextId);
        return list;
    }

    /// <summary>
    /// The walkers' endpoints (#1134): on each arm with a crossing, one on either sidewalk <see cref="CornerOut"/> m out (by the
    /// corners), each sending its half of the crossing's walkers (<see cref="SignalCapacity.Walkers"/>) over it to the other. The
    /// walk graph has no way round a corner from one arm's sidewalk to the next arm's (the region's corners are paths for riders):
    /// a walker's way is the crossing in front of it, a two-stage one's island included (J7's east arm).
    /// </summary>
    private static int Corners(IReadOnlyList<Lights> lights, Dictionary<(Lights, int), ArmEnd> ends, List<RegionEndpoint> list, int nextId)
    {
        foreach (var l in lights)
            foreach (var (arm, perMinute) in SignalCapacity.Walkers(l.Plan).OrderBy(x => x.Key))
            {
                if (!ends.TryGetValue((l, arm), out var end)) continue;
                double h = l.Plan.Arms[arm].Heading;
                // (an arm into the next lights close by: the sidewalks between them, halfway at most)
                double room = Dist((l.E, l.N), end.At) * (end.Joins is null ? 2 : 1);
                double out_ = Math.Min(CornerOut, room / 2 - 4);
                if (out_ < 8) continue;
                int left = nextId++, right = nextId++;
                foreach (var (id, other, side, name) in new[] { (left, right, 1.0, "left"), (right, left, -1.0, "right") })
                {
                    // left of the arm's way out: counter-clockwise of it
                    double d = side * end.Width;
                    var at = (E: l.E + Math.Cos(h) * out_ - Math.Sin(h) * d, N: l.N + Math.Sin(h) * out_ + Math.Cos(h) * d);
                    list.Add(new RegionEndpoint(id, EndpointMode.Walker, at.E, at.N, (float)Math.IEEERemainder(h + Math.PI, 2 * Math.PI),
                        perMinute > 0, true, perMinute / 2, [(other, 1f)], l.Name, Compass(h) + " " + name));
                }
            }
        return nextId;
    }

    /// <summary>
    /// The trams' endpoints (#1134): at each end of a tram line, <see cref="TramIn"/> m in. A double-track line's both ways; a single
    /// track's where its trams keep right (the parallel track on their left, as the region draws its pairs): a generator heading in
    /// there, a destination at the other end. A tram every <see cref="TramHeadwayMinutes"/> min each way.
    /// </summary>
    /// <summary>
    /// Buses (#2181): an endpoint at each arm end whose approach has a bus lane, sending <see cref="BusPerMinute"/> to the others
    /// alike and taking theirs (a line along the bus street, both ways; a bus turning off it uses the car lanes).
    /// </summary>
    private static void Buses(List<ArmEnd> ordered, List<RegionEndpoint> list, int nextId)
    {
        var ends = ordered.Where(x => x.Lights.Approaches.TryGetValue(x.Arm, out var a) && a.Lanes.Any(l => l.Kind == ApproachLaneKind.Bus)).ToList();
        if (ends.Count < 2) return;
        int first = nextId;
        for (int i = 0; i < ends.Count; i++)
        {
            var x = ends[i];
            var shares = Enumerable.Range(0, ends.Count).Where(k => k != i).Select(k => (first + k, 1f / (ends.Count - 1))).ToArray();
            list.Add(new RegionEndpoint(first + i, EndpointMode.Bus, x.At.E, x.At.N, x.HeadingIn, true, true, BusPerMinute, shares,
                x.Lights.Name, ArmName(x.Lights.Plan, x.Arm)));
        }
    }

    private static int Trams(List<CompiledRoad> lines, List<RegionEndpoint> list, int nextId)
    {
        var trams = lines.Where(l => l.IsTrack && (l.Flags & RoadFlags.Tramway) != 0).ToList();
        var graph = new LineGraph(trams.Select(l => l.Points));
        foreach (var (k, at) in graph.At.OrderBy(x => x.Value.N).ThenBy(x => x.Value.E))
        {
            if (graph.Degree(k) != 1) continue;
            var line = trams.First(l => NodeKey(l.Points[0]) == k || NodeKey(l.Points[^1]) == k);
            double inward = Math.Atan2(graph.At[graph.Next[k][0]].N - at.N, graph.At[graph.Next[k][0]].E - at.E);
            var (path, _) = graph.Walk(k, inward, TramIn + 1, _ => false);
            var (spot, h) = Along(path, Math.Min(TramIn, PathLength(path) / 2));
            bool generates = (line.Flags & RoadFlags.DoubleTrack) != 0 || KeepsRight(trams, spot, h);
            list.Add(new RegionEndpoint(nextId++, EndpointMode.Tram, spot.E, spot.N, (float)h, generates, true,
                generates ? 1f / TramHeadwayMinutes : 0f, [], line.Road.Id, Compass(h + Math.PI)));
        }
        return nextId;
    }

    /// <summary>Whether a single tram track's trams run <paramref name="heading"/> at <paramref name="at"/>: the nearest other tram track within 6 m lies on their left.</summary>
    private static bool KeepsRight(List<CompiledRoad> trams, (double E, double N) at, double heading)
    {
        double best = 6, side = 0;
        foreach (var l in trams)
            for (int i = 0; i + 1 < l.Points.Length; i++)
            {
                var (a, b) = (l.Points[i], l.Points[i + 1]);
                double dx = b.E - a.E, dn = b.N - a.N, len2 = dx * dx + dn * dn;
                if (len2 < 1e-6) continue;
                double t = Math.Clamp(((at.E - a.E) * dx + (at.N - a.N) * dn) / len2, 0, 1);
                double px = a.E + dx * t - at.E, pn = a.N + dn * t - at.N, d = Math.Sqrt(px * px + pn * pn);
                if (d < 0.5 || d >= best) continue;
                best = d;
                side = Math.Cos(heading) * pn - Math.Sin(heading) * px;   // > 0: left of the heading
            }
        return side > 0;
    }

    /// <summary>Writes the region's endpoints beside its tiles and logs a line per junction (cars and riders a minute by arm).</summary>
    private static List<RegionEndpoint> WriteTraffic(string chunkDir, IReadOnlyList<Junction> junctions, List<CompiledRoad> lines, Action<string> log)
    {
        var lights = ReadLights(chunkDir, junctions);
        var endpoints = Endpoints(lights, lines, log);
        TrafficEndpointsFile.Write(Path.Combine(chunkDir, TrafficEndpointsFile.FileName), endpoints);
        var inv = CultureInfo.InvariantCulture;
        foreach (var j in endpoints.GroupBy(x => x.Junction))
        {
            string Rates(EndpointMode m) => string.Join(" ", j.Where(x => x.Mode == m && x.Generates).Select(x => string.Create(inv, $"{x.Arm} {x.PerMinute:0.0}")));
            log($"traffic {j.Key,-18} cars/min {Rates(EndpointMode.Car)}; bikes/min {Rates(EndpointMode.Bike)}; walkers/min {Rates(EndpointMode.Walker)}"
                + (j.Any(x => x.Mode == EndpointMode.Tram) ? $"; trams/min {Rates(EndpointMode.Tram)}" : ""));
        }
        log($"[testregion] traffic (#1134): {endpoints.Count} endpoints ({string.Join(", ", endpoints.GroupBy(x => x.Mode).Select(g => $"{g.Count()} {g.Key.ToString().ToLowerInvariant()}"))}) "
            + $"at {lights.Count} lit junctions, {TrafficEndpointsFile.FileName}");
        return endpoints;
    }
}
