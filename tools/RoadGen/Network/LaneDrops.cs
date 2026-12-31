using System.Globalization;
using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;

namespace UnitSport.Tools.RoadGen.Network;

/// <summary>
/// Where a one-way high-speed road (motorway, expressway, ramp) runs on with fewer lanes, or more, at a node with nothing else
/// (#2451; TLM draws the two pieces centred on one point, so the narrower simply started there, its lanes half a lane off the
/// wider one's and traffic jumping across): the wider piece carries the change as a transition. Its right lane (lanes) closes
/// over a 1:<see cref="TaperPerMetre"/> taper to the node (opens from it, a gain), and its lane block eases sideways
/// 1:<see cref="ShiftPerMetre"/> so the lanes that go on meet the narrower piece's exactly there; the narrower piece is
/// left alone. Its edge lines follow the lanes' edges and the closing lane's line ends where the taper starts; the game's traffic
/// follows the lanes and leaves a closing one through a gap before it ends. The wider piece's paved margins (left of the lanes,
/// right of them) ease to the narrower piece's own, the right one over the taper, so the pavement meets the narrower piece's
/// edge for edge (#3505: OSM draws a 1-lane and a 2-lane ramp both 8.5 m wide, so the closing lane's pavement stayed as shoulder
/// there, and the edge stepped a whole lane where the margin did not grow).
/// </summary>
public static class LaneDrops
{
    /// <summary>A closing (opening) lane's taper: metres along per metre across.</summary>
    public const double TaperPerMetre = 25;
    /// <summary>The lanes going on ease sideways this gently: metres along per metre across.</summary>
    public const double ShiftPerMetre = 50;
    /// <summary>Two piece ends this near are one node, m.</summary>
    private const double Near = 0.5;

    public sealed class Stats
    {
        public int Drops, Gains, Pieces, TooMany;
        public string Format() => string.Create(CultureInfo.InvariantCulture,
            $"    lane drops (#2451): {Drops:N0} lanes closing and {Gains:N0} opening at plain nodes, on {Pieces:N0} pieces; left as they were: {TooMany:N0} more than two lanes at once");
    }

    private static bool Candidate(RoadSegment s) => RoadCrossSection.IsHighSpeed(s.Class) && s.Attributes.OneWay != 0 && s.PointCount >= 2
        && !s.Attributes.Has(RoadAttrFlags.InTransition) && s.Surface == RoadSurface.Paved;

    /// <summary>A piece's travel start and end (x, z).</summary>
    private static ((double X, double Z) Start, (double X, double Z) End) Ends(RoadSegment s)
    {
        var a = ((double)s.Points[0], (double)s.Points[2]);
        var b = ((double)s.Points[^3], (double)s.Points[^1]);
        return s.Attributes.OneWay > 0 ? (a, b) : (b, a);
    }

