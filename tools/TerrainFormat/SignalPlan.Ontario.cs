namespace UnitSport.Terrain.Format;

/// <summary>How an approach's left turn is signalled under shared arrows (#2246, <see cref="SignalTiming.SharedArrows"/>).</summary>
public enum OntarioLeft : byte
{
    /// <summary>On the circular green, giving way to oncoming traffic and walkers: no arrow (most junctions).</summary>
    Permissive = 0,
    /// <summary>
    /// A leading dual left: both opposing approaches' lefts on green arrows under red balls, then amber arrows, before the axis's
    /// permissive through phase (a big junction, a left lane on both sides).
    /// </summary>
    Dual = 1,
    /// <summary>
    /// A one-direction advance: green ball and green arrow for this approach while the opposing one is red, then the permissive phase
    /// (a big junction where only this side of the road has a left lane).
    /// </summary>
    Advance = 2,
    /// <summary>
    /// A BRT road's left (a centre-running bus lane on the approach or the opposing one): protected only, on a full 3-section left-arrow
    /// head of its own (<see cref="SignalGroup.OwnHead"/>), red while the through traffic and the buses run.
    /// </summary>
    Brt = 3,
}

/// <summary>
/// One approach's heads under shared arrows (#2246, the data contract with the head drawing): two heads hung over the lanes on the far
/// side, each a ball (<see cref="Ball"/>, the approach's car group) with, where its arrow kind is not none, a 4th section showing its
/// arrow group (<see cref="SignalPlan.ArrowSection"/>: off, amber or green); a BRT left's own full arrow head; the bus lane's transit pair.
/// Indices are group indices, -1 for none.
/// </summary>
public readonly record struct SharedHeads(int Arm, int Ball, int LeftArrow, int RightArrow, int OwnLeft, IReadOnlyList<int> Transit)
{
    /// <summary>The left head's arrow kind: <see cref="SignalMoves.Left"/> where it has a 4th section, else none.</summary>
    public SignalMoves LeftHeadArrow => LeftArrow >= 0 ? SignalMoves.Left : SignalMoves.None;
    /// <summary>The right head's arrow kind.</summary>
    public SignalMoves RightHeadArrow => RightArrow >= 0 ? SignalMoves.Right : SignalMoves.None;
}

public sealed partial class SignalPlan
{
    /// <summary>
    /// What an arrow group's state shows in a shared head's 4th section (#2246): its green or amber arrow, else dark. The section has
    /// no red: the ball beside it says stop.
    /// </summary>
    public static SignalAspect ArrowSection(SignalAspect aspect) => aspect is SignalAspect.Green or SignalAspect.Amber ? aspect : SignalAspect.Off;

    /// <summary>The heads of approach <paramref name="arm"/> under shared arrows (#2246, <see cref="SharedHeads"/>).</summary>
    public SharedHeads HeadsOf(int arm)
    {
        int ball = -1, left = -1, right = -1, own = -1;
        var transit = new List<int>();
        for (int g = 0; g < Groups.Count; g++)
        {
            var group = Groups[g];
            if (group.Arm != arm) continue;
            switch (group.Kind)
            {
                case SignalGroupKind.Car when ball < 0: ball = g; break;
                case SignalGroupKind.LeftArrow when group.OwnHead: own = g; break;
                case SignalGroupKind.LeftArrow: left = g; break;
                case SignalGroupKind.RightArrow: right = g; break;
                case SignalGroupKind.Transit when group.Bus: transit.Add(g); break;
            }
        }
        return new SharedHeads(arm, ball, left, right, own, transit);
    }

