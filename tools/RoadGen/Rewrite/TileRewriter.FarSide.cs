namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;

/// <summary>
/// North American signal heads across the junction (#2223, Ontario P6a of #2183), where the rules profile's
/// <see cref="RulesProfile.SignalHeads"/> is <see cref="SignalHeadSide.FarSide"/>. The near-side planner still places the corner
/// poles (they keep only their walkers' heads and push buttons); each approach then gets a galvanised mast-arm pole on its far-right
/// corner and a mast arm reaching left over the lanes it drives into, a head hung over each of its lanes (OTM Book 12, as London
/// builds them). The pole carries the approach's secondary head. Laid out from the junction's own plan (its arms' axes, the
/// approach's lanes at its stop line), not a copy of the near-side planner. Sources: <c>docs/notes/tools/ontario-street-sources.md</c>.
/// </summary>
public static partial class TileRewriter
{
    /// <summary>
    /// The exit straight ahead of an approach: its axis within this of the approach's travel (cos 30°, as
    /// <c>TurnLanes</c>' straightest exit).
    /// </summary>
    private const double FarStraight = 0.87;
    /// <summary>The far-side pole stands this far out along the exit from its mouth where the exit has no pole spot of its own (m).</summary>
    private const double FarPoleAlong = 1.5;
    /// <summary>
    /// Where no exit lies straight ahead (a T's stem): the far kerb is looked for along the approach's middle from this far past its
    /// stop line to <see cref="FarLookTo"/> (m), in steps of <see cref="FarLookStep"/>; the pole then stands right of the approach's
    /// lanes by <see cref="FarRightOf"/> past their right edge.
    /// </summary>
    private const double FarLookFrom = 6, FarLookTo = 60, FarLookStep = 0.5, FarRightOf = 1.0;
    /// <summary>
    /// A London mast arm reaches at most this far (m: the longest single arms seen on Wellington Rd and Dundas St are 12-14 m; a head
    /// further out goes without) and runs on this far past its last head.
    /// </summary>
    private const double MastReach = 14.0, MastBeyond = 0.6;
    /// <summary>
    /// The backplates' lower edge over the road (OTM Book 12 s.2 p.20, HTA Reg. 626 s.1(5): 4.5 m least over the travelled way,
    /// measured to the bottom of the head or backboard; s.5.5 Table 25 p.154: 5.0 m desirable), m.
    /// </summary>
    private const float FarHeadClearance = 5.0f;
    /// <summary>The secondary head stands this far across from the primary at least and at most (OTM Book 12 s.5.6 p.161: 5.0 m least, 22 m absolute most), m.</summary>
    private const double SecondaryLeast = 5.0, SecondaryMost = 22.0;
    /// <summary>A far-side pole within this of a corner pole already planned stands on it (one pole per corner, m).</summary>
    private const double FarShareCorner = 1.5;