    /// <summary>The lane changes' transitions; their lines go into <paramref name="lines"/> (the block's own paint).</summary>
    public static List<RoadTransition> Plan(List<RoadSegment> segments, List<RoadPaint> lines, IEnumerable<List<RoadPaint>> allPaint, Stats stats,
        MarkingRules? rules = null)
    {
        var fw = rules?.Freeway;   // a country's own freeway lines (#2488); null: the Swiss ones
        var result = new List<RoadTransition>();
        // every piece end by its node, to see that nothing else meets there
        var at = new Dictionary<(long, long), int>();
        (long, long) Key((double X, double Z) p) => ((long)Math.Round(p.X / Near), (long)Math.Round(p.Z / Near));
        int Count((double X, double Z) p)
        {
            var (kx, kz) = Key(p);
            int n = 0;
            for (long dx = -1; dx <= 1; dx++)
                for (long dz = -1; dz <= 1; dz++)
                    if (at.TryGetValue((kx + dx, kz + dz), out int c)) n += c;
            return n;
        }
        foreach (var s in segments)
        {
            // (a TLM Verbindung, a marked crossing stub, ends at a carriageway's node without breaking it)
            if (s.PointCount < 2 || s.Class == RoadClass.Link) continue;
            foreach (var p in new[] { ((double)s.Points[0], (double)s.Points[2]), ((double)s.Points[^3], (double)s.Points[^1]) })
                at[Key(p)] = at.GetValueOrDefault(Key(p)) + 1;
        }
        var ones = segments.Where(Candidate).ToList();
        var byStart = ones.GroupBy(s => Key(Ends(s).Start)).ToDictionary(g => g.Key, g => g.ToList());
        var byEnd = ones.GroupBy(s => Key(Ends(s).End)).ToDictionary(g => g.Key, g => g.ToList());
        // the one candidate going on from (coming into) a plain node
        RoadSegment? Next(RoadSegment a)
        {
            var end = Ends(a).End;
            if (Count(end) != 2 || !byStart.TryGetValue(Key(end), out var l)) return null;
            return l.FirstOrDefault(x => !ReferenceEquals(x, a) && Math.Abs(Ends(x).Start.X - end.X) < Near && Math.Abs(Ends(x).Start.Z - end.Z) < Near);
        }
        RoadSegment? Prev(RoadSegment a)
        {
            var start = Ends(a).Start;
            if (Count(start) != 2 || !byEnd.TryGetValue(Key(start), out var l)) return null;
            return l.FirstOrDefault(x => !ReferenceEquals(x, a) && Math.Abs(Ends(x).End.X - start.X) < Near && Math.Abs(Ends(x).End.Z - start.Z) < Near);
        }
        var events = new Dictionary<RoadSegment, List<Event>>(ReferenceEqualityComparer.Instance);
        foreach (var a in ones)
        {
            var b = Next(a);
            if (b is null) continue;
            int la = RampPlanner.Layout(a).Lanes, lb = RampPlanner.Layout(b).Lanes;
            if (la == lb) continue;
            if (Math.Abs(la - lb) > 2) { stats.TooMany++; continue; }
            bool drop = la > lb;
            var wide = drop ? a : b;
            var narrow = drop ? b : a;
            var (half, laneRight, lane, n) = RampPlanner.Layout(wide);
            var (oh, olr, ol, on) = RampPlanner.Layout(narrow);
            double ls = Math.Max(0, half + laneRight - n * lane), ols = Math.Max(0, oh + olr - on * ol);
            double shift = (-oh + ols) - (-half + ls);   // the narrower lane block's left edge less the wider's, right of travel
            double taper = (n - on) * lane * TaperPerMetre;
            double ease = Math.Max(taper, Math.Abs(shift) * ShiftPerMetre);
            // the run of pieces the change spreads over: back from a drop, on from a gain, while nothing else meets and the lanes stay
            var run = new List<RoadSegment> { wide };
            double room = RampPlanner.Widening.PlanLength(wide);
            for (var p = drop ? Prev(wide) : Next(wide); p is not null && room < ease && run.Count < 12 && RampPlanner.Layout(p).Lanes == n && !run.Contains(p);
                 p = drop ? Prev(p) : Next(p))
            {
                run.Add(p);
                room += RampPlanner.Widening.PlanLength(p);
            }
            var ev = new Event(drop, on, taper, shift, ease, room, ols, Math.Max(0, oh - olr));
            double d = 0;   // the node's distance from each piece's travel start (a drop) or end (a gain)
            foreach (var p in run)
            {
                double len = RampPlanner.Widening.PlanLength(p);
                d += len;
                if (!events.TryGetValue(p, out var list)) events[p] = list = new();
                list.Add(ev with { D = drop ? d : d - len });
            }
            if (drop) stats.Drops += n - on;
            else stats.Gains += n - on;
        }
        var ranges = new List<LineRanges>();   // each transition's, by its place in the result
        var replaced = new Dictionary<RoadSegment, RoadSegment>(ReferenceEqualityComparer.Instance);
        foreach (var (w, list) in events)
        {
            if (Transition(w, list) is not var (t, lineRanges)) continue;
            result.Add(t);
            ranges.Add(lineRanges);
            replaced[w] = t.Segment;
            stats.Pieces++;
        }
        if (replaced.Count == 0) return result;
        for (int i = 0; i < segments.Count; i++)
            if (replaced.TryGetValue(segments[i], out var copy)) segments[i] = copy;
        // the piece's own cross-section lines give way to the transition's
        foreach (var list in allPaint)
        {
            list.RemoveAll(p => p.Segment is { } on && replaced.ContainsKey(on) && p.Shape == PaintShape.Polyline
                && p.Type is PaintType.WhiteSolid or PaintType.WhiteDashed);
            for (int i = 0; i < list.Count; i++)
                if (list[i].Segment is { } on && replaced.TryGetValue(on, out var copy))
                {
                    var p = list[i];
                    list[i] = new RoadPaint
                    {
                        Shape = p.Shape, Type = p.Type, Variant = p.Variant, Rgba = p.Rgba, Width = p.Width, Dash = p.Dash, Gap = p.Gap,
                        Vertices = p.Vertices, Segment = copy, Offset = p.Offset, From = p.From, To = p.To, Transition = p.Transition,
                        Boundary = p.Boundary, Indices = p.Indices,
                    };
                }
        }
        for (int i = 0; i < result.Count; i++) lines.AddRange(Lines(result[i], ranges[i], fw));
        return result;
    }

