namespace UnitSport.ShootingRange;

/// <summary>The printed face a lane's target carries (#2407). Which one a distance gets: <see cref="RangeLayout.TypeFor"/>.</summary>
public enum TargetType : byte
{
    /// <summary>ISSF 300 m rifle target (rule 6.3.4.1): ten rings of 100 mm diameter steps, a black of 600 mm.</summary>
    Rifle300,
    /// <summary>ISSF 50 m rifle target (rule 6.3.4.2): 10 ring 10.4 mm, 16 mm diameter steps, a black of 112.4 mm.</summary>
    Rifle50,
    /// <summary>ISSF 25 m precision and 50 m pistol target (rule 6.3.4.5): 10 ring 50 mm, 50 mm diameter steps, a black of 200 mm.</summary>
    Pistol,
    /// <summary>The ordinance's target A with the five-point zones (SR 512.311 annex 2, 1): five rings of 200 mm diameter steps, a black of 600 mm, a white ground (#2499).</summary>
    A5,
    /// <summary>The ordinance's field target B with the four-point zones (SR 512.311 annex 2, 2): a dark green bust 450 x 500 mm among camouflage patches on light grey (#2499).</summary>
    B4,
    /// <summary>The ordinance's 25 m rapid-fire pistol target (SR 512.311 annex 2, 5): a black of 450 x 760 mm with the upright zones 10 to 6 (#2499).</summary>
    RapidPistol,
}

/// <summary>
/// One target face as plain data and its scoring (#2407, no Godot). Sizes are the ISSF General Technical Rules, edition 2017
/// (first print 01/2017, 6.3.4.1, 6.3.4.2 and 6.3.4.5, read from the rule book's own tables; the 2022 edition keeps the
/// 300 m and 50 m pistol rings), nominal values without the tolerances (10 ring +-0.5 mm at 300 m, +-0.1 mm at 50 m rifle).
/// Rings are listed from the 10 outwards: <see cref="RingRadii"/>[0] is the outer edge of the 10 ring.
/// <para>
/// The cards of the Swiss programmes (#2499) are here too: <see cref="TargetType.A5"/> has rings, <see cref="TargetType.B4"/> and <see cref="TargetType.RapidPistol"/> have zones that
/// are not round, scored by <see cref="Score(double, double, double)"/> alone. A hole touching a line has the higher value on all of them. No lane is built with one: a held
/// lane wears it over its own card while a programme runs.
/// </para>
/// </summary>
public sealed class TargetFace
{
    /// <summary>Bullet diameters for <see cref="Score(double, double)"/>, m: the ISSF scoring gauges' measuring edges (GTR 2017, "Scoring gauges"): 8.00 mm for the 300 m rifle, 5.6 mm small bore, 9.65 mm 25 m centre fire pistol.</summary>
    public const double Calibre300 = 0.008, CalibreSmallBore = 0.0056, CalibreCentreFire = 0.00965;

    public TargetType Type { get; }

    /// <summary>The outer radius of ring 10, then 9 ... 1, metres.</summary>
    public IReadOnlyList<double> RingRadii { get; }

    /// <summary>The black aiming mark's radius, m (the card is white outside it; the rings 1 to 4 or 6 show as lines).</summary>
    public double BlackRadius { get; }

    /// <summary>Half the printed card's side, m: the smallest visible card the rules give (1300, 250 and 550 mm).</summary>
    public double CardHalf { get; }

    /// <summary>The most a shot scores here: 10, 5 on the A5, 4 on the B4.</summary>
    public int Best { get; }

    /// <summary>Half the printed card's width and height, m: <see cref="CardHalf"/> both ways but for the tall rapid-fire target.</summary>
    public double HalfWidth { get; }
    public double HalfHeight { get; }

    /// <summary>What the foresight is held round, m from the middle: the black's radius, or a circle round the bust or the tall black.</summary>
    public double AimRadius { get; }

    private TargetFace(TargetType type, double ring10Diameter, double step, double black, double card, int rings = 10)
        : this(type, Enumerable.Range(0, rings).Select(i => (ring10Diameter + i * step) / 2).ToArray(), rings, black / 2, card / 2, card / 2, black / 2) { }

