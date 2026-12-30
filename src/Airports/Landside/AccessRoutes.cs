using UnitSport.Terrain.Format;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Landside;

/// <summary>
/// A junction's paved middle, on the site's plane: the roads that end at its edge meet in it. <paramref name="Paving"/> is what is paved, as
/// triangles; without it the round of <paramref name="Radius"/> is.
/// </summary>
public sealed record AccessJunction(SitePoint At, double Radius, int Layer, IReadOnlyList<SitePoint[]>? Paving = null)
{
    /// <summary>How far a point is from the paving, metres; 0 in it.</summary>
    public double From(SitePoint p)
    {
        if (Paving is not { Count: > 0 } paving) return Math.Max(0, At.DistanceTo(p) - Radius);
        double far = double.MaxValue;
        foreach (var t in paving)
        {
            if (SiteGeometry.InRing(t, p)) return 0;
            far = Math.Min(far, SiteGeometry.NearestOnRing(t, p).Distance);
        }
        return far;
    }

    /// <summary>
    /// How badly a road's end sits at this junction, metres: it ends at the paving's edge, so of two pavings that meet or overlap its own is
    /// the one whose edge it lies on, not the one it is deeper in.
    /// </summary>
    public double Misfit(SitePoint p) => Paving is { Count: > 0 } && From(p) is > 0 and var d ? d : Paving is { Count: > 0 } ? Edge(p) : At.DistanceTo(p) - Radius;

    private double Edge(SitePoint p)
    {
        // the paving's outline: the sides only one triangle has
        double far = double.MaxValue;
        for (int i = 0; i < Paving!.Count; i++)
            for (int k = 0; k < Paving[i].Length; k++)
            {
                var (a, b) = (Paving[i][k], Paving[i][(k + 1) % Paving[i].Length]);
                bool shared = false;
                for (int o = 0; o < Paving.Count && !shared; o++) shared = o != i && Array.IndexOf(Paving[o], a) >= 0 && Array.IndexOf(Paving[o], b) >= 0;
                if (!shared) far = Math.Min(far, SiteGeometry.Project(p, a, b).At.DistanceTo(p));
            }
        return far;
    }
}

public enum RouteTurn { Straight, HalfLeft, Left, HalfRight, Right, Back }

/// <summary>
/// A road sign to the airport (#2633): it stands right of the way driven, <paramref name="Ahead"/> metres before the place it
/// speaks of (<paramref name="Speaks"/>), facing who comes. <paramref name="On"/> is the road it stands beside, <paramref name="Onto"/> the one it sends to.
/// <paramref name="Span"/>: over 0, what it speaks of is several junctions with less road than this between them, and the arrow is the way out of them all.
/// </summary>
public sealed record RouteSign(SitePoint At, SitePoint OnRoad, double Drives, SitePoint Speaks, RouteTurn Turn, double Ahead, RoadClass On, RoadClass Onto, bool Motorway, double Span = 0)
{
    /// <summary>What it names: the airport, a terminal, or the car parks that lie the same way.</summary>
    public List<RouteGoal> For { get; init; } = [];
    /// <summary>Whether it speaks of several junctions as one.</summary>
    public bool Through => Span > 0;
    /// <summary>How many boards its post carries below it.</summary>
    public int Over { get; init; }
    /// <summary>How much higher than its foot the road lies, metres: a board is as high over the road as on level ground (#3386).</summary>
    public double Lift { get; init; }
}

/// <summary>
/// Which roads lead to an airport and where a sign must say so (#2633). A graph of the streamed roads, searched backwards from the
/// terminal's kerb; the way in from every large road near it is signed at each place a driver could leave it. Pure.
/// </summary>
public sealed class AccessRoutes
{
    /// <summary>Road ends this near one another are one; an end this far past a junction's paving still belongs to it, metres.</summary>
    private const double Snap = 1.6, JunctionReach = 2.5;
    /// <summary>Two junctions with no more road than this between them are one to a driver: no sign finds room there, metres.</summary>
    private const double Close = 15;
    /// <summary>The next sign that says "straight on" is never further than this behind the last one, metres.</summary>
    public const double Confirm = 900;

    /// <summary>Which destination the edges' ways on are asked about now, 0 for the airport.</summary>
    private sealed class Asked { public int Goal; }
    private readonly Asked _asked = new();

    private sealed class Edge(Asked asked, int goals, List<SitePoint> line)
    {
        private readonly Edge?[] _next = new Edge?[goals];
        private readonly double[] _rest = Enumerable.Repeat(double.MaxValue, goals).ToArray();
        private readonly bool[] _kerb = new bool[goals];
        public required AccessRoad Road;
        /// <summary>In the direction driven.</summary>
        public List<SitePoint> Line { get; } = line;
        private readonly double _x0 = line.Min(p => p.X), _x1 = line.Max(p => p.X), _y0 = line.Min(p => p.Y), _y1 = line.Max(p => p.Y);
        /// <summary>Whether it may come within some metres of a point: told by its box.</summary>
        public bool May(SitePoint p, double metres) => p.X > _x0 - metres && p.X < _x1 + metres && p.Y > _y0 - metres && p.Y < _y1 + metres;
        public int From, To;
        public double Length, Cost;
        public Edge? Back;
        /// <summary>The way on to the kerb from its end, and what that costs; the kerb's own road has none.</summary>
        public Edge? Next { get => _next[asked.Goal]; set => _next[asked.Goal] = value; }
        public double Rest { get => _rest[asked.Goal]; set => _rest[asked.Goal] = value; }
        public bool Kerb { get => _kerb[asked.Goal]; set => _kerb[asked.Goal] = value; }
    }

    private readonly List<SitePoint> _nodes = [];
    private readonly List<List<Edge>> _out = [], _in = [];
    /// <summary>Where a driver of each route is first seen, before its first sign.</summary>
    private readonly List<Edge> _starts = [];

    /// <summary>The whole ways signed, from a large road to the kerb, as they are driven.</summary>
    public List<List<SitePoint>> Routes { get; } = [];
    public List<RouteSign> Signs { get; } = [];
    /// <summary>Where the signs lead; the first is the airport.</summary>
    public IReadOnlyList<RouteGoal> Goals { get; }
    /// <summary>The ways to the other destinations that their signs lead along: which one, on which of <see cref="Routes"/> it begins, and the whole of it.</summary>
    public List<(int Goal, int Route, List<SitePoint> Line)> Partings { get; } = [];
    /// <summary>The ways in that begin on another one, beyond where that one's drivers were sent to a destination: nobody bound there comes by them.</summary>
    public List<(int Goal, int Route)> Past { get; } = [];
    public List<string> Notes { get; } = [];

    /// <summary>What a metre of road costs, as time: a driver from afar is kept on the large roads.</summary>
    private static double Speed(RoadClass c) => c switch
    {
        RoadClass.Motorway => 33, RoadClass.Expressway => 27, RoadClass.Major => 17, RoadClass.Ramp or RoadClass.Link => 14, RoadClass.Road => 13, RoadClass.Minor => 8, _ => 4,
    };

    private static bool Fast(RoadClass c) => c is RoadClass.Motorway or RoadClass.Expressway;
    /// <summary>What counts as large: a driver finds it on any map.</summary>
    public static bool Large(RoadClass c) => Fast(c) || c == RoadClass.Major;

    /// <param name="keepClear">Where other signs and posts stand already.</param>
    /// <param name="paving">What is paved beyond the roads' own width.</param>
    /// <param name="sight">What may hide a board.</param>
    /// <param name="name">The airport's, which its boards on a motorway carry.</param>
    public AccessRoutes(IReadOnlyList<AccessRoad> roads, IReadOnlyList<AccessJunction> junctions, SiteKerb kerb, IReadOnlyList<SitePoint> keepClear, IReadOnlyList<RouteGoal>? others = null,
        IReadOnlyList<AccessPaving>? paving = null, string name = "", AccessSight? sight = null)
    {
        _sight = sight ?? new([], []);
        (_paving, _junctions, _letters) = (paving ?? [], junctions, name.Length);
        _drawn = roads.Where(r => r.Drivable && !r.Tunnel && r.Line.Count > 1)
            .Select(r => (r, new SitePoint(r.Line.Min(p => p.X), r.Line.Min(p => p.Y)), new SitePoint(r.Line.Max(p => p.X), r.Line.Max(p => p.Y)))).ToList();
        Goals = [new RouteGoal(RouteGoalKind.Airport, "", ""), .. others ?? []];
        _closed = roads.Where(r => r.Drivable && r.Restricted && r.Line.Count > 1 && !Large(r.Class)).ToList();
        Join(Stitched(roads, junctions), junctions);
        Search(kerb);
        var ways = Gateways().Select(Way).Where(w => w.Count > 0).ToList();
        foreach (var w in ways)
        {
            var whole = Before(w[0], Fast(w[0].Road.Class) ? 900 : 300);
            _starts.Add(whole.Count > 0 ? whole[0] : w[0]);
            Routes.Add(whole.Concat(w).SelectMany((e, i) => i == 0 ? e.Line : e.Line.Skip(1)).ToList());
        }
        if (ways.Count == 0) Notes.Add($"no large road leads here: {EndsOfSearch()}");
        PutSigns(ways, keepClear);
        for (int g = 1; g < Goals.Count; g++) Part(g, ways, keepClear);
        Spread(keepClear);
        _asked.Goal = 0;
    }

