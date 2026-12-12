namespace UnitSport.Tools.RoadGen.Junctions;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Network;

/// <summary>
/// The control of a junction beyond its priority plan (#2231, Ontario P5a; <c>docs/notes/tools/junction-control.md</c>): stops
/// mapped in OSM, the profile's inferred two-way stops and its rule for untagged junctions, and the turn-on-red flags at lights.
/// Pure: the rewriter resolves the OSM rows to arms and writes the result (<see cref="RoadEndControl"/> on the arms' segment
/// ends, stop rows where the bars go). Every choice is a column of the profile, never "is this Ontario"; for the Swiss
/// profile, with no stop mapped, it decides nothing (the yield bits say it all).
/// </summary>
public static class ControlPlanner
{
    /// <summary>What OSM maps on one arm's approach (or on the junction's node, resolved to the arms it stops).</summary>
    public enum ArmTag : byte { None, Stop, StopAll, GiveWay, NoTurnOnRed }

    /// <summary>One arm's decision: its control, flags and, for a stop, where its bar lies (metres from the junction's centre along the arm).</summary>
    public readonly record struct ArmDecision(int LinkId, LinkEnd End, bool Approach, ArmControl Control, ArmFlags Flags, double StopAt);

    /// <summary>A stop bar across an approach's lanes (plan view), at <see cref="ArmDecision.StopAt"/>.</summary>
    public readonly record struct StopRow(int LinkId, Vec2 From, Vec2 To);

    public sealed class Decision
    {
        public JunctionControl Kind;
        public ControlSource Source;
        public readonly List<ArmDecision> Arms = new();
        public readonly List<StopRow> Rows = new();

        /// <summary>The record an arm's segment end carries, or null where the yield bits say it (Free at a priority junction, no flags).</summary>
        public RoadEndControl ControlOf(ArmDecision a, float stopBack, IReadOnlyList<TimedBan>? bans = null) =>
            new(Kind, Source, a.Control, a.Flags, a.Control == ArmControl.Stop ? stopBack : 0f, Bans: bans);

        /// <summary>
        /// The record of a junction nothing else controls but a timed ban (#2231): its priority plan as it stands, the yielding
        /// arms giving way, the lights' arms under the lights.
        /// </summary>
        public static Decision Plain(PriorityPlanner.Plan plan, IReadOnlyList<int> carArms)
        {
            bool lights = plan.Kind == PriorityPlanner.Kind.Signal;
            var d = new Decision { Kind = lights ? JunctionControl.Signal : JunctionControl.Priority, Source = ControlSource.Tagged };
            foreach (int i in carArms)
            {
                var a = plan.Arms[i];
                var control = lights ? ArmControl.Signal : a.Approach && a.Role == PriorityPlanner.Role.Yield ? ArmControl.Yield : ArmControl.Free;
                d.Arms.Add(new ArmDecision(a.LinkId, a.End, a.Approach, control, ArmFlags.None, 0));
            }
            return d;
        }
    }

    /// <summary>The control decided over a run (#2231), for the network stage's report.</summary>
    public sealed class Stats
    {
        public readonly int[] Kinds = new int[Enum.GetValues<JunctionControl>().Length];
        public readonly int[] Sources = new int[Enum.GetValues<ControlSource>().Length];
        public int StopArms, YieldArms, RightOnRed, LeftOnRed, NoTurnOnRed, Rows, UnresolvedTags, TimedBans, UnreadConditions, Pxos, PxosOffLine;

        public void Count(Decision d)
        {
            Kinds[(int)d.Kind]++;
            Sources[(int)d.Source]++;
            foreach (var a in d.Arms)
            {
                if (a.Control == ArmControl.Stop) StopArms++;
                if (a.Control == ArmControl.Yield) YieldArms++;
                if ((a.Flags & ArmFlags.RightOnRed) != 0) RightOnRed++;
                if ((a.Flags & ArmFlags.LeftOnRed) != 0) LeftOnRed++;
                if ((a.Flags & ArmFlags.NoTurnOnRedSign) != 0) NoTurnOnRed++;
            }
            Rows += d.Rows.Count;
        }

        /// <summary>Adds <paramref name="o"/>'s counts (frames run side by side: the caller locks).</summary>
        public void Add(Stats o)
        {
            for (int i = 0; i < Kinds.Length; i++) Kinds[i] += o.Kinds[i];
            for (int i = 0; i < Sources.Length; i++) Sources[i] += o.Sources[i];
            StopArms += o.StopArms; YieldArms += o.YieldArms; RightOnRed += o.RightOnRed; LeftOnRed += o.LeftOnRed;
            NoTurnOnRed += o.NoTurnOnRed; Rows += o.Rows; UnresolvedTags += o.UnresolvedTags; TimedBans += o.TimedBans;
            UnreadConditions += o.UnreadConditions; Pxos += o.Pxos; PxosOffLine += o.PxosOffLine;
        }