    /// <summary>
    /// The phases of a shared-arrow junction (#2246): per road, its protected lefts first (a leading dual left, or one direction's
    /// advance with its through), then its permissive phase, both balls green and ending together; the higher-ranked road first. A tee
    /// runs its main road's advance, the main road, then the stem.
    /// </summary>
    private static List<Phase> OntarioPhases(IReadOnlyList<SignalArm> arms, OntarioScheme s, int[] car, int[] left)
    {
        var phases = new List<Phase>();
        void Add(Phase p, params int[] groups)
        {
            foreach (int g in groups) if (g >= 0 && !p.Base.Contains(g)) p.Base.Add(g);
            if (p.Base.Count > 0) phases.Add(p);
        }
        int Of(int[] groups, int a) => a >= 0 ? groups[a] : -1;
        float Rank(int a) => a >= 0 && arms[a].In ? arms[a].Rank : 0;
        // a left phase: what clearing the longer of its pockets' queues takes (#982), TurnPhaseGreen where unknown
        Phase Lefts(params int[] approaches)
        {
            float green = 0;
            foreach (int a in approaches) green = Math.Max(green, TurnPhase(arms, a, true).FixedGreen);
            return new Phase(0, green, TurnPhaseGreen);
        }
        if (s.Kind == OntarioScheme.Shape.Cross)
        {
            var roads = s.Axes.Select(x => (A: s.Approach[x.P], B: s.Approach[x.Q]))
                .OrderByDescending(x => Rank(x.A) + Rank(x.B)).ThenBy(x => Math.Min(x.A < 0 ? int.MaxValue : x.A, x.B < 0 ? int.MaxValue : x.B)).ToList();
            foreach (var (a, b) in roads)
            {
                int la = Of(left, a), lb = Of(left, b);
                // leading, never lagging: a lagging left under a shared head is a yellow trap (the user)
                if (la >= 0 && lb >= 0) Add(Lefts(a, b), la, lb);
                else if (la >= 0) Add(Lefts(a), Of(car, a), la);
                else if (lb >= 0) Add(Lefts(b), Of(car, b), lb);
                Add(new Phase(Math.Max(1, Rank(a) + Rank(b))), Of(car, a), Of(car, b));
            }
        }
        else
        {
            var (p, q) = s.Axes[0];
            int a = s.Approach[p], b = s.Approach[q], st = s.Approach[s.Stem];
            int ml = s.MainLeft;
            if (ml >= 0 && left[ml] >= 0) Add(Lefts(ml), car[ml], left[ml]);
            Add(new Phase(Math.Max(1, Rank(a) + Rank(b))), Of(car, a), Of(car, b));
            Add(new Phase(Math.Max(1, Rank(st))), Of(car, st), Of(left, st));
        }
        return phases;
    }
}

/// <summary>
/// Which of a shared-arrow junction's turns get a protected phase (#2246; the user's rules in <c>docs/plans/ontario-london.md</c>,
/// "Ontario signal heads and phases" and "London's BRT junctions"; <c>docs/notes/tools/junction-control.md</c>). The junction's arms are
/// grouped into road ends (a divided road's two carriageways, within 30 degrees, are one end) and the ends into roads.
/// <list type="bullet">
/// <item>A <b>big</b> junction: every approach has two through lanes at least. There a road whose two approaches both have a left lane
/// gets a leading dual left, one with a left lane on one side only that side's advance (a tee's main road turning into the stem too).
/// Anywhere else the lefts are permissive.</item>
/// <item>A <b>BRT</b> road (an arriving carriageway of a divided road with its bus lane at its left edge, centre-running): its approaches'
/// lefts are protected only, on heads of their own, whatever the size.</item>
/// <item>A <b>right arrow</b> where the approach has a right lane and the crossing road has a protected left phase, in which the right
/// turn may run protected (the planner keeps it only where some phase gives it a conflict-free green).</item>
/// </list>
/// </summary>
internal sealed class OntarioScheme
{
    public enum Shape : byte { Other, Cross, Tee }

