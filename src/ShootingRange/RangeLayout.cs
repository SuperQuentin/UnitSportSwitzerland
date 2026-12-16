using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>A point of a range in its own frame, metres: X to the shooter's right looking at the targets, Y up, Z toward the shooters (the faces' normal).</summary>
public readonly record struct RangePoint(double X, double Y, double Z);

/// <summary>One lane (#2407): its number (1 on the shooter's left), the ground at the foot of its target and the face's height over it, and where its shooter lies.</summary>
/// <param name="Target">The ground at the target's foot, on the target line; the face's centre is <paramref name="FaceHeight"/> above it.</param>
/// <param name="Firing">Where the shooter lies (the mat's middle), on the ground (the platform's lift not included), outside the facade by <see cref="RangeLayout.SetbackM"/>;
/// null on an unresolved row and on a lane whose firing point lies in front of no part of the facade or in another range's line of fire (<see cref="RangeLayout"/>).</param>
/// <param name="Shootable">False when the face is not visible over the ground even with the row's lifts (the table's <c>blocked</c> list): the lane is closed.</param>
/// <param name="Shared">True when the firing point stands on a pad of a longer range of the facility (several ranges fire from one facade): that range builds the pad, this lane builds none and its shooter stands on it.</param>
/// <param name="HasTarget">False when the lane's frame would stand in a longer range's line of fire (the table's <c>omit</c> list): it has no target, no firing point and is not shootable.</param>
/// <param name="PadLift">How far the pad the shooter stands on is raised over the ground, m: the row's own platform lift, or the longer range's when <paramref name="Shared"/>.</param>
public readonly record struct RangeLane(int Number, RangePoint Target, double FaceHeight, RangePoint? Firing, bool Shootable = true, bool Shared = false, double PadLift = 0, bool HasTarget = true);

/// <summary>How a row's firing points sit against its lanes (<see cref="RangeLayout.Rule"/>).</summary>
public enum FiringRule
{
    /// <summary>No firing line.</summary>
    None,
    /// <summary>The facade spans every lane (within half a pitch each side): a firing point opposite every target.</summary>
    Own,
    /// <summary>The facade is narrower than the targets but gives each lane at least <see cref="RangeLayout.MinFiringPitch"/>: shooters packed closer than the targets, their lines of fire slightly angled.</summary>
    Packed,
    /// <summary>The facade is too narrow for every lane: only the lanes opposite it (within half a pitch) get a firing point, the others keep their target.</summary>
    Fewer,
}

/// <summary>
/// What a row of <see cref="ShootingRanges"/> looks like as a range (#2407, no Godot, stage 2): lanes along the target line, each
/// with its face and, when the row has a firing line, its firing point. A pure function of the row (and of its facility's other rows,
/// for the way an unresolved line faces), so the server, every client and every bot get the same numbers. The frame
/// is the range's own (<see cref="RangePoint"/>): origin at the middle of the target line, Z toward the shooters; <see cref="ToEcef"/> puts it on the
/// Earth. Numbers and sources: <c>docs/notes/terrain/shooting-ranges.md</c>.
/// </summary>
public sealed class RangeLayout
{
    /// <summary>
    /// The least a lane's firing point lies in front of the row's firing line, m, and what a row with no measured setback gets. The line is at the
    /// nominal distance; the house's front edge lies 1.5 m nearer the targets in the median, but up to 12 m nearer at 300 m, and the game's
    /// buildings are closed solids, so the whole pad must lie in front of it. <c>tools/RangeSight</c> measures the real front lane by lane and the
    /// table carries the setback (<see cref="ShootingRangeRecord.Setback"/>); a 300 m lane is then 288-297 m long.
    /// </summary>
    public const double SetbackM = 2.7;

    /// <summary>
    /// The least a shooter's place is wide when the facade is narrower than the targets, m: the model's mat is 0.8 m and a prone shooter needs a little more; the
    /// data's own lower tail agrees (a facade over 300 m lanes gives them a median 2.6 m each, the 10th percentile 1.18 m: <c>docs/notes/terrain/shooting-ranges.md</c>).
    /// </summary>
    public const double MinFiringPitch = 1.2;