    /// <summary>
    /// Whether a road on the ground runs through a terminal's walls: mapped under a wing that stands on posts, or drawn there before the building
    /// was, and closed either way, for our terminals stand on the ground all round (#2999).
    /// </summary>
    public static bool Walled(AccessRoad r, IReadOnlyList<SiteTerminal> terminals)
    {
        if (!r.Drivable || r.Layer != 0 || r.Tunnel || r.Bridge || r.Line.Count < 2) return false;
        foreach (var t in terminals)
        {
            var ring = t.Outline.Outer;
            if (ring.Count < 3 || !LandsideRules.Every(r.Line, 20).Any(p => SiteGeometry.NearestOnRing(ring, p).Distance < 30 || SiteGeometry.InRing(ring, p))) continue;
            if (LandsideRules.Every(r.Line, 1).Any(p => SiteGeometry.Contains(t.Outline, p) && SiteGeometry.NearestOnRing(ring, p).Distance > 1)) return true;
        }
        return false;
    }

    // ---- signs too close in a row ----------------------------------------------------------------

    /// <summary>Two posts along one road, the second hidden by the first until that is passed.</summary>
    public IEnumerable<(RouteSign First, RouteSign Next)> TooClose()
    {
        var posts = Signs.Where(s => s.Over == 0).ToList();
        foreach (var a in posts)
            foreach (var b in posts)
            {
                if (a.At == b.At || SiteGeometry.AngleBetween(a.Drives, b.Drives) >= 40) continue;
                var (ahead, to) = (SitePoint.Dir(a.Drives), b.At - a.At);
                double along = SiteGeometry.Dot(ahead, to);
                if (along >= 0 && along < InARow(a.On) - 0.1 && Math.Abs(SiteGeometry.Cross(ahead, to)) <= RowWide) yield return (a, b);
            }
    }

    /// <summary>
    /// Where a way was signed only with posts closer than a driver reads them (#3386): two that speak of one junction become one post, or one
    /// moves along the road to where there is room, and one that is hidden to where it is seen. Only what leaves every way as well signed as it was.
    /// </summary>
    private void Spread(IReadOnlyList<SitePoint> keepClear)
    {
        (_room, _close, _swing, _seen) = (Apart, Close, false, View.Clear);
        var arrive = Enumerable.Range(0, Routes.Count).Where(r => DriveBySigns(r) == 0).ToList();
        var tried = new HashSet<(SitePoint, SitePoint)>();
        while (TooClose().Where(p => tried.Add((p.First.At, p.Next.At))).Take(1).ToList() is [var (a, b)])
        {
            _seen = View.Clear;
            Ease(() => Join(a.At, b.At), () => Join(b.At, a.At), () => Move(b.At), () => Move(a.At), () => { _seen = View.Trees; return Move(b.At); }, () => Move(a.At));
        }
        // to where nothing hides it, else to where only a tree does
        foreach (var least in new[] { View.Clear, View.Trees })
        {
            _seen = least;
            foreach (var s in Signs.Where(s => s.Over == 0 && Seen(s) < least).ToList()) Ease(() => Move(s.At));
        }

        void Ease(params Func<bool>[] ways)
        {
            foreach (var way in ways)
            {
                var had = Signs.ConvertAll(s => s with { For = [.. s.For] });
                if (way() && arrive.All(r => DriveBySigns(r) == 0) && Partings.All(p => DriveBySigns(p.Route, p.Goal) == 0)) return;
                Signs.Clear();
                Signs.AddRange(had);
            }
        }

        // the boards of one post onto another before the same junction
        bool Join(SitePoint from, SitePoint to)
        {
            var (boards, there) = (Signs.Where(s => s.At == from).ToList(), Signs.Where(s => s.At == to).ToList());
            if (boards.Any(s => there.All(t => t.Speaks != s.Speaks))) return false;
            Signs.RemoveAll(boards.Contains);
            foreach (var s in boards)
            {
                var same = there.Where(t => t.Turn == s.Turn && t.Span == s.Span && t.Speaks == s.Speaks).ToList();
                if (same.Any(t => s.For.All(t.For.Contains))) continue;
                if (same.Find(t => t.For.Concat(s.For).All(f => f.Kind == RouteGoalKind.CarPark) && t.For.Union(s.For).Count() <= Words) is { } one)
                {
                    one.For.AddRange(s.For.Except(one.For).ToList());
                    continue;
                }
                if (there.Count >= Boards) return false;
                there.Add(s with { At = to, OnRoad = there[0].OnRoad, Drives = there[0].Drives, Ahead = there[0].Ahead, On = there[0].On, Lift = there[0].Lift, Over = there.Count });
                Signs.Add(there[^1]);
            }
            return true;
        }

        // a post with all its boards, the least way that takes, over the road's joints and side streets too but not past what it speaks of
        bool Move(SitePoint from)
        {
            const double step = 5, most = 90;
            var boards = Signs.Where(s => s.At == from).ToList();
            if (boards.Count == 0 || _out.SelectMany(o => o).FirstOrDefault(e => Passed(e, boards[0])) is not { } on) return false;
            double at = KerbPlan.Project(on.Line, boards[0].OnRoad, out _);
            Signs.RemoveAll(boards.Contains);
            for (double by = step; by <= most; by += step)
                foreach (double back in new[] { by, -by })
                {
                    if (boards.Any(s => s.Ahead + back < 6) || Along(on, at - back) is not var (e, x) || Foot(e, x, keepClear) is not { } foot) continue;
                    var (p, heading) = AccessWalks.Along(e.Line, x);
                    Signs.AddRange(boards.Select(s => s with { At = foot, OnRoad = p, Drives = heading, Ahead = s.Ahead + back, On = e.Road.Class, Lift = Lift(foot, p) }));
                    return true;
                }
            return false;

            (Edge Road, double At)? Along(Edge e, double x)
            {
                for (int hops = 0; hops < 12; hops++)
                {
                    if (x < 0) { if (Came(e) is not { } b) return null; (e, x) = (b, x + b.Length); continue; }
                    if (x <= e.Length - 4) return x >= 2 ? (e, x) : null;
                    if (x <= e.Length || boards.Any(s => s.Speaks == _nodes[e.To])) return null;
                    double heading = HeadingAt(e.Line, true), length = e.Length;
                    if (_out[e.To].Where(o => o != e.Back && SiteGeometry.AngleBetween(heading, HeadingAt(o.Line, false)) < 40).MinBy(o => SiteGeometry.AngleBetween(heading, HeadingAt(o.Line, false))) is not { } on) return null;
                    (e, x) = (on, x - length);
                }
                return null;
            }
        }
    }

    // ---- the other destinations -----------------------------------------------------------------

