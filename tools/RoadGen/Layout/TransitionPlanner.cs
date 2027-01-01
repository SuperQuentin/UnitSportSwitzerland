namespace UnitSport.Tools.RoadGen.Layout;

using UnitSport.Terrain.Format;
using System.Globalization;

/// <summary>
/// Lays each arm's transition (#818, step 4 of <c>docs/plans/junction-layout.md</c>): from its mouth section to the street's
/// normal one, with one timing rule by role (the user, Oct 13 2026): a pocket lane held over its storage, then closing over its
/// taper (on the centre side it gives way to a lead-in hatch, the closing line the diagonal where the two meet; on the kerb side
/// the kerb moves in, the centre line moving with a split lead-in's share); an exit hatch closing over <see cref="ExitTaper"/>; an
/// added bike lane held <see cref="AddedBikeHold"/> m and going at 1:6; every other width change at 1:6 just beyond its side's last
/// opening. Where the street between two planned mouths is too short for both ends' transitions (or a pocket merged with the exit
/// beyond, #325), one transition holds both: every strip sums both ends' changes, the median between the two directions (an exit
/// hatch, a lead-in hatch) is the wider of what each end wants there. Pure.
/// </summary>
public static class TransitionPlanner
{
    /// <summary>An exit hatch closes over this (#123's exit taper), m.</summary>
    public const double ExitTaper = 30;
    /// <summary>A through bike lane the mouth adds is held this far (the lights' solid centre line, #711), m.</summary>
    public const double AddedBikeHold = 20;
    /// <summary>Any other width change: metres along per metre across (1:6, #120's lead-in), and its least length.</summary>
    public const double EasePerMetre = 6, EaseMin = 6;
    /// <summary>A lead-in hatch's angled closing line runs this far along the road, at most half the taper (#700).</summary>
    public const double ClosingSlant = 10;
    /// <summary>A one-way approach opening its pockets in two stages (#2381) runs at least this long on two lanes between them, m.</summary>
    public const double TwoLaneHold = 25;
    /// <summary>A pocket merged with the exit beyond (#325) opens out of its hatch over this diagonal.</summary>
    public const double MergedEntry = 15;
    /// <summary>The lead-in hatch between the centre line and the through lanes, on the arriving side (a centre-side pocket's taper).</summary>
    public const int LeadInHatchId = 131;
    /// <summary>A far end's strips the planner added get their id plus this in the near end's frame.</summary>
    public const int FarIdOffset = 1000;

    /// <summary>One end of a transition in its own arm's frame: each strip's width and the centre line along it.</summary>
    /// <summary>
    /// A flat transition's length (#2505, <see cref="ArmWants.ArrowsAlong"/>): both of a lane's arrows, the second's tail
    /// <see cref="TransitionPaint.ArrowFirst"/> + <see cref="TransitionPaint.ArrowApart"/> + an arrow on from the stop line, which
    /// stands a few metres in from the mouth.
    /// </summary>
    public const double FlatArrowsLength = 40;

    /// <summary>(#3272) An arm's own piece shorter than this (m) gets no flat transition: no room for an arrow.</summary>
    public const double FlatLeast = 6;

    private sealed class End
    {
        public required ArmPlan Arm;
        public required List<Strip> Order;
        public required Dictionary<int, Profile> Widths;
        public required HashSet<int> Right;
        public required Profile Centre;
        public List<string> Events = new();
        public double Length;
        /// <summary>(#2930) Run on to the seam with the street beyond: never squeezed.</summary>
        public bool Held;
    }

    /// <summary>
    /// (#2930, #2944) Where a band of a held arm changes toward the seam: over the seam's taper (or its own <paramref name="ease"/>,
    /// if longer) ending there, but not before the carriageway strips outside it (toward its kerb) have closed
    /// (<paramref name="outsideClosed"/>: a verge opening while the right pocket beyond it still closed lay between the lanes, two
    /// London junctions not built), nor before it is held to (<paramref name="end"/>); at the seam itself when nothing is left.
    /// </summary>
    public static (double From, double To) SeamSpan(double outsideClosed, double ease, double end, double seam, double seamTaper) =>
        (Math.Min(seam, Math.Max(Math.Max(end, outsideClosed), seam - Math.Max(seamTaper, ease))), seam);

    /// <summary>(#2930) A median's change at a seam: over the left pocket's longest taper that leaves half the street, else half of it.</summary>
    internal static double MedianTaper(double street) =>
        PocketRules.Left.Sizes.Select(z => z.Taper).Where(t => t <= street * 0.5).DefaultIfEmpty(street * 0.5).Max();

    /// <summary>The width of the strip <paramref name="id"/> in <paramref name="s"/>, 0 where it has none.</summary>
    private static double WidthOf(Section s, int id)
    {
        foreach (var x in s.Strips) if (x.Id == id) return x.Width;
        return 0;
    }

    /// <summary>The strips of <paramref name="other"/> that <paramref name="list"/> lacks, each put after its left neighbour there.</summary>
    private static void MergeInto(List<Strip> list, IEnumerable<Strip> other)
    {
        int after = -1;
        foreach (var x in other)
        {
            int at = list.FindIndex(y => y.Id == x.Id);
            if (at >= 0) { after = at; continue; }
            list.Insert(++after, x);
        }
    }

    /// <summary>
    /// The transitions of every planned arm: each arm's own, or one shared with the arm at its street's far end
    /// where both do not fit apart (<see cref="ArmPlan.FarArm"/>, the street between <see cref="ArmPlan.TransitionRoom"/> long). Sets
    /// <see cref="ArmPlan.Transition"/> (the same object on both arms of a shared one).
    /// </summary>
    public static void PlanAll(IEnumerable<JunctionPlan> plans)
    {
        var arms = plans.SelectMany(p => p.Arms).ToList();
        foreach (var a in arms) a.Transition = null;
        var done = new HashSet<ArmPlan>();
        foreach (var a in arms)
        {
            if (!done.Add(a)) continue;
            var b = a.FarArm;
            var ea = EndOf(a, merged: a.MergedWith is not null && a.MergedWith == b);
            if (b is not null && !done.Contains(b))
            {
                var eb = EndOf(b, merged: b.MergedWith is not null && b.MergedWith == a);
                // (#2998: as long as the street the writer leaves between the mouths, a street under a metre too)
                double d = Math.Max(ShortestStreet, a.TransitionRoom);
                // (#2944) a held end only where the street leaves the far end its least: else planned as without the hold
                if (ea.Held && !HoldFits(ea.Length, d, Least(eb))) { ea = EndOf(a, merged: a.MergedWith is not null && a.MergedWith == b, mayHold: false); Interlocked.Increment(ref _holdsDropped); }
                if (eb.Held && !HoldFits(eb.Length, d, Least(ea))) { eb = EndOf(b, merged: b.MergedWith is not null && b.MergedWith == a, mayHold: false); Interlocked.Increment(ref _holdsDropped); }
                bool together = !ea.Held && !eb.Held && (a.MergedWith == b || b.MergedWith == a || ea.Length + eb.Length > d);
                if (together && Joined(ea, eb, d) is { } t)
                {
                    done.Add(b);
                    a.Transition = b.Transition = t;
                    Interlocked.Increment(ref _joins);
                    Check(a, "joined");
                    Check(b, "joined");
                    continue;
                }
                if (together) Interlocked.Increment(ref _joinsApart);
                // apart: each takes at most its share of the street
                double share = ea.Held ? double.MaxValue : ea.Length + eb.Length > d ? d * ea.Length / (ea.Length + eb.Length) : double.MaxValue;
                a.Transition = Single(ea, share);
                b.Transition = Single(eb, eb.Held ? double.MaxValue : ea.Length + eb.Length > d ? (ea.Held ? d - ea.Length : d - share) : double.MaxValue);
                done.Add(b);
                Check(a, together ? "planned apart" : "own");
                Check(b, together ? "planned apart" : "own");
                continue;
            }
            a.Transition = Single(ea, b is null ? a.TransitionRoom : double.MaxValue);
            Check(a, "own");
        }
    }