    /// <summary>A firing pad's rear edge lies this far behind (toward the facade of) the shooter's point, m; the pad is <see cref="PadDepth"/> deep.</summary>
    public const double PadBehind = 1.2;

    /// <summary>How deep a firing pad is, m.</summary>
    public const double PadDepth = 3.0;

    /// <summary>The widest a lane of the 300 m class is, m: measured, stage 1's multiples of about 3.4 m on 300 m lines (no published norm found).</summary>
    public const double Pitch300 = 3.4;

    /// <summary>Lane pitch of 50 m stands, m: SSV RSAnl 1.10.4040 (2022), 4.1: 1.6 m between shooters' axes at least for small-bore pistol (the lines show no pitch).</summary>
    public const double Pitch50 = 1.6;

    /// <summary>Lane pitch of 25 m and other short stands, m: measured, 25 m lines are 4.0-4.5 m (3 lanes) or 9.0 m (6 lanes) long (no published norm found).</summary>
    public const double Pitch25 = 1.5;

    public ShootingRangeRecord Row { get; }
    public TargetType Type { get; }
    public TargetFace Face => TargetFace.Of(Type);
    public double PitchM { get; }

    /// <summary>The target line's length, m.</summary>
    public double LengthM { get; }

    public IReadOnlyList<RangeLane> Lanes { get; }

    /// <summary>How the firing points sit against the lanes.</summary>
    public FiringRule Rule { get; }

    /// <summary>The spacing of the firing points, m: the lane pitch, or the facade's width over the lanes when they are <see cref="FiringRule.Packed"/>.</summary>
    public double FiringPitchM { get; }

    /// <summary>The width of one lane's pad, m.</summary>
    public double PadWidthM => Math.Min(PitchM, FiringPitchM);

    /// <summary>Whether any lane has a firing point.</summary>
    public bool HasFiring { get; }

    /// <summary>Whether this row builds a pad of its own (a firing point not shared with a longer range's pad).</summary>
    public bool HasPads { get; private set; }

    /// <summary>How far the firing platform stands over the ground and the target frames over theirs, m (the table's lifts from the sight-line pass): a lane's eye is its <see cref="RangeLane.Firing"/> ground plus this.</summary>
    public double FiringLiftM { get; }
    public double TargetLiftM { get; }

    /// <summary>
    /// The most the stop butt may stand over the ground at the frames, m: entry 0 the slope past the left end, 1..n the lanes' sections, n + 1 the slope past the right end; null = no limit, 0 = nothing
    /// there. Set where the bank would stand in another range's line of fire (the table's <c>bank</c> list). Empty when nothing is limited.
    /// </summary>
    public IReadOnlyList<double?> BankLimits { get; }

    /// <summary>The target line's ends in the range frame (Z 0).</summary>
    public RangePoint TargetA { get; }
    public RangePoint TargetB { get; }

    /// <summary>The row's firing line (nominal distance, Z about the distance) in the range frame; null when unresolved.</summary>
    public (RangePoint A, RangePoint B)? FiringLine { get; }

    /// <summary>
    /// True when nothing says which way the targets face (an unresolved row with no parallel resolved sibling): the faces are drawn on both sides, Z is then toward
    /// the left of A to B. False when the row's own firing line says it, or <see cref="Inferred"/>.
    /// </summary>
    public bool BothSides { get; }

    /// <summary>True when the facing comes from a resolved sibling line of the facility, not from the row's own firing line.</summary>
    public bool Inferred { get; }

    private readonly EnuFrame _frame;
    private readonly (double East, double North) _z, _x;   // the range's Z and X axes as unit vectors east, north

    /// <summary>The face a distance gets: 100 m and beyond (and an unknown distance) the 300 m rifle target, nearer the pistol target (Swiss 25 and 50 m stands are pistol and small-bore; the 50 m rifle face's 154 mm would be a speck, <see cref="TargetType.Rifle50"/> is the data for a later stage).</summary>
    public static TargetType TypeFor(int distanceM) => distanceM == 0 || distanceM >= 100 ? TargetType.Rifle300 : TargetType.Pistol;