    /// <summary>The signs to another destination, from where its way leaves each way in to the airport's kerb; none that would not lead there.</summary>
    private void Part(int goal, List<List<Edge>> ways, IReadOnlyList<SitePoint> keepClear)
    {
        _asked.Goal = goal;
        var g = Goals[goal];
        _why.Clear();
        var why = new List<string>();
        int led = 0;
        // (where the ways in come to a car park by different roads, the next pass finds the road of those the last one left)
        var left = Enumerable.Range(0, ways.Count).ToList();
        var ends = new HashSet<Edge>();
        while (left.Count > 0)
        {
            _asked.Goal = goal;
            var asking = left.ConvertAll(r => ways[r]);
            if (g.Kerb is { } kerb) Search(kerb, quiet: true); else SearchArea(g.Area!, asking);
            var come = g.Kerb != null ? left : left.Where(r => ways[r].Any(e => e.Rest < double.MaxValue)).ToList();
            if (come.Count == 0) come = left;
            ends.UnionWith(_out.SelectMany(o => o).Where(e => e.Kerb));
            foreach (int r in come) Lead(r);
            left = left.Except(come).ToList();
            // (whoever drives a way in that begins on another one came by that, and passed its sign)
            foreach (int r in left.Where(r => come.Any(o => ways[o].IndexOf(ways[r][0]) > 0)).ToList())
            {
                Past.Add((goal, r));
                left.Remove(r);
            }
        }
        _asked.Goal = goal;
        foreach (var e in ends) (e.Kerb, e.Rest) = (true, 0);
        (_room, _close, _swing, _share) = (Apart, Close, false, false);
        int past = Past.Count(p => p.Goal == goal);
        if (led + past < ways.Count) Notes.Add($"{g}: signed on {led} of {ways.Count - past} ways in: {string.Join("; ", why.Distinct())}");

        void Lead(int r)
        {
            _asked.Goal = goal;
            var main = ways[r];
            // off the large road with everybody; from there the first junction where its own way is another
            int at = main.Count > 1 && Large(main[0].Road.Class) ? 1 : 0;
            if (main[at].Rest == double.MaxValue) at = 0;
            while (at < main.Count - 1 && !main[at].Kerb && main[at].Next == main[at + 1]) at++;
            var rest = Way(main[at]);
            if (rest.Count == 0 && !main[at].Kerb) { why.Add("no road leads there"); return; }
            List<Edge> way = [.. main.Take(at), .. rest.Count == 0 ? [main[at]] : rest];
            // one sign for several junctions before signs in too close a row (#3386); closer to other signs, posts and one another only where the way is not signed otherwise
            string lostBy = "";
            (double, double)[] looser = [(Apart, Close), (Apart, 2 * Close), (Apart / 2, Close), (Apart / 3, Close), (Apart / 2, 2 * Close), (Apart / 3, 2 * Close)];
            // (on the posts of other ways first, wherever they stand before it; a way that is lost by that gets its own)
            foreach (var ((room, close), swing, share) in new[] { true, false }.SelectMany(share => new[] { false, true }.SelectMany(swing => looser.Select(l => (l, swing, share)))))
            {
                (_room, _close, _swing, _share) = (room, close, swing, share);
                var (signs, named, notes) = (Signs.ToHashSet(ReferenceEqualityComparer.Instance), Signs.Where(s => s.For.Contains(g)).ToHashSet(ReferenceEqualityComparer.Instance), Notes.Count);
                PutSigns([way], keepClear, at);
                if (!Signs.Any(s => s.For.Contains(g)) || g.Area != null) AtEntrance(way, g, keepClear);
                var missing = Notes.Skip(notes).ToList();
                Notes.RemoveRange(notes, Notes.Count - notes);
                double lost = Signs.Any(s => s.For.Contains(g)) ? DriveBySigns(r, goal) : 1;
                if (lost == 0) { led++; Partings.Add((goal, r, way.SelectMany((e, i) => i == 0 ? e.Line : e.Line.Skip(1)).ToList())); lostBy = ""; break; }
                lostBy = $"lost at {LostAt}{string.Concat(missing.Select(m => ", " + m))}";
                // (a sign that leads nobody there is worse than none)
                foreach (var s in Signs) if (!named.Contains(s)) s.For.Remove(g);
                Signs.RemoveAll(s => s.For.Count == 0 && !signs.Contains(s));
            }
            if (lostBy.Length > 0) why.Add(lostBy);
        }
    }

    /// <summary>
    /// The way to a car park: to a road that goes in, else to where the car park's own lanes (closed to everybody else) leave the public road,
    /// else to a road that ends at it, else to the road it lies beside, the data often having no more than that; the first that the ways in come to.
    /// </summary>
    private void SearchArea(IReadOnlyList<SitePoint> ring, List<List<Edge>> ways)
    {
        var middle = SiteGeometry.Centroid(ring);
        double reach = ring.Max(p => p.DistanceTo(middle)) + 60;
        var roads = _out.SelectMany(o => o).Where(e => e.May(middle, reach) && !Fast(e.Road.Class) && e.Road.Class != RoadClass.Ramp && !e.Road.Tunnel).ToList();
        // (a stub between two bridges is as high as they are; and a road cut off from all others is none to come by)
        var driven = Driveable(ways);
        roads = roads.Where(e => driven.Contains(e) && !Aloft(e)).ToList();
        var ground = roads.Where(e => e.Road is { Layer: 0, Bridge: false }).ToList();
        double Far(SitePoint p) => SiteGeometry.InRing(ring, p) ? 0 : SiteGeometry.NearestOnRing(ring, p).Distance;
        _gates = [];
        // (from the road's edge, the nearest road only: past it is another side of the car park)
        List<Edge> Beside(double most)
        {
            var near = ground.Select(e => (Edge: e, Off: LandsideRules.Every(e.Line, 2).Min(Far) - e.Road.Width / 2)).Where(e => e.Off <= most).ToList();
            return near.Where(e => e.Off <= near.Min(o => o.Off) + 3).Select(e => e.Edge).ToList();
        }
        foreach (var goals in new Func<List<Edge>>[]
        {
            () => ground.Where(e => LandsideRules.Every(e.Line, 1).Count(p => SiteGeometry.InRing(ring, p)) >= 4).ToList(),
            () =>
            {
                _gates = Gates(Far);
                return _out.SelectMany(o => o).Where(e => e.Road is { Layer: 0, Bridge: false, Tunnel: false } && !Fast(e.Road.Class) && _gates.Any(g => Reaches(e, g.At))).ToList();
            },
            // (a road that goes on from there only passes)
            () => roads.Where(e => Far(e.Line[^1]) < EndsAt && !Others(e, e.To).Any()).ToList(),
            () => roads.Where(e => Far(e.Line[^1]) < 6 && !e.Road.Bridge).ToList(),
            () => Beside(4), () => Beside(12), () => Beside(25),
        })
        {
            foreach (var e in _out.SelectMany(o => o)) (e.Next, e.Rest, e.Kerb) = (null, double.MaxValue, false);
            SearchFrom(goals());
            if (ways.Any(w => w.Any(e => e.Rest < double.MaxValue))) return;
            _gates = [];
        }
    }

    /// <summary>A road that ends this near a car park, and goes nowhere else, is its way in, metres.</summary>
    private const double EndsAt = 10;

    /// <summary>Whether a short piece only joins bridges, at both its ends: whatever the survey calls it, it is as high as they are.</summary>
    private bool Aloft(Edge e) => e.Length < Close && Others(e, e.From).ToList() is { Count: > 0 } a && Others(e, e.To).ToList() is { Count: > 0 } b && a.Concat(b).All(o => o.Road.Bridge);

    /// <summary>The other roads that meet a road at one of its ends, whichever way they are driven.</summary>
    private IEnumerable<Edge> Others(Edge e, int node) => _out[node].Concat(_in[node]).Where(o => o != e && o != e.Back);

    /// <summary>The roads that whoever comes by some ways in can drive on to.</summary>
    private HashSet<Edge> Driveable(List<List<Edge>> ways)
    {
        var seen = ways.Select(w => w[0]).ToHashSet();
        var next = new Queue<Edge>(seen);
        while (next.TryDequeue(out var e))
            foreach (var o in _out[e.To]) if (o != e.Back && seen.Add(o)) next.Enqueue(o);
        return seen;
    }

    /// <summary>Whether a road leads past the mouth of a car park's lane, or to the junction it opens on.</summary>
    private bool Reaches(Edge e, SitePoint gate) => e.May(gate, 20)
        && (SiteGeometry.NearestOnLine(e.Line, gate).Distance < e.Road.Width / 2 + 3 || e.Line[^1].DistanceTo(gate) < 16 && _nodes[e.To].DistanceTo(gate) < 12);

    /// <summary>Where a car park's own lanes come out, each with a point on the way in; empty when it was reached otherwise.</summary>
    private List<(SitePoint At, SitePoint In)> _gates = [];
    private readonly List<AccessRoad> _closed;

    private List<(SitePoint At, SitePoint In)> Gates(Func<SitePoint, double> far)
    {
        const int hops = 6;
        var own = _closed.Where(r => far(r.Line[0]) < SiteGeometry.Length(r.Line) + 5 && LandsideRules.Every(r.Line, 2).Any(p => far(p) < 3)).ToHashSet();
        for (int k = 0; k < hops; k++)
        {
            var more = _closed.Where(r => !own.Contains(r) && own.Any(o => Ends(o).Any(a => Ends(r).Any(b => a.DistanceTo(b) < Snap)))).ToList();
            if (more.Count == 0) break;
            own.UnionWith(more);
        }
        return own.SelectMany(r => new[] { (r.Line[0], AccessWalks.Along(r.Line, 10).At), (r.Line[^1], AccessWalks.Along(Enumerable.Reverse(r.Line).ToList(), 10).At) }).ToList();

        static SitePoint[] Ends(AccessRoad r) => [r.Line[0], r.Line[^1]];
    }