    /// <summary>
    /// (#2998) Transitions shared by both ends of a short street, those that could not be and were planned apart, and ends of either
    /// kind (or of an arm's own) that do not begin on their mouth (<see cref="OffMouth"/>), since the process started; and of the
    /// joined, how many have a lane line steeper than <see cref="EasePerMetre"/> allows (<see cref="Steepness"/>) and the steepest.
    /// </summary>
    public static (int Joined, int Apart, int OffJoined, int OffApart, int OffOwn, int Steep, double Steepest, int UnderMetre) Joins
    {
        get { lock (Gate) return (_joins, _joinsApart, _offJoined, _offApart, _offOwn, _steepJoins, _steepest, _underMetre); }
    }
    private static readonly object Gate = new();
    private static readonly HashSet<(long, bool)> OffEnds = [];
    private static int _joins, _joinsApart, _offJoined, _offApart, _offOwn, _steepJoins, _underMetre;
    private static double _steepest;

    // an end that is not its mouth's: counted and told where; a joined transition's lines measured once, from its near end
    private static void Check(ArmPlan x, string how)
    {
        if (x.Transition is not { } t) return;
        if (how == "joined" && t.Arm == x)
        {
            var (slope, _) = Steepness(t);
            lock (Gate)
            {
                // (a street under a metre is counted apart: any line between two mouths that differ is steep there, #3017)
                if (t.Length < 1) _underMetre++;
                else
                {
                    if (slope > 1 / EasePerMetre + 1e-6) _steepJoins++;
                    _steepest = Math.Max(_steepest, slope);
                }
            }
        }
        if (OffMouth(ExteriorPlanner.SectionAt(x, 0), x.Mouth) is not { } why) return;
        lock (Gate)
            // (each end once: the planner passes over a junction more than once)
            if (!OffEnds.Add((x.LinkId, x.AtEnd))) return;
            else if (how == "joined") _offJoined++;
            else if (how == "planned apart") _offApart++;
            else _offOwn++;
        var at = x.Axis?.At(0, 0) ?? default;
        Console.Error.WriteLine(FormattableString.Invariant(
            $"  [WARN] transition planner (#2998): the street of link {x.LinkId} ({how}) does not begin on its mouth at {at.X:F1},{at.Y:F1}: {why}"));
    }

    /// <summary>
    /// (#2998) How steeply a transition's lane lines move across the street: the most a car or bus lane's edge moves sideways per metre
    /// along it (a lane there at both ends of the stretch), and the narrowest a lane running its whole length gets (m). Exact: widths and
    /// the centre line are linear between the stations.
    /// </summary>
    public static (double Slope, double Narrowest) Steepness(Transition t)
    {
        double slope = 0, narrowest = double.PositiveInfinity;
        bool Lane(int k) => t.Strips[k].Strip.IsCarLane || t.Strips[k].Strip.IsBusLane;
        for (int k = 0; k < t.Strips.Count; k++)
        {
            if (!Lane(k)) continue;
            var w = t.Strips[k].Widths;
            if (w[0] >= 2 && w[^1] >= 2) narrowest = Math.Min(narrowest, w.Min());
            for (int i = 1; i < t.Stations.Length; i++)
            {
                double ds = t.Stations[i] - t.Stations[i - 1];
                if (ds < 1e-6 || w[i - 1] < 0.1 || w[i] < 0.1) continue;
                var (f0, t0) = t.SpanAt(k, t.Stations[i - 1]);
                var (f1, t1) = t.SpanAt(k, t.Stations[i]);
                slope = Math.Max(slope, Math.Max(Math.Abs(f1 - f0), Math.Abs(t1 - t0)) / ds);
            }
        }
        return (slope, narrowest);
    }

    /// <summary>
    /// An arm's transition planned again alone, in <paramref name="room"/> metres: the junction it shared one with keeps its street
    /// as it is (#2934, <see cref="ArmPlan.GiveUpTransition"/>).
    /// </summary>
    public static void PlanAlone(ArmPlan a, double room)
    {
        a.Transition = Single(EndOf(a, merged: false), room);
        Check(a, "own");
    }

    /// <summary>
    /// Which strips of a section lie right of its centre line, by <see cref="Section.CentreLine"/>'s own rule: from the first arriving
    /// lane, none arriving past the last leaving one, a bus lane not counting (#2934: counted here and not there, a one-way with its
    /// bus lane beside the cars' had its whole transition a bus lane's width off its mouth).
    /// </summary>
    private static int AnchorOf(Section s)
    {
        int lastOut = -1;
        for (int k = 0; k < s.Strips.Count; k++)
        {
            if (!s.Strips[k].InCarriageway || s.Strips[k].IsBusLane) continue;
            if (s.Strips[k].Way == StripWay.In) return k;
            if (s.Strips[k].Way == StripWay.Out) lastOut = k;
        }
        return lastOut >= 0 ? lastOut + 1 : s.LastCarriageway >= 0 ? s.LastCarriageway + 1 : s.Strips.Count;
    }

    /// <summary>
    /// (#2944) Whether an end held to its seam (<paramref name="held"/> metres from its mouth, never squeezed) may be: the seam lies
    /// before the far mouth (<paramref name="room"/>, the street between the two mouths) with the far end's least
    /// (<paramref name="farLeast"/>) left beyond it. Otherwise the held pocket would run into the far core, or the far end be laid at
    /// its full length over it (<see cref="Single"/> squeezes only into more than a metre).
    /// </summary>
    public static bool HoldFits(double held, double room, double farLeast) => held + farLeast <= room;

    /// <summary>(#2944) The least an end can be laid in: all of it when held, else its own length up to <see cref="EaseMin"/> and more than the metre <see cref="Single"/> squeezes into.</summary>
    public static double FarLeast(double length, bool held) => held ? length : Math.Max(1.01, Math.Min(length, EaseMin));

    private static double Least(End e) => e.Length < 1e-6 ? 0 : FarLeast(e.Length, e.Held);

    /// <summary>(#2944) Held ends planned as without the hold, their street too short past the seam for the far end (since the process started).</summary>
    public static int HoldsDropped => _holdsDropped;
    private static int _holdsDropped;

