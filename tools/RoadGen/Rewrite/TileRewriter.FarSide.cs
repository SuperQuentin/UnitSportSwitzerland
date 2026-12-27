namespace UnitSport.Tools.RoadGen.Rewrite;

using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Geometry;
using UnitSport.Tools.RoadGen.Layout;

/// <summary>
/// North American signal heads across the junction (#2223, Ontario P6a of #2183), where the rules profile's
/// <see cref="RulesProfile.SignalHeads"/> is <see cref="SignalHeadSide.FarSide"/>. The near-side planner still places the corner
/// poles (they keep only their walkers' heads and push buttons); each approach then gets a galvanised mast-arm pole on its far-right
/// corner and a mast arm reaching left over the lanes it drives into (OTM Book 12, as London builds them), its two heads hung
/// over the lanes (#2242, the user: no heads on the poles; <see cref="NaHeadKind"/>). Laid out from the junction's own plan (its arms' axes, the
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
    /// <summary>
    /// A bus lane's two transit heads hang this far apart, centre to centre (#2242, the user: "two normal heads close together"; a
    /// 300 mm head's backplate is ~0.64 m wide, its visors and fittings a little more), m.
    /// </summary>
    private const double TransitApart = 1.0;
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
            Vec2? foot = null;
            float lift = 0f;
            int exit = -1;
            double best = FarStraight;
            for (int j = 0; j < jp.Arms.Count; j++)
            {
                // (#2505) an exit carries lanes away: where carriageways are split (Highbury Ave N at Oxford St E, 7 arms) the
                // opposite carriageway, arriving only, lies as straight ahead, and its kerb put the pole on the median
                if (j == k || jp.Arms[j].Axis is not { } ja || j < arms.Count && !arms[j].Out) continue;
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

            // the arm reaches to the drivers' left, square to their way, its heads where they hang across the approach (#2242, the
            // user's Ontario heads): two ball heads over its lanes, one over each half (over a lone lane's two edges), whatever the lane
            // count; a BRT approach's own left-arrow head over its left lanes and its bus lane's transit pair close together
            var dir = -right;
            var shared = plan.HeadsOf(k);
            var lefts = shared.OwnLeft >= 0 ? lanes.Where(l => l.Moves == SignalMoves.Left).ToList() : [];
            var balls = lanes.Where(l => !lefts.Contains(l)).ToList();
            if (balls.Count == 0) (balls, lefts) = (lanes, []);
            var wanted = new List<(double Offset, SignalMoves Kind)>();
            double from = balls.Min(l => l.Span.From), to = balls.Max(l => l.Span.To);
            if (balls.Count == 1) wanted.AddRange([(from, NaHeadKind.LeftHead), (to, NaHeadKind.RightHead)]);
            else wanted.AddRange([(from + (to - from) * 0.25, NaHeadKind.LeftHead), (from + (to - from) * 0.75, NaHeadKind.RightHead)]);
            if (lefts.Count > 0) wanted.Add(((lefts.Min(l => l.Span.From) + lefts.Max(l => l.Span.To)) * 0.5, NaHeadKind.OwnLeft));
            // (a centre-running bus lane only, left of every car lane: a kerb-side one keeps the ordinary rules, the user's BRT rule;
            // none where the mouth dropped it)
            double carsFrom = lanes.Min(l => l.Span.From);
            if (shared.Transit.Count > 0 && Enumerable.Range(0, sec.Strips.Count)
                    .Where(i => sec.Strips[i].IsBusLane && sec.Strips[i].Way == StripWay.In && sec.Span(i).To <= carsFrom + 0.01)
                    .Select(i => sec.Span(i)).ToList() is { Count: > 0 } bus)
            {
                double c = (bus.Min(b => b.From) + bus.Max(b => b.To)) * 0.5;
                wanted.AddRange([(c - TransitApart * 0.5, NaHeadKind.Transit), (c + TransitApart * 0.5, NaHeadKind.Transit)]);
            }
            var heads = new List<OverheadHead>();
            foreach (var (offset, kind) in wanted)
            {
                double along = (axis.At(m0 + stop, offset) - at).Dot(dir);
                if (along < MastBase) continue;
                if (along > MastReach - MastBeyond) { stats.FarSideHeadsOutOfReach++; continue; }
                heads.Add(new OverheadHead((float)along, kind));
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
            // a NO RIGHT TURN ON RED plate (#2231's NoTurnOnRedSign) on the mast-arm pole, its top at the heads' bottom, facing the
            // arriving drivers: Book 5's Rb-79R stands by the signal it governs, far side
            foreach (var sign in ex.Signs)
                if (sign.OnMainPole && sign.Type == PointPropType.YieldSign && (sign.Variant & OtmSigns.HintMask) == OtmSigns.HintNoTurnOnRed)
                {
                    signs.Add(new RoadPointProp(sign.Type, sign.Variant, PropFlags.Solid | PropFlags.OnSignalPole, atLocal[0], atLocal[1], atLocal[2],
                        heading, road + FarHeadClearance - atLocal[1]));
                    stats.FarSideNoTurnOnRed++;
                }
            StopHereOnRed(ex, a, axis, m0 + stop, u, home, clear, poles, sampleAt, signs, stats);
            stats.FarSideArms++;
            stats.FarSideHeads += heads.Count;
            if (exit < 0) stats.FarSideAcrossT++;
            if (share >= 0) stats.FarSideOnCorner++;
            if (heads.Any(h => h.Moves == NaHeadKind.OwnLeft)) stats.FarSideOwnLeft++;
            if (heads.Any(h => h.Moves == NaHeadKind.Transit)) stats.FarSideTransit++;
            // (OTM Book 12 s.5.6 p.160: the primary head 12 m least, 15 m preferred, 55 m most past the stop line) counted, not enforced
            double past = (at - middle).Dot(travel);
            if (past < 12 || past > 55) stats.FarSideOutOfRange++;
        }
    }

    /// <summary>
    /// A Rb-78 STOP HERE ON RED SIGNAL at every signalled approach (#2438, the user's London playtest rule: snow hides the line):
    /// on the drivers' right in line with the stop line (OTM Book 5 p. 207-210), <see cref="PoleClear"/> past the carriageway's
    /// right edge (the nearest clear spot where that is road or path), on a corner pole when one stands within
    /// <see cref="StopHereOnPole"/>, facing the arriving drivers.
    /// </summary>
    private static void StopHereOnRed(ArmExterior ex, ArmPlan a, ArmAxis axis, double station, Vec2 toward, TileId home, Func<Vec2, bool> clear,
        List<SignalPole> poles, Func<ArmPlan, Vec2, float> sampleAt, List<RoadPointProp> signs, LayoutWriteStats stats)
    {
        var wanted = axis.At(station, ExteriorPlanner.SectionAt(a, ex.CarStop!.Value).CarriagewayRight + PoleClear);
        if ((clear(wanted) ? wanted : NearestClear(wanted, clear)) is not { } at) { stats.FarSideStopHereNoRoom++; return; }
        var local = Local(home, [at], p => sampleAt(a, p), 0f);
        var flags = PropFlags.Solid;
        foreach (var pole in poles)
            if (Math.Sqrt((pole.X - local[0]) * (pole.X - local[0]) + (pole.Z - local[2]) * (pole.Z - local[2])) < StopHereOnPole)
            {
                (local, flags) = ([pole.X, pole.Y, pole.Z], PropFlags.Solid | PropFlags.OnSignalPole);
                break;
            }
        byte v = (byte)OtmSignKind.StopHereOnRed;
        signs.Add(new RoadPointProp(PointPropType.OtmSign, v, flags, local[0], local[1], local[2], Heading(home, at, toward), OtmSigns.Height(v)));
        stats.FarSideStopHere++;
    }

    /// <summary>A STOP HERE ON RED sign within this of a corner pole goes on the pole (m).</summary>
    private const double StopHereOnPole = 1.2;

    /// <summary>A mast-arm pole's base radius in RoadGen's units (m): a head nearer the pole than this has no room (as SignalBuilder draws it).</summary>
    private const double MastBase = 0.2;
}