        /// <summary>One report line; empty where nothing was decided (a Swiss run).</summary>
        public string Format()
        {
            if (Kinds.Sum() == 0 && UnresolvedTags == 0 && TimedBans == 0 && UnreadConditions == 0 && Pxos == 0 && PxosOffLine == 0) return "";
            return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"      control (#2231): two-way stops {Kinds[(int)JunctionControl.TwoWayStop]:N0}, all-way stops {Kinds[(int)JunctionControl.AllWayStop]:N0}, "
                + $"first to arrive {Kinds[(int)JunctionControl.FirstToArrive]:N0}, lights with turns on red {Kinds[(int)JunctionControl.Signal]:N0}; "
                + $"tagged {Sources[(int)ControlSource.Tagged]:N0}, inferred {Sources[(int)ControlSource.Inferred]:N0}, default {Sources[(int)ControlSource.Default]:N0}; "
                + $"stop arms {StopArms:N0} ({Rows:N0} bars), yield arms {YieldArms:N0}, right on red {RightOnRed:N0}, left on red {LeftOnRed:N0}, "
                + $"no turn on red {NoTurnOnRed:N0}; OSM stops on no arm's way {UnresolvedTags:N0}; timed turn bans {TimedBans:N0} "
                + $"({UnreadConditions:N0} conditions not read); pedestrian crossovers {Pxos:N0} ({PxosOffLine:N0} on no written car line)\n");
        }
    }

    /// <summary>Stop rows stop this short of the arm's edge and of its centre line (as the Wartelinie's teeth).</summary>
    private const double RowMargin = 0.15;

    /// <summary>
    /// The junction's control under <paramref name="rules"/>, or null when nothing beyond the priority plan applies (a Swiss
    /// junction with nothing mapped; a roundabout; a motorway node). <paramref name="tags"/> is per junction arm.
    /// </summary>
    public static Decision? Decide(Junction j, RoadNetwork net, PriorityPlanner.Plan plan, Func<RoadLink, PriorityPlanner.LinkInfo?> infoOf,
        RulesProfile rules, IReadOnlyList<ArmTag> tags)
    {
        int n = j.Arms.Count;
        if (plan.Arms.Count != n || tags.Count != n) return null;
        if (plan.Kind is PriorityPlanner.Kind.NotRoad or PriorityPlanner.Kind.HighSpeed or PriorityPlanner.Kind.Minor or PriorityPlanner.Kind.Roundabout)
            return null;

        var infos = new PriorityPlanner.LinkInfo?[n];
        var car = new bool[n];
        for (int i = 0; i < n; i++)
        {
            infos[i] = infoOf(net.Links[j.Arms[i].LinkId]);
            car[i] = infos[i] is { } info && PriorityPlanner.IsCarRoad(info.Class) && (info.Flags & RoadFlags.Stairs) == 0;
        }
        bool Approaching(int i) => car[i] && plan.Arms[i].Approach;

        var d = new Decision();
        var control = new ArmControl[n];
        var flags = new ArmFlags[n];

        if (plan.Kind == PriorityPlanner.Kind.Signal)
        {
            // the lights govern; only the turns on red are this planner's (HTA s. 144(19)(a), (b))
            if (!rules.RightTurnOnRed) return null;
            bool any = false;
            for (int i = 0; i < n; i++)
            {
                if (!car[i]) continue;
                control[i] = ArmControl.Signal;
                if (!Approaching(i)) continue;
                if (tags[i] == ArmTag.NoTurnOnRed) { flags[i] |= ArmFlags.NoTurnOnRedSign; any = true; continue; }
                flags[i] |= ArmFlags.RightOnRed;
                if (LeftIntoOneWay(j, net, plan, infos, car, i)) flags[i] |= ArmFlags.LeftOnRed;
                any = true;
            }
            if (!any) return null;
            d.Kind = JunctionControl.Signal;
            d.Source = ControlSource.Tagged;
        }
        else if (tags.Any(t => t is ArmTag.StopAll) || tags.Any(t => t is ArmTag.Stop or ArmTag.GiveWay))
        {
            // mapped: every approach of an all-way stop stops, else the tagged arms (a stop on every approach is all-way)
            d.Source = ControlSource.Tagged;
            var approaches = Enumerable.Range(0, n).Where(Approaching).ToList();
            bool all = tags.Any(t => t is ArmTag.StopAll) || approaches.Count >= 2 && approaches.All(i => tags[i] == ArmTag.Stop);
            d.Kind = all ? JunctionControl.AllWayStop : JunctionControl.TwoWayStop;
            // an untagged arm the plan has yield takes the profile's side-road control
            foreach (int i in approaches)
                control[i] = all || tags[i] == ArmTag.Stop ? ArmControl.Stop : tags[i] == ArmTag.GiveWay ? ArmControl.Yield
                    : plan.Arms[i].Role == PriorityPlanner.Role.Yield ? rules.SideRoadControl : ArmControl.Free;
        }
        else if (plan.Kind == PriorityPlanner.Kind.Main && rules.SideRoadControl == ArmControl.Stop)
        {
            // the profile's inference: the minor arms stop where the main road outranks them
            d.Kind = JunctionControl.TwoWayStop;
            d.Source = ControlSource.Inferred;
            for (int i = 0; i < n; i++)
                if (Approaching(i)) control[i] = plan.Arms[i].Role == PriorityPlanner.Role.Yield ? ArmControl.Stop : ArmControl.Free;
        }
        else if (plan.Kind is PriorityPlanner.Kind.RightBeforeLeft or PriorityPlanner.Kind.Unresolved
                 && rules.MinorFourWay == MinorFourWayControl.FirstToArrive)
        {
            d.Kind = JunctionControl.FirstToArrive;
            d.Source = ControlSource.Default;
        }
        else return null;

        for (int i = 0; i < n; i++)
        {
            if (!car[i]) continue;
            var arm = j.Arms[i];
            double stopAt = control[i] == ArmControl.Stop ? StopAt(j, i, car, rules.StopBarSetbackM) : 0;
            d.Arms.Add(new ArmDecision(arm.LinkId, plan.Arms[i].End, plan.Arms[i].Approach, control[i], flags[i], stopAt));
            if (control[i] == ArmControl.Stop && infos[i]!.Value.Surface == RoadSurface.Paved)
            {
                var u = Vec2.FromHeading(arm.OutwardHeading);
                var right = u.Perp;   // the approaching driver's right (they drive along -u)
                var centre = j.Centre + u * stopAt;
                double h = arm.HalfWidth;
                bool every = infos[i]!.Value.Attributes.OneWay != 0;   // a one-way approach: every lane approaches
                double from = every ? -h + RowMargin : RowMargin, to = h - RowMargin;
                if (to - from >= 0.5) d.Rows.Add(new StopRow(arm.LinkId, centre + right * from, centre + right * to));
            }
        }
        return d;
    }

    /// <summary>
    /// Where arm <paramref name="i"/>'s stop bar lies, metres from the centre along it: the near edge of the widest road it
    /// stops for (the other car arms across its way, as the Wartelinie finds the main road's edge) plus the setback, never
    /// further in than its mouth plus the setback.
    /// </summary>
    public static double StopAt(Junction j, int i, IReadOnlyList<bool> car, double setback)
    {
        var arm = j.Arms[i];
        var u = Vec2.FromHeading(arm.OutwardHeading);
        double edge = 0;
        for (int k = 0; k < j.Arms.Count; k++)
        {
            if (k == i || !car[k]) continue;
            var o = j.Arms[k];
            double sin = Math.Abs(u.Cross(Vec2.FromHeading(o.OutwardHeading)));
            if (sin > 0.3) edge = Math.Max(edge, o.HalfWidth / sin);
        }
        if (edge == 0) edge = arm.Trim;
        return Math.Min(edge, arm.Trim) + setback;
    }

    /// <summary>
    /// A one-way arriving at a one-way leaving to its left (HTA s. 144(19)(b)): the left on red. The exit is the car arm whose
    /// heading turns the driver 45-135 degrees left.
    /// </summary>
    private static bool LeftIntoOneWay(Junction j, RoadNetwork net, PriorityPlanner.Plan plan, PriorityPlanner.LinkInfo?[] infos, bool[] car, int i)
    {
        if (infos[i]!.Value.Attributes.OneWay == 0) return false;
        var drive = -Vec2.FromHeading(j.Arms[i].OutwardHeading);
        for (int k = 0; k < j.Arms.Count; k++)
        {
            if (k == i || !car[k] || plan.Arms[k].Approach) continue;
            var info = infos[k]!.Value;
            if (info.Attributes.OneWay == 0 || !PriorityPlanner.Leaves(info, plan.Arms[k].End)) continue;
            var exit = Vec2.FromHeading(j.Arms[k].OutwardHeading);
            double turn = Math.Atan2(drive.Cross(exit), drive.Dot(exit));   // + to the left (plan view: x east, y north)
            if (turn > Math.PI / 4 && turn < 3 * Math.PI / 4) return true;
        }
        return false;
    }
}