    /// <summary>The lane pitch of a distance, m.</summary>
    public static double PitchFor(int distanceM) => distanceM == 0 || distanceM >= 100 ? Pitch300 : distanceM >= 50 ? Pitch50 : Pitch25;

    /// <summary>
    /// Height of a face's centre over the ground at the target's foot, m: SSV RSAnl 1.10.4040 (2022) 4.3: 0.75 m at 50 m, 1.40 m at 25 m (both over the shooters'
    /// stand there, taken over the target's foot here); 1.2 m at 300 m (no published figure found: the 1.3 m card's lower edge 0.55 m over the foot).
    /// </summary>
    public static double FaceHeightFor(int distanceM) => distanceM == 0 || distanceM >= 100 ? 1.2 : distanceM >= 50 ? 0.75 : 1.4;

    /// <summary>The layout of a row among the rows standing round it (<see cref="ShootingRanges.Around"/>), whatever facility they are filed under.</summary>
    public static RangeLayout Of(ShootingRangeRecord row) => new(row, ShootingRanges.Around(row));

    /// <summary>As <see cref="Of(ShootingRangeRecord)"/> with the rows round it given (the row itself may be among them). Those of its facility decide the facing of an unresolved row.</summary>
    public static RangeLayout Of(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings) => new(row, siblings);

    private RangeLayout(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings, bool trim = true)
    {
        Row = row;
        FiringLiftM = row.FiringLift;
        TargetLiftM = row.TargetLift;
        BankLimits = row.BankLimits;
        Type = TypeFor(row.DistanceM);
        PitchM = PitchFor(row.DistanceM);

        // the frame at the middle of the target line, east-up-south
        var ga = row.TargetA.Geo; var gb = row.TargetB.Geo;
        _frame = new EnuFrame(new Geodetic((ga.Lat + gb.Lat) / 2, (ga.Lon + gb.Lon) / 2, (ga.H + gb.H) / 2));
        var (ae, an, ah) = Enu(row.TargetA);
        var (be, bn, bh) = Enu(row.TargetB);
        double dx = be - ae, dy = bn - an, len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) { dx = 0; dy = 1; len = 1e-6; }
        LengthM = len;
        (double East, double North) left = (-dy / len, dx / len);   // the left of A to B seen from above

        // which way the shooters are: the row's own firing line, else a parallel resolved sibling's, else nowhere
        double sign = 0;
        if (row.FiringA is { } fa && row.FiringB is { } fb)
        {
            var (e1, n1, _) = Enu(fa); var (e2, n2, _) = Enu(fb);
            sign = Math.Sign(((e1 + e2) / 2 - (ae + be) / 2) * left.East + ((n1 + n2) / 2 - (an + bn) / 2) * left.North);
        }
        else if (SiblingSide(row, siblings, (ae + be) / 2, (an + bn) / 2, left) is { } s)
        {
            sign = s;
            Inferred = true;
        }
        if (sign == 0) { sign = 1; BothSides = true; }
        _z = (sign * left.East, sign * left.North);
        _x = (-_z.North, _z.East);

        TargetA = Local(ae, an, ah);
        TargetB = Local(be, bn, bh);

        (RangePoint, RangePoint)? fl = null;
        if (row.FiringA is { } f1 && row.FiringB is { } f2)
        {
            var (e1, n1, h1) = Enu(f1); var (e2, n2, h2) = Enu(f2);
            fl = (Local(e1, n1, h1), Local(e2, n2, h2));
        }
        FiringLine = fl;

