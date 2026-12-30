using System.Collections.Concurrent;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// A bridge end over a lower line (#3381): OSM sometimes ends a bridge right over the line it crosses (the 401's north
/// carriageway at London ends 5.6 m from the Talbot Spur's centreline), so its open end takes the cutting's ground and the
/// deck dives onto the track. Such an end takes the ground beyond the lower line instead, found along the approach that goes
/// on from it, and the approach's stretch across the line's band is raised to that height so deck and approach still meet.
/// The bridge's other ends are then looked at too: one that lies in a pit is raised out of it the same way (#3396: a deck raised
/// at one end only slopes into the other's pit). Every other line that meets a raised one follows, eased down at its class's grade.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>An open end lies over a lower line within the line's half width plus this, in plan.</summary>
    public const double EndOverMargin = 5;

    /// <summary>Past the band, the highest ground within this many metres along the approach is the ground beyond.</summary>
    public const double EndBeyondReach = 30;

    /// <summary>The ground beyond is the nearest point whose ground lies within this of the highest along that reach.</summary>
    public const double EndBeyondTop = 0.3;

    /// <summary>The approach must leave the lower line's band within this many metres of the end (else it runs along the line).</summary>
    public const double EndLeaveReach = 40;

    /// <summary>An end changes only when the ground beyond lies at least this much over the end's own (else it is only near a line).</summary>
    public const double EndMinRaise = 1.5;

    /// <summary>An eased line is back on its own ground within this many metres of the raised end, steeper than its class's grade if it must.</summary>
    public const double EndEaseReach = 100;

    /// <summary>Grades are compared over this many metres (the whole line where it is shorter).</summary>
    private const double EndGradeOver = 10;

    /// <summary>The steepest grade a raised bridge, its approaches and the lines eased from it may take where they were not steeper before.</summary>
    internal static double EndGrade(RoadClass cls) => cls switch
    {
        RoadClass.Railway => 0.04,
        RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp => 0.08,
        RoadClass.Path => 0.15,
        _ => 0.12,
    };

    /// <summary>A bridge end to raise: its position, its node, its own ground and the one it takes, the approach and its raised window.</summary>
    private sealed record EndRaise(int Deck, (double Lat, double Lon) At, long Node, double Own, double Ground, int Approach, RoadExtractor.Notch Window, string Why);

    /// <summary>The ends logged once a run (a line is cut into every frame that reaches it).</summary>
    private static readonly ConcurrentDictionary<(long Deck, long Node), bool> EndLogged = new();
    private static readonly ConcurrentDictionary<(long Line, long Node), bool> EaseLogged = new();

    /// <summary>
    /// The open ends over a lower line that passes under their bridge: the ground each takes instead of its own, by its position (as the structure graph
    /// carries it), and the raised windows of the approaches by their index in <paramref name="lines"/>. With <paramref name="decks"/> (#3514) a bridge
    /// on its fitted deck is left out, but for the lines that meet its ends, and an end the surface model confirms in its pit is raised.
    /// </summary>
    private static (Dictionary<(double Lat, double Lon), double> Ground, Dictionary<int, List<RoadExtractor.Notch>> Raised) DeckEnds<TTile>(
        List<Planar> lines, IRoadSpace<TTile> space, Dictionary<int, LidarBridge>? decks = null, bool quiet = false) where TTile : struct, IEquatable<TTile>
    {
        var ground = new Dictionary<(double, double), double>();
        var raised = new Dictionary<int, List<RoadExtractor.Notch>>();
        // the lines a structure end may lie over, and those that may go on from it, by the node they end at
        var lower = new List<int>();
        var byEnd = new Dictionary<long, List<int>>();
        for (int k = 0; k < lines.Count; k++)
        {
            var l = lines[k];
            if (l.P.IsStructure || l.X.Length < 2) continue;
            lower.Add(k);
            foreach (long r in (long[])[l.P.Refs[0], l.P.Refs[^1]])
            {
                if (!byEnd.TryGetValue(r, out var list)) byEnd[r] = list = new();
                list.Add(k);
            }
        }
        // the first rule: the open ends over a lower line
        var raises = new Dictionary<(double Lat, double Lon), EndRaise>();
        for (int di = 0; di < lines.Count; di++)
        {
            var deck = lines[di];
            if (!deck.P.IsStructure || (deck.P.Flags & RoadFlags.Bridge) == 0 || deck.X.Length < 2 || deck.P.Ends == null) continue;
            if (decks != null && decks.TryGetValue(di, out var known) && known.Rule == 1) continue;   // on its fitted deck
            foreach (int end in (int[])[0, 1])
            {
                int i = end == 0 ? 0 : deck.X.Length - 1;
                double lat = deck.P.Lat[i], lon = deck.P.Lon[i];
                if (!IsOpenEnd(deck.P.Ends[end], lat, lon)) continue;
                double ex = deck.X[i], ey = deck.Y[i];
                // the lower line it lies over: a lower layer, none of the bridge's nodes, passing under the bridge, within its band
                int under = -1; double band = 0;
                foreach (int k in lower)
                {
                    var l = lines[k];
                    if (l.P.Attr.Layer >= deck.P.Attr.Layer || Touches(l.P, deck.P)) continue;
                    double b = l.P.Width * 0.5 + EndOverMargin;
                    if (Distance(l, ex, ey) >= b || Crossing(l, deck) is null) continue;   // beside the bridge, not under it
                    under = k; band = b; break;
                }
                if (under < 0 || space.Ground.Sample(ex, ey) is not { } own) continue;
                long node = end == 0 ? deck.P.Refs[0] : deck.P.Refs[^1];
                if (!byEnd.TryGetValue(node, out var goOn)) continue;
                foreach (int a in goOn)
                {
                    var app = lines[a];
                    if (Touches(app.P, lines[under].P)) continue;   // the lower line itself, or one that joins it
                    bool atStart = app.P.Refs[0] == node;
                    if (Beyond(app, atStart, lines[under], band, space) is not { } beyond) continue;
                    var (m, g) = beyond;
                    if (g - own < EndMinRaise) break;
                    raises[(lat, lon)] = new EndRaise(di, (lat, lon), node, own, g, a, Level(app, atStart, m, g), $"over {lines[under].P.Uuid} ({lines[under].P.Cls})");
                    break;
                }
            }
        }
        // the ends in a pit the surface model confirms (#3514)
        var confirmed = new HashSet<(double Lat, double Lon)>();
        var fitted = new List<EndRaise>();
        if (decks != null)
            foreach (var (k, b) in decks)
            {
                var deck = lines[k];
                foreach (int end in (int[])[0, 1])
                {
                    var at = end == 0 ? (deck.P.Lat[0], deck.P.Lon[0]) : (deck.P.Lat[^1], deck.P.Lon[^1]);
                    long node = end == 0 ? deck.P.Refs[0] : deck.P.Refs[^1];
                    if (!b.Ends.TryGetValue(at, out double height)) continue;
                    if (b.Rule == 1)
                    {
                        if (space.Ground.Sample(end == 0 ? deck.X[0] : deck.X[^1], end == 0 ? deck.Y[0] : deck.Y[^1]) is { } own)
                            fitted.Add(new EndRaise(k, at, node, own, height, -1, default, "on its fitted deck"));
                    }
                    else if (b.Rule == 2 && !raises.ContainsKey(at) && Pit(lines, byEnd, k, at, node, space, LidarPit * 0.9) is { } pit)
                    {
                        raises[at] = pit with { Why = "in a pit, as deep as the surface model shows" };
                        confirmed.Add(at);
                    }
                }
            }
        if (raises.Count == 0 && fitted.Count == 0) return (ground, raised);

        // the raised bridges' other ends, each raised where it lies in a pit; a bridge that got steeper than it was stays as it was
        var accepted = new List<EndRaise>();
        foreach (var (parts, ends) in RaisedBridges(lines, raises))
        {
            var bridge = new List<EndRaise>();
            bool alone = ends.All(e => !raises.ContainsKey(e.At) || confirmed.Contains(e.At));   // only ends the surface confirms: no other is raised on the pit test alone
            foreach (var (at, di, node) in ends)
            {
                if (raises.TryGetValue(at, out var r)) bridge.Add(r);
                else if (!alone && Pit(lines, byEnd, di, at, node, space) is { } pit) bridge.Add(pit);
            }
            var heights = bridge.ToDictionary(r => r.At, r => r.Ground);
            var (was, _) = SteepestOver(lines, byEnd, parts, ends, null, null, space);
            var (now, limit) = SteepestOver(lines, byEnd, parts, ends, heights, bridge, space);
            bool ok = now <= limit || now <= was;
            foreach (var r in bridge)
            {
                var deck = lines[r.Deck].P;
                if (!quiet && EndLogged.TryAdd((deck.Id, r.Node), true))
                    Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                        $"  deck end: {deck.Uuid} ({deck.Cls}) at {r.At.Lat:F5},{r.At.Lon:F5} {r.Why}: ground there {r.Own:F2}, beyond {r.Ground:F2} ({r.Window.To - r.Window.From:F0} m out along {lines[r.Approach].P.Uuid}): ")
                        + string.Create(CultureInfo.InvariantCulture, $"{(ok ? "end raised" : "left as it was, not raised")} {r.Ground - r.Own:F2} m; steepest of the bridge and its approaches {was * 100:F1} % -> {now * 100:F1} %"));
            }
            if (ok) accepted.AddRange(bridge);
        }
        foreach (var r in accepted)
        {
            ground[r.At] = r.Ground;
            Window(raised, r.Approach, r.Window);
        }
        accepted.AddRange(fitted);
        if (accepted.Count > 0) Ease(lines, lower, accepted, raised, space, quiet);
        return (ground, raised);
    }

    private static void Window(Dictionary<int, List<RoadExtractor.Notch>> raised, int line, RoadExtractor.Notch n)
    {
        if (!raised.TryGetValue(line, out var list)) raised[line] = list = new();
        list.Add(n);
    }

    /// <summary>A level raised window from a line's end at the bridge to <paramref name="m"/> metres along it.</summary>
    private static RoadExtractor.Notch Level(Planar app, bool atStart, double m, double g) =>
        new(atStart ? 0 : m, atStart ? m : app.Along[^1], g, g, Raise: true);

    /// <summary>
    /// The bridges with a raised end: each one's parts (OSM cuts a bridge into several ways) and its open ends, joined
    /// through the open ends each part reaches.
    /// </summary>
    private static List<(List<int> Parts, List<((double Lat, double Lon) At, int Deck, long Node)> Ends)> RaisedBridges(
        List<Planar> lines, Dictionary<(double Lat, double Lon), EndRaise> raises)
    {
        var partsAt = new Dictionary<(double, double), List<int>>();
        var open = new Dictionary<(double, double), (int Deck, long Node)>();
        for (int k = 0; k < lines.Count; k++)
        {
            var p = lines[k].P;
            if (!p.IsStructure || (p.Flags & RoadFlags.Bridge) == 0 || lines[k].X.Length < 2 || p.Ends == null) continue;
            foreach (int end in (int[])[0, 1])
            {
                var at = end == 0 ? (p.Lat[0], p.Lon[0]) : (p.Lat[^1], p.Lon[^1]);
                if (IsOpenEnd(p.Ends[end], at.Item1, at.Item2)) open[at] = (k, end == 0 ? p.Refs[0] : p.Refs[^1]);
                foreach (var (lat, lon, _) in p.Ends[end])
                {
                    if (!partsAt.TryGetValue((lat, lon), out var list)) partsAt[(lat, lon)] = list = new();
                    if (!list.Contains(k)) list.Add(k);
                }
            }
        }
        var result = new List<(List<int>, List<((double, double), int, long)>)>();
        var seen = new HashSet<(double, double)>();
        foreach (var start in raises.Keys)
        {
            if (!seen.Add(start)) continue;
            var parts = new List<int>();
            var ends = new List<((double, double), int, long)>();
            var queue = new Queue<(double, double)>([start]);
            while (queue.TryDequeue(out var at))
            {
                if (open.TryGetValue(at, out var o)) ends.Add((at, o.Deck, o.Node));
                foreach (int k in partsAt[at])
                {
                    if (parts.Contains(k)) continue;
                    parts.Add(k);
                    foreach (var side in lines[k].P.Ends!)
                        foreach (var (lat, lon, _) in side)
                            if (seen.Add((lat, lon))) queue.Enqueue((lat, lon));
                }
            }
            result.Add((parts, ends));
        }
        return result;
    }

    /// <summary>
    /// A raised bridge's other end in a pit: within <see cref="EndLeaveReach"/> along an approach the ground climbs
    /// <see cref="EndMinRaise"/> more than the approach's class may (<see cref="EndGrade"/>). It takes the ground of the pit's brink,
    /// the point furthest over that grade. Null where the ground just goes on.
    /// </summary>
    private static EndRaise? Pit<TTile>(List<Planar> lines, Dictionary<long, List<int>> byEnd, int deck, (double Lat, double Lon) at, long node, IRoadSpace<TTile> space, double least = EndMinRaise)
        where TTile : struct, IEquatable<TTile>
    {
        if (!byEnd.TryGetValue(node, out var goOn)) return null;
        EndRaise? best = null;
        double most = least;
        foreach (int a in goOn)
        {
            var app = lines[a];
            bool atStart = app.P.Refs[0] == node;
            double len = app.Along[^1], limit = EndGrade(app.P.Cls);
            var (x0, y0) = At(app, atStart ? 0 : len);
            if (space.Ground.Sample(x0, y0) is not { } own) continue;
            for (double d = 1; d <= Math.Min(len, EndLeaveReach); d += 1)
            {
                double m = atStart ? d : len - d;
                var (x, y) = At(app, m);
                if (space.Ground.Sample(x, y) is not { } g || g - own - limit * d <= most) continue;
                most = g - own - limit * d;
                best = new EndRaise(deck, at, node, own, g, a, Level(app, atStart, m, g), "in a pit at its bridge's other end");
            }
        }
        return best;
    }

    /// <summary>
    /// The steepest grade of a bridge and its approaches (their first <see cref="EndLeaveReach"/> metres and the window after), as they
    /// are or with ends raised, and the grade its class may take.
    /// </summary>
    private static (double Grade, double Limit) SteepestOver<TTile>(List<Planar> lines, Dictionary<long, List<int>> byEnd, List<int> parts,
        List<((double Lat, double Lon) At, int Deck, long Node)> ends, Dictionary<(double Lat, double Lon), double>? heights, List<EndRaise>? bridge, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        double steepest = 0, limit = double.MaxValue;
        foreach (int k in parts)
        {
            var p = lines[k].P;
            limit = Math.Min(limit, EndGrade(p.Cls));
            if (EndHeight(p.Ends![0], space, heights) is { } a && EndHeight(p.Ends![1], space, heights) is { } b)
                steepest = Math.Max(steepest, Math.Abs(b - a) / Math.Max(lines[k].Along[^1], 1));
        }
        foreach (var (_, _, node) in ends)
        {
            if (!byEnd.TryGetValue(node, out var goOn)) continue;
            foreach (int a in goOn)
            {
                var app = lines[a];
                bool atStart = app.P.Refs[0] == node;
                double len = app.Along[^1], over = Math.Min(EndGradeOver, len);
                if (over < 1) continue;
                double? Height(double d)
                {
                    double m = atStart ? d : len - d;
                    var (x, y) = At(app, m);
                    if (space.Ground.Sample(x, y) is not { } g) return null;
                    if (bridge != null)
                        foreach (var r in bridge)
                            if (r.Approach == a && m >= r.Window.From && m <= r.Window.To) g = Math.Max(g, r.Ground);
                    return g;
                }
                for (double d = 0; d + over <= Math.Min(len, EndLeaveReach + EndGradeOver) + 1e-6; d += 1)
                    if (Height(d) is { } from && Height(d + over) is { } to) steepest = Math.Max(steepest, Math.Abs(to - from) / over);
            }
        }
        return (steepest, limit);
    }

    /// <summary>
    /// Every other line that meets a raised one follows it: from the shared node a raised window falls at the line's own class's
    /// grade (<see cref="EndGrade"/>) until it meets the ground, on through the next lines where a line ends before that. Within
    /// <see cref="EndEaseReach"/> metres in all, or by another structure's end, it is straight down to the ground there.
    /// Lines meet by position, not by node id: at a merged dual carriageway a ramp keeps its own node, moved onto the merged one.
    /// </summary>
    private static void Ease<TTile>(List<Planar> lines, List<int> free, List<EndRaise> ends, Dictionary<int, List<RoadExtractor.Notch>> raised, IRoadSpace<TTile> space, bool quiet = false)
        where TTile : struct, IEquatable<TTile>
    {
        const double Least = 0.05;   // a node this little over its ground pulls nothing with it
        static (long, long) Key(double lat, double lon) => ((long)Math.Round(lat * 1e7), (long)Math.Round(lon * 1e7));   // to a centimetre
        var at = new Dictionary<(long, long), List<(int Line, int Point)>>();
        foreach (int k in free)
            for (int i = 0; i < lines[k].P.Refs.Length; i++)
            {
                var r = Key(lines[k].P.Lat[i], lines[k].P.Lon[i]);
                if (!at.TryGetValue(r, out var list)) at[r] = list = new();
                list.Add((k, i));
            }
        var structures = new HashSet<(long, long)>();
        foreach (var l in lines)
            if (l.P.IsStructure) { structures.Add(Key(l.P.Lat[0], l.P.Lon[0])); structures.Add(Key(l.P.Lat[^1], l.P.Lon[^1])); }

        // the highest first: a node is left once, at the highest line that reaches it
        var queue = new PriorityQueue<((long, long) Node, double H, double Out, bool Fitted), double>();
        var left = new HashSet<(long, long)>();
        var done = new HashSet<(int Line, int Point, int Dir)>();
        void Pull(int line, double from, double to, double zFrom, double zTo, Func<double, double> outAt, bool fitted = false)
        {
            var l = lines[line];
            for (int i = 0; i < l.P.Refs.Length; i++)
            {
                double m = l.Along[i];
                if (m < from - 1e-6 || m > to + 1e-6) continue;
                double h = zFrom + (zTo - zFrom) * (m - from) / Math.Max(to - from, 1e-6);
                if (space.Ground.Sample(l.X[i], l.Y[i]) is { } g && h - g > Least) queue.Enqueue((Key(l.P.Lat[i], l.P.Lon[i]), h, outAt(m), fitted), -h);
            }
        }
        foreach (var r in ends)
        {
            queue.Enqueue((Key(r.At.Lat, r.At.Lon), r.Ground, 0, r.Approach < 0), -r.Ground);
            if (r.Approach < 0) continue;   // a fitted deck's end (#3514): every line that meets it is eased
            // its approach has its window already, from the end on
            var app = lines[r.Approach];
            bool atStart = app.P.Refs[0] == r.Node;
            done.Add((r.Approach, atStart ? 0 : app.X.Length - 1, atStart ? 1 : -1));
            double end = atStart ? 0 : app.Along[^1];
            for (int i = 0; i < app.X.Length; i++)
                if (app.Along[i] >= r.Window.From - 1e-6 && app.Along[i] <= r.Window.To + 1e-6)
                    foreach (int dir in (int[])[-1, 1]) done.Add((r.Approach, i, dir));
            Pull(r.Approach, r.Window.From, r.Window.To, r.Ground, r.Ground, m => Math.Abs(m - end));
        }
        // the ground point ahead that a straight line from this height reaches first with no ground over it, down at most at the class's
        // grade: on through the next line where this one ends, null where there is none
        (double D, double G)? Brink(int line, int point, int dir, double h, double horizon, double grade)
        {
            (double D, double G)? best = null;
            double most = -grade, from = 0, m0 = lines[line].Along[point];
            var seen = new HashSet<int> { line };
            for (double d = 1; d <= horizon; d += 1)
            {
                var l = lines[line];
                double room = dir > 0 ? l.Along[^1] - m0 : m0;
                while (d - from > room)
                {
                    int e = dir > 0 ? l.X.Length - 1 : 0, before = e - dir;
                    var node = Key(l.P.Lat[e], l.P.Lon[e]);
                    if (structures.Contains(node)) return best;
                    double ux = l.X[e] - l.X[before], uy = l.Y[e] - l.Y[before], straight = 0.5;
                    (int Line, int Dir)? on = null;
                    foreach (var (o, i) in at[node])
                    {
                        var n = lines[o];
                        if (seen.Contains(o) || (i != 0 && i != n.X.Length - 1)) continue;
                        int go = i == 0 ? 1 : -1;
                        double vx = n.X[i + go] - n.X[i], vy = n.Y[i + go] - n.Y[i];
                        double cos = (ux * vx + uy * vy) / Math.Max(Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy)), 1e-9);
                        if (cos > straight) (straight, on) = (cos, (o, go));
                    }
                    if (on is not { } next) return best;
                    from += room;
                    (line, dir) = next;
                    seen.Add(line);
                    l = lines[line];
                    m0 = dir > 0 ? 0 : l.Along[^1];
                    room = l.Along[^1];
                }
                var (x, y) = At(l, m0 + dir * (d - from));
                if (space.Ground.Sample(x, y) is not { } g) continue;
                double slope = (g - h) / d;
                if (slope > most) (most, best) = (slope, (d, g));
                if (g >= h) break;   // back up at the deck's height: there it goes on on the ground
            }
            return best;
        }

        while (queue.TryDequeue(out var q, out _))
        {
            if (!left.Add(q.Node) || !at.TryGetValue(q.Node, out var meet)) continue;
            foreach (var (k, point) in meet)
                foreach (int dir in (int[])[-1, 1])
                {
                    var l = lines[k];
                    double m0 = l.Along[point], room = dir > 0 ? l.Along[^1] - m0 : m0;
                    if (room < 0.01 || !done.Add((k, point, dir))) continue;
                    double grade = EndGrade(l.P.Cls), reach = Math.Min(room, Math.Max(EndEaseReach - q.Out, 1));
                    double? G(double d) { var (x, y) = At(l, m0 + dir * d); return space.Ground.Sample(x, y); }
                    if (G(0) is not { } own || q.H - own <= Least) continue;
                    double? meets = null;
                    for (double d = 1; d < reach && meets is null; d += 1)
                        if (G(d) is { } g && g >= q.H - grade * d) meets = d;
                    double to = meets ?? reach, z = q.H - grade * to;
                    // from a fitted deck (#3514) straight to the bank's brink, not down into the pit before it and up again
                    if (q.Fitted && Brink(k, point, dir, q.H, LidarMeetReach - q.Out, grade) is { } brink)
                    {
                        to = Math.Min(brink.D, room);
                        z = q.H + (brink.G - q.H) * to / brink.D;
                        meets = brink.D <= room ? to : null;
                        reach = to;
                    }
                    bool goesOn = meets is null && reach >= room - 1e-6 && EndEaseReach - q.Out - reach > 1
                        && !structures.Contains(dir > 0 ? Key(l.P.Lat[^1], l.P.Lon[^1]) : Key(l.P.Lat[0], l.P.Lon[0]));
                    if (!goesOn && G(to) is { } there) z = there;
                    double m1 = m0 + dir * to;
                    var window = dir > 0 ? new RoadExtractor.Notch(m0, m1, q.H, z, Raise: true) : new RoadExtractor.Notch(m1, m0, z, q.H, Raise: true);
                    Window(raised, k, window);
                    // the points it passes have their windows on this line: only their other lines follow from there
                    for (int i = 0; i < l.X.Length; i++)
                        if (l.Along[i] > window.From + 1e-6 && l.Along[i] < window.To - 1e-6)
                            foreach (int side in (int[])[-1, 1]) done.Add((k, i, side));
                    int last = dir > 0 ? l.X.Length - 1 : 0;
                    if (Math.Abs(l.Along[last] - m1) < 1e-6) done.Add((k, last, -dir));
                    Pull(k, window.From, window.To, window.ZFrom, window.ZTo, m => q.Out + Math.Abs(m - m0), q.Fitted);
                    if (!quiet && EaseLogged.TryAdd((l.P.Id, l.P.Refs[point]), true))
                        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  deck end eased: {l.P.Uuid} ({l.P.Cls}) at {l.P.Lat[point]:F5},{l.P.Lon[point]:F5}: from {q.H:F2} ({q.H - own:F2} m over its ground) down to {z:F2} over {to:F0} m, {(q.H - z) / to * 100:F1} %"));
                }
        }
    }

    /// <summary>Whether an end is open: the structure graph reached it from itself (no other part of the structure goes on there).</summary>
    private static bool IsOpenEnd((double Lat, double Lon, double M)[] ends, double lat, double lon)
    {
        foreach (var (la, lo, m) in ends)
            if (m < 0.01 && la == lat && lo == lon) return true;
        return false;
    }

    /// <summary>
    /// Along the approach from the bridge's end, the first point outside the lower line's band (within
    /// <see cref="EndLeaveReach"/>), then on to
    /// <see cref="EndBeyondReach"/> more every 2 m: the nearest point whose ground lies within <see cref="EndBeyondTop"/> of the
    /// highest, as metres along the approach and its ground. Null where the approach never leaves the band, or has no ground.
    /// </summary>
    private static (double Along, double Ground)? Beyond<TTile>(Planar app, bool atStart, Planar under, double band, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        double len = app.Along[^1];
        double d = 0;
        double reach = Math.Min(len, EndLeaveReach);
        for (; d <= reach; d += 1)
        {
            var (x, y) = At(app, atStart ? d : len - d);
            if (Distance(under, x, y) >= band) break;
        }
        if (d > reach) return null;
        var samples = new List<(double M, double G)>();
        for (double e = d; e <= Math.Min(len, d + EndBeyondReach); e += 2)
        {
            double m = atStart ? e : len - e;
            var (x, y) = At(app, m);
            if (space.Ground.Sample(x, y) is { } g) samples.Add((m, g));
        }
        if (samples.Count == 0) return null;
        double highest = samples.Max(s => s.G);
        foreach (var s in samples)
            if (s.G >= highest - EndBeyondTop) return s;
        return null;
    }

    /// <summary>The distance in plan from a point to a line.</summary>
    private static double Distance(Planar l, double x, double y)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < l.X.Length; i++)
        {
            double ax = l.X[i], ay = l.Y[i], bx = l.X[i + 1] - ax, by = l.Y[i + 1] - ay;
            double t = Math.Clamp(((x - ax) * bx + (y - ay) * by) / Math.Max(bx * bx + by * by, 1e-12), 0, 1);
            double dx = ax + bx * t - x, dy = ay + by * t - y;
            best = Math.Min(best, dx * dx + dy * dy);
        }
        return Math.Sqrt(best);
    }

    /// <summary>
    /// The rule on a made-up crossing (#3381, run by <c>--osm-check</c>): a railway N-S in a cutting 8 m deep and 14 m wide,
    /// a bridge whose east end lies 5.6 m from the track (the 401's north deck), and one whose ends lie 20 m from it.
    /// </summary>
    internal static List<string> DeckEndChecks()
    {
        var fails = new List<string>();
        void Expect(bool ok, string what) { if (!ok) fails.Add("deck ends (#3381): " + what); }
        var plane = SourceCrs.Parse("tm:43,-81,1,0,0:wgs84");
        var nodes = new Dictionary<long, (double E, double N)>();
        var onPlane = new Dictionary<(double, double), (double, double)>();
        var roads = new List<Part>();
        var rails = new List<Part>();
        Part Way(List<Part> into, long id, Dictionary<string, string> tags, params (long Id, double E, double N)[] pts)
        {
            foreach (var q in pts) nodes[q.Id] = (q.E, q.N);
            var ll = pts.Select(q => plane.ToLatLon(q.E, q.N)).ToArray();
            for (int i = 0; i < pts.Length; i++) onPlane[(ll[i].LatDeg, ll[i].LonDeg)] = (pts[i].E, pts[i].N);
            var e = pts.Select(q => q.E).ToArray();
            var n = pts.Select(q => q.N).ToArray();
            var part = new Part { Id = id, Index = 0, Lat = ll.Select(x => x.LatDeg).ToArray(), Lon = ll.Select(x => x.LonDeg).ToArray(), E = e, N = n, Refs = pts.Select(q => q.Id).ToArray(), Tags = tags, Length = Length(e, n) };
            into.Add(part);
            return part;
        }
        Dictionary<string, string> T(params string[] kv) => Enumerable.Range(0, kv.Length / 2).ToDictionary(i => kv[2 * i], i => kv[2 * i + 1]);
        Way(rails, 1, T("railway", "rail"), (1, 0, -200), (2, 0, 200));
        var north = Way(roads, 2, T("highway", "primary", "bridge", "yes", "layer", "1"), (10, -7.5, 25), (11, 5.6, 30.5));
        Way(roads, 3, T("highway", "primary"), (12, -200, -50), (10, -7.5, 25));
        var east = Way(roads, 4, T("highway", "primary"), (11, 5.6, 30.5), (13, 200, 100));
        var wide = Way(roads, 5, T("highway", "primary", "bridge", "yes", "layer", "1"), (20, -20, -60), (21, 20, -60));
        Way(roads, 6, T("highway", "primary"), (22, -200, -60), (20, -20, -60));
        var wideEast = Way(roads, 7, T("highway", "primary"), (21, 20, -60), (23, 200, -60));
        // a road in its own cutting at E = 135, beside the end of a bridge over nothing (100 to 130 m), not under it
        Way(roads, 8, T("highway", "residential"), (30, 135, -150), (31, 135, -100));
        var beside = Way(roads, 9, T("highway", "primary", "bridge", "yes", "layer", "1"), (32, 100, -120), (33, 130, -120));
        Way(roads, 10, T("highway", "primary"), (34, 60, -120), (32, 100, -120));
        var besideEast = Way(roads, 11, T("highway", "primary"), (33, 130, -120), (35, 200, -120));
        // a ramp that starts at the raised end, by a node of its own (as at a merged dual carriageway), and stays in the cutting (#3396)
        var ramp = Way(roads, 12, T("highway", "motorway_link", "oneway", "yes"), (15, 5.6, 30.5), (14, 5.6, 230));
        // a railway bridge with a pit at both abutments, only its east end over a track
        var pits = Way(rails, 13, T("railway", "rail", "bridge", "yes", "layer", "1"), (40, -180, 150), (41, -130, 150));
        var pitWest = Way(rails, 14, T("railway", "rail"), (42, -240, 150), (40, -180, 150));
        var pitEast = Way(rails, 15, T("railway", "rail"), (41, -130, 150), (43, -60, 150));
        Way(roads, 16, T("highway", "track"), (44, -134, 125), (45, -134, 180));
        // a short bridge whose far end lies low for good: raising the end over the track would make it steeper than it was
        var low = Way(roads, 17, T("highway", "primary", "bridge", "yes", "layer", "1"), (50, -100, -200), (51, -90, -200));
        Way(roads, 18, T("highway", "primary"), (52, -200, -200), (50, -100, -200));
        var lowEast = Way(roads, 19, T("highway", "primary"), (51, -90, -200), (53, -20, -200));
        Way(roads, 20, T("highway", "track"), (54, -93, -230), (55, -93, -180));
        var (lat0, lon0) = plane.ToLatLon(-250, -250);
        var (lat1, lon1) = plane.ToLatLon(250, 250);
        var region = new Region
        {
            Pbf = "selfcheck.osm.pbf", Crs = "tm:43,-81,1,0,0:wgs84", Plane = plane, Box = (lat0, lon0, lat1, lon1), Roads = roads, Rails = rails,
            Platforms = [], Points = [], RailPoints = [], Relations = [], Nodes = nodes, Rules = RulesProfile.Ontario,
        };
        Prepare(region);
        var lines = Lines(region, new CheckSpace(onPlane, new CutGround()));
        var byUuid = lines.GroupBy(l => l.Uuid).ToDictionary(g => g.Key, g => g.First());
        var deck = byUuid[north.Uuid].Line;
        Expect(Math.Abs(deck.Z[0] - (240 + EndLift)) < 0.01 && Math.Abs(deck.Z[^1] - (240 + EndLift)) < 0.01,
            $"the end over the cutting takes the ground beyond it, the deck stays level ({deck.Z[0]:F2} to {deck.Z[^1]:F2})");
        var raise = byUuid[east.Uuid].Notches;
        Expect(raise is { Length: 1 } && raise[0].Raise && raise[0].From == 0 && raise[0].To > 1 && raise[0].To < 10 && Math.Abs(raise[0].ZFrom - 240) < 0.01,
            $"its approach is raised from the end across the band ({(raise is { Length: > 0 } ? $"{raise[0].From:F1}-{raise[0].To:F1} m at {raise[0].ZFrom:F2}" : "none")})");
        var far = byUuid[wide.Uuid].Line;
        Expect(Math.Abs(far.Z[0] - (240 + EndLift)) < 0.01 && Math.Abs(far.Z[^1] - (240 + EndLift)) < 0.01 && byUuid[wideEast.Uuid].Notches == null,
            $"a bridge whose ends lie clear of the line is as it was ({far.Z[0]:F2} to {far.Z[^1]:F2})");
        var side = byUuid[beside.Uuid].Line;
        Expect(Math.Abs(side.Z[^1] - (232 + EndLift)) < 0.01 && byUuid[besideEast.Uuid].Notches == null,
            $"an end beside a line that does not pass under its bridge is as it was ({side.Z[^1]:F2})");
        var down = byUuid[ramp.Uuid].Notches;
        Expect(down is { Length: 1 } && down[0].Raise && down[0].From == 0 && Math.Abs(down[0].ZFrom - 240) < 0.01 && down[0].To is > 95 and < 101 && Math.Abs(down[0].ZTo - 232) < 0.2,
            $"a ramp from the raised end is eased down at 8 % ({(down is { Length: > 0 } ? $"{down.Length}: {down[0].From:F1}-{down[0].To:F1} m, {down[0].ZFrom:F2} to {down[0].ZTo:F2}" : "none")})");
        var both = byUuid[pits.Uuid].Line;
        Expect(Math.Abs(both.Z[0] - (240 + EndLift)) < 0.01 && Math.Abs(both.Z[^1] - (240 + EndLift)) < 0.01,
            $"a bridge with a pit at both ends is raised at both ({both.Z[0]:F2} to {both.Z[^1]:F2})");
        Expect(byUuid[pitWest.Uuid].Notches is { Length: 1 } w && Math.Abs(w[0].To - 60) < 0.01 && w[0].From is > 45 and < 53 && byUuid[pitEast.Uuid].Notches is { Length: 1 },
            "both approaches of the bridge between two pits are raised");
        var kept = byUuid[low.Uuid].Line;
        Expect(Math.Abs(kept.Z[0] - (232 + EndLift)) < 0.01 && Math.Abs(kept.Z[^1] - (232 + EndLift)) < 0.01 && byUuid[lowEast.Uuid].Notches == null,
            $"a bridge that would get steeper than it was stays as it was ({kept.Z[0]:F2} to {kept.Z[^1]:F2})");
        // an approach that ends at its bridge: its last point, summed a hair past the window's end, is still raised (#3396)
        var y = new double[] { 232, 232, 232 };
        RoadExtractor.Lower([new RoadExtractor.Notch(2, 10, 240, 240, Raise: true)], 0, [0, 5, 10 + 1e-7], y, 0);
        Expect(y[0] == 232 && y[1] == 240 && y[2] == 240, $"a raised window holds the line's last point at its end ({y[0]:F2}, {y[1]:F2}, {y[2]:F2})");
        return fails;
    }

    /// <summary>
    /// The check's ground: 240 m; cuttings 8 m deep 7 m either side of the railway at E = 0 and of the road at E = 135, S of
    /// N = -100; pits as deep at E = -180 and -130, N of N = 120; 232 m W of E = -88, S of N = -170, rising to 240 over 30 m.
    /// </summary>
    private sealed class CutGround : IGround
    {
        public double? Sample(double x, double y)
        {
            if (y < -170 && x < -58) return 232 + 8 * Math.Clamp((x + 88) / 30, 0, 1);
            if (y > 120 && (Math.Abs(x + 180) < 9 || Math.Abs(x + 130) < 9)) return 232;
            return Math.Abs(x) < 7 || (Math.Abs(x - 135) < 7 && y < -100) ? 232 : 240;
        }
    }

    /// <summary>The check's plane: the made-up ways' own metres, looked up by their points' latitude and longitude.</summary>
    private sealed class CheckSpace(Dictionary<(double, double), (double, double)> onPlane, IGround ground, bool writes = false) : IRoadSpace<TileId>
    {
        public IReadOnlyCollection<TileId> Tiles => [];
        public bool Writes(TileId tile) => writes;
        public bool Carves(TileId tile) => false;
        public ISourceRegion Lv95Region(double marginM) => throw new NotSupportedException();
        public GeoPackageReader.Polyline FromLv95(GeoPackageReader.Polyline line) => throw new NotSupportedException();
        public (double X, double Y) FromLv95(double e, double n, double h) => throw new NotSupportedException();
        public (double X, double Y) FromLatLon(double latDeg, double lonDeg) => onPlane[(latDeg, lonDeg)];
        public IGround Ground => ground;
        public List<RoadPiece<TileId>> Split(GeoPackageReader.Polyline line) => throw new NotSupportedException();
        public TileId TileAt(double x, double y) => default;
        public (float X, float Y, float Z) ToTile(TileId tile, double x, double y, double h) => throw new NotSupportedException();
        public RoadTile NewTile(TileId tile) => throw new NotSupportedException();
        public IEnumerable<(TileId Tile, int Quad, double X, double Y)> QuadsNear(double x, double y, double reach) => [];
    }
}
