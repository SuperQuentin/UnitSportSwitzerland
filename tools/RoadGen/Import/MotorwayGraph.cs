namespace UnitSport.Tools.RoadGen.Import;

using System.Globalization;
using UnitSport.Tools.RoadGen.Geometry;

/// <summary>
/// OpenStreetMap's motorways, expressways and their links as a directed graph, and the sign sites round their interchanges
/// (#2196, <c>docs/notes/tools/motorway-signs.md</c>). Pure: ways with their tags, node positions (LV95) and the junction nodes'
/// tags in, <see cref="MotorwaySite"/>s out. The rules (which signs, how far before the exit) are <see cref="Plan"/>'s.
/// </summary>
public sealed class MotorwayGraph
{
    /// <summary>An OSM way: its id, node ids and the tags kept.</summary>
    public sealed record Way(long Id, long[] Refs, Dictionary<string, string> Tags);

    /// <summary>A town of <c>places.json</c>: an exit with no OSM destination leads to the nearest one.</summary>
    public sealed record Town(string Name, double E, double N, int Buildings);

    /// <summary>Sign distances before the exit, metres (SSV Art. 50/54, ASTRA; the note has the sources).</summary>
    public sealed record Rules(
        /// <summary>Advance signs before an Anschluss, metres before the exit lane opens (SSV Art. 86: 4.60 at 1000 m, 4.61 at 500 m).</summary>
        int[] AdvanceExit,
        /// <summary>Advance signs before a Verzweigung (motorway to motorway; SSV Art. 87: 4.66 at 1500 m, 4.67 at 1000 m, 4.68 at 500 m).</summary>
        int[] AdvanceBranch,
        /// <summary>The exit lane (Verzögerungsstreifen) opens this far before OSM's split node.</summary>
        double ExitLane,
        /// <summary>The gore sign stands where the ramp's line is this far from the carriageway's (m, centre to centre).</summary>
        double GoreSeparation,
        /// <summary>An advance sign keeps this far past the exit before it (m): it is not put among another exit's signs.</summary>
        double PastPrevious,
        /// <summary>The start / end signs on a ramp, this far from its end (m).</summary>
        double RampSign)
    {
        public static readonly Rules Swiss = new(AdvanceExit: [1000, 500], AdvanceBranch: [1500, 1000, 500],
            ExitLane: 150, GoreSeparation: 13, PastPrevious: 80, RampSign: 30);
    }