    private TargetFace(TargetType type, double[] radii, int best, double blackRadius, double halfWidth, double halfHeight, double aimRadius)
    {
        (Type, RingRadii, Best, BlackRadius, CardHalf) = (type, radii, best, blackRadius, halfWidth);
        (HalfWidth, HalfHeight, AimRadius) = (halfWidth, halfHeight, aimRadius);
    }

    private static readonly TargetFace[] Faces =
    {
        new(TargetType.Rifle300, 0.100, 0.100, 0.600, 1.300),   // 10: 100 mm ... 1: 1000 mm; black from 5 to 10 = 600 mm
        new(TargetType.Rifle50, 0.0104, 0.016, 0.1124, 0.250),  // 10: 10.4 mm ... 1: 154.4 mm; black 112.4 mm
        new(TargetType.Pistol, 0.050, 0.050, 0.200, 0.550),     // 10: 50 mm ... 1: 500 mm; black from 7 to 10 = 200 mm
        // the ordinance prints A and B on grounds of at least 1500 x 1650 mm; ours are the lane's own 1300 mm card, the 1000 mm hit field whole on it
        new(TargetType.A5, 0.200, 0.200, 0.600, 1.300, rings: 5),
        new(TargetType.B4, [0.1, 0.4, 0.5], 4, 0, 0.65, 0.65, 0.30),
        new(TargetType.RapidPistol, [], 10, 0, RapidWidth / 2 + RapidRim, RapidHeight / 2 + RapidRim, RapidHeight / 2),
    };

    // ---- the field target B -----------------------------------------------------------------------------------------------

    /// <summary>
    /// The bust's outline, m right and up of the middle, counter-clockwise: 450 mm wide and 500 mm high as the ordinance says. The ordinance gives no other size, so the neck's
    /// place, the slope of the shoulders and how the figure stands over the 4 (300 mm above the middle, 200 mm below) are ours, read off a club's picture of the target.
    /// </summary>
    public static readonly IReadOnlyList<(double X, double Y)> Bust =
        [(-0.225, -0.200), (0.225, -0.200), (0.225, 0.180), (0.100, 0.200), (0.100, 0.300), (-0.100, 0.300), (-0.100, 0.200), (-0.225, 0.180)];

    /// <summary>The olive patches of the camouflage round the bust (the rest of its 1000 x 1000 mm is grey), each convex, m: the ordinance gives the size and the colours, the shapes are ours.</summary>
    public static readonly IReadOnlyList<(double X, double Y)[]> Camouflage =
    [
        [(-0.50, 0.22), (-0.30, 0.16), (-0.17, 0.30), (-0.22, 0.50), (-0.50, 0.50)],
        [(0.10, 0.36), (0.32, 0.30), (0.50, 0.40), (0.50, 0.50), (0.06, 0.50)],
        [(0.24, -0.02), (0.36, -0.16), (0.50, -0.12), (0.50, 0.18), (0.28, 0.12)],
        [(-0.50, -0.34), (-0.31, -0.30), (-0.20, -0.10), (-0.34, 0.04), (-0.50, -0.05)],
        [(-0.26, -0.50), (0.20, -0.50), (0.12, -0.26), (-0.16, -0.23)],
        [(0.36, -0.50), (0.50, -0.50), (0.50, -0.24), (0.30, -0.28)],
    ];

    /// <summary>Half the width of the camouflage's square, m.</summary>
    public const double CamouflageHalf = 0.5;

