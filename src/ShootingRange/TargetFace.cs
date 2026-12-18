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
}

/// <summary>
/// One target face as plain data and its scoring (#2407, no Godot). Sizes are the ISSF General Technical Rules, edition 2017
/// (first print 01/2017, 6.3.4.1, 6.3.4.2 and 6.3.4.5, read from the rule book's own tables; the 2022 edition keeps the
/// 300 m and 50 m pistol rings), nominal values without the tolerances (10 ring +-0.5 mm at 300 m, +-0.1 mm at 50 m rifle).
/// Rings are listed from the 10 outwards: <see cref="RingRadii"/>[0] is the outer edge of the 10 ring.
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

    private TargetFace(TargetType type, double ring10Diameter, double step, double black, double card)
    {
        Type = type;
        var radii = new double[10];
        for (int i = 0; i < 10; i++) radii[i] = (ring10Diameter + i * step) / 2;
        RingRadii = radii;
        BlackRadius = black / 2;
        CardHalf = card / 2;
    }

    private static readonly TargetFace[] Faces =
    {
        new(TargetType.Rifle300, 0.100, 0.100, 0.600, 1.300),   // 10: 100 mm ... 1: 1000 mm; black from 5 to 10 = 600 mm
        new(TargetType.Rifle50, 0.0104, 0.016, 0.1124, 0.250),  // 10: 10.4 mm ... 1: 154.4 mm; black 112.4 mm
        new(TargetType.Pistol, 0.050, 0.050, 0.200, 0.550),     // 10: 50 mm ... 1: 500 mm; black from 7 to 10 = 200 mm
    };

    public static TargetFace Of(TargetType type) => Faces[(int)type];

    /// <summary>The ring value (10 to 1) of a hole's centre at <paramref name="radius"/> from the face's centre, 0 for a miss.</summary>
    /// <param name="radius">Distance of the hole's centre from the middle of the 10 ring, m.</param>
    /// <param name="calibre">The hole's diameter, m (0: a point). ISSF rule: a shot touching a ring line scores the higher ring, so the
    /// hole's inner edge (radius minus half the calibre) is what counts.</param>
    public int Score(double radius, double calibre = 0)
    {
        double edge = Math.Max(0, radius) - calibre / 2;
        for (int i = 0; i < RingRadii.Count; i++)
            if (edge <= RingRadii[i]) return 10 - i;
        return 0;
    }

    /// <summary>The ring value of a hole at an offset (right, up) from the middle, m.</summary>
    public int Score(double right, double up, double calibre) => Score(Math.Sqrt(right * right + up * up), calibre);
}