    /// <summary>The last sign to a destination: beside the road that goes in or passes it, a little before, its arrow to the side it lies on.</summary>
    private void AtEntrance(List<Edge> way, RouteGoal g, IReadOnlyList<SitePoint> keepClear)
    {
        var e = way[^1];
        double enter = double.MaxValue;
        SitePoint? inside = null;
        if (g.Area != null && _gates.Where(o => Reaches(e, o.At)).OrderBy(o => KerbPlan.Project(e.Line, o.At, out _)).ToList() is { Count: > 0 } gates)
            (enter, inside) = (KerbPlan.Project(e.Line, gates[0].At, out _), gates[0].In);
        else
        {
            double Far(SitePoint p) => g.Area is not { } a ? SiteGeometry.NearestOnLine(g.Kerb!.Line, p).Distance : SiteGeometry.InRing(a, p) ? 0 : SiteGeometry.NearestOnRing(a, p).Distance;
            // where it first comes as near as it ever does
            var steps = LandsideRules.Every(e.Line, 1).ToList();
            double least = steps.Min(Far);
            enter = KerbPlan.Project(e.Line, steps.First(p => Far(p) <= least + 1), out _);
            if (g.Area is { } area && least > 0) inside = SiteGeometry.NearestOnRing(area, AccessWalks.Along(e.Line, enter).At).At;
        }
        var (at, heading) = AccessWalks.Along(e.Line, enter);
        double side = inside is { } p ? SiteGeometry.Cross(SitePoint.Dir(heading), p - at) : 0;
        var arrow = Math.Abs(side) < 1 ? RouteTurn.Straight : side < 0 ? RouteTurn.Right : RouteTurn.Left;
        // (one that says so already, from the junction just before)
        if (arrow == RouteTurn.Straight && Signs.Any(s => s.For.Contains(g) && s.Speaks.DistanceTo(e.Line[0]) < 40)) return;
        foreach (double back in new[] { 12.0, 8, 18, 25, 35, 4, 45, 60 })
        {
            // (on the road before, where that is plainly the one)
            var (on, s) = (e, enter - back);
            if (s < 2 && way.Count > 1) (on, s) = (way[^2], way[^2].Length + s);
            if (s < 2 || on != e && Unsigned(on) != e) continue;
            var (road, drives) = AccessWalks.Along(on.Line, s);
            if (g.Kind == RouteGoalKind.CarPark && Signs.Find(o => !o.Through && o.For.All(f => f.Kind == RouteGoalKind.CarPark) && o.For.Count < 3 && o.Turn == arrow && Passed(on, o) && o.Speaks.DistanceTo(at) < 5) is { } same)
            {
                if (!same.For.Contains(g)) same.For.Add(g);
                return;
            }
            if (Foot(on, s, keepClear) is not { } foot) continue;
            Signs.Add(new RouteSign(foot, road, drives, at, arrow, back, on.Road.Class, e.Road.Class, false) { For = [g] });
            return;
        }
    }

    // ---- the graph ------------------------------------------------------------------------------

    /// <summary>The roads cut where another ends on them with no junction paved there, and those ends led to the cut.</summary>
    private static List<AccessRoad> Stitched(IReadOnlyList<AccessRoad> all, IReadOnlyList<AccessJunction> junctions)
    {
        var roads = all.Where(r => r.Drivable && !r.Restricted && r.Line.Count > 1).ToList();
        var boxes = roads.ConvertAll(r => (X0: r.Line.Min(p => p.X), X1: r.Line.Max(p => p.X), Y0: r.Line.Min(p => p.Y), Y1: r.Line.Max(p => p.Y)));
        var cuts = new Dictionary<int, List<double>>();
        var lines = roads.ConvertAll(r => r.Line.ToList());
        for (int i = 0; i < roads.Count; i++)
            foreach (bool first in new[] { true, false })
            {
                var end = first ? roads[i].Line[0] : roads[i].Line[^1];
                (int Road, double S, SitePoint At, double Far)? hit = null;
                for (int k = 0; k < roads.Count; k++)
                {
                    double reach = roads[k].Width / 2 + 1.5;
                    var b = boxes[k];
                    if (k == i || roads[k].Layer != roads[i].Layer || end.X < b.X0 - reach || end.X > b.X1 + reach || end.Y < b.Y0 - reach || end.Y > b.Y1 + reach) continue;
                    double s = KerbPlan.Project(roads[k].Line, end, out double off);
                    if (off > reach || off >= (hit?.Far ?? double.MaxValue)) continue;
                    // (its own end: the nodes join those)
                    if (end.DistanceTo(roads[k].Line[0]) < Snap || end.DistanceTo(roads[k].Line[^1]) < Snap) { hit = null; break; }
                    if (s < 0.5 || s > SiteGeometry.Length(roads[k].Line) - 0.5) continue;
                    hit = (k, s, AccessWalks.Along(roads[k].Line, s).At, off);
                }
                if (hit is not { } h || junctions.Any(j => Holds(j, end))) continue;
                if (!cuts.TryGetValue(h.Road, out var list)) cuts[h.Road] = list = [];
                list.Add(h.S);
                if (h.Far > 0.01) lines[i].Insert(first ? 0 : lines[i].Count, h.At);
            }
        var made = new List<AccessRoad>();
        for (int i = 0; i < roads.Count; i++)
        {
            if (!cuts.TryGetValue(i, out var at)) { made.Add(roads[i] with { Line = lines[i] }); continue; }
            // (lengths along the road as it was: a point put before its first one moves them)
            double moved = lines[i][0] == roads[i].Line[0] ? 0 : lines[i][0].DistanceTo(roads[i].Line[0]);
            var piece = new List<SitePoint> { lines[i][0] };
            var stops = new Queue<double>(at.Select(s => s + moved).Distinct().Order());
            double done = 0;
            for (int k = 1; k < lines[i].Count; k++)
            {
                double d = lines[i][k].DistanceTo(lines[i][k - 1]);
                while (stops.TryPeek(out double s) && s <= done + d)
                {
                    stops.Dequeue();
                    var p = AccessWalks.Along(lines[i], s).At;
                    if (piece[^1].DistanceTo(p) < 0.01 && piece.Count == 1) continue;
                    piece.Add(p);
                    made.Add(roads[i] with { Line = piece });
                    piece = [p];
                }
                if (piece[^1].DistanceTo(lines[i][k]) > 0.01) piece.Add(lines[i][k]);
                done += d;
            }
            if (piece.Count > 1) made.Add(roads[i] with { Line = piece });
        }
        return made;
    }

    /// <summary>Whether a road that ends here ends at the junction.</summary>
    private static bool Holds(AccessJunction j, SitePoint end) => j.At.DistanceTo(end) <= j.Radius + JunctionReach && j.From(end) <= JunctionReach;

    private void Join(IReadOnlyList<AccessRoad> roads, IReadOnlyList<AccessJunction> junctions)
    {
        var cells = new Dictionary<(int, int), List<int>>();
        var layerOf = new List<int>();
        int New(SitePoint p, int layer)
        {
            _nodes.Add(p); _out.Add([]); _in.Add([]); layerOf.Add(layer);
            return _nodes.Count - 1;
        }
        var big = new Dictionary<(int, int), List<(AccessJunction J, int Node)>>();
        foreach (var j in junctions)
        {
            int node = New(j.At, j.Layer);
            double r = j.Radius + JunctionReach;
            for (int x = (int)Math.Floor((j.At.X - r) / 40); x <= (int)Math.Floor((j.At.X + r) / 40); x++)
                for (int y = (int)Math.Floor((j.At.Y - r) / 40); y <= (int)Math.Floor((j.At.Y + r) / 40); y++)
                {
                    if (!big.TryGetValue((x, y), out var list)) big[(x, y)] = list = [];
                    list.Add((j, node));
                }
        }
        int Node(SitePoint p, int layer)
        {
            if (big.TryGetValue(((int)Math.Floor(p.X / 40), (int)Math.Floor(p.Y / 40)), out var near))
            {
                var hits = near.Where(n => Holds(n.J, p)).OrderBy(n => n.J.Layer == layer ? 0 : 1).ThenBy(n => n.J.Misfit(p)).ThenBy(n => n.Node).ToList();
                if (hits.Count > 0) return hits[0].Node;
            }
            var c = ((int)Math.Floor(p.X / 4), (int)Math.Floor(p.Y / 4));
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    if (cells.TryGetValue((c.Item1 + dx, c.Item2 + dy), out var list))
                        foreach (int k in list)
                            if (_nodes[k].DistanceTo(p) <= Snap) return k;
            int made = New(p, layer);
            if (!cells.TryGetValue(c, out var mine)) cells[c] = mine = [];
            mine.Add(made);
            return made;
        }
        foreach (var r in roads)
        {
            if (!r.Drivable || r.Restricted || r.Line.Count < 2) continue;
            var line = r.Line.ToList();
            int a = Node(line[0], r.Layer), b = Node(line[^1], r.Layer);
            double length = SiteGeometry.Length(line);
            // (a stub inside a junction)
            if (a == b && length < 30) continue;
            Edge Way(List<SitePoint> l, int from, int to) => new(_asked, Goals.Count, l) { Road = r, From = from, To = to, Length = length, Cost = length / Speed(r.Class) + 1 };
            Edge? there = r.OneWay >= 0 ? Way(line, a, b) : null, back = r.OneWay <= 0 ? Way(Enumerable.Reverse(line).ToList(), b, a) : null;
            if (there != null) { there.Back = back; _out[a].Add(there); _in[b].Add(there); }
            if (back != null) { back.Back = there; _out[b].Add(back); _in[a].Add(back); }
        }
    }