    /// <summary>
    /// One lane change as a piece of its run sees it: a drop <see cref="D"/> m past the piece's travel start (the node downstream),
    /// a gain <see cref="D"/> m before it (the node upstream); <see cref="Keep"/> lanes go on, the rest close (open) over
    /// <see cref="Taper"/>, the lane block moving <see cref="Shift"/> m right of travel over <see cref="Ease"/> to meet the narrower
    /// road's; <see cref="Room"/> the run's length. At the node the paved margins are the narrower road's,
    /// <see cref="LeftMargin"/> (reached over the ease) and <see cref="RightMargin"/> (over the taper).
    /// </summary>
    private readonly record struct Event(bool Drop, int Keep, double Taper, double Shift, double Ease, double Room, double LeftMargin, double RightMargin)
    {
        public double D { get; init; }
        private double Scale => Ease > Room * 0.9 ? Room * 0.9 / Ease : 1;
        public double T => Taper * Scale;
        public double E => Ease * Scale;
        /// <summary>The node's distance from station <paramref name="s"/> of the piece: ahead for a drop, behind for a gain.</summary>
        public double FromNode(double s) => Drop ? D - s : D + s;
        public double Open(double s) => T <= 0 ? 1 : Math.Clamp(FromNode(s) / T, 0, 1);
        /// <summary>How far along its ease the change is at station <paramref name="s"/>: 0 at the ease's far end, 1 at the node.</summary>
        public double Eased(double s) => E <= 0 ? 0 : Math.Clamp(1 - FromNode(s) / E, 0, 1);
        public double Moved(double s) => Shift * Eased(s);
        /// <summary>The piece's stations where this change bends (its taper's and ease's far ends).</summary>
        public IEnumerable<double> Breaks() => Drop ? [D - T, D - E] : [T - D, E - D];
    }

    /// <summary>
    /// Where a transition's lane lines run: <see cref="Ranges"/>[j] is the line left of lane j, in metres of travel along the wider
    /// piece (<see cref="Length"/> long; the transition's own copy is <see cref="Own"/>); <see cref="N"/> its lanes.
    /// </summary>
    private readonly record struct LineRanges(int N, (double From, double To)[] Ranges, double Length, double Own);