    private static End EndOf(ArmPlan a, bool merged, bool mayHold = true)
    {
        var mouth = a.Mouth;
        var normal = a.Normal;
        var widths = new Dictionary<int, Profile>();
        // the strips left to right, each side of the centre line apart: the mouth's, a lead-in hatch right of the centre line where
        // a centre-side pocket opens, and the normal's the mouth lacks, each after its left neighbour
        int anchor = AnchorOf(mouth), nAnchor = AnchorOf(normal);
        var left = mouth.Strips.Take(anchor).ToList();
        var rightSide = mouth.Strips.Skip(anchor).ToList();
        // (a one-way approach has no centre line to open a pocket from: its pockets open from both kerbs, #2381)
        bool oneWay = !mouth.Strips.Any(x => x.Way == StripWay.Out && x.InCarriageway);
        // a two-way left-turn lane (#2516) on the street: the centre-side pocket is that lane, no lead-in hatch opens beside it
        var turnLane = normal.Strips.FirstOrDefault(x => x.Kind == StripKind.TurnLane);
        bool fromTurnLane = turnLane.Kind == StripKind.TurnLane && mouth.Strips.Any(x => PocketRules.Of(x.Id) is { CentreSide: true });
        // a merged dual carriageway's median (#2439) the left pocket was built in (#2930): as the turn lane, the pocket closes as the
        // island opens beside it, no lead-in hatch
        var island = normal.Strips.FirstOrDefault(x => x.Kind == StripKind.Island && x.InCarriageway);
        bool fromMedian = !oneWay && !fromTurnLane && island.Kind == StripKind.Island && mouth.Strips.Any(x => PocketRules.Of(x.Id) is { CentreSide: true });
        if (!oneWay && !fromTurnLane && !fromMedian && mouth.Strips.Any(x => PocketRules.Of(x.Id) is { CentreSide: true }))
            rightSide.Insert(0, new Strip(StripKind.Hatch, 0, StripWay.None, Id: LeadInHatchId));
        MergeInto(left, normal.Strips.Take(nAnchor));
        MergeInto(rightSide, normal.Strips.Skip(nAnchor));
        var order = left.Concat(rightSide).ToList();
        var right = rightSide.Select(x => x.Id).ToHashSet();
        static double W(Section s, int id) => WidthOf(s, id);
        foreach (var x in order) widths[x.Id] = new Profile(W(mouth, x.Id));

        var events = new List<string>();
        var inv = CultureInfo.InvariantCulture;
        double eIn = 0, eOut = 0;
        double cM = mouth.CentreLine ?? 0, cN = normal.CentreLine ?? cM;
        var centre = new Profile(cM);
        bool centreDone = false;
        bool kerbs = oneWay && !merged && a.Openings.Count > 0;
        // (#2930) a merged median's pockets that the street beyond carries as its own lanes (OSM: a turn:lanes way split off a wider
        // road, its lanes running on from it): they run on to the seam at the end of the arm's own link, at the lanes' width there,
        // left ones first (they lie by the median), and the median meets the one beyond over a taper of the left pocket's tiers
        double seam = a.Length;
        var beyond = mayHold && fromMedian && !merged && seam > 1 ? a.Beyond : null;
        int Cars(PocketRule r) => mouth.Strips.Count(x => r.Owns(x.Id) && x.IsCarLane);
        int extra = beyond is null || beyond.Strips.Any(x => x.Kind == StripKind.TurnLane) ? 0
            : beyond.CarLanes(StripWay.In).Count() - normal.CarLanes(StripWay.In).Count();
        bool holdLeft = Cars(PocketRules.Left) > 0 && extra >= Cars(PocketRules.Left) && !mouth.Strips.Any(x => x.Id == MouthPlanner.LeftBikeId);
        bool holdRight = Cars(PocketRules.Right) > 0 && (Cars(PocketRules.Left) == 0 || holdLeft)
            && extra - (holdLeft ? Cars(PocketRules.Left) : 0) >= Cars(PocketRules.Right) && !mouth.Strips.Any(x => x.Id == MouthPlanner.RightBikeId);
        double? seamEnd = holdLeft || holdRight ? seam : null;
        double laneN = normal.CarLanes(StripWay.In).Select(l => l.Strip.Width).DefaultIfEmpty(3.0).First();
        // every width that changes toward the seam changes over the median's taper (or what the arm has of it), never in a step
        double seamTaper = MedianTaper(seam);
        // a held pocket's lanes widen to the street's lanes by the seam
        void ToSeam(int id)
        {
            double w = widths[id].Knots[^1].V;
            if (Math.Abs(w - laneN) > 1e-3) widths[id].HoldThen(Math.Max(widths[id].End, seam - Math.Max(seamTaper, Math.Max(EaseMin, Math.Abs(w - laneN) * EasePerMetre))), seam, laneN);
            else widths[id].HoldThen(seam, seam, w);
        }
        var ownEased = new HashSet<int>();
        if (kerbs)
        {
            // a one-way approach (#2381, the user's sketch of a motorway exit at its terminal: "no need for a striped area, as it just
            // opens lanes symmetrically"): its pockets open from both kerbs, the road widening evenly about its axis. In two stages
            // where a left pocket meets others: the left lane beside the approach's own first (one lane becomes two, left and right),
            // then the rest together, by the stop line; between them TwoLaneHold of two lanes
            var ids = mouth.Strips.Where(x => PocketRules.Of(x.Id) is not null || x.Id is MouthPlanner.LeftBikeId or MouthPlanner.RightBikeId)
                .Select(x => x.Id).ToList();
            double storage = a.Openings.Max(o => o.Storage), one = a.Openings.Max(o => o.Taper);
            var lefts = ids.Where(id => PocketRules.Left.Owns(id)).ToList();
            int? first = lefts.Count > 0 && ids.Count > 1 ? lefts[^1] : null;
            double hold = Math.Max(one, TwoLaneHold);
            double all = ids.Sum(id => W(mouth, id)), late = first is { } f ? W(mouth, f) : 0;
            // the last stage: the first left lane closing (or every pocket, in one stage) while the approach's own lanes go back to
            // the street's widths (a wide ramp lane squeezed at the mouth: one wide lane parts into two, no neck between)
            double from = first is null ? storage : storage + one + hold, to = from + one;
            foreach (int id in ids)
                if (id == first) widths[id].HoldThen(from, to, 0);
                else widths[id].HoldThen(storage, storage + one, 0);
            foreach (var x in order.Where(x => !ids.Contains(x.Id) && x.InCarriageway && Math.Abs(W(mouth, x.Id) - W(normal, x.Id)) > 1e-3))
            {
                widths[x.Id].HoldThen(from, to, W(normal, x.Id));
                ownEased.Add(x.Id);
            }
            // the road's middle moves from the mouth's to the street's, half in each stage, the kerbs either side of it (offsets grow
            // to the right; every strip stacks right of the centre line, which is the left kerb)
            double wm = order.Where(x => x.InCarriageway).Sum(x => W(mouth, x.Id)), wn = order.Where(x => x.InCarriageway).Sum(x => W(normal, x.Id));
            double mm = cM + wm * 0.5, mn = cN + wn * 0.5;
            if (first is not null) centre.HoldThen(storage, storage + one, (mm + mn) * 0.5 - (wm - (all - late)) * 0.5);
            centre.HoldThen(from, to, cN);
            centreDone = true;
            eIn = to;
            events.Add(string.Create(inv, $"one-way pockets {string.Join("+", ids.Where(id => id != first))} held {storage:F0} m, open from the kerbs to {storage + one:F0} m{(first is { } g ? $"; {g} to {eIn:F0} m" : "")}"));
        }
        foreach (var rule in kerbs ? [] : PocketRules.All)
        {
            var lanes = a.Openings.Where(o => rule.Owns(o.Id)).ToList();
            if (lanes.Count == 0) continue;
            double storage = lanes.Max(o => o.Storage), taper = lanes.Max(o => o.Taper) * lanes.Count;
            int bike = rule.CentreSide ? MouthPlanner.LeftBikeId : MouthPlanner.RightBikeId;
            var ids = mouth.Strips.Where(x => rule.Owns(x.Id) || x.Id == bike).Select(x => x.Id).ToList();
            double width = ids.Sum(id => W(mouth, id));
            if (rule.CentreSide && fromMedian && holdLeft)
            {
                // the pocket runs on to the seam, the median from the mouth's to the one beyond (0 at a centre line) over the last
                // taper, the centre line moving with it onto the street's beyond
                foreach (int id in ids) ToSeam(id);
                double medianB = beyond!.Strips.Where(x => x.Kind == StripKind.Island && x.InCarriageway).Sum(x => x.Width);
                double t = MedianTaper(seam);
                if (Math.Abs(W(mouth, island.Id) - medianB) > 1e-3) widths[island.Id].HoldThen(seam - t, seam, medianB);
                else widths[island.Id].HoldThen(seam, seam, medianB);
                ownEased.Add(island.Id);
                centre.HoldThen(seam - t, seam, beyond.CentreLine ?? cN);
                centreDone = true;
                eIn = Math.Max(eIn, seam);
                events.Add(string.Create(inv, $"pocket {string.Join("+", ids)} runs on to the seam at {seam:F0} m, median {W(mouth, island.Id):F2}->{medianB:F2} over {t:F0} m"));
            }
            else if (rule.CentreSide && fromMedian)
            {
                // (#2930) the pocket in the median: over the taper the pocket closes and the island widens back to the street's median,
                // the centre line moving with it; where the median was narrower than the pocket the road's edge comes back in with it
                double end = storage + taper;
                foreach (int id in ids) widths[id].HoldThen(storage, end, 0);
                widths[island.Id].HoldThen(storage, end, W(normal, island.Id));
                ownEased.Add(island.Id);
                centre.HoldThen(storage, end, cN);
                centreDone = true;
                eIn = Math.Max(eIn, end);
                events.Add(string.Create(inv, $"median {island.Id} is pocket {string.Join("+", ids)} for {storage:F0} m, back to {W(normal, island.Id):F2} m at {end:F0} m"));
            }
            else if (rule.CentreSide && fromTurnLane)
            {
                // the pocket is the two-way left-turn lane (#2516): over the taper the pocket closes as the centre lane opens beside it,
                // the centre line moving across the lane, the carriageway's width unchanged
                double end = storage + taper;
                foreach (int id in ids) widths[id].HoldThen(storage, end, 0);
                widths[turnLane.Id].HoldThen(storage, end, W(normal, turnLane.Id));
                ownEased.Add(turnLane.Id);
                centre.HoldThen(storage, end, cN);
                centreDone = true;
                eIn = Math.Max(eIn, end);
                events.Add(string.Create(inv, $"left-turn lane {turnLane.Id} is pocket {string.Join("+", ids)} for {storage:F0} m, across to {end:F0} m"));
            }
            else if (rule.CentreSide)
            {
                // the pocket gives way to a lead-in hatch along the angled closing line, the hatch closing over the taper; merged
                // with the exit beyond (#325), the hatch runs on to the far mouth (its median). Two or more lanes (#700, the user
                // again Oct 18): the hatch at most one lane wide, out of which only the lane by the centre line opens; the others
                // (and the left-turn bike lane) open first, beside the hatch from the through lanes over one lane's taper each, and
                // the first lane opens from them across the lane-change line
                double slant = merged ? MergedEntry : Math.Min(ClosingSlant, taper * 0.5);
                var first = ids.FirstOrDefault(id => rule.Owns(id));
                var later = merged || lanes.Count < 2 ? [] : ids.Where(id => id != first).ToList();
                if (later.Count > 0)
                {
                    double one = lanes.Max(o => o.Taper);
                    foreach (int id in later) widths[id].HoldThen(storage + slant, storage + slant + one * (lanes.Count - 1), 0);
                    width = W(mouth, first);
                }
                foreach (int id in ids.Except(later)) widths[id].HoldThen(storage, storage + slant, 0);
                var hatch = widths[LeadInHatchId];
                if (merged) hatch.HoldThen(storage, storage + slant, width);
                else hatch.HoldThen(storage, storage + slant, width * (1 - slant / Math.Max(slant, taper))).HoldThen(storage + slant, storage + taper, 0);
                // a split lead-in's share moves back with the pocket's taper (the through lane runs on one line)
                if (Math.Abs(cM - cN) > 1e-3 && !merged) { centre.HoldThen(storage, storage + taper, cN); centreDone = true; }
                double end = merged ? storage + slant : storage + taper;
                foreach (int id in later) end = Math.Max(end, widths[id].End);
                eIn = Math.Max(eIn, end);
                events.Add(string.Create(inv, $"{(merged ? "merged " : "")}pocket {string.Join("+", ids)} held {storage:F0} m, closing line {storage:F0}-{storage + slant:F0} m{(later.Count > 0 ? $" ({string.Join("+", later)} on to {storage + slant + lanes.Max(o => o.Taper) * (lanes.Count - 1):F0} m)" : "")}, lead-in hatch to {end:F0} m"));
            }
            else if (!rule.CentreSide && holdRight)
            {
                // (#2930) the kerb-side pocket runs on to the seam, the lane beyond it continues
                foreach (int id in ids) ToSeam(id);
                eIn = Math.Max(eIn, seam);
                events.Add(string.Create(inv, $"pocket {string.Join("+", ids)} runs on to the seam at {seam:F0} m"));
            }
            else
            {
                // the car pocket opens over the taper; the kerb-side bike lane beyond it opens just past (out from) it, over a short
                // ease, and is at full width over the whole taper: its line follows the kerb (the user, Oct 17)
                double bikeOpen = ids.Contains(bike) ? Math.Max(EaseMin, W(mouth, bike) * EasePerMetre) : 0;
                foreach (int id in ids)
                    widths[id].HoldThen(id == bike ? storage + taper : storage, id == bike ? storage + taper + bikeOpen : storage + taper, 0);
                eIn = Math.Max(eIn, storage + taper + bikeOpen);
                events.Add(string.Create(inv, $"pocket {string.Join("+", ids)} held {storage:F0} m, taper to {storage + taper:F0} m"));
            }
        }
        if (W(mouth, MouthPlanner.HatchId) > 0)
        {
            widths[MouthPlanner.HatchId].HoldThen(0, ExitTaper, 0);
            eOut = ExitTaper;
            events.Add(string.Create(inv, $"exit hatch closes 0-{ExitTaper:F0} m"));
        }
        if (W(mouth, MouthPlanner.LineUpHatchId) is var lineUp and > 0)
        {
            // the facing edge's share of the jog: one slope from its start to the mouth and on through the core (the user)
            widths[MouthPlanner.LineUpHatchId].HoldThen(0, ExitTaper, 0);
            eIn = Math.Max(eIn, ExitTaper);
            events.Add(string.Create(inv, $"line-up hatch {lineUp:F2} closes 0-{ExitTaper:F0} m"));
        }
        if (W(mouth, MouthPlanner.AddedBikeId) is var added and > 0)
        {
            // held as far as the lights' solid centre line, and beside a kerb-side pocket while it is there
            double hold = Math.Max(AddedBikeHold, a.Openings.Where(o => PocketRules.Right.Owns(o.Id)).Select(o => o.Storage + o.Taper).DefaultIfEmpty(0).Max());
            double end = hold + Math.Max(EaseMin, added * EasePerMetre);
            widths[MouthPlanner.AddedBikeId].HoldThen(hold, end, 0);
            eIn = Math.Max(eIn, end);
            events.Add(string.Create(inv, $"added bike lane held {hold:F0} m, gone at {end:F0} m"));
        }
        // every other width change at 1:6, just beyond its side's last opening
        var handled = new HashSet<int>(a.Openings.Select(o => o.Id))
            { MouthPlanner.LeftBikeId, MouthPlanner.RightBikeId, MouthPlanner.HatchId, MouthPlanner.AddedBikeId, LeadInHatchId, MouthPlanner.LineUpHatchId };
        handled.UnionWith(ownEased);
        // a strip with a carriageway strip still open on both sides of it at the end
        bool Between(int id)
        {
            int at = order.FindIndex(y => y.Id == id);
            bool Open(Strip y) => y.InCarriageway && widths[y.Id].Knots[^1].V > 1e-3;
            return order.Take(at).Any(Open) && order.Skip(at + 1).Any(Open);
        }
        // (#2930) at a held seam the road's outer bands (sidewalk, verge) meet the street beyond's, side by side from the kerb out:
        // the kerb and the sidewalk run on without a step
        bool OpenAtEnd(Strip y) => y.InCarriageway && widths[y.Id].Knots[^1].V > 1e-3;
        double Target(Strip x)
        {
            double wn = W(normal, x.Id);
            if (seamEnd is null || beyond is null || x.InCarriageway) return wn;
            int at = order.FindIndex(y => y.Id == x.Id);
            bool left = !order.Take(at).Any(OpenAtEnd), rightSide = !order.Skip(at + 1).Any(OpenAtEnd);
            if (left == rightSide) return wn;
            var mine = (left ? order.AsEnumerable() : order.AsEnumerable().Reverse()).TakeWhile(y => !OpenAtEnd(y)).Where(y => y.Kind == x.Kind).ToList();
            var theirs = (left ? beyond.Strips.AsEnumerable() : beyond.Strips.AsEnumerable().Reverse())
                .TakeWhile(y => !(y.InCarriageway && y.Width > 1e-3)).Where(y => y.Kind == x.Kind).ToList();
            int k = mine.FindIndex(y => y.Id == x.Id);
            // a band the street beyond has none of (a verge where its sidewalk stands at the kerb) closes
            return k < 0 ? wn : k < theirs.Count ? theirs[k].Width : 0;
        }
        // (#2944) where the carriageway strips outside a band (toward its kerb: a right pocket beyond a verge) have last changed
        double OutsideClosed(Strip x)
        {
            int at = order.FindIndex(y => y.Id == x.Id);
            bool rightOfLanes = !order.Skip(at + 1).Any(OpenAtEnd);
            var outside = rightOfLanes ? order.Skip(at + 1) : order.Take(at);
            return outside.Where(y => y.InCarriageway).Select(y => widths[y.Id].End).DefaultIfEmpty(0).Max();
        }
        foreach (var x in order)
        {
            if (handled.Contains(x.Id)) continue;
            // a held transition meets the street beyond, never its own normal section: its bands go to the beyond's straight
            double wm = W(mouth, x.Id), wb = Target(x), wn = seamEnd is null ? W(normal, x.Id) : wb;
            if (Math.Abs(wm - wn) < 1e-3) continue;
            double from = right.Contains(x.Id) ? eIn : eOut, to = from + Math.Max(EaseMin, Math.Abs(wm - wn) * EasePerMetre);
            // (#2930) a transition run on to the seam has every width the street's there; a band a held pocket took the place of (the
            // verge inside a right pocket) stays as at the mouth: the lane beyond it runs on
            if (seamEnd is not null && !x.InCarriageway && Between(x.Id)) continue;
            // on a held arm every width changes at the seam, over its taper (the mouth's widths held to there, as the pockets are)
            if (seamEnd is { } se) (from, to) = SeamSpan(OutsideClosed(x), to - from, widths[x.Id].End, se, seamTaper);
            widths[x.Id].HoldThen(from, to, wn);
            events.Add(string.Create(inv, $"{Section.Name(x.Kind)} {x.Id} {wm:F2}->{wn:F2} at {from:F0}-{to:F0} m{(seamEnd is not null && !x.InCarriageway ? ", as the street beyond" : "")}"));
        }
        if (!centreDone && Math.Abs(centre.Knots[^1].V - cN) > 1e-3)
        {
            double from = merged ? eIn : Math.Max(eIn, eOut);
            centre.HoldThen(from, from + Math.Max(EaseMin, Math.Abs(cM - cN) * EasePerMetre), cN);
        }
        double length = Math.Max(centre.End, widths.Values.Select(p => p.End).DefaultIfEmpty(0).Max());
        // (#2505) nothing changes width, but the lanes arriving have moves to show: a flat transition for their arrows
        // (#3272) on the arm's own piece only (Length: its segment between the mouths): it carries that piece's section, so it never
        // runs on over a narrower piece beyond (London, a Major's 17 m on to a Road's 10 m) and up to a far mouth it is wider than
        if (length < 1e-6 && a.Wants.ArrowsAlong && mouth.CarLanes(StripWay.In).Any(l => l.Strip.Moves != SignalMoves.None) && a.Length > FlatLeast)
        {
            length = Math.Min(FlatArrowsLength, a.Length);
            events.Add(string.Create(inv, $"flat {length:F0} m for the lane arrows"));
        }
        return new End { Arm = a, Order = order, Widths = widths, Right = right, Centre = centre, Events = events, Length = length, Held = seamEnd is not null };
    }