    /// <summary>
    /// The quickest way to the kerb from the end of every road, searched from the kerb against the traffic. From road to road, not from
    /// junction to junction: nobody turns back where a road was only cut (a leaf's edge), nor drives in at the kerb's far end to do so.
    /// </summary>
    private void Search(SiteKerb kerb, bool quiet = false)
    {
        var goals = new List<Edge>();
        foreach (double reach in KerbReach)
        {
            goals = Along(kerb, reach);
            if (goals.Count > 0) break;
        }
        if (goals.Count == 0 && !quiet) Notes.Add("the kerb lies on no road");
        SearchFrom(goals);
    }

    /// <summary>
    /// How far beside a kerb the road that serves it may lie, metres: the first that finds one. The kerb and the road are two surveys', up to
    /// 20 m apart where a forecourt is wide (#3096).
    /// </summary>
    private static readonly double[] KerbReach = [6, 12, 25];
    /// <summary>A road turned more than this from the kerb crosses it, degrees; and one this much further off than the nearest is another street, metres.</summary>
    private const double KerbTurn = 35, KerbNext = 3;

    /// <summary>The edges that run along a kerb within some metres of it, driven as the kerb is; a stub that only crosses it is none.</summary>
    private List<Edge> Along(SiteKerb kerb, double reach)
    {
        // (step by step: the road may be cut anywhere along it)
        var line = LandsideRules.Every(kerb.Line, 4).ToList();
        double heading = line[0].HeadingTo(line[^1]);
        var found = new List<(Edge Edge, double Off)>();
        foreach (var e in _out.SelectMany(o => o))
        {
            if (e.Road.Layer != kerb.Layer) continue;
            int on = 0;
            double off = 0;
            foreach (var p in line)
            {
                if (!e.May(p, reach)) continue;
                double s = KerbPlan.Project(e.Line, p, out double far);
                if (far >= reach) continue;
                double turn = SiteGeometry.AngleBetween(AccessWalks.Along(e.Line, s).Heading, AccessWalks.Along(kerb.Line, KerbPlan.Project(kerb.Line, p, out _)).Heading);
                if (Math.Min(turn, 180 - turn) > KerbTurn) continue;
                (on, off) = (on + 1, off + far);
            }
            if (on < 2 && on < line.Count) continue;
            var (a, b) = (KerbPlan.Project(e.Line, line[0], out _), KerbPlan.Project(e.Line, line[^1], out _));
            // (against the mapped way only where the road is driven no other: what the leaves say of a one-way street is what is driven)
            if (e.Back != null && (b < a || SiteGeometry.AngleBetween(heading, e.Line[0].HeadingTo(e.Line[^1])) > 120 && e.Length < 200)) continue;
            found.Add((e, off / on));
        }
        if (found.Count == 0) return [];
        double least = found.Min(f => f.Off);
        return found.Where(f => f.Off < KerbReach[0] || f.Off < least + KerbNext).Select(f => f.Edge).ToList();
    }

    private void SearchFrom(List<Edge> goals)
    {
        var queue = new PriorityQueue<Edge, (double, int)>();
        int order = 0;
        foreach (var e in goals)
        {
            (e.Kerb, e.Rest) = (true, 0);
            queue.Enqueue(e, (0, order++));
        }
        while (queue.TryDequeue(out var on, out var d))
        {
            if (d.Item1 > on.Rest) continue;
            // (arriving at the head of the kerb's road is arriving)
            double cost = on.Kerb ? 0 : on.Rest + on.Cost;
            if (cost > 1500) continue;
            foreach (var e in _in[on.From])
            {
                if (e == on.Back || cost >= e.Rest || Turns(e, on)) continue;
                (e.Rest, e.Next) = (cost, on);
                queue.Enqueue(e, (cost, order++));
            }
        }
    }

    /// <summary>Whether the way on turns round over links of a few metres and back by the same road: nobody does where they would not at one junction.</summary>
    private static bool Turns(Edge e, Edge on)
    {
        const double links = 6;
        if (e.Back == null) return false;
        double run = 0;
        for (var o = on; o is { Kerb: false } && (run += o.Length) < links; o = o.Next) if (o.Next == e.Back) return true;
        return false;
    }

    /// <summary>In words, how far back from the kerb the roads could be followed: for the log, where a way in is cut.</summary>
    private string EndsOfSearch()
    {
        var known = _out.SelectMany(o => o).Where(e => e.Rest < double.MaxValue).ToList();
        var ends = known.Where(e => _in[e.From].All(i => i == e.Back)).OrderBy(e => e.Rest).Select(e => $"{_nodes[e.From]} {e.Road.Class}").Take(6);
        return $"{known.Count} roads do, that begin at {string.Join(", ", ends)}";
    }

    // ---- the ways in ----------------------------------------------------------------------------

    /// <summary>
    /// Where the ways in begin: every edge that leaves a large road for a smaller one towards the airport, with the stretch of the
    /// large road before it. Of several that go on alike, the nearest few.
    /// </summary>
    private List<Edge> Gateways()
    {
        var starts = new List<(Edge Large, double Cost)>();
        foreach (var e in _out.SelectMany(o => o))
        {
            if (!Large(e.Road.Class) || e.Next is not { } on || Large(on.Road.Class) && !(Fast(e.Road.Class) && !Fast(on.Road.Class))) continue;
            // (whoever comes back by the road they were on was driving away from the airport)
            // (nor past the turning: where this road begins, another is the better way)
            if (_out[e.From].Any(o => o != e && o.Rest + o.Cost < e.Rest + e.Cost - 1)) continue;
            var way = Way(e);
            if (way.Count == 0 || way.Any(w => w.Back != null && way.Contains(w.Back))) continue;
            starts.Add((e, e.Rest));
        }
        // each kind of large road for itself: the motorway's way in may be long after the main road's
        var list = new List<Edge>();
        foreach (bool fast in new[] { true, false })
        {
            var kind = starts.Where(s => Fast(s.Large.Road.Class) == fast).OrderBy(s => s.Cost).ThenBy(s => s.Large.Line[0].X).ThenBy(s => s.Large.Line[0].Y).ToList();
            if (kind.Count > 0) list.AddRange(kind.Where(s => s.Cost <= kind[0].Cost + 150).Take(fast ? 4 : 6).SelectMany(s => Signable(s.Large, 0)).Distinct());
        }
        return list;
    }

    /// <summary>A stretch between two junctions close together has no room for the way in's first sign: the large roads that come to it have; with none, nobody begins there.</summary>
    private IEnumerable<Edge> Signable(Edge e, int deep)
    {
        if (e.Length >= Close || deep > 4) return [e];
        return _in[e.From].Where(p => p != e.Back && p.Next == e && Large(p.Road.Class)).SelectMany(p => Signable(p, deep + 1));
    }

    private List<Edge> Way(Edge start)
    {
        var list = new List<Edge> { start };
        if (start.Kerb && _asked.Goal > 0) return list;
        for (var e = start.Next; e != null && list.Count < 400; e = e.Next)
        {
            list.Add(e);
            if (e.Kerb) return list;
        }
        return [];
    }

    /// <summary>The road a driver came by, as far back as it is plainly the one before.</summary>
    private List<Edge> Before(Edge e, double metres)
    {
        var list = new List<Edge>();
        for (double far = e.Length; far < metres && Came(e) is { } b && !list.Contains(b); far += b.Length) list.Insert(0, e = b);
        return list;
    }

    private Edge? Came(Edge e)
    {
        var into = _in[e.From].Where(p => p != e.Back && p.Road.Class == e.Road.Class && Unsigned(p) == e).ToList();
        return into.Count == 1 ? into[0] : null;
    }

    // ---- signs ----------------------------------------------------------------------------------

    public static RouteTurn TurnOf(double from, double to)
    {
        double d = ((to - from) % 360 + 540) % 360 - 180;
        double a = Math.Abs(d);
        return a < 20 ? RouteTurn.Straight : a > 155 ? RouteTurn.Back : a < 55 ? d < 0 ? RouteTurn.HalfLeft : RouteTurn.HalfRight : d < 0 ? RouteTurn.Left : RouteTurn.Right;
    }

    /// <summary>The way a line is driven at its start or its end, over some metres.</summary>
    private static double HeadingAt(List<SitePoint> line, bool end)
    {
        double len = SiteGeometry.Length(line), arm = Math.Min(15, len / 2);
        return end ? AccessWalks.Along(line, len - arm).At.HeadingTo(line[^1]) : line[0].HeadingTo(AccessWalks.Along(line, arm).At);
    }

    /// <summary>The arrow for one of the ways on: two that lie alike (a motorway and its exit) are told apart by which is further round.</summary>
    private RouteTurn TurnAt(Edge from, Edge on, double span = 0)
    {
        // (where the arrow that says it best would be read as another way out, the next best that is read right)
        var best = ToldApart(from, on, span);
        double mine = ((HeadingAt(on.Line, false) - HeadingAt(from.Line, true)) % 360 + 540) % 360 - 180;
        // an arrow down over a road means its lane, not a turn: a sharp turn is signed by its side where that is read as meant (#2937)
        if (best == RouteTurn.Back && (mine < 0 ? RouteTurn.Left : RouteTurn.Right) is var side && Read(from, side, span) == on) return side;
        return Enum.GetValues<RouteTurn>().OrderBy(t => t == best ? 0 : 1).ThenBy(t => SiteGeometry.AngleBetween(Degrees(t), mine))
            .Where(t => t == best || SiteGeometry.AngleBetween(Degrees(t), mine) < 60).Where(t => Read(from, t, span) == on).DefaultIfEmpty(best).First();
    }

