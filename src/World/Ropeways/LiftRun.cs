using System;

namespace UnitSport.World.Ropeways;

/// <summary>
/// How one lift runs since its last change (#3383): its own time as a function of the shared simulation clock. A lift
/// nobody touched is <see cref="Normal"/>, its time is the clock's and nothing is sent. The server closes, slows or stops
/// one by sending the next run, dated a little ahead: until then every peer is still in the old one, which this run goes
/// on giving before <see cref="At"/>. The speed ramps, so no carrier ever jumps. Pure.
/// </summary>
/// <param name="At">The simulation time it begins, s.</param>
/// <param name="Lift">The lift's own time then, s.</param>
/// <param name="From">Its rate before (1: normal speed).</param>
/// <param name="To">Its rate once the ramp is over (0: stopped).</param>
/// <param name="Open">Whether anyone may board.</param>
public readonly record struct LiftRun(double At, double Lift, float From, float To, bool Open)
{
    /// <summary>Seconds a change of speed takes.</summary>
    public const double Ramp = 4;

    public static readonly LiftRun Normal = new(0, 0, 1, 1, true);

    /// <summary>The lift's own time at a simulation time: what <see cref="RopewayMotion"/> takes.</summary>
    public double TimeAt(double sim)
    {
        double d = sim - At;
        if (d <= 0 || From == To) return Lift + d * From;
        if (d < Ramp) return Lift + From * d + (To - From) * d * d / (2 * Ramp);
        return Lift + (From + To) / 2.0 * Ramp + To * (d - Ramp);
    }

    /// <summary>Its rate at a simulation time: the carriers' speeds are the profile's times this.</summary>
    public float RateAt(double sim) => (float)(From + (To - From) * Math.Clamp((sim - At) / Ramp, 0, 1));

    /// <summary>The run that takes over from this one at <paramref name="at"/>.</summary>
    public LiftRun Then(double at, float to, bool open) => new(at, TimeAt(at), RateAt(at), to, open);
}