    public Shape Kind { get; private set; } = Shape.Other;
    /// <summary>Per arm, its left's signalling.</summary>
    public OntarioLeft[] Left { get; }
    /// <summary>Per arm, whether its right pocket gets an arrow (the 4th section of the right head).</summary>
    public bool[] RightArrow { get; }
    /// <summary>
    /// Per arm, whether its bus lane is a BRT road's centre lane, the only one given a transit group: a kerb-side bus lane keeps the
    /// ordinary rules (the user), its buses on the car ball as the cars beside them.
    /// </summary>
    public bool[] CentreBus { get; }
    /// <summary>Per end, its arriving arm (-1: none, a one-way out).</summary>
    public List<int> Approach { get; } = new();
    /// <summary>The roads through the junction: pairs of ends about opposite.</summary>
    public List<(int P, int Q)> Axes { get; } = new();
    /// <summary>A tee's stem end, -1 else.</summary>
    public int Stem { get; private set; } = -1;
    /// <summary>A tee's main road approach turning left into the stem, -1 none.</summary>
    public int MainLeft { get; private set; } = -1;

    private OntarioScheme(int arms)
    {
        Left = new OntarioLeft[arms];
        RightArrow = new bool[arms];
        CentreBus = new bool[arms];
    }

    /// <summary>A divided road's carriageways lie within this of each other (as <see cref="SignalPlan.Twin"/>).</summary>
    private const double TwinRad = Math.PI / 6;
    /// <summary>Two ends are one road through the junction within this of opposite (as the planner's axes).</summary>
    private const double AxisRad = 40 * Math.PI / 180;
    /// <summary>The through lanes of every approach of a big junction (the user).</summary>
    public const int BigThroughLanes = 2;