    public sealed class Stats
    {
        public int Junctions, Exits, Anschluss, Verzweigung, OsmDestinations, TownDestinations, NameDestinations, NoMain, NoThrough, SameRoad;
        public int Sites, Advance, Exit, Gore, Start, End, AdvanceDropped, GoreNotFound;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Junctions:N0} junction nodes, {Exits:N0} exits ({Anschluss:N0} Anschluss, {Verzweigung:N0} Verzweigung; destinations: OSM {OsmDestinations:N0}, a town {TownDestinations:N0}, the junction's name {NameDestinations:N0}); skipped: {NoMain:N0} off the carriageway, {NoThrough:N0} with no carriageway going on, {SameRoad:N0} where a carriageway is drawn as two ways. "
            + $"Sites {Sites:N0}: {Advance:N0} advance signs ({AdvanceDropped:N0} among an earlier exit's, left out), {Exit:N0} where the exit lane opens, {Gore:N0} gore signs ({GoreNotFound:N0} gores not found), {Start:N0} start and {End:N0} end signs");
    }

    private readonly record struct Edge(long From, long To, int Way, Vec2 A, Vec2 B)
    {
        public Vec2 Dir => (B - A).Normalized();
        public double Length => (B - A).Length;
    }

    private readonly List<Way> _ways;
    private readonly Dictionary<long, Vec2> _pos = new();
    private readonly IReadOnlyDictionary<long, Dictionary<string, string>> _junctions;
    private readonly List<Town> _towns;
    private readonly Rules _rules;
    private readonly List<Edge> _edges = new();
    private readonly Dictionary<long, List<int>> _out = new(), _in = new();

    public MotorwayGraph(List<Way> ways, IReadOnlyDictionary<long, (double E, double N)> positions,
        IReadOnlyDictionary<long, Dictionary<string, string>> junctions, List<Town> towns, Rules? rules = null)
    {
        _ways = ways;
        _junctions = junctions;
        _towns = towns;
        _rules = rules ?? Rules.Swiss;
        foreach (var (id, p) in positions) _pos[id] = new Vec2(p.E, p.N);
        for (int w = 0; w < ways.Count; w++)
        {
            if (!IsMain(w) && !IsLink(w)) continue;
            string oneway = Tag(w, "oneway");
            string hw = Tag(w, "highway");
            bool implied = hw is "motorway" or "motorway_link";
            bool forward = oneway is "yes" or "1" or "true" || oneway == "" && implied;
            bool backward = oneway == "-1";
            bool both = !forward && !backward;
            var r = ways[w].Refs;
            for (int i = 0; i + 1 < r.Length; i++)
            {
                if (!_pos.TryGetValue(r[i], out var a) || !_pos.TryGetValue(r[i + 1], out var b) || (b - a).Length < 1e-6) continue;
                if (forward || both) Add(new Edge(r[i], r[i + 1], w, a, b));
                if (backward || both) Add(new Edge(r[i + 1], r[i], w, b, a));
            }
        }
    }

    private void Add(Edge e)
    {
        int k = _edges.Count;
        _edges.Add(e);
        (_out.TryGetValue(e.From, out var o) ? o : _out[e.From] = new()).Add(k);
        (_in.TryGetValue(e.To, out var i) ? i : _in[e.To] = new()).Add(k);
    }

    private string Tag(int w, string key) => _ways[w].Tags.GetValueOrDefault(key, "");
    private bool IsMain(int w) => Tag(w, "highway") == "motorway" || Tag(w, "highway") == "trunk" && Tag(w, "motorroad") == "yes";
    private bool IsLink(int w) => Tag(w, "highway") is "motorway_link" or "trunk_link";
    private bool IsExpressway(int w) => Tag(w, "highway") is "trunk" or "trunk_link";
    private int Lanes(int w) => int.TryParse(Tag(w, "lanes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : 0;
    private IEnumerable<int> Outs(long n) => _out.TryGetValue(n, out var l) ? l : [];
    private IEnumerable<int> Ins(long n) => _in.TryGetValue(n, out var l) ? l : [];

    /// <summary>Splits an OSM list value (<c>;</c>), trimmed, empties dropped.</summary>
    private static string[] List(string v) => v.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every sign site of the graph, in a stable order.</summary>
    public List<MotorwaySite> Sites(out Stats stats)
    {
        stats = new Stats();
        var sites = new List<MotorwaySite>();
        // the junctions that send traffic off the carriageway: an advance sign of the next exit keeps clear of them
        var exitsAt = new HashSet<long>();
        foreach (var (j, _) in _junctions)
            if (Split(j) is { Exits.Count: > 0 }) exitsAt.Add(j);
        foreach (var (j, tags) in _junctions.OrderBy(kv => kv.Key))
        {
            if (!_pos.ContainsKey(j)) continue;
            stats.Junctions++;
            if (!Ins(j).Any(e => IsMain(_edges[e].Way))) { stats.NoMain++; continue; }
            if (Split(j) is not { } split) { stats.NoThrough++; continue; }
            foreach (int exit in split.Exits)
                Exit(j, tags, split.In, split.Through, exit, exitsAt, sites, stats);
        }
        Ramps(sites, stats);
        // one site of a kind per place: two OSM junction nodes on one split, a ramp met twice
        var kept = new List<MotorwaySite>();
        foreach (var s in sites)
            if (!kept.Any(k => k.Kind == s.Kind && k.Distance == s.Distance && Math.Abs(k.E - s.E) < 30 && Math.Abs(k.N - s.N) < 30
                               && k.DirE * s.DirE + k.DirN * s.DirN > 0.7))
                kept.Add(s);
        stats.Sites = kept.Count;
        foreach (var s in kept)
            switch (s.Kind)
            {
                case MotorwaySiteKind.Advance: stats.Advance++; break;
                case MotorwaySiteKind.Exit: stats.Exit++; break;
                case MotorwaySiteKind.Gore: stats.Gore++; break;
                case MotorwaySiteKind.Start: stats.Start++; break;
                case MotorwaySiteKind.End: stats.End++; break;
            }
        return kept;
    }

    /// <summary>A junction node's carriageway in, the carriageway going on, and the edges leaving it otherwise (its exits).</summary>
    private (int In, int Through, List<int> Exits)? Split(long j)
    {
        var ins = Ins(j).Where(e => IsMain(_edges[e].Way)).ToList();
        var outs = Outs(j).ToList();
        if (ins.Count == 0 || outs.Count < 2) return null;
        // the carriageway going on: a main way out, the straightest from a main way in (the same ref first)
        (int In, int Out, double Score)? best = null;
        foreach (int i in ins)
            foreach (int o in outs)
            {
                if (!IsMain(_edges[o].Way) || _edges[o].To == _edges[i].From) continue;
                double score = _edges[i].Dir.Dot(_edges[o].Dir) + (Tag(_edges[i].Way, "ref") == Tag(_edges[o].Way, "ref") ? 1 : 0);
                if (best is null || score > best.Value.Score) best = (i, o, score);
            }
        if (best is not { } b) return null;
        var exits = outs.Where(o => o != b.Out && _edges[o].To != _edges[b.In].From && (IsLink(_edges[o].Way) || IsMain(_edges[o].Way))).ToList();
        return (b.In, b.Out, exits);
    }

    private void Exit(long j, Dictionary<string, string> tags, int inEdge, int throughEdge, int exitEdge, HashSet<long> exitsAt,
        List<MotorwaySite> sites, Stats stats)
    {
        stats.Exits++;
        var din = _edges[inEdge].Dir;
        int side = din.Cross(_edges[exitEdge].Dir) < 0 ? 1 : -1;
        // where the exit leads: OSM's destination on the link (or the first of its ways that has one), a motorway it joins
        var (dest, refs, branch, branchRef, end) = Follow(exitEdge, Tag(_edges[inEdge].Way, "ref"));
        if (IsMain(_edges[exitEdge].Way) && !branch) { stats.SameRoad++; stats.Exits--; return; }   // the carriageway drawn as two ways, not an exit
        string number = tags.GetValueOrDefault("ref", "");
        if (number.Length == 0) number = Tag(_edges[exitEdge].Way, "junction:ref");
        string name = tags.GetValueOrDefault("name", "");
        // ref and name swapped in OSM ("ref=Lutry name=12")
        if (number.Length > 0 && !number.Any(char.IsDigit) && name.Length > 0 && name.All(c => char.IsDigit(c) || c is ',' or '-' or '.' or ' '))
            (number, name) = (name, number);
        if (dest.Length > 0) stats.OsmDestinations++;
        else if (!branch && NearestTown(end, name) is { } town) { dest = [town]; stats.TownDestinations++; }
        else if (name.Length > 0) { dest = [name]; stats.NameDestinations++; }
        if (refs.Length == 0 && branch && branchRef.Length > 0) refs = [branchRef];
        if (branch) stats.Verzweigung++; else stats.Anschluss++;
        // where the carriageway goes on: a Verzweigung's signs show both ways' destinations; an Anschluss's 4.61 the next exit's
        // name in its green field ("↑ Oensingen" over "↗ Niederbipp"), else the next Verzweigung's
        var (through, throughRefs) = branch ? Onward(throughEdge) : (Array.Empty<string>(), Array.Empty<string>());
        if (!branch && NextExit(throughEdge, exitsAt) is { } next) through = [next];
        bool expressway = IsExpressway(_edges[inEdge].Way);

        // the carriageway walked back from the split: where each sign before the exit stands
        var back = Back(inEdge, exitsAt, Math.Max(_rules.AdvanceBranch.Max(), _rules.AdvanceExit.Max()) + _rules.ExitLane + 50);
        MotorwaySite Site(MotorwaySiteKind kind, double before, int distance)
        {
            var (p, d, lanes) = back.At(before);
            return new MotorwaySite(kind, p.X, p.Y, d.X, d.Y, side, lanes, branch, number, name, dest, refs, through, throughRefs, distance, expressway, j);
        }
        double lane = _rules.ExitLane;
        foreach (int d in branch ? _rules.AdvanceBranch : _rules.AdvanceExit)
        {
            double at = lane + d;
            if (at > back.Length) continue;
            if (back.Blocked is { } blocked && at > blocked - _rules.PastPrevious) { stats.AdvanceDropped++; continue; }
            sites.Add(Site(MotorwaySiteKind.Advance, at, d));
        }
        if (lane <= back.Length) sites.Add(Site(MotorwaySiteKind.Exit, lane, 0));
        // the gore: down the exit until it is clear of the carriageway, the sign between the two
        if (Gore(exitEdge, throughEdge) is { } gore)
            sites.Add(new MotorwaySite(MotorwaySiteKind.Gore, gore.At.X, gore.At.Y, gore.Dir.X, gore.Dir.Y, side, 0, branch, number, name, dest, refs,
                through, throughRefs, 0, expressway, j));
        else stats.GoreNotFound++;
    }

    /// <summary>Two OSM <c>ref</c>s name the same road (the same set of route numbers).</summary>
    private static bool SameRef(string a, string b) => List(a).Order().SequenceEqual(List(b).Order());

    /// <summary>
    /// Down an exit: the first OSM destination met on its links, whether it joins another motorway (a Verzweigung: a main way of
    /// another <c>ref</c> than <paramref name="fromRef"/>; an Anschluss's ramp that loops back onto its own motorway the other way
    /// is not one) and its ref, the link's last point.
    /// </summary>
    private (string[] Dest, string[] Refs, bool Branch, string BranchRef, Vec2 End) Follow(int exitEdge, string fromRef)
    {
        string[] dest = [], refs = [];
        var seen = new HashSet<int>();
        int e = exitEdge;
        double gone = 0;
        bool branch = false;
        string branchRef = "";
        if (IsMain(_edges[e].Way)) { branchRef = Tag(_edges[e].Way, "ref"); branch = !SameRef(branchRef, fromRef); }
        while (gone < 3000 && seen.Add(e))
        {
            int w = _edges[e].Way;
            if (dest.Length == 0)
            {
                dest = List(Tag(w, "destination"));
                if (dest.Length == 0) dest = List(Tag(w, "exit_to"));
                refs = List(Tag(w, "destination:ref"));
            }
            gone += _edges[e].Length;
            var next = Outs(_edges[e].To).Where(o => _edges[o].To != _edges[e].From).ToList();
            if (next.Any(o => IsMain(_edges[o].Way)) && !IsMain(w))
            {
                string r = Tag(_edges[next.First(o => IsMain(_edges[o].Way))].Way, "ref");
                if (!SameRef(r, fromRef)) { branch = true; branchRef = r; }
                break;
            }
            if (IsMain(w)) break;
            // on along the link (its own way first, then the straightest)
            var on = next.Where(o => IsLink(_edges[o].Way)).OrderByDescending(o => (_edges[o].Way == w ? 1 : 0) + _edges[o].Dir.Dot(_edges[e].Dir)).ToList();
            if (on.Count == 0) break;
            e = on[0];
        }
        return (dest, refs, branch, branchRef, _edges[e].B);
    }

    /// <summary>The carriageway's own destinations past the split (OSM <c>destination</c> on its next ways), and its ref.</summary>
    private (string[] Dest, string[] Refs) Onward(int throughEdge)
    {
        int e = throughEdge;
        double gone = 0;
        var seen = new HashSet<int>();
        while (gone < 2000 && seen.Add(e))
        {
            int w = _edges[e].Way;
            if (List(Tag(w, "destination")) is { Length: > 0 } d) return (d, List(Tag(w, "destination:ref")) is { Length: > 0 } r ? r : List(Tag(w, "ref")));
            gone += _edges[e].Length;
            var on = Outs(_edges[e].To).Where(o => IsMain(_edges[o].Way) && _edges[o].To != _edges[e].From)
                .OrderByDescending(o => _edges[o].Dir.Dot(_edges[e].Dir)).ToList();
            if (on.Count == 0) break;
            e = on[0];
        }
        return ([], List(Tag(_edges[throughEdge].Way, "ref")));
    }

    /// <summary>The name of the next junction with an exit down the carriageway (within 30 km), or null.</summary>
    private string? NextExit(int throughEdge, HashSet<long> exitsAt)
    {
        int e = throughEdge;
        double gone = 0;
        var seen = new HashSet<int>();
        while (gone < 30_000 && seen.Add(e))
        {
            long n = _edges[e].To;
            if (exitsAt.Contains(n) && _junctions.TryGetValue(n, out var t) && t.GetValueOrDefault("name", "") is { Length: > 0 } name) return name;
            gone += _edges[e].Length;
            var on = Outs(n).Where(o => IsMain(_edges[o].Way) && _edges[o].To != _edges[e].From)
                .OrderByDescending(o => (Tag(_edges[o].Way, "ref") == Tag(_edges[e].Way, "ref") ? 1 : 0) + _edges[o].Dir.Dot(_edges[e].Dir)).ToList();
            if (on.Count == 0) break;
            e = on[0];
        }
        return null;
    }

    /// <summary>The town nearest a link's end that is not the junction's own name (within 8 km), or null.</summary>
    private string? NearestTown(Vec2 end, string name)
    {
        Town? best = null;
        double bestD = 8000;
        foreach (var t in _towns)
        {
            if (t.Buildings < 40 || string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
            double d = (new Vec2(t.E, t.N) - end).Length;
            if (d < bestD) { bestD = d; best = t; }
        }
        // the junction's own town first when it is a town: "Nyon" leads to Nyon
        var own = _towns.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
        return own?.Name ?? best?.Name;
    }

    /// <summary>The carriageway upstream of a split: a polyline from the split backwards, the distance back to the exit before it.</summary>
    private sealed class BackPath
    {
        public readonly List<(Vec2 P, Vec2 Dir, double S, int Lanes)> Points = new();
        public double Length => Points.Count == 0 ? 0 : Points[^1].S;
        public double? Blocked;

        /// <summary>The point <paramref name="s"/> metres back from the split, the traffic's way there, the lanes.</summary>
        public (Vec2 P, Vec2 Dir, int Lanes) At(double s)
        {
            for (int i = 0; i + 1 < Points.Count; i++)
            {
                var (a, da, sa, la) = Points[i];
                var (b, _, sb, _) = Points[i + 1];
                if (s > sb && i + 2 < Points.Count) continue;
                double t = sb > sa ? Math.Clamp((s - sa) / (sb - sa), 0, 1) : 0;
                return (a + (b - a) * t, da, la);
            }
            return Points.Count > 0 ? (Points[0].P, Points[0].Dir, Points[0].Lanes) : (default, new Vec2(0, 1), 0);
        }
    }

    private BackPath Back(int inEdge, HashSet<long> exitsAt, double reach)
    {
        var path = new BackPath();
        int e = inEdge;
        var seen = new HashSet<int>();
        double s = 0;
        path.Points.Add((_edges[e].B, _edges[e].Dir, 0, Lanes(_edges[e].Way)));
        while (s < reach && seen.Add(e))
        {
            var edge = _edges[e];
            s += edge.Length;
            // the point at the edge's start; the traffic's way along this edge
            path.Points.Add((edge.A, edge.Dir, s, Lanes(edge.Way)));
            if (path.Blocked is null && exitsAt.Contains(edge.From)) path.Blocked = s;
            var ins = Ins(edge.From).Where(i => IsMain(_edges[i].Way) && _edges[i].From != edge.To).ToList();
            if (ins.Count == 0) break;
            string r = Tag(edge.Way, "ref");
            e = ins.OrderByDescending(i => (Tag(_edges[i].Way, "ref") == r ? 1 : 0) + _edges[i].Dir.Dot(edge.Dir)).First();
        }
        return path;
    }

    /// <summary>Down the exit until its line is <see cref="Rules.GoreSeparation"/> from the carriageway's: the gore sign's place (between them) and the carriageway's way there.</summary>
    private (Vec2 At, Vec2 Dir)? Gore(int exitEdge, int throughEdge)
    {
        // the carriageway on past the split, as a polyline
        var main = new List<Vec2> { _edges[throughEdge].A };
        int t = throughEdge;
        var seen = new HashSet<int>();
        double gone = 0;
        while (gone < 600 && seen.Add(t))
        {
            main.Add(_edges[t].B);
            gone += _edges[t].Length;
            var on = Outs(_edges[t].To).Where(o => IsMain(_edges[o].Way) && _edges[o].To != _edges[t].From)
                .OrderByDescending(o => _edges[o].Dir.Dot(_edges[t].Dir)).ToList();
            if (on.Count == 0) break;
            t = on[0];
        }
        int e = exitEdge;
        seen.Clear();
        gone = 0;
        while (gone < 500 && seen.Add(e))
        {
            var edge = _edges[e];
            // step along the edge in 5 m strides
            int n = Math.Max(1, (int)Math.Ceiling(edge.Length / 5));
            for (int k = 1; k <= n; k++)
            {
                var p = edge.A + (edge.B - edge.A) * (k / (double)n);
                var (q, qd) = Nearest(main, p);
                if ((p - q).Length >= _rules.GoreSeparation) return ((p + q) * 0.5, qd);
            }
            gone += edge.Length;
            var on = Outs(edge.To).Where(o => _edges[o].To != edge.From && (IsLink(_edges[o].Way) || IsMain(_edges[o].Way)))
                .OrderByDescending(o => _edges[o].Dir.Dot(edge.Dir)).ToList();
            if (on.Count == 0) break;
            e = on[0];
        }
        return null;
    }

    private static (Vec2 Q, Vec2 Dir) Nearest(List<Vec2> line, Vec2 p)
    {
        double best = double.MaxValue;
        (Vec2, Vec2) at = (line[0], new Vec2(0, 1));
        for (int i = 0; i + 1 < line.Count; i++)
        {
            var ab = line[i + 1] - line[i];
            double l2 = ab.LengthSquared;
            if (l2 < 1e-9) continue;
            double u = Math.Clamp((p - line[i]).Dot(ab) / l2, 0, 1);
            var q = line[i] + ab * u;
            double d = (p - q).Length;
            if (d < best) { best = d; at = (q, ab / Math.Sqrt(l2)); }
        }
        return at;
    }

    /// <summary>
    /// The ramps' own signs: the motorway sign (4.01, an expressway's 4.03) a little after an entrance ramp leaves the ordinary
    /// road, and the end sign (4.02 / 4.04) a little before an exit ramp meets it.
    /// </summary>
    private void Ramps(List<MotorwaySite> sites, Stats stats)
    {
        // a rest area's ramps (no junction node: OSM numbers only interchanges) get no motorway signs: an end sign only where the
        // exit left at a junction node, a start sign only within an interchange's reach of one
        var junctionAt = _junctions.Keys.Where(_pos.ContainsKey).Select(j => _pos[j]).ToList();
        bool NearJunction(Vec2 p) => junctionAt.Any(q => (q - p).Length < 1500);
        foreach (var (node, outs) in _out.OrderBy(kv => kv.Key))
        {
            // an entrance's start: links leave a node no link or carriageway arrives at
            if (Ins(node).Any(i => IsLink(_edges[i].Way) || IsMain(_edges[i].Way))) continue;
            foreach (int o in outs.Where(o => IsLink(_edges[o].Way)))
                if (Reaches(o, forward: true) is { } joined && Along(o, _rules.RampSign, forward: true) is { } at && NearJunction(at.P))
                    sites.Add(new MotorwaySite(MotorwaySiteKind.Start, at.P.X, at.P.Y, at.Dir.X, at.Dir.Y, 1, 0, false, "", "", [], [], [], [], 0,
                        IsExpressway(joined), node));
        }
        foreach (var (node, ins) in _in.OrderBy(kv => kv.Key))
        {
            // an exit's end: links arrive at a node no link or carriageway leaves
            if (Outs(node).Any(o => IsLink(_edges[o].Way) || IsMain(_edges[o].Way))) continue;
            foreach (int i in ins.Where(i => IsLink(_edges[i].Way)))
                if (Reaches(i, forward: false, fromJunction: true) is { } from && Along(i, _rules.RampSign, forward: false) is { } at)
                    sites.Add(new MotorwaySite(MotorwaySiteKind.End, at.P.X, at.P.Y, at.Dir.X, at.Dir.Y, 1, 0, false, "", "", [], [], [], [], 0,
                        IsExpressway(from), node));
        }
    }

    /// <summary>
    /// The main way a link chain reaches (downstream, or comes from upstream) within 3 km, or null; with
    /// <paramref name="fromJunction"/> only where it leaves the main way at a junction node.
    /// </summary>
    private int? Reaches(int edge, bool forward, bool fromJunction = false)
    {
        var seen = new HashSet<int>();
        var todo = new Queue<(int Edge, double Gone)>();
        todo.Enqueue((edge, 0));
        while (todo.Count > 0)
        {
            var (e, gone) = todo.Dequeue();
            if (!seen.Add(e) || gone > 3000) continue;
            if (IsMain(_edges[e].Way))
            {
                if (!fromJunction || _junctions.ContainsKey(_edges[e].To)) return _edges[e].Way;
                continue;
            }
            if (!IsLink(_edges[e].Way)) continue;
            long n = forward ? _edges[e].To : _edges[e].From;
            foreach (int x in forward ? Outs(n) : Ins(n)) todo.Enqueue((x, gone + _edges[e].Length));
        }
        return null;
    }

    /// <summary>A point <paramref name="m"/> metres along a link from an edge's start (or back from its end), and the traffic's way there.</summary>
    private (Vec2 P, Vec2 Dir)? Along(int edge, double m, bool forward)
    {
        int e = edge;
        var seen = new HashSet<int>();
        while (seen.Add(e))
        {
            var x = _edges[e];
            if (m <= x.Length) return (forward ? x.A + x.Dir * m : x.B - x.Dir * m, x.Dir);
            m -= x.Length;
            long n = forward ? x.To : x.From;
            var next = (forward ? Outs(n) : Ins(n)).Where(o => IsLink(_edges[o].Way)).ToList();
            if (next.Count != 1) return (forward ? x.B : x.A, x.Dir);
            e = next[0];
        }
        return null;
    }
}
