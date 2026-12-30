using System.Collections.Concurrent;
using System.Globalization;
using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Bridge decks from the lidar's surface model (#3514): the DSM shows the decks the DTM has removed. OSM often ends a bridge a few
/// metres past the brink, so its end took the ground on the bank's slope and the deck lay metres too low. In this order, for each bridge
/// (all its ways together, <see cref="Chains"/>):
/// <list type="number">
/// <item>its deck is clear in the DSM (<see cref="FitDeck"/>): the whole deck takes the fitted line;</item>
/// <item>else an end is raised out of its pit where the pit test and the raw DSM give the same height within <see cref="LidarAgree"/>;</item>
/// <item>else the rule of #3381 (<see cref="DeckEnds"/>), or the ground at its ends, as without a DSM.</item>
/// </list>
/// Without a surface model (<see cref="Region.Surface"/> null), or outside its cover, nothing changes.
/// </summary>
public static partial class OsmRoads
{
    /// <summary>A deck at least this long is fitted with a slight curve, a shorter one straight.</summary>
    public const double LidarCurveFrom = 40;

    /// <summary>A clear deck: this share of its stations lies within <see cref="LidarNear"/> of the fitted line.</summary>
    public const double LidarShare = 0.7, LidarNear = 0.25;

    /// <summary>Seen through trusses, trees and cars: this share within this much, and next to nothing more than <see cref="LidarBelow"/> under it.</summary>
    public const double LidarCoverShare = 0.6, LidarCoverNear = 0.2, LidarBelow = 0.4, LidarBelowShare = 0.05;

    /// <summary>A fitted deck may not lie further than this under the ground, nor miss its approach by more.</summary>
    public const double LidarMeets = 0.6;

    /// <summary>
    /// The ground of what goes on from a deck comes up to it within this many metres of its end, at this grade at most from there: the
    /// bank's brink. A surface that hangs over it all the way is trees, a roof or a walkway between buildings, not a deck to drive onto.
    /// </summary>
    public const double LidarMeetReach = 25, LidarMeetGrade = 0.04;

    /// <summary>
    /// Without a clear deck, the pit test and the raw surface must agree within this much, and within half the pit's depth: the surface
    /// lies nearer the brink than the end.
    /// </summary>
    public const double LidarAgree = 0.7;

    /// <summary>The pit test asks for this much where the surface confirms it (<see cref="EndMinRaise"/> on its own).</summary>
    public const double LidarPit = 0.5;

    /// <summary>The surface over a track is its rails and ballast, this much over the line's ground.</summary>
    public const double LidarRailTop = 0.2;

    /// <summary>
    /// OSM and the lidar lie a metre or two apart: a deck is looked for this far to either side of its line at most (half its width, at
    /// least 1 m), every half metre. The best is where the surface is level across and lies closest to one line.
    /// </summary>
    public const double LidarAside = 2;

    /// <summary>
    /// And level across: half the deck's stations spread no more than this over the width read, plus so much a metre of it (a banked
    /// road). Lorries along one lane, or a line on its deck's edge, do not give its height (the 401 over Pond Mills Rd, London).
    /// </summary>
    public const double LidarLevel = 0.5, LidarBanked = 0.05;

    /// <summary>What the surface model says of a bridge: how it is laid, its parts' heights (as ground heights, by the share of the way along), its raised ends.</summary>
    internal sealed class LidarBridge
    {
        /// <summary>1 the fitted deck, 2 ends the pit test and the surface agree on, 3 as without a surface model.</summary>
        public int Rule = 3;
        public int Ways;
        public double Share;
        public string Why = "";
        /// <summary>Its first part, for the log.</summary>
        public required Part Of;
        /// <summary>Rule 1: each part's heights at even steps from its first point to its last.</summary>
        public readonly Dictionary<(long Id, int Index), double[]> Heights = new();
        /// <summary>Rule 1: the open ends' heights. Rule 2: the ends the two sources agree on (the pit's own height is taken).</summary>
        public readonly Dictionary<(double Lat, double Lon), double> Ends = new();
    }

    /// <summary>A bridge's open end whose height the surface model changed, for the log.</summary>
    public sealed record DeckEndChange(string Way, RoadClass Cls, double Lat, double Lon, double Before, double After, int Rule, int Ways, double Share, string Why);

    /// <summary>A line that passes under a changed bridge: the clearance under the deck as the game draws it, before and after.</summary>
    public sealed record DeckCrossing(string Way, string Under, RoadClass Cls, double Lat, double Lon, double Before, double After);

    /// <summary>One bridge: its parts by their index in the frame's lines, in the order they are laid.</summary>
    private sealed record Chain(List<Run> Runs, List<int> Parts, string Key);

    /// <summary>Parts one behind the other, each with whether it is walked backwards; a branch starts (or ends) on a run laid before it.</summary>
    private sealed record Run(List<(int Line, bool Back)> Steps);

    private static (long, long) PointKey(double lat, double lon) => ((long)Math.Round(lat * 1e7), (long)Math.Round(lon * 1e7));   // to a centimetre