    /// <summary>One end's transition, squeezed into <paramref name="room"/> metres where it is longer; null where nothing changes.</summary>
    private static Transition? Single(End e, double room)
    {
        if (e.Length < 1e-6) return null;
        double scale = e.Length > room && room > 1 ? room / e.Length : 1;
        var stations = e.Widths.Values.SelectMany(p => p.Knots.Select(k => k.S)).Concat(e.Centre.Knots.Select(k => k.S)).Append(0).Append(e.Length)
            .Select(s => s * scale).Distinct().OrderBy(s => s).ToList();
        Dedupe(stations);
        var at = stations.ToArray();
        var strips = e.Order.Select(x => new TransitionStrip(x, at.Select(s => Math.Max(0, e.Widths[x.Id].At(s / scale))).ToArray())).ToList();
        var t = new Transition
        {
            Arm = e.Arm, Stations = at, Strips = strips, Centre = at.Select(s => e.Centre.At(s / scale)).ToArray(),
            Anchor = e.Order.Count(x => !e.Right.Contains(x.Id)), KerbLeftCm = e.Arm.Mouth.KerbLeftCm, KerbRightCm = e.Arm.Mouth.KerbRightCm,
            Squeezed = e.Length * (1 - scale), HeldToSeam = e.Held,
        };
        t.Events.AddRange(e.Events);
        return t;
    }