    private static double Degrees(RouteTurn t) => t switch { RouteTurn.HalfLeft => -45, RouteTurn.HalfRight => 45, RouteTurn.Left => -90, RouteTurn.Right => 90, RouteTurn.Back => 180, _ => 0 };

    /// <summary>The way a driver takes who read an arrow: the one that lies most as it points.</summary>
    private Edge? Read(Edge from, RouteTurn turn, double span)
    {
        double heading = HeadingAt(from.Line, true) + Degrees(turn);
        return (span > 0 ? Exits(from, span) : _out[from.To].Where(o => o != from.Back)).OrderBy(o => SiteGeometry.AngleBetween(heading, HeadingAt(o.Line, false))).ThenBy(o => o.Road.Class).FirstOrDefault();
    }

    private RouteTurn ToldApart(Edge from, Edge on, double span)
    {
        double heading = HeadingAt(from.Line, true);
        double Round(Edge e) => ((HeadingAt(e.Line, false) - heading) % 360 + 540) % 360 - 180;
        double mine = Round(on);
        var turn = TurnOf(0, mine);
        foreach (var o in span > 0 ? Exits(from, span) : _out[from.To])
        {
            if (o == on || o == from.Back || TurnOf(0, Round(o)) != turn) continue;
            double other = Round(o);
            bool sharper = Math.Abs(mine) > Math.Abs(other);
            turn = turn switch
            {
                RouteTurn.Straight when sharper || Fast(o.Road.Class) && !Fast(on.Road.Class) => mine > other ? RouteTurn.HalfRight : RouteTurn.HalfLeft,
                RouteTurn.HalfRight when sharper => RouteTurn.Right,
                RouteTurn.HalfLeft when sharper => RouteTurn.Left,
                RouteTurn.Right when !sharper => RouteTurn.HalfRight,
                RouteTurn.Left when !sharper => RouteTurn.HalfLeft,
                _ => turn,
            };
            break;
        }
        return turn;
    }

    /// <summary>The ways out of junctions so close together that they are one (<see cref="Close"/>), for who comes by a road.</summary>
    private List<Edge> Exits(Edge from, double span)
    {
        var (exits, seen) = (new List<Edge>(), new HashSet<int> { from.To });
        var next = new Queue<Edge>(_out[from.To].Where(e => e != from.Back));
        while (next.TryDequeue(out var e))
        {
            if (e.Length >= span || e.Kerb) { if (e != from.Back) exits.Add(e); continue; }
            if (!seen.Add(e.To)) continue;
            foreach (var o in _out[e.To]) if (o != e.Back) next.Enqueue(o);
        }
        return exits;
    }

    /// <summary>What a driver who is told nothing takes: the straightest way on, the larger road of two alike.</summary>
    private Edge? Unsigned(Edge from)
    {
        double heading = HeadingAt(from.Line, true);
        return _out[from.To].Where(e => e != from.Back).OrderBy(e => SiteGeometry.AngleBetween(heading, HeadingAt(e.Line, false)) + (e.Road.Class > from.Road.Class ? 15 : 0)).FirstOrDefault();
    }

    /// <param name="begin">Where on the ways the first sign is due: before that others lead there.</param>
    private void PutSigns(List<List<Edge>> ways, IReadOnlyList<SitePoint> keepClear, int begin = 0)
    {
        var goal = Goals[_asked.Goal];
        var done = new HashSet<Edge>();
        // (the signs before a junction, by the road that comes to it; and the roads too short for one)
        var before = new Dictionary<Edge, List<RouteSign>>();
        var tight = new HashSet<Edge>();
        foreach (var way in ways)
        {
            double since = Confirm;
            for (int i = begin; i + 1 < way.Count; i++)
            {
                int here = i;
                var (e, on) = (way[i], way[i + 1]);
                since += e.Length;
                int others = _out[e.To].Count(o => o != e.Back && o != on);
                if (others == 0) continue;
                bool leaves = Fast(e.Road.Class) && !Fast(on.Road.Class);
                // told where it is not the way anybody would take, at every large crossing, and now and then
                bool must = i == begin || leaves || Unsigned(e) != on || Large(e.Road.Class) && others > 1 || since > Confirm;
                if (!must) continue;
                if (tight.Contains(e)) { if (Through(way, ref i)) since = 0; continue; }
                if (!done.Add(e)) { since = 0; continue; }
                // (another way in had it already; or a board that points there takes one word more, or one more board)
                if (begin > 0 || _asked.Goal > 0)
                {
                    // (it may stand on the road before this one)
                    if (Signs.Any(s => s.For.Contains(goal) && s.Speaks == _nodes[e.To] && Enumerable.Range(0, Math.Min(here + 1, 12)).Any(k => Passed(way[here - k], s)))) { since = 0; continue; }
                    // (that post may stand on the road before this one too: a second one behind it would be hidden, #3386)
                    if (Enumerable.Range(0, _share ? Math.Min(here + 1, 12) : 1).Any(k => Beside(e, on, goal, leaves, stands: way[here - k])) || Fast(e.Road.Class) && Aboard(way, here, on, goal)) { since = 0; continue; }
                }
                // (a motorway's, a while before; and once more where the ramp leaves)
                double[] metres = leaves ? [400, 60] : [e.Road.Class == RoadClass.Major ? 70 : e.Road.Class == RoadClass.Road ? 40 : 22];
                foreach (double b in metres)
                    if (Place(way, i, b, on, leaves, keepClear) is { } sign) { Signs.Add(sign); before.TryAdd(e, []); before[e].Add(sign); since = 0; }
                if (since > 0 && e.Length < _close && tight.Add(e) && Through(way, ref i)) since = 0;
                // (a post before the last road, a bridge say, takes a board all the same)
                for (int k = 1; since > 0 && _asked.Goal > 0 && k <= Math.Min(here, 12); k++)
                    if (Beside(e, on, goal, leaves, stands: way[here - k])) since = 0;
                if (since > 0) Notes.Add($"no room for the sign at {_nodes[e.To]}, off {e.Road.Class} of {e.Length:F0} m: {string.Join(", ", _why.Distinct())}");
            }
        }

        // One sign for junctions close together, before the first of them, instead of those that spoke of each. The way goes on behind them.
        bool Through(List<Edge> way, ref int i)
        {
            int first = i, last = i + 1;
            while (first > 0 && way[first].Length < _close) first--;
            while (last + 1 < way.Count && way[last].Length < _close) last++;
            var from = way[first];
            var had = before.GetValueOrDefault(from) ?? [];
            if (_asked.Goal > 0 && !had.Any(s => s.Through))
            {
                // (on the post of whoever is told the same from here)
                // (it may stand on a road before this one, #3386: Geneva had one P11 for every way in, eight in a row)
                var come = Enumerable.Range(0, Math.Min(first + 1, 12)).Select(k => way[first - k]).ToList();
                bool named = Signs.Any(s => s.Span == _close && s.For.Contains(goal) && s.Speaks == _nodes[from.To] && come.Any(e => Passed(e, s)));
                if (named || come.Any(e => Beside(from, way[last], goal, Fast(from.Road.Class) && !Fast(way[last].Road.Class), _close, stands: e)))
                {
                    foreach (var s in had) s.For.Remove(goal);
                    Signs.RemoveAll(s => s.For.Count == 0);
                    i = last - 1;
                    return true;
                }
            }
            if (!had.Any(s => s.Through))
            {
                Signs.RemoveAll(had.Contains);
                double metres = from.Road.Class == RoadClass.Major ? 70 : from.Road.Class == RoadClass.Road ? 40 : 22;
                bool leaves = Fast(from.Road.Class) && !Fast(way[last].Road.Class);
                if (Place(way, first, leaves ? 60 : metres, way[last], leaves, keepClear, _close) is not { } sign) { Signs.AddRange(had); return false; }
                Signs.Add(sign);
                before[from] = [sign];
                done.Add(from);
            }
            i = last - 1;
            return true;
        }
    }