        int count = Math.Max(1, (int)Math.Round(len / PitchM));
        var lanes = new RangeLane[count];
        double faceHeight = FaceHeightFor(row.DistanceM);
        var blocked = row.BlockedLanes;
        var omitted = row.OmittedLanes;
        var setbacks = row.Setbacks;
        double? Setback(int lane) => setbacks.Count == 0 ? SetbackM : setbacks.Count == 1 ? setbacks[0] : setbacks[Math.Min(lane, setbacks.Count - 1)];
        var fx = new double?[count];
        FiringPitchM = PitchM;
        if (fl is { } l)
        {
            // where the shooters stand along the facade (the firing line is the whole front of the house, clipped to the target line)
            double fx0 = Math.Min(l.Item1.X, l.Item2.X), fx1 = Math.Max(l.Item1.X, l.Item2.X), mid = (fx0 + fx1) / 2;
            double LaneX(int i) => (i + 0.5 - count / 2.0) * PitchM;
            if (LaneX(0) >= fx0 - PitchM / 2 - 1e-6 && LaneX(count - 1) <= fx1 + PitchM / 2 + 1e-6)
            {
                Rule = FiringRule.Own;
                for (int i = 0; i < count; i++) fx[i] = LaneX(i);
            }
            else if ((fx1 - fx0) / count >= MinFiringPitch)
            {
                Rule = FiringRule.Packed;
                FiringPitchM = (fx1 - fx0) / count;
                for (int i = 0; i < count; i++) fx[i] = mid + (i + 0.5 - count / 2.0) * FiringPitchM;
            }
            else
            {
                Rule = FiringRule.Fewer;
                int nearest = 0;
                for (int i = 0; i < count; i++)
                {
                    if (LaneX(i) >= fx0 - PitchM / 2 - 1e-6 && LaneX(i) <= fx1 + PitchM / 2 + 1e-6) fx[i] = LaneX(i);
                    if (Math.Abs(LaneX(i) - mid) < Math.Abs(LaneX(nearest) - mid)) nearest = i;
                }
                if (fx.All(x => x == null)) fx[nearest] = LaneX(nearest);
            }
        }
        for (int i = 0; i < count; i++)
        {
            double x = (i + 0.5 - count / 2.0) * PitchM;
            var target = new RangePoint(x, Lerp(TargetA, TargetB, x), 0);
            RangePoint? firing = null;
            bool there = !omitted.Contains(i + 1);
            if (there && fl is { } l2 && fx[i] is { } xf && Setback(i) is { } back)
                firing = new RangePoint(xf, Lerp(l2.Item1, l2.Item2, xf), Lerp(l2.Item1, l2.Item2, xf, z: true) - back);
            lanes[i] = new RangeLane(i + 1, target, faceHeight, firing, there && !blocked.Contains(i + 1), false, row.FiringLift, there);
        }
        // no part of a range stands in the line of fire or on the pad of another range round it that outranks it (the longer distance, then the lower id)
        _siblings = siblings;
        Lanes = lanes;
        if (trim && fl != null)
        {
            var theirs = OthersShapes(s => s.DistanceM > row.DistanceM || (s.DistanceM == row.DistanceM && string.CompareOrdinal(s.Id, row.Id) < 0));
            for (int i = 0; i < count; i++)
            {
                if (lanes[i].Firing is not { } f) continue;
                var (pad, strip) = Occupied(lanes[i], f);
                var centre = (f.X, f.Z - PadDepth / 2 + PadBehind);
                if (theirs.FirstOrDefault(o => Inside(o.Pad, centre)) is { Pad: not null } on) lanes[i] = lanes[i] with { Shared = true, PadLift = on.Lift };   // one facade, one pad: the longer range's
                else if (theirs.Any(o => Overlap(pad, o.Pad) || (o.Open && Overlap(pad, o.Strip)) || (lanes[i].Shootable && Overlap(strip, o.Pad)))) lanes[i] = lanes[i] with { Firing = null };
            }
        }
        HasFiring = lanes.Any(x => x.Firing != null);
        HasPads = lanes.Any(x => x.Firing != null && !x.Shared);
    }

    private readonly IReadOnlyList<ShootingRangeRecord> _siblings;

    /// <summary>The pads and lines of fire (open ones: a closed lane's line is nobody's) of the other rows round it that have a firing line and pass <paramref name="which"/>, in this frame (X, Z).</summary>
    private List<((double X, double Z)[] Pad, (double X, double Z)[] Strip, double Lift, bool Open)> OthersShapes(Func<ShootingRangeRecord, bool> which)
    {
        var shapes = new List<((double X, double Z)[], (double X, double Z)[], double, bool)>();
        foreach (var s in _siblings)
        {
            if (s.Id == Row.Id || s.FiringA == null || !which(s)) continue;
            var theirs = new RangeLayout(s, [], trim: false);
            (double X, double Z)[] Mine((double X, double Z)[] poly) =>
                poly.Select(q => { var r = FromEcef(theirs.ToEcef(new RangePoint(q.X, 0, q.Z))); return (r.X, r.Z); }).ToArray();
            foreach (var lane in theirs.Lanes.Where(x => x.Firing != null))
            {
                var (pad, strip) = theirs.Occupied(lane, lane.Firing!.Value);
                shapes.Add((Mine(pad), Mine(strip), s.FiringLift, lane.Shootable));
            }
        }
        return shapes;
    }

    /// <summary>Whether a spot (a flagpole's foot) stands clear of every other range's pads and lines of fire.</summary>
    public bool FreeOfOthers(double x, double z, double halfM = 0.3)
    {
        var me = new[] { (x - halfM, z - halfM), (x + halfM, z - halfM), (x + halfM, z + halfM), (x - halfM, z + halfM) };
        return !OthersShapes(_ => true).Any(o => Overlap(me, o.Pad) || (o.Open && Overlap(me, o.Strip)));
    }

    /// <summary>The ground a lane's firing pad and its line of fire to the target cover, in the range frame (X, Z).</summary>
    private (( double X, double Z)[] Pad, (double X, double Z)[] Strip) Occupied(RangeLane lane, RangePoint f)
    {
        double pw = PadWidthM, p = PitchM;
        return ([(f.X - pw / 2, f.Z - PadDepth + PadBehind), (f.X + pw / 2, f.Z - PadDepth + PadBehind), (f.X + pw / 2, f.Z + PadBehind), (f.X - pw / 2, f.Z + PadBehind)],
            [(lane.Target.X - p / 2, 0), (lane.Target.X + p / 2, 0), (f.X + pw / 2, f.Z), (f.X - pw / 2, f.Z)]);
    }

    /// <summary>Whether a point lies inside a convex polygon.</summary>
    private static bool Inside((double X, double Z)[] poly, (double X, double Z) p)
    {
        int sign = 0;
        for (int i = 0; i < poly.Length; i++)
        {
            var (a, b) = (poly[i], poly[(i + 1) % poly.Length]);
            double cross = (b.X - a.X) * (p.Z - a.Z) - (b.Z - a.Z) * (p.X - a.X);
            if (Math.Abs(cross) < 1e-12) continue;
            if (sign == 0) sign = Math.Sign(cross); else if (Math.Sign(cross) != sign) return false;
        }
        return true;
    }

    /// <summary>Whether two convex shapes overlap by more than a hand's breadth (separating axes): touching edges are not a conflict.</summary>
    private static bool Overlap((double X, double Z)[] a, (double X, double Z)[] b)
    {
        const double Margin = 0.05;
        foreach (var poly in new[] { a, b })
            for (int i = 0; i < poly.Length; i++)
            {
                var (p, q) = (poly[i], poly[(i + 1) % poly.Length]);
                double nx = q.Z - p.Z, nz = p.X - q.X, nl = Math.Sqrt(nx * nx + nz * nz);
                if (nl < 1e-9) continue;
                nx /= nl; nz /= nl;
                double a0 = a.Min(v => v.X * nx + v.Z * nz), a1 = a.Max(v => v.X * nx + v.Z * nz), b0 = b.Min(v => v.X * nx + v.Z * nz), b1 = b.Max(v => v.X * nx + v.Z * nz);
                if (Math.Min(a1, b1) - Math.Max(a0, b0) < Margin) return false;
            }
        return true;
    }

    /// <summary>The sibling row nearest this one, resolved and parallel (within 15 degrees), says which side of this line its shooters stand on: +1 left of A to B, -1 right; null when none does.</summary>
    private double? SiblingSide(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings, double me, double mn, (double East, double North) left)
    {
        double best = double.MaxValue, side = 0;
        foreach (var s in siblings)
        {
            if (s.Id == row.Id || s.Facility != row.Facility || s.FiringA is not { } fa || s.FiringB is not { } fb) continue;
            var (e1, n1, _) = Enu(s.TargetA); var (e2, n2, _) = Enu(s.TargetB);
            var (f1e, f1n, _) = Enu(fa); var (f2e, f2n, _) = Enu(fb);
            double dx = e2 - e1, dy = n2 - n1, len = Math.Sqrt(dx * dx + dy * dy);
            if (len < 1e-6) continue;
            // parallel: the sibling's direction against this line's (left is this line's direction turned 90 degrees)
            double along = Math.Abs(dx * left.North * -1 + dy * left.East) / len;        // |d . direction| with direction = (left.North, -left.East)
            if (along < Math.Cos(15 * Math.PI / 180)) continue;
            double ce = (e1 + e2) / 2, cn = (n1 + n2) / 2;
            double dist = Math.Sqrt((ce - me) * (ce - me) + (cn - mn) * (cn - mn));
            if (dist >= best) continue;
            // its shooters' side of its own line, turned to this line's left
            double toE = (f1e + f2e) / 2 - ce, toN = (f1n + f2n) / 2 - cn;
            double v = toE * left.East + toN * left.North;
            if (Math.Abs(v) < 1) continue;
            best = dist;
            side = Math.Sign(v);
        }
        return side == 0 ? null : side;
    }

    private (double E, double N, double H) Enu(ShootingPoint p)
    {
        var (x, y, z) = _frame.ToLocal(p.Geo.ToEcef());
        return (x, -z, y);
    }

    private RangePoint Local(double e, double n, double h) => new(e * _x.East + n * _x.North, h, e * _z.East + n * _z.North);

    /// <summary>The Y (or the Z with <paramref name="z"/>) of the segment a-b at X, held to its ends.</summary>
    private static double Lerp(RangePoint a, RangePoint b, double x, bool z = false)
    {
        double t = Math.Abs(b.X - a.X) < 1e-6 ? 0.5 : Math.Clamp((x - a.X) / (b.X - a.X), 0, 1);
        return z ? a.Z + (b.Z - a.Z) * t : a.Y + (b.Y - a.Y) * t;
    }

    /// <summary>
    /// The ground the table gives at a point of the range (X along, Z toward the shooters), Y in the range frame: the target line's heights along it, falling or rising
    /// straight to the firing line's at its Z; level behind the targets and beyond the firing line. What the builders stand on where the world has no ground (a model viewer, a tile not loaded yet).
    /// </summary>
    public double TableGround(double x, double z)
    {
        double y0 = Lerp(TargetA, TargetB, x);
        if (FiringLine is not { } f || z <= 0) return y0;
        double zf = Lerp(f.A, f.B, x, z: true);
        double t = zf < 1e-6 ? 0 : Math.Clamp(z / zf, 0, 1);
        return y0 + (Lerp(f.A, f.B, x) - y0) * t;
    }

    /// <summary>A point of the range's frame on the Earth.</summary>
    public EcefPos ToEcef(RangePoint p) =>
        _frame.ToEcef(p.X * _x.East + p.Z * _z.East, p.Y, -(p.X * _x.North + p.Z * _z.North));

    /// <summary>An Earth position in the range's frame.</summary>
    public RangePoint FromEcef(EcefPos p)
    {
        var (e, h, south) = _frame.ToLocal(p);
        return Local(e, -south, h);
    }

    /// <summary>The middle of the target line, on the Earth.</summary>
    public EcefPos TargetMiddle => ToEcef(new RangePoint(0, 0, 0));
}