    /// <summary>
    /// The bridges of a frame: bridge parts that meet, by position (a merged dual carriageway's ramps keep their own node ids), at an end or
    /// at a point of one of them (a junction on the deck). Each is cut into runs, the longest first.
    /// </summary>
    private static List<Chain> Chains(List<Planar> lines)
    {
        var at = new Dictionary<((long, long), bool), List<int>>();
        var bridges = new List<int>();
        for (int k = 0; k < lines.Count; k++)
        {
            var p = lines[k].P;
            if ((p.Flags & RoadFlags.Bridge) == 0 || lines[k].X.Length < 2) continue;
            bridges.Add(k);
            for (int i = 0; i < p.Lat.Length; i++)
            {
                var key = (PointKey(p.Lat[i], p.Lon[i]), p.Rail);
                if (!at.TryGetValue(key, out var list)) at[key] = list = new();
                if (!list.Contains(k)) list.Add(k);
            }
        }
        var chains = new List<Chain>();
        var seen = new HashSet<int>();
        foreach (int start in bridges)
        {
            if (!seen.Add(start)) continue;
            var parts = new List<int>();
            var queue = new Queue<int>([start]);
            while (queue.TryDequeue(out int k))
            {
                parts.Add(k);
                var p = lines[k].P;
                for (int i = 0; i < p.Lat.Length; i++)
                    foreach (int o in at[(PointKey(p.Lat[i], p.Lon[i]), p.Rail)])
                        // two parts meet where one of them ends
                        if ((i == 0 || i == p.Lat.Length - 1 || IsEnd(lines[o].P, p.Lat[i], p.Lon[i])) && seen.Add(o)) queue.Enqueue(o);
            }
            parts.Sort((a, b) => { int c = lines[a].P.Id.CompareTo(lines[b].P.Id); return c != 0 ? c : lines[a].P.Index.CompareTo(lines[b].P.Index); });
            var left = new HashSet<int>(parts);
            var runs = new List<Run>();
            while (left.Count > 0)
            {
                Run? best = null;
                double longest = -1;
                foreach (int k in parts)
                    if (left.Contains(k))
                        foreach (bool back in (bool[])[false, true])
                        {
                            var run = Follow(k, back);
                            double length = run.Steps.Sum(s => lines[s.Line].Along[^1]);
                            if (length > longest + 0.01) (best, longest) = (run, length);
                        }
                runs.Add(best!);
                foreach (var (k, _) in best!.Steps) left.Remove(k);
            }
            // a branch is laid once a run it starts from is: order them so, from the longest that starts on no other
            int root = Math.Max(runs.FindIndex(r => !Ends(r).Any(e => runs.Any(o => o != r && o.Steps.Any(s => Has(lines[s.Line].P, e.Lat, e.Lon))))), 0);
            var laid = new List<Run> { runs[root] };
            runs.RemoveAt(root);
            while (runs.Count > 0)
            {
                int next = runs.FindIndex(r => Ends(r).Any(e => laid.Any(l => l.Steps.Any(s => Has(lines[s.Line].P, e.Lat, e.Lon)))));
                if (next < 0) next = 0;
                laid.Add(runs[next]);
                runs.RemoveAt(next);
            }
            chains.Add(new Chain(laid, parts, string.Join(",", parts.Select(k => $"{lines[k].P.Id}/{lines[k].P.Index}"))));

            Run Follow(int k, bool back)
            {
                var steps = new List<(int, bool)> { (k, back) };
                var used = new HashSet<int> { k };
                // on only where each is the other's best: a ramp that leaves a deck does not take the deck's other half with it
                while (Next(k, back) is { } go && !used.Contains(go.Line) && Next(go.Line, !go.Back) == (k, !back))
                {
                    steps.Add(go);
                    used.Add(go.Line);
                    (k, back) = go;
                }
                return new Run(steps);
            }

            (int Line, bool Back)? Next(int k, bool back)
            {
                var l = lines[k];
                var p = l.P;
                int e = back ? 0 : p.Lat.Length - 1, before = back ? 1 : e - 1;
                double ux = l.X[e] - l.X[before], uy = l.Y[e] - l.Y[before];
                (int Line, bool Back)? on = null;
                double score = 0.5;   // straight on, or nearly: 60 degrees at most
                foreach (int o in at[(PointKey(p.Lat[e], p.Lon[e]), p.Rail)])
                {
                    if (o == k || !left.Contains(o)) continue;
                    var q = lines[o];
                    foreach (bool b in (bool[])[false, true])
                    {
                        int s = b ? q.X.Length - 1 : 0, n = b ? s - 1 : 1;
                        if (PointKey(q.P.Lat[s], q.P.Lon[s]) != PointKey(p.Lat[e], p.Lon[e])) continue;
                        double vx = q.X[n] - q.X[s], vy = q.Y[n] - q.Y[s];
                        double cos = (ux * vx + uy * vy) / Math.Max(Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy)), 1e-9);
                        double sc = cos <= 0.5 ? 0 : cos + (q.P.Cls == p.Cls ? 1 : 0);
                        if (sc > score) (score, on) = (sc, (o, b));
                    }
                }
                return on;
            }
        }
        return chains;

        IEnumerable<(double Lat, double Lon)> Ends(Run r) => [EndOf(lines, r, false), EndOf(lines, r, true)];
        static bool IsEnd(Part p, double lat, double lon) => PointKey(p.Lat[0], p.Lon[0]) == PointKey(lat, lon) || PointKey(p.Lat[^1], p.Lon[^1]) == PointKey(lat, lon);
        static bool Has(Part p, double lat, double lon)
        {
            for (int i = 0; i < p.Lat.Length; i++)
                if (PointKey(p.Lat[i], p.Lon[i]) == PointKey(lat, lon)) return true;
            return false;
        }
    }

    /// <summary>A run's first or last point.</summary>
    private static (double Lat, double Lon) EndOf(List<Planar> lines, Run r, bool last)
    {
        var (k, back) = last ? r.Steps[^1] : r.Steps[0];
        var p = lines[k].P;
        return last != back ? (p.Lat[^1], p.Lon[^1]) : (p.Lat[0], p.Lon[0]);
    }

    /// <summary>
    /// What the surface model says of each bridge of a frame, by its line's index. A bridge is looked at once a run, in the first frame that has
    /// the ground of all its deck and approaches, so that every frame that cuts it lays the same deck.
    /// </summary>
    private static Dictionary<int, LidarBridge> LidarDecks<TTile>(Region region, List<Planar> lines, IRoadSpace<TTile> space) where TTile : struct, IEquatable<TTile>
    {
        var result = new Dictionary<int, LidarBridge>();
        var surface = region.Surface!;
        var chains = Chains(lines);
        if (chains.Count == 0) return result;
        // the lines that may go on from a bridge's end, by the points they pass
        var free = new Dictionary<(long, long), List<(int Line, int Point)>>();
        var byEnd = new Dictionary<long, List<int>>();
        for (int k = 0; k < lines.Count; k++)
        {
            var p = lines[k].P;
            if (p.IsStructure || lines[k].X.Length < 2) continue;
            for (int i = 0; i < p.Lat.Length; i++)
            {
                var key = PointKey(p.Lat[i], p.Lon[i]);
                if (!free.TryGetValue(key, out var list)) free[key] = list = new();
                list.Add((k, i));
            }
            foreach (long r in (long[])[p.Refs[0], p.Refs[^1]])
            {
                if (!byEnd.TryGetValue(r, out var list)) byEnd[r] = list = new();
                list.Add(k);
            }
        }
        foreach (var chain in chains)
        {
            if (!region.LidarBridges.TryGetValue(chain.Key, out var bridge))
            {
                bridge = Look(chain);
                if (bridge == null) continue;   // part of its ground is outside this frame
                region.LidarBridges[chain.Key] = bridge;
            }
            foreach (int k in chain.Parts) result[k] = bridge;
        }
        return result;

        LidarBridge? Look(Chain chain)
        {
            var b = new LidarBridge { Of = lines[chain.Parts[0]].P, Ways = chain.Parts.Select(k => lines[k].P.Id).Distinct().Count() };
            var laid = new Dictionary<(long, long), double>();   // the heights of the points of the runs laid so far
            var stations = new List<(Run Run, double[] S, List<Aside> Surface, double[] Ground)>();
            foreach (var run in chain.Runs)
            {
                if (Stations(lines, run, surface, space) is not { } st) return null;
                stations.Add((run, st.S, st.Surface, st.Ground));
            }
            for (int n = 0; n < chain.Runs.Count; n++)
            {
                var (run, s, top, ground) = stations[n];
                var cls = lines[run.Steps[0].Line].P.Cls;
                double limit = EndGrade(cls), length = s[^1], rail = cls == RoadClass.Railway ? LidarRailTop : 0;
                var (first, last) = (EndOf(lines, run, false), EndOf(lines, run, true));
                double? h0 = laid.TryGetValue(PointKey(first.Lat, first.Lon), out double a0) ? a0 : null, h1 = laid.TryGetValue(PointKey(last.Lat, last.Lon), out double a1) ? a1 : null;
                double[] deck;
                if (h0 is { } u && h1 is { } w) deck = s.Select(m => u + (w - u) * m / Math.Max(length, 1e-6)).ToArray();   // between two points of the deck
                else
                {
                    (double[]? Deck, double Share, string? Why) fit = default;
                    double least = double.MaxValue;
                    foreach (var aside in top)   // the line itself first
                    {
                        var z = aside.Z.Select(v => v - rail).ToArray();
                        var f = FitDeck(s, z, ground, limit, h0, h1);
                        if (f.Deck != null && (h0 is null && Misses(run, false, f.Deck[0]) || h1 is null && Misses(run, true, f.Deck[^1]))) f = (null, f.Share, "does not meet its approach");
                        double spread = Median(aside.Spread.Order().ToArray());
                        if (f.Deck != null && spread > LidarLevel + LidarBanked * lines[run.Steps[0].Line].P.Width * 0.7) f = (null, f.Share, "not level across (vehicles, trees, or the deck's edge)");
                        if (aside.Offset == 0) fit = f;
                        if (f.Deck == null) continue;
                        double score = spread + Enumerable.Range(0, s.Length).Average(i => Math.Min(Math.Abs(z[i] - f.Deck[i]), LidarNear)) + 0.02 * Math.Abs(aside.Offset);
                        if (score < least) (least, fit) = (score, f);
                    }
                    string? why = fit.Why;
                    if (why != null || fit.Deck == null)
                    {
                        if (n == 0) { b.Why = why!; b.Share = fit.Share; return Agree(chain, b, stations); }
                        // a branch the surface does not show: from its junction straight to the ground at its other end
                        double p0 = h0 ?? ground[0], p1 = h1 ?? ground[^1];
                        deck = s.Select(m => p0 + (p1 - p0) * m / Math.Max(length, 1e-6)).ToArray();
                    }
                    else
                    {
                        deck = fit.Deck;
                        if (n == 0) b.Share = fit.Share;
                        // an open end no lower than its own ground, and on it where the two all but agree; the correction fades into the deck
                        if (h0 is null) Seat(deck, s, ground[0], false);
                        if (h1 is null) Seat(deck, s, ground[^1], true);
                    }
                }
                Join(run, s, deck, laid);
                double from = 0;
                foreach (var (k, back) in run.Steps)
                {
                    var l = lines[k];
                    double len = l.Along[^1];
                    int steps = Math.Max(1, (int)Math.Ceiling(len));
                    var h = new double[steps + 1];
                    for (int i = 0; i <= steps; i++)
                    {
                        double m = len * i / steps;
                        h[i] = Interpolate(s, deck, from + (back ? len - m : m));
                    }
                    b.Heights[(l.P.Id, l.P.Index)] = h;
                    for (int i = 0; i < l.P.Lat.Length; i++) laid.TryAdd(PointKey(l.P.Lat[i], l.P.Lon[i]), Interpolate(s, deck, from + (back ? len - l.Along[i] : l.Along[i])));
                    from += len;
                }
                if (h0 is null) b.Ends[first] = deck[0];
                if (h1 is null) b.Ends[last] = deck[^1];
            }
            b.Rule = 1;
            return b;
        }

        // two runs that cross at a junction on the deck: the later one bends to the earlier one's height there, over 30 m either side
        void Join(Run run, double[] s, double[] deck, Dictionary<(long, long), double> laid)
        {
            double from = 0;
            foreach (var (k, back) in run.Steps)
            {
                var l = lines[k];
                double len = l.Along[^1];
                for (int i = 0; i < l.P.Lat.Length; i++)
                {
                    if (!laid.TryGetValue(PointKey(l.P.Lat[i], l.P.Lon[i]), out double h)) continue;
                    double m = from + (back ? len - l.Along[i] : l.Along[i]), d = h - Interpolate(s, deck, m);
                    if (Math.Abs(d) < 0.001) continue;
                    for (int j = 0; j < s.Length; j++)
                    {
                        double t = Math.Min(Math.Abs(s[j] - m) / 30, 1);
                        deck[j] += d * (1 - t * t * (3 - 2 * t));
                    }
                }
                from += len;
            }
        }

        // no ground comes up to the deck past its end: along the lines that go on from it, or straight on where none does
        bool Misses(Run run, bool last, double height)
        {
            var end = EndOf(lines, run, last);
            bool Meets(double x, double y, double d) => space.Ground.Sample(x, y) is { } g && Math.Abs(g - height) <= LidarMeets + LidarMeetGrade * d;
            if (free.TryGetValue(PointKey(end.Lat, end.Lon), out var on))
            {
                foreach (var (k, i) in on)
                    foreach (int dir in (int[])[-1, 1])
                    {
                        var l = lines[k];
                        double m0 = l.Along[i], room = dir > 0 ? l.Along[^1] - m0 : m0;
                        for (double d = 0; d <= Math.Min(room, LidarMeetReach); d += 1)
                        {
                            var (x, y) = At(l, m0 + dir * d);
                            if (Meets(x, y, d)) return false;
                        }
                    }
                return true;
            }
            var (q, back) = last ? run.Steps[^1] : run.Steps[0];
            var deck = lines[q];
            int e = last != back ? deck.X.Length - 1 : 0, before = e == 0 ? 1 : e - 1;
            double ux = deck.X[e] - deck.X[before], uy = deck.Y[e] - deck.Y[before], len = Math.Max(Math.Sqrt(ux * ux + uy * uy), 1e-9);
            for (double d = 0; d <= LidarMeetReach; d += 1)
                if (Meets(deck.X[e] + ux / len * d, deck.Y[e] + uy / len * d, d)) return false;
            return true;
        }

        // the second rule: the ends in a pit whose brink the raw surface confirms, at the end or 5 m in
        LidarBridge Agree(Chain chain, LidarBridge b, List<(Run Run, double[] S, List<Aside> Surface, double[] Ground)> stations)
        {
            foreach (var (run, s, asides, _) in stations)
                foreach (bool last in (bool[])[false, true])
                {
                    var at = EndOf(lines, run, last);
                    int k = last ? run.Steps[^1].Line : run.Steps[0].Line;
                    var p = lines[k].P;
                    long node = PointKey(p.Lat[0], p.Lon[0]) == PointKey(at.Lat, at.Lon) ? p.Refs[0] : p.Refs[^1];
                    if (p.Ends == null || !p.Ends.Any(e => IsOpenEnd(e, at.Lat, at.Lon))) continue;
                    if (Pit(lines, byEnd, k, at, node, space, LidarPit) is not { } pit) continue;
                    double rail = p.Cls == RoadClass.Railway ? LidarRailTop : 0;
                    bool agree = false;
                    foreach (double d in (double[])[0, Math.Min(5, s[^1] / 2)])
                    foreach (var (_, top, _) in asides.Where(a => Math.Abs(a.Offset) <= 1))   // as far apart as OSM and the lidar lie
                    {
                        double m = last ? s[^1] - d : d;
                        var near = Enumerable.Range(0, s.Length).Where(i => Math.Abs(s[i] - m) <= 1.01 && !double.IsNaN(top[i])).Select(i => top[i]).Order().ToArray();
                        if (near.Length > 0 && Math.Abs(Median(near) - rail - pit.Ground) <= Math.Min(LidarAgree, (pit.Ground - pit.Own) / 2)) agree = true;
                    }
                    if (!agree) continue;
                    b.Ends[at] = pit.Ground;
                    b.Rule = 2;
                }
            return b;
        }
    }

    /// <summary>The surface along a line this far aside of a run: its median and its spread (the middle 80 %) across the deck.</summary>
    private sealed record Aside(double Offset, double[] Z, double[] Spread);

    /// <summary>
    /// A run every metre: the metres along, the surface (the median across the deck's width without its edges; over both carriageways of a
    /// merged road without the gap between them), NaN outside the surface model, on the line first and then to either side of it
    /// (<see cref="LidarAside"/>), and the ground. Null where the frame lacks its ground.
    /// </summary>
    private static (double[] S, List<Aside> Surface, double[] Ground)? Stations<TTile>(List<Planar> lines, Run run, Func<double, double, double> surface, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        double total = run.Steps.Sum(s => lines[s.Line].Along[^1]);
        int n = Math.Max(1, (int)Math.Ceiling(total));
        var s = new double[n + 1];
        double far = Math.Floor(Math.Clamp(run.Steps.Max(q => lines[q.Line].P.Width) / 2, 1, LidarAside) * 2) / 2;
        var asides = new List<Aside> { new(0, new double[n + 1], new double[n + 1]) };
        for (double o = 0.5; o <= far; o += 0.5)
            foreach (int sign in (int[])[-1, 1]) asides.Add(new Aside(sign * o, new double[n + 1], new double[n + 1]));
        var read = new Dictionary<int, double>();
        var ground = new double[n + 1];
        int step = 0;
        double from = 0;
        var across = new List<double>();
        for (int i = 0; i <= n; i++)
        {
            s[i] = total * i / n;
            while (step < run.Steps.Count - 1 && s[i] > from + lines[run.Steps[step].Line].Along[^1]) from += lines[run.Steps[step++].Line].Along[^1];
            var (k, back) = run.Steps[step];
            var l = lines[k];
            double len = l.Along[^1], m = Math.Clamp(back ? len - (s[i] - from) : s[i] - from, 0, len);
            int j = Array.BinarySearch(l.Along, m);
            j = Math.Clamp(j >= 0 ? j + 1 : ~j, 1, l.X.Length - 1);
            double t = Math.Clamp((m - l.Along[j - 1]) / Math.Max(l.Along[j] - l.Along[j - 1], 1e-9), 0, 1);
            var (x, y) = (l.X[j - 1] + (l.X[j] - l.X[j - 1]) * t, l.Y[j - 1] + (l.Y[j] - l.Y[j - 1]) * t);
            if (space.Ground.Sample(x, y) is not { } g) return null;
            ground[i] = g;
            var p = l.P;
            double lat = p.Lat[j - 1] + (p.Lat[j] - p.Lat[j - 1]) * t, lon = p.Lon[j - 1] + (p.Lon[j] - p.Lon[j - 1]) * t;
            const double PerLat = 111_130;
            double perLon = 111_320 * Math.Cos(lat * Math.PI / 180);
            double dx = (p.Lon[j] - p.Lon[j - 1]) * perLon, dy = (p.Lat[j] - p.Lat[j - 1]) * PerLat, dl = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-9);
            read.Clear();
            var offsets = Across(p, m).ToArray();
            foreach (var aside in asides)
            {
                across.Clear();
                foreach (double at in offsets)
                {
                    double o = at + (back ? -aside.Offset : aside.Offset);   // the same side all along the run
                    int key = (int)Math.Round(o * 100);
                    if (!read.TryGetValue(key, out double h)) read[key] = h = surface(lat + o * dx / dl / PerLat, lon - o * dy / dl / perLon);
                    if (!double.IsNaN(h)) across.Add(h);
                }
                across.Sort();
                aside.Z[i] = across.Count == 0 ? double.NaN : Median(across);
                aside.Spread[i] = across.Count == 0 ? 0 : across[(int)Math.Round((across.Count - 1) * 0.9)] - across[(int)Math.Round((across.Count - 1) * 0.1)];
            }
        }
        return (s, asides, ground);
    }

    /// <summary>The sideways offsets a deck is read at: the middle 70 % of its width (of each carriageway's, for a merged road), every half metre.</summary>
    private static IEnumerable<double> Across(Part p, double along)
    {
        double gap = p.Merged is { Count: > 0 } spans ? (spans.Find(q => along <= q.To) ?? spans[^1]).GapM : 0;
        if (gap <= 0)
        {
            for (double r = Math.Max(p.Width * 0.35, 0.5), o = -r; o <= r + 1e-6; o += 0.5) yield return o;
            yield break;
        }
        double side = Math.Max((p.Width - gap) / 2, 1), centre = gap / 2 + side / 2, reach = Math.Max(side * 0.35, 0.5);
        foreach (int sign in (int[])[-1, 1])
            for (double o = -reach; o <= reach + 1e-6; o += 0.5) yield return sign * centre + o;
    }

    private static double Median(IReadOnlyList<double> sorted) =>
        sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;

    private static double Interpolate(double[] s, double[] z, double m)
    {
        int i = Array.BinarySearch(s, m);
        if (i >= 0) return z[i];
        i = Math.Clamp(~i, 1, s.Length - 1);
        return z[i - 1] + (z[i] - z[i - 1]) * Math.Clamp((m - s[i - 1]) / Math.Max(s[i] - s[i - 1], 1e-9), 0, 1);
    }

    /// <summary>
    /// The deck's line through its surface (<paramref name="z"/> at <paramref name="s"/> metres along): straight, or slightly curved from
    /// <see cref="LidarCurveFrom"/> on, the one most stations lie on; from a height it must start or end at where one is given (a branch).
    /// Not found where too few lie on it, where it is steeper than such a deck may be, or where it lies under the ground.
    /// </summary>
    internal static (double[]? Deck, double Share, string? Why) FitDeck(double[] s, double[] z, double[] ground, double grade, double? start = null, double? end = null)
    {
        double length = s[^1], edge = Math.Min(1.5, length * 0.15);
        if (z.Any(double.IsNaN)) return (null, 0, "outside the surface model");
        var inner = Enumerable.Range(0, s.Length).Where(i => s[i] >= edge && s[i] <= length - edge).ToArray();
        if (inner.Length < 4) return (null, 0, "too short to tell");
        bool curved = length >= LidarCurveFrom;
        double? anchor = start ?? end;
        double A(double m) => (start is null && end is not null ? length - m : m) / length;   // an anchored line runs from its anchor
        int free = (curved ? 3 : 2) - (anchor is null ? 0 : 1);
        var clear = Best(LidarNear, 0, 0, 4);
        var (deck, share, why) = Judge(clear, LidarNear, LidarShare, 1);
        if (deck != null) return (deck, share, null);
        // under trusses, trees and cars: the line with the most on it and next to nothing below
        if (inner.Length >= 8)
        {
            var under = Best(LidarCoverNear, LidarBelow, curved ? 0.4 : 0.3, 1);
            var second = Judge(under, LidarCoverNear, LidarCoverShare, LidarBelowShare);
            if (second.Deck != null) return second;
        }
        return (null, share, why);

        double Value(double[] c, double m)
        {
            double a = A(m);
            return anchor is { } h ? h + a * (c[0] + (c.Length > 1 ? a * c[1] : 0)) : c[0] + a * (c[1] + (c.Length > 2 ? a * c[2] : 0));
        }

        double[]? Solve(IReadOnlyList<int> on)
        {
            var m = new double[free, free + 1];
            var b = new double[free];
            foreach (int i in on)
            {
                double a = A(s[i]), v = z[i] - (anchor ?? 0);
                b[0] = anchor is null ? 1 : a;
                for (int q = 1; q < free; q++) b[q] = b[q - 1] * a;
                for (int r = 0; r < free; r++)
                {
                    for (int q = 0; q < free; q++) m[r, q] += b[r] * b[q];
                    m[r, free] += b[r] * v;
                }
            }
            for (int c = 0; c < free; c++)
            {
                int top = c;
                for (int r = c + 1; r < free; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[top, c])) top = r;
                if (Math.Abs(m[top, c]) < 1e-12) return null;
                if (top != c) for (int q = 0; q <= free; q++) (m[c, q], m[top, q]) = (m[top, q], m[c, q]);
                for (int r = 0; r < free; r++)
                {
                    if (r == c) continue;
                    double f = m[r, c] / m[c, c];
                    for (int q = c; q <= free; q++) m[r, q] -= f * m[c, q];
                }
            }
            return Enumerable.Range(0, free).Select(c => m[c, free] / m[c, c]).ToArray();
        }

        // through every choice of a few evenly spread stations, so that the same deck always gives the same line
        double[]? Best(double near, double below, double spread, int rounds)
        {
            int count = Math.Min(inner.Length, 24);
            var picks = Enumerable.Range(0, count).Select(i => inner[(int)Math.Round((double)i * (inner.Length - 1) / Math.Max(count - 1, 1))]).Distinct().ToArray();
            double[]? best = null;
            double most = double.MinValue, off = double.MaxValue;
            var chosen = new int[free];
            Choose(0, 0);
            if (best == null) return null;
            for (int r = 0; r < rounds; r++)
            {
                var on = inner.Where(i => Math.Abs(z[i] - Value(best, s[i])) < near).ToArray();
                if (on.Length <= free || Solve(on) is not { } better) break;
                best = better;
            }
            return best;

            void Choose(int n, int from)
            {
                if (n < free)
                {
                    for (int i = from; i < picks.Length; i++) { chosen[n] = picks[i]; Choose(n + 1, i + 1); }
                    return;
                }
                if (free > 1 && s[chosen[^1]] - s[chosen[0]] < length * spread || Solve(chosen) is not { } c) return;
                double score = 0, sum = 0;
                foreach (int i in inner)
                {
                    double d = z[i] - Value(c, s[i]);
                    if (Math.Abs(d) < near) { score++; sum += Math.Abs(d); }
                    else if (below > 0 && d < -below) score -= 2;
                }
                if (score > most || score == most && sum < off) (most, off, best) = (score, sum, c);
            }
        }

        (double[]? Deck, double Share, string? Why) Judge(double[]? c, double near, double least, double belowShare)
        {
            if (c == null) return (null, 0, "rough");
            double share = (double)inner.Count(i => Math.Abs(z[i] - Value(c, s[i])) < near) / inner.Length;
            if (share < least || inner.Count(i => z[i] - Value(c, s[i]) < -LidarBelow) > belowShare * inner.Length) return (null, share, "rough (trees, cars, a line beside its bridge, or no deck)");
            var line = s.Select(m => Value(c, m)).ToArray();
            for (int i = 1; i < s.Length; i++)
                if (Math.Abs(line[i] - line[i - 1]) > grade * 1.25 * (s[i] - s[i - 1]) + 1e-9) return (null, share, "too steep for a deck");
            for (int i = 0; i < s.Length; i++)
                if (line[i] < ground[i] - LidarMeets) return (null, share, "under the ground");
            return (line, share, null);
        }
    }

    /// <summary>An open end no lower than its ground, and exactly on it within 5 cm; what that takes fades out over 30 m, or half the deck.</summary>
    private static void Seat(double[] deck, double[] s, double ground, bool last)
    {
        double d = ground - (last ? deck[^1] : deck[0]);
        if (d <= 0 && d < -0.05) return;
        double over = Math.Min(30, s[^1] / 2);
        for (int i = 0; i < s.Length; i++)
        {
            double t = Math.Min((last ? s[^1] - s[i] : s[i]) / Math.Max(over, 1e-6), 1);
            deck[i] += d * (1 - t * t * (3 - 2 * t));
        }
    }

    /// <summary>A bridge part laid on its fitted deck: its points, and more of them where the deck curves away from straight between two.</summary>
    private static Planar OnDeck(Planar l, double[] heights)
    {
        double length = Math.Max(l.Along[^1], 1e-6);
        double H(double m)
        {
            double f = Math.Clamp(m / length, 0, 1) * (heights.Length - 1);
            int i = Math.Min((int)f, heights.Length - 2);
            return heights[i] + (heights[i + 1] - heights[i]) * (f - i) + EndLift;
        }
        var x = new List<double> { l.X[0] };
        var y = new List<double> { l.Y[0] };
        var z = new List<double> { H(0) };
        var along = new List<double> { 0 };
        for (int i = 1; i < l.X.Length; i++)
        {
            double a = l.Along[i - 1], b = l.Along[i], ha = H(a), hb = H(b), off = 0;
            int n = (int)Math.Ceiling((b - a) / 4);
            for (int j = 1; j < n; j++) off = Math.Max(off, Math.Abs(H(a + (b - a) * j / n) - (ha + (hb - ha) * j / n)));
            for (int j = off > 0.005 ? 1 : n; j < n; j++)
            {
                double t = (double)j / n;
                x.Add(l.X[i - 1] + (l.X[i] - l.X[i - 1]) * t);
                y.Add(l.Y[i - 1] + (l.Y[i] - l.Y[i - 1]) * t);
                z.Add(H(a + (b - a) * t));
                along.Add(a + (b - a) * t);
            }
            x.Add(l.X[i]);
            y.Add(l.Y[i]);
            z.Add(hb);
            along.Add(b);
        }
        return new Planar(l.P, x.ToArray(), y.ToArray(), z.ToArray(), along.ToArray(), true);
    }

    /// <summary>The structure's depth as the game draws it (<c>BridgeBuilder.Size</c>, the plain slab of <c>RoadMeshBuilder</c> for paths and tracks): keep them in step.</summary>
    private static double DeckDepth(RoadClass cls, double over)
    {
        if (cls is RoadClass.Railway or RoadClass.Path) return 0.7;
        bool motorway = cls is RoadClass.Motorway or RoadClass.Expressway or RoadClass.Ramp, viaduct = over >= 10;
        return Math.Clamp(over - 4.6, 0.6, motorway ? (viaduct ? 2.2 : 1.3) : viaduct ? 1.5 : 0.9);
    }

    /// <summary>
    /// What the surface model changed on the leaves this frame writes: the bridges' open ends, and every line under a changed bridge
    /// with its clearance as it was and as it is.
    /// </summary>
    private static void LogDecks<TTile>(Region region, Dictionary<int, LidarBridge> decks, List<Planar> before, List<Planar> after,
        Dictionary<int, List<RoadExtractor.Notch>> keptBefore, Dictionary<int, List<RoadExtractor.Notch>> keptAfter,
        Dictionary<int, List<RoadExtractor.Notch>>? raisedBefore, Dictionary<int, List<RoadExtractor.Notch>>? raisedAfter, IRoadSpace<TTile> space)
        where TTile : struct, IEquatable<TTile>
    {
        foreach (var (k, b) in decks)
        {
            var (was, now) = (before[k], after[k]);
            if (!was.Structure || !now.Structure || was.P.Ends == null) continue;
            var p = now.P;
            foreach (int end in (int[])[0, 1])
            {
                var at = end == 0 ? (p.Lat[0], p.Lon[0]) : (p.Lat[^1], p.Lon[^1]);
                double h0 = end == 0 ? was.Z[0] : was.Z[^1], h1 = end == 0 ? now.Z[0] : now.Z[^1];
                if (!IsOpenEnd(p.Ends![end], at.Item1, at.Item2) || Math.Abs(h1 - h0) < 0.01) continue;
                if (!space.Writes(space.TileAt(end == 0 ? now.X[0] : now.X[^1], end == 0 ? now.Y[0] : now.Y[^1]))) continue;
                region.DeckEndChanges.TryAdd((p.Id, p.Index, end), new DeckEndChange(p.Uuid, p.Cls, at.Item1, at.Item2, h0, h1, b.Rule, b.Ways, b.Share, b.Why));
            }
            bool moved = Enumerable.Range(0, now.X.Length).Any(i => Math.Abs(now.Z[i] - Interpolate(was.Along, was.Z, now.Along[i])) > 0.01);
            if (!moved) continue;
            double minX = now.X.Min(), maxX = now.X.Max(), minY = now.Y.Min(), maxY = now.Y.Max();
            for (int q = 0; q < after.Count; q++)
            {
                var low = after[q];
                if (low.Structure || low.X.Length < 2 || low.X.Min() > maxX || low.X.Max() < minX || low.Y.Min() > maxY || low.Y.Max() < minY) continue;
                if (Touches(low.P, p) || Crossing(low, now) is not { } c || Crossing(before[q], was) is not { } c0) continue;
                if (!space.Writes(space.TileAt(c.X, c.Y)) || space.Ground.Sample(c.X, c.Y) is not { } g) continue;
                double lowBefore = Under(keptBefore, raisedBefore), lowAfter = Under(keptAfter, raisedAfter);
                region.DeckCrossings.TryAdd((p.Id, p.Index, low.P.Id, low.P.Index), new DeckCrossing(p.Uuid, low.P.Uuid, low.P.Cls, c.Lat, c.Lon,
                    c0.DeckZ - lowBefore - DeckDepth(p.Cls, c0.DeckZ - lowBefore), c.DeckZ - lowAfter - DeckDepth(p.Cls, c.DeckZ - lowAfter)));

                double Under(Dictionary<int, List<RoadExtractor.Notch>>? kept, Dictionary<int, List<RoadExtractor.Notch>>? raised)
                {
                    var h = new double[] { g };
                    foreach (var windows in (Dictionary<int, List<RoadExtractor.Notch>>?[])[kept, raised])
                        if (windows != null && windows.TryGetValue(q, out var n)) RoadExtractor.Lower(n.ToArray(), c.Along, [0], h, 0);
                    return h[0] + EndLift;
                }
            }
        }
    }

    /// <summary>The changed bridge ends and the clearances under changed bridges (#3514), in the region's temporary folder.</summary>
    public const string DecksFileName = "osm_decks.tsv";

    /// <summary><see cref="DecksFileName"/>, sorted, and a summary on the console with every clearance that shrank or is under 4.5 m over a road.</summary>
    public static void WriteDecks(Region region, string dir)
    {
        var inv = CultureInfo.InvariantCulture;
        var ends = region.DeckEndChanges.OrderBy(e => e.Key.Id).ThenBy(e => e.Key.Part).ThenBy(e => e.Key.End).Select(e => e.Value).ToList();
        var under = region.DeckCrossings.OrderBy(e => e.Key.Id).ThenBy(e => e.Key.Part).ThenBy(e => e.Key.Low).ThenBy(e => e.Key.LowPart).Select(e => e.Value).ToList();
        var text = new System.Text.StringBuilder("# osm_decks v1: bridge ends and clearances the surface model changed, and the rule (1 to 3) each bridge is laid by (#3514)\nkind\tway\tclass\tlat\tlon\tbefore\tafter\trule\tways\tshare\tunder\twhy\n");
        foreach (var e in ends) text.Append(inv, $"end\t{e.Way}\t{e.Cls}\t{e.Lat:F6}\t{e.Lon:F6}\t{e.Before:F2}\t{e.After:F2}\t{e.Rule}\t{e.Ways}\t{e.Share:F2}\t\t{e.Why}\n");
        foreach (var c in under) text.Append(inv, $"clearance\t{c.Way}\t{c.Cls}\t{c.Lat:F6}\t{c.Lon:F6}\t{c.Before:F2}\t{c.After:F2}\t\t\t\t{c.Under}\t\n");
        foreach (var b in region.LidarBridges.Values.OrderBy(b => b.Of.Id).ThenBy(b => b.Of.Index))
            text.Append(inv, $"bridge\t{b.Of.Uuid}\t{b.Of.Cls}\t{b.Of.Lat[0]:F6}\t{b.Of.Lon[0]:F6}\t\t\t{b.Rule}\t{b.Ways}\t{b.Share:F2}\t\t{b.Why}\n");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, DecksFileName), text.ToString());
        var bridges = region.LidarBridges.Values.ToList();
        Console.WriteLine(string.Create(inv, $"  decks from the surface model (#3514): {bridges.Count} bridges, {bridges.Count(b => b.Rule == 1)} on their fitted deck ({bridges.Count(b => b.Rule == 1 && b.Ways > 1)} of several ways), ")
            + string.Create(inv, $"{bridges.Count(b => b.Rule == 2)} raised where pit test and surface agree, {bridges.Count(b => b.Rule == 3)} as before; {ends.Count} ends changed, {ends.Count(e => Math.Abs(e.After - e.Before) > 0.5)} by over 0.5 m"));
        foreach (var c in under)
        {
            bool road = c.Cls is not (RoadClass.Path or RoadClass.Track or RoadClass.Railway);
            if (c.After < c.Before - 0.01) Console.WriteLine(string.Create(inv, $"  deck clearance lost: {c.Under} ({c.Cls}) under {c.Way} at {c.Lat:F5},{c.Lon:F5}: {c.Before:F2} -> {c.After:F2} m"));
            if (road && c.After < 4.5) Console.WriteLine(string.Create(inv, $"  deck clearance under 4.5 m: {c.Under} ({c.Cls}) under {c.Way} at {c.Lat:F5},{c.Lon:F5}: {c.Before:F2} -> {c.After:F2} m"));
        }
    }
}