    /// <summary>Stations closer than a centimetre are one.</summary>
    private static void Dedupe(List<double> stations)
    {
        for (int k = stations.Count - 1; k > 0; k--)
            if (stations[k] - stations[k - 1] < 0.01) stations.RemoveAt(k == stations.Count - 1 ? k - 1 : k);
    }

    /// <summary>
    /// Both ends' transitions as one over the street of <paramref name="d"/> metres between their mouths, in the near end's frame:
    /// every strip its normal width (easing from one end's normal to the other's) plus both ends' changes; the median (exit and
    /// lead-in hatches) the wider of the two ends'. Where one end's changes reach the other's mouth and move a car lane off the
    /// core's there (#2934), both mouths are held (<see cref="Joined(End, End, double, bool)"/>). Null where the two ends' normal
    /// sections do not match strip for strip.
    /// </summary>
    private static Transition? Joined(End a, End b, double d)
    {
        var t = Joined(a, b, d, held: false);
        // (#2991: one whose section cannot be made at some station is not asked for its ends: held instead, and where held is
        // not buildable either, the two ends apart)
        // (#2998: on its mouth to the centimetre at both ends, not only with every lane's middle on some lane: the core's paths are
        // laid on the mouth, and a street a little off it had them step sideways onto its lanes)
        if (t is null || t.FirstInvalid() is null && OffMouth(t.At(0), a.Arm.Mouth) is null && OffMouth(ExteriorPlanner.Mirrored(t.At(t.Length)), b.Arm.Mouth) is null)
            return t;
        if (t.FirstInvalid() is { } bad) Unbuildable(a.Arm, "joined", bad);
        var held = Joined(a, b, d, held: true);
        if (held is null) return null;
        if (held.FirstInvalid() is { } badHeld)
        {
            // the near mouth's kerb-side verge easing shut where the far end's kerb-side pocket opens outside it: the verge to the kerb
            if (held.WithKerbSideVerges() is { } kerb && kerb.FirstInvalid() is null) held = kerb;
            else
            {
                Unbuildable(a.Arm, "joined with both mouths held", badHeld);
                return null;
            }
        }
        // (#2998) held, the other end's changes are eased in over the street, each over its own length: on a street shorter than
        // they are its lines can swing more steeply than the planner's 1:6 and than the two mouths need. Every line then runs
        // straight from mouth to mouth, the least steep a street can be that begins and ends on both (what the street had between,
        // a median the mouths narrow away, is given up for it)
        double steep = Steepness(held).Slope;
        if (steep <= 1 / EasePerMetre + 1e-6) return held;
        // the least steep of: held, held with each end's offset eased off over the whole street, every line straight; of those that
        // keep every lane and pocket held has (#2998: a double left and a right pocket tapered away over 34.8 m lost their arrows)
        var best = held;
        foreach (var other in (Transition?[])[Buildable(Joined(a, b, d, held: true, spread: true)), Straight(held)])
            if (other is not null && OnMouths(other) && Steepness(other).Slope < steep - 1e-6)
            {
                if (KeepsLanes(held, other)) (best, steep) = (other, Steepness(other).Slope);
                else Interlocked.Increment(ref _lanesKept);
            }
        return best;

        bool OnMouths(Transition x) => OffMouth(x.At(0), a.Arm.Mouth) is null && OffMouth(ExteriorPlanner.Mirrored(x.At(x.Length)), b.Arm.Mouth) is null;
        static Transition? Buildable(Transition? x) =>
            x is null ? null : x.FirstInvalid() is null ? x : x.WithKerbSideVerges() is { } k && k.FirstInvalid() is null ? k : null;
    }