    public static OntarioScheme Of(IReadOnlyList<SignalArm> arms, ulong noRightArrow)
    {
        var s = new OntarioScheme(arms.Count);
        var endOf = new int[arms.Count];
        Array.Fill(endOf, -1);
        var ends = new List<List<int>>();
        for (int a = 0; a < arms.Count; a++)
        {
            if (endOf[a] >= 0) continue;
            endOf[a] = ends.Count;
            var end = new List<int> { a };
            for (int b = a + 1; b < arms.Count; b++)
                if (endOf[b] < 0 && Math.Abs(Math.IEEERemainder(arms[b].Heading - arms[a].Heading, 2 * Math.PI)) < TwinRad)
                {
                    endOf[b] = ends.Count;
                    end.Add(b);
                }
            ends.Add(end);
        }
        for (int a = 0; a < arms.Count; a++) s.CentreBus[a] = Brt(arms, a, ends[endOf[a]].Count);
        foreach (var end in ends)
        {
            var ins = end.Where(a => arms[a].In).ToList();
            // (two arriving arms at one end: not a shape these rules plan, every left permissive)
            if (ins.Count > 1) return s.Fallback(arms, endOf, ends);
            s.Approach.Add(ins.Count == 1 ? ins[0] : -1);
        }

        // roads: ends about opposite, the straightest pairs first, then by rank
        double Heading(int e) => arms[s.Approach[e] >= 0 ? s.Approach[e] : ends[e][0]].Heading;
        int RankOf(int e) => ends[e].Sum(a => arms[a].Rank);
        var pairs = new List<(int P, int Q, double Off)>();
        for (int e = 0; e < ends.Count; e++)
        for (int f = e + 1; f < ends.Count; f++)
        {
            double off = Math.Abs(Math.IEEERemainder(Heading(f) - Heading(e) - Math.PI, 2 * Math.PI));
            if (off < AxisRad) pairs.Add((e, f, off));
        }
        var used = new bool[ends.Count];
        foreach (var (e, f, _) in pairs.OrderBy(x => x.Off).ThenByDescending(x => RankOf(x.P) + RankOf(x.Q)).ThenBy(x => x.P).ThenBy(x => x.Q))
        {
            if (used[e] || used[f]) continue;
            used[e] = used[f] = true;
            s.Axes.Add((e, f));
        }
        if (ends.Count == 4 && s.Axes.Count == 2) s.Kind = Shape.Cross;
        else if (ends.Count == 3 && s.Axes.Count == 1)
        {
            s.Kind = Shape.Tee;
            s.Stem = Enumerable.Range(0, 3).First(e => !used[e]);
        }
        else return s.Fallback(arms, endOf, ends);

        bool Centre(int a) => Brt(arms, a, ends[endOf[a]].Count);
        bool Pocket(int a) => a >= 0 && arms[a].LeftPocket;
        bool Wide(int a) => a < 0 || arms[a].ThroughLanes >= BigThroughLanes;
        if (s.Kind == Shape.Cross)
        {
            bool big = s.Approach.All(Wide);
            foreach (var (e, f) in s.Axes)
            {
                int a = s.Approach[e], b = s.Approach[f];
                if (a >= 0 && Centre(a) || b >= 0 && Centre(b))
                {
                    foreach (int x in (ReadOnlySpan<int>)[a, b]) if (Pocket(x)) s.Left[x] = OntarioLeft.Brt;
                    continue;
                }
                // (a one-way road: nothing opposes its left)
                if (!big || a < 0 || b < 0) continue;
                if (Pocket(a) && Pocket(b)) s.Left[a] = s.Left[b] = OntarioLeft.Dual;
                else if (Pocket(a)) s.Left[a] = OntarioLeft.Advance;
                else if (Pocket(b)) s.Left[b] = OntarioLeft.Advance;
            }
            // a right lane's arrow where the crossing road has a protected left phase
            for (int k = 0; k < 2; k++)
            {
                var (e, f) = s.Axes[k];
                var (g, h) = s.Axes[1 - k];
                bool crossProtected = s.Left[Math.Max(0, s.Approach[g])] != OntarioLeft.Permissive && s.Approach[g] >= 0
                    || s.Approach[h] >= 0 && s.Left[s.Approach[h]] != OntarioLeft.Permissive;
                foreach (int x in (ReadOnlySpan<int>)[s.Approach[e], s.Approach[f]])
                    if (x >= 0 && crossProtected && arms[x].RightPocket && (noRightArrow & (1UL << x)) == 0) s.RightArrow[x] = true;
            }
        }
        else
        {
            var (e, f) = s.Axes[0];
            int a = s.Approach[e], b = s.Approach[f], st = s.Approach[s.Stem];
            // the main road's approach turning left into the stem
            foreach (int x in (ReadOnlySpan<int>)[a, b])
                if (x >= 0 && ends[s.Stem].Any(o => arms[o].Out && SignalPlan.Turn(arms, x, o) == SignalMoves.Left)) s.MainLeft = x;
            int ml = s.MainLeft;
            if (ml >= 0 && Pocket(ml))
            {
                if (a >= 0 && Centre(a) || b >= 0 && Centre(b)) s.Left[ml] = OntarioLeft.Brt;
                else if (a >= 0 && b >= 0 && Wide(a) && Wide(b)) s.Left[ml] = OntarioLeft.Advance;
            }
            // the stem's right lane during the main road's advance
            if (st >= 0 && ml >= 0 && s.Left[ml] != OntarioLeft.Permissive && arms[st].RightPocket && (noRightArrow & (1UL << st)) == 0)
                s.RightArrow[st] = true;
        }
        return s;
    }

    /// <summary>A shape these rules do not plan (split phasing): every left permissive but a BRT road's.</summary>
    private OntarioScheme Fallback(IReadOnlyList<SignalArm> arms, int[] endOf, List<List<int>> ends)
    {
        Kind = Shape.Other;
        for (int a = 0; a < arms.Count; a++)
            if (arms[a].In && arms[a].LeftPocket && Brt(arms, a, ends[endOf[a]].Count)) Left[a] = OntarioLeft.Brt;
        return this;
    }

    /// <summary>
    /// A centre-running bus lane (#2246, the user): an arriving carriageway of a divided road (its end has two arms) with its buses'
    /// lane at its left edge (<see cref="SignalArm.BusSide"/> -1, from OSM <c>bus:lanes</c> with its leftmost lane designated on a one-way).
    /// </summary>
    private static bool Brt(IReadOnlyList<SignalArm> arms, int a, int endArms) =>
        endArms > 1 && arms[a].BusSide < 0 && arms[a].BusMoves != SignalMoves.None;
}