    /// <summary>The wider piece <paramref name="w"/>'s transition carrying the changes <paramref name="events"/> it sees, and its lane lines' ranges.</summary>
    private static (RoadTransition Transition, LineRanges Lines)? Transition(RoadSegment w, List<Event> events)
    {
        double length = RampPlanner.Widening.PlanLength(w);
        if (length < 1) return null;
        var (half, laneRight, lane, n) = RampPlanner.Layout(w);
        double ls = Math.Max(0, half + laneRight - n * lane), rs = Math.Max(0, half - laneRight);
        double LaneW(int j, double s)
        {
            double open = 1;
            foreach (var e in events) if (j >= e.Keep) open = Math.Min(open, e.Open(s));
            return lane * open;
        }
        // the paved margins easing to the narrower road's (#3505); the lane block's left edge moves only by the shift
        double LeftM(double s) => ls + events.Sum(e => (e.LeftMargin - ls) * e.Eased(s));
        double RightM(double s) => rs + events.Sum(e => (e.RightMargin - rs) * (1 - e.Open(s)));
        double Left(double s) => -half + ls + events.Sum(e => e.Moved(s)) - LeftM(s);
        var travel = new List<double> { 0, length };
        travel.AddRange(events.SelectMany(e => e.Breaks()).Where(x => x > 0.3 && x < length - 0.3));
        travel.Sort();
        for (int i = travel.Count - 2; i > 0; i--) if (travel[i] - travel[i - 1] < 0.3) travel.RemoveAt(i);
        bool forward = w.Attributes.OneWay > 0;
        int m = travel.Count;
        var order = Enumerable.Range(0, m).Select(i => forward ? i : m - 1 - i).ToArray();
        float[] Along(Func<double, double> g) => order.Select(i => RoadTransition.Cm(g(travel[i]))).ToArray();
        sbyte dir = (sbyte)(forward ? 1 : -1);
        var carriage = new List<RoadTransitionStrip> { new() { Kind = StripKind.Hatch, Id = 1, Travel = 0, Widths = Along(LeftM) } };
        for (int j = 0; j < n; j++)
        {
            int jj = j;
            carriage.Add(new() { Kind = StripKind.CarLane, Id = 10 + j, Travel = dir, Widths = Along(s => LaneW(jj, s)) });
        }
        carriage.Add(new() { Kind = StripKind.Hatch, Id = 2, Travel = 0, Widths = Along(RightM) });
        if (!forward) carriage.Reverse();
        var left = RampPlanner.Widening.Bands(w.Attributes.Left, m, 100);
        var right = RampPlanner.Widening.Bands(w.Attributes.Right, m, 200);
        left.Reverse();
        var strips = new List<RoadTransitionStrip>(left);
        strips.AddRange(carriage);
        strips.AddRange(right);
        double Total(double s) => LeftM(s) + RightM(s) + Enumerable.Range(0, n).Sum(j => LaneW(j, s));
        var centre = order.Select(i => RoadTransition.Cm(forward ? Left(travel[i]) : -(Left(travel[i]) + Total(travel[i])))).ToArray();
        var drawing = order.Select(i => (float)(forward ? travel[i] : length - travel[i])).ToArray();
        var copy = new RoadSegment
        {
            Class = w.Class, Surface = w.Surface, Flags = w.Flags, Width = w.Width, Rail = w.Rail,
            Points = Rewrite.TileRewriter.WithPointsAt(w.Points, drawing.Select(d => (double)d)),
            Attributes = w.Attributes with { Flags = w.Attributes.Flags | RoadAttrFlags.InTransition },
        };
        double own = RampPlanner.Widening.PlanLength(copy);
        drawing[0] = 0;
        drawing[^1] = (float)own;
        var tr = new RoadTransition { Segment = copy, Stations = drawing, Centre = centre, Anchor = left.Count, Strips = strips };
        // each lane line where both its lanes are fully open: the closing (opening) lanes' between their tapers
        var ranges = new (double From, double To)[n];
        for (int j = 1; j < n; j++)
        {
            double from = 0, to = length;
            foreach (var e in events)
                if (j >= e.Keep)
                {
                    if (e.Drop) to = Math.Min(to, e.D - e.T);
                    else from = Math.Max(from, e.T - e.D);
                }
            ranges[j] = (from, to);
        }
        return (tr, new LineRanges(n, ranges, length, own));
    }

    /// <summary>The transition's Randlinien and lane lines (<see cref="PaintEmitter.CrossSectionLines"/>'s, along its lanes).</summary>
    private static IEnumerable<RoadPaint> Lines(RoadTransition t, LineRanges r, FreewayMarkings? fw)
    {
        var w = t.Segment;
        bool forward = w.Attributes.OneWay > 0;
        float edge = fw?.Line ?? PaintEmitter.HighSpeedEdge(w.Class), line = fw?.Line ?? PaintEmitter.LineWidth;
        var (dash, gap) = fw is null ? PaintEmitter.Leitlinie(w) : (fw.Dash, fw.Gap);
        uint leftRgba = fw?.LeftEdgeRgba ?? PaintEmitter.White;
        int Index(int id) => t.Strips.FindIndex(x => x.Id == id);
        double scale = r.Own / Math.Max(1e-6, r.Length);
        // a travel range to the drawing's stations
        (double From, double To) Drawn(double a, double b) => forward ? (a * scale, b * scale) : ((r.Length - b) * scale, (r.Length - a) * scale);
        RoadPaint Solid(int boundary, double offset, uint rgba = PaintEmitter.White) => RoadPaint.AlongTransition(t, boundary,
            rgba == PaintEmitter.White ? PaintType.WhiteSolid : PaintType.YellowSolid, rgba, edge, 0, 0, offset, 0, double.PositiveInfinity);
        int first = Index(10), last = Index(10 + r.N - 1);
        // the left Randlinie just outside the first lane, the right one outside the last (following its taper)
        yield return forward ? Solid(first, -edge * 0.5, leftRgba) : Solid(first + 1, edge * 0.5, leftRgba);
        yield return forward ? Solid(last + 1, edge * 0.5) : Solid(last, -edge * 0.5);
        for (int j = 0; j + 1 < r.N; j++)
        {
            // the line between lane j and j + 1: where j + 1 closes or opens, only along its full width
            var (a, b) = r.Ranges[j + 1];
            if (b - a < 1) continue;
            var (from, to) = Drawn(a, b);
            int boundary = forward ? Index(10 + j + 1) : Index(10 + j);
            yield return RoadPaint.AlongTransition(t, boundary, PaintType.WhiteDashed, PaintEmitter.White, line, dash, gap, 0, from, to);
        }
    }
}