    /// <summary>
    /// (#2998) Whether <paramref name="other"/> keeps every car lane and pocket <paramref name="held"/> has at either mouth: the same
    /// strip (id and way) at the same width there (5 cm), and its storage from that mouth (how far it stays at 95 % of that width or
    /// more) no shorter than in <paramref name="held"/> by more than <see cref="StorageGiven"/>.
    /// </summary>
    internal static bool KeepsLanes(Transition held, Transition other)
    {
        for (int k = 0; k < held.Strips.Count; k++)
        {
            var strip = held.Strips[k].Strip;
            if (!strip.IsCarLane) continue;
            int j = other.Strips.FindIndex(x => x.Strip.Id == strip.Id && x.Strip.Way == strip.Way);
            foreach (bool far in (bool[])[false, true])
            {
                var w = held.Strips[k].Widths;
                double mouth = far ? w[^1] : w[0];
                if (mouth < 2) continue;
                if (j < 0) return false;
                var o = other.Strips[j].Widths;
                if (Math.Abs((far ? o[^1] : o[0]) - mouth) > 0.05) return false;
                if (Storage(other, j, far, 0.95 * mouth) < Storage(held, k, far, 0.95 * mouth) - StorageGiven) return false;
            }
        }
        return true;
    }

    /// <summary>(#2998) How much storage a candidate may give up against held before held is kept instead (m).</summary>
    public const double StorageGiven = 2;

    /// <summary>(#2998) How far from one end a strip stays at least <paramref name="width"/> wide (m): linear between stations.</summary>
    internal static double Storage(Transition t, int k, bool fromFar, double width)
    {
        var w = t.Strips[k].Widths;
        var st = t.Stations;
        int n = st.Length;
        double sum = 0;
        for (int q = 1; q < n; q++)
        {
            int i0 = fromFar ? n - q : q - 1, i1 = fromFar ? n - 1 - q : q;
            double ds = Math.Abs(st[i1] - st[i0]), w0 = w[i0] - width, w1 = w[i1] - width;
            if (w0 < 0) break;
            if (w1 >= 0) { sum += ds; continue; }
            sum += ds * w0 / (w0 - w1);
            break;
        }
        return sum;
    }

    /// <summary>(#2998) Held joins on streets of <see cref="ShortMedianFrom"/> to <see cref="ShortMedianTo"/> m whose far straddling median
    /// still eases at the near mouth, by link: the street, the median's width there, whether it was taken off there, and the near mouth.</summary>
    public static readonly System.Collections.Concurrent.ConcurrentDictionary<long, (double Street, double Across, bool TakenOff, UnitSport.Tools.RoadGen.Geometry.Vec2 At)> ShortMedianStreets = new();
    public const double ShortMedianFrom = 1.5, ShortMedianTo = 12;

    /// <summary>(#2998) Held joins kept steeper than a less steep candidate that lost a lane or a pocket's storage, since the process started.</summary>
    public static int LanesKept => _lanesKept;
    private static int _lanesKept;

    /// <summary>
    /// (#2998) A transition with its two ends only, every width and the centre line straight between them: null where that section
    /// cannot be made (a strip that is no carriageway opening between two lanes).
    /// </summary>
    internal static Transition? Straight(Transition t)
    {
        if (t.Stations.Length <= 2) return null;
        var straight = new Transition
        {
            Arm = t.Arm, Far = t.Far, Stations = [0, t.Length], Centre = [t.Centre[0], t.Centre[^1]], Anchor = t.Anchor,
            Strips = t.Strips.Select(x => new TransitionStrip(x.Strip, [x.Widths[0], x.Widths[^1]])).ToList(),
            KerbLeftCm = t.KerbLeftCm, KerbRightCm = t.KerbRightCm, HeldToSeam = t.HeldToSeam,
        };
        if (straight.FirstInvalid() is not null)
        {
            if (straight.WithKerbSideVerges() is not { } kerb || kerb.FirstInvalid() is not null) return null;
            straight = kerb;
        }
        straight.Events.AddRange(t.Events);
        straight.Events.Add(string.Create(CultureInfo.InvariantCulture, $"every line straight from mouth to mouth over {t.Length:F1} m (#2998), steepest {Steepness(straight).Slope:F2} m/m"));
        return straight;
    }