    /// <summary>How far a point is from the bust, m; 0 on it.</summary>
    private static double OffBust(double x, double y)
    {
        bool inside = false;
        double best = double.MaxValue;
        for (int i = 0, j = Bust.Count - 1; i < Bust.Count; j = i++)
        {
            var (ax, ay) = Bust[j];
            var (bx, by) = Bust[i];
            if (ay > y != by > y && x < (bx - ax) * (y - ay) / (by - ay) + ax) inside = !inside;
            double dx = bx - ax, dy = by - ay, t = Math.Clamp(((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy), 0, 1);
            double ox = x - ax - t * dx, oy = y - ay - t * dy;
            best = Math.Min(best, ox * ox + oy * oy);
        }
        return inside ? 0 : Math.Sqrt(best);
    }

    // ---- the 25 m rapid-fire target -----------------------------------------------------------------------------------------

    /// <summary>The rapid-fire target's black and the white rim round it, m.</summary>
    public const double RapidWidth = 0.450, RapidHeight = 0.760, RapidRim = 0.010;

    /// <summary>
    /// The zone of <paramref name="value"/> (10 to 6) on the rapid-fire target: half the length of its two upright lines and the radius of the half circles joining them, m. The 10 is
    /// 100 mm wide and 150 mm high; each lower one is 100 mm wider, 150 mm higher and of the same shape, cut off at the black's edge.
    /// </summary>
    public static (double HalfLine, double Radius) RapidZone(int value) => (0.025 * (11 - value), 0.050 * (11 - value));

    /// <summary>The outline of a zone as drawn, counter-clockwise, cut off at the black's edge, m.</summary>
    public static (double X, double Y)[] RapidOutline(int value, int perHalf = 16)
    {
        var (line, radius) = RapidZone(value);
        var points = new (double X, double Y)[2 * (perHalf + 1)];
        for (int i = 0; i < points.Length; i++)
        {
            bool top = i <= perHalf;
            double a = Math.PI * (top ? i : i - 1) / perHalf;
            points[i] = (Math.Clamp(radius * Math.Cos(a), -RapidWidth / 2, RapidWidth / 2), Math.Clamp(radius * Math.Sin(a) + (top ? line : -line), -RapidHeight / 2, RapidHeight / 2));
        }
        return points;
    }

    private static int ScoreRapid(double x, double y, double hole)
    {
        (x, y) = (Math.Abs(x), Math.Abs(y));
        if (x - hole > RapidWidth / 2 || y - hole > RapidHeight / 2) return 0;
        for (int value = 10; value >= 6; value--)
        {
            var (line, radius) = RapidZone(value);
            double over = Math.Max(0, y - line);
            if (Math.Sqrt(x * x + over * over) - hole <= radius + Touch) return value;
        }
        return 0;
    }

    /// <summary>A line touched to a thousandth of a millimetre is touched: the numbers are read as written, not as their rounding in binary.</summary>
    private const double Touch = 1e-6;

    public static TargetFace Of(TargetType type) => Faces[(int)type];

    /// <summary>The ring value (<see cref="Best"/> to 1) of a hole's centre at <paramref name="radius"/> from the face's centre, 0 for a miss.</summary>
    /// <param name="radius">Distance of the hole's centre from the middle of the 10 ring, m.</param>
    /// <param name="calibre">The hole's diameter, m (0: a point). ISSF rule: a shot touching a ring line scores the higher ring, so the
    /// hole's inner edge (radius minus half the calibre) is what counts.</param>
    public int Score(double radius, double calibre = 0)
    {
        double edge = Math.Max(0, radius) - calibre / 2;
        for (int i = 0; i < RingRadii.Count; i++)
            if (edge <= RingRadii[i]) return Best - i;
        return 0;
    }

    /// <summary>Whether a place is on the dark of the card (the black, the bust and its camouflage): a mark there is drawn bright, elsewhere dark.</summary>
    public bool OnDark(double right, double up) => Type switch
    {
        TargetType.B4 => Math.Abs(right) <= CamouflageHalf && Math.Abs(up) <= CamouflageHalf,
        TargetType.RapidPistol => Math.Abs(right) <= RapidWidth / 2 && Math.Abs(up) <= RapidHeight / 2,
        _ => right * right + up * up <= BlackRadius * BlackRadius,
    };

    /// <summary>The value of a hole at an offset (right, up) from the middle, m: its ring, or its zone on the cards that have no round ones.</summary>
    public int Score(double right, double up, double calibre)
    {
        double radius = Math.Sqrt(right * right + up * up), hole = calibre / 2;
        return Type switch
        {
            TargetType.B4 => radius - hole <= 0.1 + Touch ? 4 : OffBust(right, up) <= hole + Touch ? 3 : radius - hole <= 0.4 + Touch ? 2 : radius - hole <= 0.5 + Touch ? 1 : 0,
            TargetType.RapidPistol => ScoreRapid(right, up, hole),
            _ => Score(radius, calibre),
        };
    }
}
