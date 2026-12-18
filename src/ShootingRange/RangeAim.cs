namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/terrain/shooting-ranges.md).

/// <summary>
/// The hold of a shooter at a held lane (#2407): how the sight wanders, how holding the breath steadies it, and the little a shot still strays. Everything is in
/// <b>rings</b> (one ring's width at the target), so a lane of any distance is as hard as another. Only <c>RangeSession</c> uses it, and only while the server has
/// granted the lane: everywhere else a gun keeps its <c>WeaponDef</c> spread.
/// </summary>
public sealed class RangeAim
{
    /// <summary>The sight's wander with no care taken and with the breath held, rings (the radius it mostly stays within).</summary>
    public const double Loose = 6.0, Steady = 2.5;

    /// <summary>How long a breath is held before the hold gets worse again, and how long it takes to get it back, s.</summary>
    public const double BreathSeconds = 6, RecoverSeconds = 4;

    /// <summary>What a shot strays from where the sight stood, rings (one standard deviation each way).</summary>
    public const double Stray = 1.0;

    /// <summary>How far a shot throws the sight up, rings, and how fast it comes back, 1/s.</summary>
    public const double Kick = 6, KickDecay = 4;

    private readonly double _p1, _p2, _p3, _p4;
    private double _t, _size = Loose, _kick;
    private bool _spent;

    /// <summary>The breath left, 1 full to 0 spent.</summary>
    public double Breath { get; private set; } = 1;

    /// <summary>The breath is being held and steadies the sight.</summary>
    public bool Held { get; private set; }

    public RangeAim(int seed)
    {
        var r = new Random(seed);
        (_p1, _p2, _p3, _p4) = (r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau);
    }

    /// <summary>Moves the hold on by <paramref name="dt"/> seconds and returns where the sight stands off the shooter's aim, rings right and up.</summary>
    public (double Right, double Up) Step(double dt, bool hold)
    {
        dt = Math.Clamp(dt, 0, 0.1);
        _t += dt;
        // a spent breath must be let go of before it can be held again
        if (!hold) _spent = false;
        Held = hold && !_spent;
        Breath = Math.Clamp(Breath + (Held ? -dt / BreathSeconds : dt / RecoverSeconds), 0, 1);
        if (Held && Breath <= 0) (_spent, Held) = (true, false);
        _size += ((Held ? Steady : Loose) - _size) * (1 - Math.Exp(-dt * (Held ? 3.5 : 1.8)));
        _kick *= Math.Exp(-dt * KickDecay);
        double x = 0.62 * Math.Sin(0.83 * _t + _p1) + 0.30 * Math.Sin(1.97 * _t + _p2) + 0.08 * Math.Sin(5.3 * _t + _p3);
        double y = 0.62 * Math.Sin(1.07 * _t + _p4) + 0.30 * Math.Sin(2.41 * _t + _p1) + 0.08 * Math.Sin(6.1 * _t + _p2);
        return (_size * x, _size * y + _kick);
    }

    /// <summary>A shot went off: the sight jumps.</summary>
    public void Fired() => _kick += Kick;

    /// <summary>Where a shot goes off the sight, rings.</summary>
    public static (double Right, double Up) StrayOf(Random rng)
    {
        double r = Stray * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())), a = rng.NextDouble() * Math.Tau;
        return (r * Math.Cos(a), r * Math.Sin(a));
    }

    /// <summary>One ring's width on a face, m.</summary>
    public static double Ring(TargetFace face) => face.RingRadii[1] - face.RingRadii[0];
}