    /// <summary>The shortest street a joined transition is planned over (m, #2998): a street between two mouths this close is all but none.</summary>
    public const double ShortestStreet = 0.05;

    /// <summary>How far a transition's end may lie off its mouth (m): the centimetre the file keeps (#2998).</summary>
    public const double MouthTolerance = 0.01;

    /// <summary>
    /// Where <paramref name="end"/>, the section a street's transition has at a mouth, leaves <paramref name="mouth"/> (#2998): a car or
    /// bus lane more or fewer, one going the other way, a lane's middle or the centre line more than <see cref="MouthTolerance"/> off.
    /// Null where it is the mouth's: the core's paths, laid on the mouth, meet the street's lanes.
    /// </summary>
    public static string? OffMouth(Section end, Section mouth)
    {
        static List<(StripWay Way, double Mid)> Lanes(Section s) =>
            Enumerable.Range(0, s.Strips.Count).Where(k => (s.Strips[k].IsCarLane || s.Strips[k].IsBusLane) && s.Strips[k].Width > 0.1)
                .Select(k => (s.Strips[k].Way, (s.Span(k).From + s.Span(k).To) * 0.5)).ToList();
        var got = Lanes(end);
        var want = Lanes(mouth);
        if (got.Count != want.Count) return $"{got.Count} lanes, the mouth {want.Count}";
        for (int k = 0; k < want.Count; k++)
        {
            if (got[k].Way != want[k].Way) return $"lane {k} goes the other way";
            if (Math.Abs(got[k].Mid - want[k].Mid) > MouthTolerance)
                return string.Create(CultureInfo.InvariantCulture, $"lane {k} at {got[k].Mid:F2}, on the mouth {want[k].Mid:F2}");
        }
        double c = end.CentreLine ?? 0, cm = mouth.CentreLine ?? 0;
        return Math.Abs(c - cm) > MouthTolerance ? string.Create(CultureInfo.InvariantCulture, $"centre line at {c:F2}, on the mouth {cm:F2}") : null;
    }

    /// <summary>Joined transitions that could not be built and were planned another way (#2991), since the process started.</summary>
    public static int UnbuildableJoined => _unbuildableJoined;
    private static int _unbuildableJoined;

    private static void Unbuildable(ArmPlan a, string how, (double S, string Why) bad)
    {
        Interlocked.Increment(ref _unbuildableJoined);
        var at = a.Axis?.At(0, 0) ?? default;
        Console.Error.WriteLine(FormattableString.Invariant(
            $"  [WARN] transition planner (#2991): the street of link {a.LinkId} {how} cannot be built ({bad.Why} at {bad.S:F2} m), mouth at {at.X:F1},{at.Y:F1}; planned another way"));
    }

    /// <summary>
    /// A car lane of <paramref name="mouth"/> whose middle lies on no car lane of <paramref name="start"/>, the section its street's
    /// transition starts with there: the core's paths would leave off a lane.
    /// </summary>
    public static bool MissesLane(Section start, Section mouth)
    {
        static List<(double From, double To)> Lanes(Section s) =>
            Enumerable.Range(0, s.Strips.Count).Where(k => s.Strips[k].IsCarLane && s.Strips[k].Width > 0.1).Select(s.Span).ToList();
        var got = Lanes(start);
        return Lanes(mouth).Any(l => !got.Any(g => (l.From + l.To) * 0.5 > g.From + 0.05 && (l.From + l.To) * 0.5 < g.To - 0.05));
    }