    /// <summary>Two signs stand this far apart, metres, on whatever roads; along one road much further (<see cref="InARow"/>).</summary>
    private const double Apart = 12;
    /// <summary>A driver reads one board in this time before the next stands free of it, seconds (#3386).</summary>
    private const double Reading = 2;
    /// <summary>How far a sign along the same road stands behind the one before it, metres: read one after the other at the road's speed.</summary>
    public static double InARow(RoadClass on) => Math.Max(Apart, Speed(on) * Reading);
    private readonly IReadOnlyList<AccessPaving> _paving;
    private readonly List<(AccessRoad Road, SitePoint Low, SitePoint High)> _drawn;
    private readonly IReadOnlyList<AccessJunction> _junctions;
    private readonly int _letters;
    private readonly AccessSight _sight;
    /// <summary>What the view of a board has to be for a place to be taken: clear first, then with trees before it, at last any.</summary>
    private View _seen;
    /// <summary>The same for the signs being put, and which junctions are one to them (<see cref="Close"/>).</summary>
    private double _room = Apart, _close = Close;
    /// <summary>Whether a board goes on any post before its junction, not only on one along the last road.</summary>
    private bool _share;

    /// <summary>What was in the way of the last sign tried.</summary>
    private readonly List<string> _why = [];

    /// <summary>Where a sign is tried, metres from where it is best; then step by step, for the few metres free between two bridges.</summary>
    private static readonly double[] Shifts = [0, -8, 8, -15, 15, -25, 25, -35, -45, -55, 40, 60, 90, .. Enumerable.Range(0, 28).Select(k => 5.0 * k)];

    /// <summary>Beside the road, so far before the end of an edge: nearer or further where a bridge, a tunnel or another sign is in the way.</summary>
    private RouteSign? Place(List<Edge> way, int at, double before, Edge on, bool leaves, IReadOnlyList<SitePoint> keepClear, double span = 0)
    {
        _why.Clear();
        for (_seen = View.Clear; _seen > View.Hidden; _seen--)
            if (Placed(way, at, before, on, leaves, keepClear, span) is { } open) return open;
        return Placed(way, at, before, on, leaves, keepClear, span);
    }

    private RouteSign? Placed(List<Edge> way, int at, double before, Edge on, bool leaves, IReadOnlyList<SitePoint> keepClear, double span)
    {
        var node = way[at];
        var turn = TurnAt(node, on, span);
        // before a junction where others join the way in, they would not pass it: only where there is no room behind that
        foreach (bool early in new[] { false, true })
        foreach (double shift in Shifts)
        {
            double back = before + shift;
            if (back < 6) continue;
            // up the road the driver came by, as long as it is plainly the one before
            var (e, rest) = (node, back);
            bool joined = false;
            for (int hops = 0; rest > e.Length - 4 && hops < 12; hops++)
            {
                rest -= e.Length;
                // (where the way in comes by another road, a sign on this one would not be passed)
                if (Came(e) is not { } b || at - hops > 0 && way[at - hops - 1] != b) { rest = double.MaxValue; break; }
                joined |= _in[e.From].Count(p => p != e.Back && p.Next == e) > 1;
                e = b;
            }
            if (rest > e.Length - 4) { _why.Add("the road before is not plain"); continue; }
            if (joined != early) continue;
            var road = e.Road;
            if (Foot(e, e.Length - rest, keepClear) is not { } foot) continue;
            var (p, heading) = AccessWalks.Along(e.Line, e.Length - rest);
            return new RouteSign(foot, p, heading, _nodes[node.To], turn, back, road.Class, on.Road.Class, leaves, span) { For = [Goals[_asked.Goal]], Lift = Lift(foot, p) };
        }
        return null;
    }

    /// <summary>
    /// A sign to another destination where one stands before this junction already: another car park the same way shares its board, anything
    /// else gets a board of its own on that post.
    /// </summary>
    /// <param name="stands">The road its post stands by, where that is not <paramref name="e"/> but one driven before it.</param>
    private bool Beside(Edge e, Edge on, RouteGoal goal, bool leaves, double span = 0, Edge? stands = null)
    {
        var turn = TurnAt(e, on, span);
        var there = Signs.Where(s => !Fast(s.On) && s.Speaks == _nodes[e.To] && Passed(stands ?? e, s)).ToList();
        if (leaves || there.Count == 0) return false;
        if (goal.Kind == RouteGoalKind.CarPark && there.Find(s => s.Turn == turn && s.Span == span && s.For.Count < Words && s.For.All(f => f.Kind == RouteGoalKind.CarPark)) is { } same)
        {
            same.For.Add(goal);
            return true;
        }
        var post = there[0];
        int over = Signs.Count(s => s.At == post.At);
        if (over >= Boards) return false;
        Signs.Add(post with { Turn = turn, Onto = on.Road.Class, Over = over, Span = span, For = [goal] });
        return true;
    }

    /// <summary>
    /// The same before a motorway's exit (#3386), where a junction is told twice: every post on the way there takes the words, or none does.
    /// Boards of their own would stand in a row at a distance nobody reads them from.
    /// </summary>
    private bool Aboard(List<Edge> way, int here, Edge on, RouteGoal goal)
    {
        var turn = TurnAt(way[here], on);
        var posts = Signs.Where(s => s.Over == 0 && Fast(s.On) && s.Speaks == _nodes[way[here].To] && Enumerable.Range(0, Math.Min(here + 1, 12)).Any(k => Passed(way[here - k], s))).ToList();
        if (posts.Count == 0) return false;
        var plans = posts.ConvertAll(post =>
        {
            var there = Signs.Where(s => s.At == post.At).ToList();
            var same = goal.Kind != RouteGoalKind.CarPark ? null : there.Find(s => s.Turn == turn && s.Span == 0 && s.For.Count < Words && s.For.All(f => f.Kind == RouteGoalKind.CarPark));
            return (Post: post, There: there.Count, Same: same);
        });
        if (plans.Any(p => p.Same == null && p.There >= Boards)) return false;
        foreach (var (post, there, same) in plans)
            if (same != null) same.For.Add(goal);
            else Signs.Add(post with { Turn = turn, Onto = on.Road.Class, Over = there, For = [goal] });
        return true;
    }

    /// <summary>How many boards one post carries, and how many car parks one board.</summary>
    private const int Boards = 3, Words = 3;

    /// <summary>Whether a sign stands beside this very road, for who drives it this way.</summary>
    private static bool Passed(Edge e, RouteSign s) => e.May(s.OnRoad, 1) && SiteGeometry.NearestOnLine(e.Line, s.OnRoad).Distance < 0.05
        && SiteGeometry.AngleBetween(s.Drives, AccessWalks.Along(e.Line, KerbPlan.Project(e.Line, s.OnRoad, out _)).Heading) < 30;

    /// <summary>No sign stands this close after a tight turn, metres; only where the way is not signed otherwise (<see cref="_swing"/>).</summary>
    public const double SwingOut = 12;
    private bool _swing;

    /// <summary>Whether who comes to a point of a road turned by more than 40 degrees in the last metres, at a junction or in a bend.</summary>
    private bool Swings(Edge e, double s)
    {
        double heading = AccessWalks.Along(e.Line, s).Heading;
        bool Turned(IReadOnlyList<SitePoint> line, double at, double back)
        {
            for (double b = 0; b <= back && at - b >= 0; b += 1) if (SiteGeometry.AngleBetween(AccessWalks.Along(line, at - b).Heading, heading) > 40) return true;
            return false;
        }
        return Turned(e.Line, s, SwingOut) || s < SwingOut && _in[e.From].Any(b => b != e.Back && b.Next == e && Turned(b.Line, Math.Max(0, b.Length - 0.1), SwingOut - s));
    }

    /// <summary>A board's edge and its posts stay this far off a road's, metres; and signs no further to either side than this stand in one row.</summary>
    private const double OffEdge = 0.3, RowWide = 8;

    /// <summary>The longest a board says on such a road: the airport's name on a motorway, else its word or a terminal's name.</summary>
    private int Letters(RoadClass on) => Math.Max(Fast(on) && _letters <= 34 ? _letters : 0, 11);

    /// <summary>What tells whether points near one place lie on paving: a road's, a lane's beside it, a junction's.</summary>
    private Func<SitePoint, bool> PavedNear(int layer, SitePoint near)
    {
        const double reach = 30;
        var junctions = _junctions.Where(j => j.Layer == layer && j.At.DistanceTo(near) < j.Radius + reach).ToList();
        var lanes = _paving.Where(a => a.Layer == layer && a.Ring.Any(c => c.DistanceTo(near) < reach)).ToList();
        // (every road that is drawn, also those nobody is sent along)
        var roads = _drawn.Where(r => r.Road.Layer == layer && near.X > r.Low.X - reach && near.X < r.High.X + reach && near.Y > r.Low.Y - reach && near.Y < r.High.Y + reach).ToList();
        return q => junctions.Any(j => j.From(q) < OffEdge) || lanes.Any(a => SiteGeometry.InRing(a.Ring, q) || SiteGeometry.NearestOnRing(a.Ring, q).Distance < OffEdge)
            || roads.Any(o => SiteGeometry.NearestOnLine(o.Road.Line, q).Distance < o.Road.Width / 2 + OffEdge / 3);
    }

