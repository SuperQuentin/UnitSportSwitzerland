namespace UnitSport.ShootingRange;

// Plain C#, no Godot: linked into the unit tests (docs/notes/terrain/shooting-ranges.md).

/// <summary>
/// The hold of a shooter at a held lane (#2407): how the sight wanders, how holding the breath steadies it, how a shot throws it and it settles again, and the little a
/// shot still strays. Everything is in <b>rings</b> (one ring's width at the target), so a lane of any distance is as hard as another with the same <see cref="Hold"/>.
/// Only <c>RangeSession</c> uses it, and only while the server has granted the lane: everywhere else a gun keeps its <c>WeaponDef</c> spread.
/// </summary>
public sealed class RangeAim
{
    /// <summary>
    /// How steady a stance is, rings and seconds. <paramref name="Loose"/>, <paramref name="Steady"/>: the sight's wander with no care taken and with the breath held (the radius it
    /// mostly stays within). <paramref name="Breath"/>, <paramref name="Recover"/>: how long a breath is held before the hold gets worse again, and how long it takes to get it back.
    /// <paramref name="Stray"/>: what a shot strays from where the sight stood (one standard deviation each way: the trigger). <paramref name="Kick"/>, <paramref name="KickDecay"/>: how
    /// far a shot throws the sight up and how fast it comes back, 1/s. <paramref name="Shake"/>, <paramref name="ShakeDecay"/>: how much wider the wander is just after a shot, rings,
    /// and how fast that settles, 1/s (the sights found again). <paramref name="Side"/>: the share of the kick that goes right. <paramref name="Tremble"/>: the hand's quick tremble, too fast for any pull to follow, as a share of the wander.
    /// </summary>
    public sealed record Hold(double Loose, double Steady, double Breath, double Recover, double Stray, double Kick, double KickDecay, double Shake, double ShakeDecay, double Side, double Tremble);

    /// <summary>Lying on the mat with a rifle, elbows on the ground (50 m and beyond).</summary>
    public static readonly Hold Prone = new(Loose: 6.0, Steady: 2.5, Breath: 6, Recover: 4, Stray: 1.0, Kick: 6, KickDecay: 4, Shake: 0, ShakeDecay: 1, Side: 0, Tremble: 0);

    /// <summary>
    /// Standing with a pistol at arm's length (25 m): the whole body sways, the hand trembles, a breath steadies it less and for less long, and after each shot the
    /// muzzle flips up and the sights must be found again, which takes a good second or two.
    /// </summary>
    public static readonly Hold Standing = new(Loose: 8.5, Steady: 7.0, Breath: 3.5, Recover: 5, Stray: 2.5, Kick: 9, KickDecay: 1.3, Shake: 4, ShakeDecay: 0.8, Side: 0.25, Tremble: 0.15);

    /// <summary>The stance this aim is held in.</summary>
    public Hold Stance { get; }

    private readonly double _p1, _p2, _p3, _p4;
    private double _t, _size, _kick, _shake;
    private bool _spent;

    /// <summary>The breath left, 1 full to 0 spent.</summary>
    public double Breath { get; private set; } = 1;

    /// <summary>The breath is being held and steadies the sight.</summary>
    public bool Held { get; private set; }

    public RangeAim(int seed) : this(seed, Prone) { }

    public RangeAim(int seed, Hold stance)
    {
        Stance = stance;
        _size = stance.Loose;
        var r = new Random(seed);
        (_p1, _p2, _p3, _p4) = (r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau, r.NextDouble() * Math.Tau);
    }

    /// <summary>The hold for a lane: standing with the pistol where there is no mat, else lying.</summary>
    public static Hold For(int distanceM) => RangeBook.Prone(distanceM) ? Prone : Standing;

    /// <summary>Moves the hold on by <paramref name="dt"/> seconds and returns where the sight stands off the shooter's aim, rings right and up.</summary>
    public (double Right, double Up) Step(double dt, bool hold)
    {
        var s = Stance;
        dt = Math.Clamp(dt, 0, 0.1);
        _t += dt;
        // a spent breath must be let go of before it can be held again
        if (!hold) _spent = false;
        Held = hold && !_spent;
        Breath = Math.Clamp(Breath + (Held ? -dt / s.Breath : dt / s.Recover), 0, 1);
        if (Held && Breath <= 0) (_spent, Held) = (true, false);
        _size += ((Held ? s.Steady : s.Loose) - _size) * (1 - Math.Exp(-dt * (Held ? 3.5 : 1.8)));
        _kick *= Math.Exp(-dt * s.KickDecay);
        _shake *= Math.Exp(-dt * s.ShakeDecay);
        double x = 0.62 * Math.Sin(0.83 * _t + _p1) + 0.30 * Math.Sin(1.97 * _t + _p2) + 0.08 * Math.Sin(5.3 * _t + _p3) + s.Tremble * Math.Sin(9.7 * _t + _p4);
        double y = 0.62 * Math.Sin(1.07 * _t + _p4) + 0.30 * Math.Sin(2.41 * _t + _p1) + 0.08 * Math.Sin(6.1 * _t + _p2) + s.Tremble * Math.Sin(11.3 * _t + _p3);
        double size = _size + _shake;
        // the muzzle flip comes back down, a little to the side for a hand that turns with it
        return (size * x + s.Side * _kick, size * y + _kick);
    }

    /// <summary>A shot went off: the sight jumps and the hold is unsettled.</summary>
    public void Fired() => (_kick, _shake) = (_kick + Stance.Kick, _shake + Stance.Shake);

    /// <summary>Where a shot goes off the sight, rings, with the prone hold's stray.</summary>
    public static (double Right, double Up) StrayOf(Random rng) => StrayOf(rng, Prone.Stray);

    /// <summary>Where a shot goes off the sight, rings, for a stray of <paramref name="stray"/> (one standard deviation each way).</summary>
    public static (double Right, double Up) StrayOf(Random rng, double stray)
    {
        double r = stray * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())), a = rng.NextDouble() * Math.Tau;
        return (r * Math.Cos(a), r * Math.Sin(a));
    }

    /// <summary>Where a shot of this hold goes off the sight, rings.</summary>
    public (double Right, double Up) StrayShot(Random rng) => StrayOf(rng, Stance.Stray);

    /// <summary>One ring's width on a face, m.</summary>
    public static double Ring(TargetFace face) => face.RingRadii[1] - face.RingRadii[0];
}