    /// <summary>
    /// Each approach's far-side mast arm and pole (#2223): the pole on the far-right corner (the straight exit's left kerb, else the
    /// far kerb right of the approach's lanes), the arm over every lane of the approach (where its middle line meets the arm),
    /// facing the arriving drivers. Adds to <paramref name="poles"/> and <paramref name="overheads"/>; counts in <paramref name="stats"/>.
    /// </summary>
    private static void FarSideHeads(JunctionPlan jp, List<ArmExterior> exterior, List<SignalArm> arms, SignalPlan plan, TileId home,
        Func<Vec2, bool> clear, List<SignalPole> poles, List<SignalOverhead> overheads, LayoutWriteStats stats,
        Func<ArmPlan, Vec2, float> sampleAt, List<RoadPointProp> signs)
    {
        for (int k = 0; k < arms.Count; k++)
        {
            var ex = exterior[k];
            if (!arms[k].In || ex.CarStop is not { } stop) continue;
            var a = ex.Arm;
            var axis = a.Axis!;
            double m0 = jp.Core!.Mouths.First(m => m.Arm == a.Arm).Station;
            var u = axis.DirAt(m0);          // out along the arm: toward the arriving drivers
            var travel = -u;                 // the drivers' way into the junction
            var right = axis.RightAt(m0);    // the arriving drivers' right
            var sec = ExteriorPlanner.SectionAt(a, stop);
            var lanes = sec.CarLanes(StripWay.In).Select(l => (Span: sec.Span(l.Index), l.Strip.Moves)).ToList();
            if (lanes.Count == 0) continue;
            double laneRight = lanes.Max(l => l.Span.To);
            var middle = axis.At(m0 + stop, (lanes.Min(l => l.Span.From) + laneRight) * 0.5);

            // the far-right corner: the straight exit's left kerb (the arm's own kerb as its arriving drivers see it)
            Vec2? foot = null, leftFoot = null;
            float lift = 0f, leftLift = 0f;
            int exit = -1;
            double best = FarStraight;
            for (int j = 0; j < jp.Arms.Count; j++)
            {
                if (j == k || jp.Arms[j].Axis is not { } ja) continue;
                double mj = jp.Core.Mouths.First(m => m.Arm == jp.Arms[j].Arm).Station;
                if (ja.DirAt(mj).Dot(travel) is var d && d > best) (best, exit) = (d, j);
            }
            if (exit >= 0)
            {
                var ej = exterior[exit];
                var aj = jp.Arms[exit];
                double mj = jp.Core.Mouths.First(m => m.Arm == aj.Arm).Station;
                double station = ej.Poles.Count > 0 ? ej.Poles.Min(p => p.Station) : FarPoleAlong;
                Vec2 Pj(double s, double o) => aj.Axis!.At(mj + s, o);
                if (ClearFoot(new PoleSpot(station, RightKerb: false, OnRefuge: false, SignalPoleFlags.None), ej, aj, Pj, clear) is var (f, l))
                    (foot, lift) = (f, l);
                // the far-left corner for the secondary head: the exit's right kerb
                if (ClearFoot(new PoleSpot(station, RightKerb: true, OnRefuge: false, SignalPoleFlags.None), ej, aj, Pj, clear) is var (lf, ll))
                    (leftFoot, leftLift) = (lf, ll);
            }
            // no exit ahead (a T's stem) or no room at its kerb: the far kerb along the approach's middle, right of its lanes
            if (foot is null)
            {
                bool onRoad = false;
                for (double t = FarLookFrom; t <= FarLookTo; t += FarLookStep)
                {
                    var q = middle + travel * t;
                    if (!clear(q)) { onRoad = true; continue; }
                    if (!onRoad) continue;
                    var spot = q + right * (laneRight - (lanes.Min(x => x.Span.From) + laneRight) * 0.5 + FarRightOf);
                    foot = clear(spot) ? spot : NearestClear(spot, clear);
                    break;
                }
            }
            if (foot is not { } at) { stats.FarSideNoCorner++; continue; }
            // one pole per corner: onto the walkers' pole planned there
            int share = -1;
            double near = FarShareCorner;
            var atLocal = Local(home, [at], p => sampleAt(a, p), lift);
            for (int i = 0; i < poles.Count; i++)
                if (Math.Sqrt((poles[i].X - atLocal[0]) * (poles[i].X - atLocal[0]) + (poles[i].Z - atLocal[2]) * (poles[i].Z - atLocal[2])) is var dd && dd < near)
                    (near, share) = (dd, i);
            if (share >= 0) atLocal = [poles[share].X, poles[share].Y, poles[share].Z];

            // the arm reaches to the drivers' left, square to their way; a head where each lane's middle line meets it
            var dir = -right;
            var heads = new List<OverheadHead>();
            bool rightArrow = plan.Groups.Any(g => g.Kind == SignalGroupKind.RightArrow && g.Arm == k);
            foreach (var (span, moves) in lanes)
            {
                // (a right-turn lane has no head of its own without a right arrow: it turns on the through heads' green)
                if (moves == SignalMoves.Right && !rightArrow) continue;
                var c = axis.At(m0 + stop, (span.From + span.To) * 0.5);
                double along = (c - at).Dot(dir);
                if (along < MastBase) continue;
                if (along > MastReach - MastBeyond) { stats.FarSideHeadsOutOfReach++; continue; }
                heads.Add(new OverheadHead((float)along, moves));
            }
            if (heads.Count == 0) { stats.FarSideNoHeads++; continue; }
            heads.Sort((x, y) => x.Along.CompareTo(y.Along));
            double length = heads[^1].Along + MastBeyond;
            var tip = at + dir * length;
            var tipLocal = Local(home, [tip], p => sampleAt(a, p), 0f);
            // the clearance over the highest road under the heads
            float road = heads.Max(h => Local(home, [at + dir * h.Along], p => sampleAt(a, p), 0f)[1]);
            float heading = Heading(home, at, u);
            overheads.Add(new SignalOverhead
            {
                Kind = OverheadKind.MastArm, Arm = (byte)k, X = atLocal[0], Y = atLocal[1], Z = atLocal[2],
                EndX = tipLocal[0], EndY = atLocal[1], EndZ = tipLocal[2], Bottom = road + FarHeadClearance, Heading = heading, Heads = heads,
            });
            // the secondary head (OTM Book 12 s.5.6 p.161-162): on the far-left corner, 5-22 m across from the primary (the mast arm's
            // head over the curb lane); on the mast arm's pole where the far-left has no room or lies outside that span
            double primary = heads[0].Along;
            float[] second = atLocal;
            if (leftFoot is { } lfoot && (lfoot - (at + dir * primary)).Dot(dir) is var apart && apart >= SecondaryLeast && apart <= SecondaryMost)
            {
                second = Local(home, [lfoot], p => sampleAt(a, p), leftLift);
                int corner = -1;
                double nearL = FarShareCorner;
                for (int i = 0; i < poles.Count; i++)
                    if (Math.Sqrt((poles[i].X - second[0]) * (poles[i].X - second[0]) + (poles[i].Z - second[2]) * (poles[i].Z - second[2])) is var dl && dl < nearL)
                        (nearL, corner) = (dl, i);
                if (corner >= 0) second = [poles[corner].X, poles[corner].Y, poles[corner].Z];
                stats.FarSideSecondaryLeft++;
            }
            poles.Add(new SignalPole(second[0], second[1], second[2], Heading(home, second == atLocal ? at : leftFoot!.Value, u), heading,
                (byte)k, SignalPoleFlags.Main));
            // a NO RIGHT TURN ON RED plate (#2231's NoTurnOnRedSign) on the mast-arm pole, its top at the heads' bottom, facing the
            // arriving drivers: Book 5's Rb-79R stands by the signal it governs, far side
            foreach (var sign in ex.Signs)
                if (sign.OnMainPole && sign.Type == PointPropType.YieldSign && (sign.Variant & OtmSigns.HintMask) == OtmSigns.HintNoTurnOnRed)
                {
                    signs.Add(new RoadPointProp(sign.Type, sign.Variant, PropFlags.Solid | PropFlags.OnSignalPole, atLocal[0], atLocal[1], atLocal[2],
                        heading, road + FarHeadClearance - atLocal[1]));
                    stats.FarSideNoTurnOnRed++;
                }
            stats.FarSideArms++;
            stats.FarSideHeads += heads.Count;
            if (exit < 0) stats.FarSideAcrossT++;
            if (share >= 0) stats.FarSideOnCorner++;
            // (OTM Book 12 s.5.6 p.160: the primary head 12 m least, 15 m preferred, 55 m most past the stop line) counted, not enforced
            double past = (at - middle).Dot(travel);
            if (past < 12 || past > 55) stats.FarSideOutOfRange++;
        }
    }

    /// <summary>A mast-arm pole's base radius in RoadGen's units (m): a head nearer the pole than this has no room (as SignalBuilder draws it).</summary>
    private const double MastBase = 0.2;
}
