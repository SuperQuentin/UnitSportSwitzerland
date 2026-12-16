using UnitSport.Terrain.Format;

namespace UnitSport.ShootingRange;

/// <summary>A point of a range in its own frame, metres: X to the shooter's right looking at the targets, Y up, Z toward the shooters (the faces' normal).</summary>
public readonly record struct RangePoint(double X, double Y, double Z);

/// <summary>One lane (#2407): its number (1 on the shooter's left), the ground at the foot of its target and the face's height over it, and where its shooter lies.</summary>
/// <param name="Target">The ground at the target's foot, on the target line; the face's centre is <paramref name="FaceHeight"/> above it.</param>
/// <param name="Firing">Where the shooter lies (the mat's middle), on the ground, outside the facade by <see cref="RangeLayout.SetbackM"/>; null on an unresolved row.</param>
public readonly record struct RangeLane(int Number, RangePoint Target, double FaceHeight, RangePoint? Firing);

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
    /// How far a lane's firing point lies in front of the row's firing line, m. The line is at the nominal distance; the real facade's
    /// front edge lies 1.5 m nearer the targets (stage 1's offset histogram: 1-2 m, 812 of 1,147 rows), and the game's buildings are closed
    /// solids, so a prone shooter (a 2.0 m mat, 1.0 m either side of its middle) plus 0.2 m must lie in front of it: 1.5 + 1.0 + 0.2.
    /// A shooter is thus 2.7 m nearer than the nominal distance.
    /// </summary>
    public const double SetbackM = 2.7;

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

    /// <summary>The layout of a row, its facility's other rows deciding the facing of an unresolved one.</summary>
    public static RangeLayout Of(ShootingRangeRecord row) => new(row, ShootingRanges.Facility(row.Facility));

    /// <summary>As <see cref="Of(ShootingRangeRecord)"/> with the sibling rows given (the row itself may be among them).</summary>
    public static RangeLayout Of(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings) => new(row, siblings);

    private RangeLayout(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings)
    {
        Row = row;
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
        for (int i = 0; i < count; i++)
        {
            double x = (i + 0.5 - count / 2.0) * PitchM;
            var target = new RangePoint(x, Lerp(TargetA, TargetB, x), 0);
            RangePoint? firing = null;
            if (fl is { } l)
                firing = new RangePoint(x, Lerp(l.Item1, l.Item2, x), Lerp(l.Item1, l.Item2, x, z: true) - SetbackM);
            lanes[i] = new RangeLane(i + 1, target, faceHeight, firing);
        }
        Lanes = lanes;
    }

    /// <summary>The sibling row nearest this one, resolved and parallel (within 15 degrees), says which side of this line its shooters stand on: +1 left of A to B, -1 right; null when none does.</summary>
    private double? SiblingSide(ShootingRangeRecord row, IReadOnlyList<ShootingRangeRecord> siblings, double me, double mn, (double East, double North) left)
    {
        double best = double.MaxValue, side = 0;
        foreach (var s in siblings)
        {
            if (s.Id == row.Id || s.FiringA is not { } fa || s.FiringB is not { } fb) continue;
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