    /// <summary>Where a sign's foot is beside a road, so far along it; null, and why, where something is in the way.</summary>
    private SitePoint? Foot(Edge e, double s, IReadOnlyList<SitePoint> keepClear)
    {
        var road = e.Road;
        if (road.Tunnel || road.Bridge) { _why.Add("a bridge or tunnel"); return null; }
        // (a car swings wide out of a tight turn: a post there is driven into)
        bool swings = Swings(e, s);
        if (!_swing && swings) { _why.Add("a tight turn just before"); return null; }
        var (p, heading) = AccessWalks.Along(e.Line, s);
        bool drawn = e.Line[0] == road.Line[0];
        // over a sidewalk rather than behind it: the houses there stand up to its edge, and one would hide the board from the lane
        double walk = drawn ? road.WalkRight : road.WalkLeft;
        // (a car does not keep to the middle of a lane of its own width, and least behind a bend)
        double off = Math.Max(road.Width, 3.5) / 2 + (swings ? 1.5 : 0) + (Fast(road.Class) ? walk + 2.2 : walk > 0 ? Math.Min(walk + 0.9, 1.5) : 0.9);
        // no post on any paving, its own road's and an exit's lane included, and the board over none: as far out as it takes (#3386)
        float wide = RoadBoard.Width(road.Class, Letters(road.Class)), legs = RoadBoard.Legs(wide);
        off = Math.Max(off, Math.Max(road.Width, 3.5) / 2 + wide / 2 + OffEdge);
        var across = SitePoint.Dir(heading + 90);
        double most = off + (Fast(road.Class) ? 8 : 3);
        var paved = PavedNear(road.Layer, p);
        double[] stands = [-wide / 2, -legs, 0, legs, wide / 2];
        while (off <= most && stands.Any(x => paved(p + across * (off + x)))) off += 0.5;
        if (off > most) { _why.Add("paving"); return null; }
        var foot = p + across * off;
        // (one behind another hides the next: they are read one by one, at the road's speed)
        var ahead = SitePoint.Dir(heading);
        double row = InARow(road.Class) * _room / Apart;
        if (Signs.Any(o => SiteGeometry.AngleBetween(o.Drives, heading) < 40 && o.At - foot is var to && Math.Abs(SiteGeometry.Cross(ahead, to)) < RowWide && to.DistanceTo(default) < row)) { _why.Add("another sign in the row"); return null; }
        if (Signs.Any(o => o.At.DistanceTo(foot) < _room) || keepClear.Any(k => k.DistanceTo(foot) < (Fast(road.Class) ? 45 : _room * 0.75))) { _why.Add("another sign or post"); return null; }
        // never on another road beside it
        if (_out.SelectMany(o => o).Any(o => o.May(foot, 30) && o.Road != road && o.Road.Layer == road.Layer && SiteGeometry.NearestOnLine(o.Line, foot).Distance < o.Road.Width / 2 + 0.6)) { _why.Add("another road"); return null; }
        if (_seen > View.Hidden && Seen(e, s, foot, across, wide) is var view && view < _seen) { _why.Add(view == View.Trees ? "a tree before it" : "a railing, a wall or a bank before it"); return null; }
        return foot;
    }

    /// <summary>A board's face is free to a driver from this far, metres, or from as far as signs along that road stand apart.</summary>
    private const double SeenFrom = 60;

    /// <summary>What is before a board: a railing, a wall or a bank; a tree only; nothing.</summary>
    public enum View { Hidden, Trees, Clear }

    /// <summary>Whether a sign's whole face is free of railings, walls and banks (#3386) and of trees (#3543) to who drives up to it.</summary>
    public View Seen(RouteSign sign) => _out.SelectMany(o => o).FirstOrDefault(e => Passed(e, sign)) is not { } e ? View.Clear
        : Seen(e, KerbPlan.Project(e.Line, sign.OnRoad, out _), sign.At, SitePoint.Dir(sign.Drives + 90), RoadBoard.Width(sign.On, Letters(sign.On)));

    /// <summary>How far below its road a sign's foot stands, on a bank or behind a wall, where that is known; its posts reach no higher than so much more.</summary>
    private double Lift(SitePoint foot, SitePoint onRoad)
    {
        double up = Math.Round(_sight.Ground(onRoad) - _sight.Ground(foot), 1);
        return up >= 0.3 ? Math.Min(up, 3) : 0;
    }

    /// <summary>How wide a sign's board may be, and how far its posts stand from its middle, metres.</summary>
    public (float Wide, float Legs) Size(RouteSign sign) => RoadBoard.Width(sign.On, Letters(sign.On)) is var wide ? (wide, RoadBoard.Legs(wide)) : default;

    /// <summary>The place some metres back along a road, as far as it is plainly the one driven.</summary>
    private (Edge On, double At)? Behind(Edge e, double s, double back)
    {
        double at = s - back;
        for (int hops = 0; at < 0 && hops < 12 && Came(e) is { } b; hops++) (e, at) = (b, at + b.Length);
        return at < 0 ? null : (e, at);
    }

    /// <summary>Where a driver is some metres before a sign, on the road they come along and not straight back from it: for pictures. Null where that is not plain.</summary>
    public SitePoint? Before(RouteSign sign, double back) => _out.SelectMany(o => o).FirstOrDefault(e => Passed(e, sign)) is { } e
        && Behind(e, KerbPlan.Project(e.Line, sign.OnRoad, out _), back) is var (on, at) ? AccessWalks.Along(on.Line, at).At : null;

    private View Seen(Edge e, double s, SitePoint foot, SitePoint across, double wide)
    {
        double ground = _sight.Ground(foot);
        if (double.IsNaN(ground)) return View.Clear;
        var view = View.Clear;
        double low = ground + Lift(foot, AccessWalks.Along(e.Line, s).At) + RoadBoard.Low(e.Road.Class), high = low + RoadBoard.Height(e.Road.Class), from = Math.Min(SeenFrom, InARow(e.Road.Class));
        var near = _sight.Screens.Where(w => SiteGeometry.Project(foot, w.A, w.B).At.DistanceTo(foot) < from + 10).ToList();
        for (int k = 1; k <= 4; k++)
        {
            if (Behind(e, s, from * k / 4) is not { } back) break;
            var (on, at) = back;
            if (on.Road.Bridge || on.Road.Tunnel) continue;
            var eye = AccessWalks.Along(on.Line, at).At;
            double up = _sight.Ground(eye) + AccessSight.Eye;
            if (double.IsNaN(up)) continue;
            var trees = view == View.Clear ? _sight.TreesBetween(eye, foot) : [];
            foreach (double x in new[] { -0.45, 0, 0.45 })
                foreach (double z in new[] { low + 0.1, high - 0.1 })
                {
                    var face = foot + across * (wide * x);
                    if (!_sight.Free(eye, up, face, z, near)) return View.Hidden;
                    if (view == View.Clear && !AccessSight.Past(eye, up, face, z, trees)) view = View.Trees;
                }
        }
        return view;
    }

    /// <summary>Where the last driver of <see cref="DriveBySigns"/> gave up.</summary>
    public SitePoint LostAt { get; private set; }
    /// <summary>The junctions that driver came through.</summary>
    public List<SitePoint> Driven { get; } = [];

    // ---- the proof ------------------------------------------------------------------------------

    /// <summary>
    /// A driver with no map: from the start of a signed way, taking what the last sign passed said at the next junction, and the straightest way on
    /// where none did. How far from the kerb's road they give up, 0 when they arrive. One bound for another destination follows the airport's
    /// signs until the first that names it, and from then on only those.
    /// </summary>
    public double DriveBySigns(int route, int goal = 0)
    {
        var (bound, parted) = (Goals[goal], false);
        _asked.Goal = goal;
        var e = _starts[route];
        // (what was read and not come to yet: a sign may stand before a side street that has nothing to do with it)
        var told = new List<RouteSign>();
        LostAt = default;
        Driven.Clear();
        for (int hops = 0; hops < 400; hops++)
        {
            foreach (var s in Signs)
                if ((s.For.Contains(bound) || !parted && s.For.Contains(Goals[0])) && Passed(e, s) && !told.Contains(s)) told.Add(s);
            if (e.Kerb) return 0;
            Driven.Add(_nodes[e.To]);
            if (Unsigned(e) is not { } on) break;
            var speak = told.FindAll(s => s.Speaks.DistanceTo(_nodes[e.To]) < 0.01);
            if ((speak.FindLast(s => s.For.Contains(bound)) ?? speak.LastOrDefault()) is { } here)
            {
                if (goal > 0 && here.For.Contains(bound)) (parted, told) = (true, told.FindAll(s => s.For.Contains(bound)));
                _asked.Goal = here.For.Contains(bound) ? goal : 0;
                on = Read(e, here.Turn, here.Span) ?? on;
                _asked.Goal = goal;
                told.RemoveAll(s => s.Speaks.DistanceTo(_nodes[e.To]) < 0.01);
            }
            e = on;
        }
        LostAt = _nodes[e.To];
        return Math.Max(1, LostAt.DistanceTo(goal == 0 ? Routes[route][^1] : bound.Kerb?.Line[0] ?? SiteGeometry.Centroid(bound.Area!)));
    }
}