    /// <param name="held">The section at each end is that arm's mouth, strip for strip: what the other end's changes still do there is
    /// taken off it, easing in at <see cref="EasePerMetre"/> (over the whole street at most).</param>
    private static Transition? Joined(End a, End b, double d, bool held, bool spread = false)
    {
        var na = a.Arm.Normal.Strips;
        var nb = b.Arm.Normal.Strips;
        if (na.Count != nb.Count) return null;
        for (int k = 0; k < na.Count; k++)
            if (na[k].Kind != nb[na.Count - 1 - k].Kind) return null;
        // the far end's ids in the near end's frame: its normal strips mirrored, its median hatches swapped (its exit hatch is the
        // near end's lead-in median and the other way round), whatever else it added offset
        int Map(int id)
        {
            int k = nb.ToList().FindIndex(x => x.Id == id);
            if (k >= 0) return na[na.Count - 1 - k].Id;
            return id == MouthPlanner.HatchId ? LeadInHatchId : id == LeadInHatchId ? MouthPlanner.HatchId : id + FarIdOffset;
        }
        static StripWay Flip(StripWay w) => w == StripWay.In ? StripWay.Out : w == StripWay.Out ? StripWay.In : StripWay.None;

        // the order, each side of the centre line apart: the near end's, the far end's (reversed, mapped) merged in; the far end's
        // strips right of its centre line are left of the near end's
        var mirrored = Enumerable.Reverse(b.Order).Select(x => (Right: !b.Right.Contains(x.Id), Strip: x with { Id = Map(x.Id), Way = Flip(x.Way) })).ToList();
        var left = a.Order.Where(x => !a.Right.Contains(x.Id)).ToList();
        var rightSide = a.Order.Where(x => a.Right.Contains(x.Id)).ToList();
        // (#2930) a strip left of both ends' centre lines (a merged dual carriageway's median: the centre line runs along the
        // arriving lanes' edge at each end) is one strip, on the near end's side; the far end's centre line, on its other edge,
        // is moved across it below. Any such strip, an island or a striped median alike (#2998: a hatch taken in on both sides
        // was drawn twice as wide, the centre line moved across it at the mouth)
        var straddles = mirrored.Where(x => x.Right && left.Any(y => y.Id == x.Strip.Id)).Select(x => x.Strip.Id).ToHashSet();
        mirrored = mirrored.Where(x => !(x.Right && straddles.Contains(x.Strip.Id))).ToList();
        MergeInto(left, mirrored.Where(x => !x.Right).Select(x => x.Strip));
        MergeInto(rightSide, mirrored.Where(x => x.Right).Select(x => x.Strip));
        var order = left.Concat(rightSide).ToList();
        var right = rightSide.Select(x => x.Id).ToHashSet();
        var bWidths = b.Widths.ToDictionary(kv => Map(kv.Key), kv => kv.Value);
        double NormalA(int id) => WidthOf(a.Arm.Normal, id);
        double NormalB(int id)
        {
            foreach (var x in nb) if (Map(x.Id) == id) return x.Width;
            return 0;
        }
        bool Median(int id) => id is MouthPlanner.HatchId or LeadInHatchId;
        // the median at each mouth is that mouth's own: the other end's (a pocket merged with the exit beyond holds its hatch on
        // to the far mouth, #325) eases down to it at 1:6, the departing lane there where the core's lanes leave (#854)
        double MedianA(int id, double s) => a.Widths.TryGetValue(id, out var p) ? p.At(s) : NormalA(id);
        double MedianB(int id, double s) => bWidths.TryGetValue(id, out var p) ? p.At(d - s) : NormalB(id);
        double Eased(int id, double s) => Math.Max(
            Math.Min(MedianA(id, s), MedianB(id, d) + (d - s) / EasePerMetre),
            Math.Min(MedianB(id, s), MedianA(id, 0) + s / EasePerMetre));
        var easeEnds = new List<double>();
        foreach (int id in (ReadOnlySpan<int>)[MouthPlanner.HatchId, LeadInHatchId])
        {
            double mostA = a.Widths.TryGetValue(id, out var pa) ? pa.Knots.Max(k => k.V) : NormalA(id);
            double mostB = bWidths.TryGetValue(id, out var pb) ? pb.Knots.Max(k => k.V) : NormalB(id);
            if (mostB > MedianA(id, 0)) easeEnds.Add((mostB - MedianA(id, 0)) * EasePerMetre);
            if (mostA > MedianB(id, d)) easeEnds.Add(d - (mostA - MedianB(id, d)) * EasePerMetre);
        }

        var stations = a.Widths.Values.SelectMany(p => p.Knots.Select(k => k.S)).Concat(a.Centre.Knots.Select(k => k.S))
            .Concat(b.Widths.Values.SelectMany(p => p.Knots.Select(k => d - k.S))).Concat(b.Centre.Knots.Select(k => d - k.S))
            .Concat(easeEnds).Append(0).Append(d).Where(s => s >= 0 && s <= d).Distinct().OrderBy(s => s).ToList();
        double WidthAt(int id, double s)
        {
            double wa = a.Widths.TryGetValue(id, out var pa) ? pa.At(s) : NormalA(id);
            double wb = bWidths.TryGetValue(id, out var pb) ? pb.At(d - s) : NormalB(id);
            double nA = NormalA(id), nB = NormalB(id);
            return Median(id) ? Eased(id, s) : nA + (nB - nA) * (s / d) + (wa - nA) + (wb - nB);
        }
        double cA = a.Arm.Normal.CentreLine ?? 0, cB = -(b.Arm.Normal.CentreLine ?? 0);
        double CentreAt(double s) => cA + (cB - cA) * (s / d) + (a.Centre.At(s) - cA) + (-b.Centre.At(d - s) - cB);
        // held: how far each strip and the centre line are off their own mouth at each end, and over what that eases in
        (double Near, double Far) OffWidth(int id) => held
            ? (Math.Max(0, WidthAt(id, 0)) - (a.Widths.TryGetValue(id, out var pa) ? pa.At(0) : NormalA(id)), Math.Max(0, WidthAt(id, d)) - (bWidths.TryGetValue(id, out var pb) ? pb.At(0) : NormalB(id)))
            : (0, 0);
        // (a straddling strip: the far end's centre line taken to its near-end edge, its normal width eased in along the street
        // and its width at the far end's stations on top, #2930)
        double Across(double s) => straddles.Sum(id => NormalB(id) * (s / d - 1) + (bWidths.TryGetValue(id, out var p) ? p.At(d - s) : NormalB(id)));
        // (#2998) held, the far end's straddling strip still easing at the near mouth is taken off there with the rest: left on, it
        // moved the near mouth's centre line by the median's width (a pocket that is the far end's median at its mouth)
        // (#2998) kept on only where the far mouth's left pocket comes out of that straddling strip and the street, 1.5 to 6 m
        // (EaseMin), has no room to ease it: taken off there, the pocket was eased away within the street and lost its arrow and
        // stop line (London 42.9839,-81.1978, link 1945: 1.77 m), so the near joint stays off its centre line (a lane before a joint).
        // Under 1.5 m no arrow or stop line fits and on a longer street the pocket keeps its storage: the joint first. EaseMin lies
        // between the two streets measured, 1.77 m (kept) and link 1600's 11.8 m (taken off); the stage lists those between
        bool farPocketOut = b.Arm.Mouth.Strips.Any(x => PocketRules.Left.Owns(x.Id))
            && straddles.Any(id => bWidths.TryGetValue(id, out var p) && p.At(0) < NormalB(id) - 0.05);
        bool keepAcross = farPocketOut && d >= ShortMedianFrom && d < EaseMin;
        var offCentre = held ? (Near: CentreAt(0) + (keepAcross ? 0 : Across(0)) - a.Centre.At(0), Far: CentreAt(d) + b.Centre.At(0)) : (0, 0);
        if (held && !spread && d >= ShortMedianFrom && d < ShortMedianTo && Math.Abs(Across(0)) > 0.01 && a.Arm.Axis is { } axis)
            ShortMedianStreets.TryAdd(a.Arm.LinkId, (d, Across(0), !keepAcross, axis.At(0, 0)));
        // (#2998) spread: each end's offset eased off over the whole street, the least it can swing on top of the street's own changes
        double Ease(double most) => spread ? d : Math.Min(d, Math.Max(EaseMin, most * EasePerMetre));
        double near = Ease(order.Select(x => Math.Abs(OffWidth(x.Id).Near)).Append(Math.Abs(offCentre.Near)).Max());
        double far = Ease(order.Select(x => Math.Abs(OffWidth(x.Id).Far)).Append(Math.Abs(offCentre.Far)).Max());
        // (#2998) each strip's offset, and the centre line's, eased off over its own length: eased over the largest (a far island
        // wider than the street is long), a near pocket was tapered away over the whole street and lost its arrows
        double Off((double Near, double Far) off, double s) => off.Near * Math.Max(0, 1 - s / Ease(Math.Abs(off.Near)))
            + off.Far * Math.Max(0, 1 - (d - s) / Ease(Math.Abs(off.Far)));
        if (held)
            stations = stations.Concat(order.Select(x => OffWidth(x.Id)).Append(offCentre)
                    .SelectMany(o => (double[])[Ease(Math.Abs(o.Near)), d - Ease(Math.Abs(o.Far))]))
                .Distinct().OrderBy(s => s).ToList();
        Dedupe(stations);
        var at0 = stations.ToArray();
        var strips = new List<TransitionStrip>();
        foreach (var x in order)
        {
            var off = OffWidth(x.Id);
            strips.Add(new TransitionStrip(x, at0.Select(s => Math.Max(0, held ? Math.Max(0, WidthAt(x.Id, s)) - Off(off, s) : WidthAt(x.Id, s))).ToArray()));
        }
        var centre = at0.Select(s => (held ? CentreAt(s) - Off(offCentre, s) : CentreAt(s)) + Across(s)).ToArray();
        var t = new Transition
        {
            Arm = a.Arm, Far = b.Arm, Stations = at0, Strips = strips, Centre = centre, Anchor = order.Count(x => !right.Contains(x.Id)),
            KerbLeftCm = a.Arm.Mouth.KerbLeftCm, KerbRightCm = a.Arm.Mouth.KerbRightCm,
        };
        t.Events.AddRange(a.Events);
        t.Events.AddRange(b.Events.Select(e => "far end: " + e));
        if (held) t.Events.Add(string.Create(CultureInfo.InvariantCulture, $"both mouths held (#2934), the other end's changes eased in over {near:F0} m and {far:F0} m"));
        return t;
    }
}
