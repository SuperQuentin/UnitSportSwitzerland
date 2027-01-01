using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// A turnaround as it goes (#2818): the plan on three clocks. The vehicles go by the real time, each a little behind it while somebody is in its way
/// (<see cref="RampPace"/>); the tug and the two on foot wait at off blocks until the aircraft really goes, and count from there; and before it is there,
/// the two on foot go by how far off it still is.
/// </summary>
public sealed class RampLive
{
    public RampTurn Turn { get; }
    public RampCrew Crew { get; }
    private readonly RampPace[] _paces;
    private readonly double[] _at;
    private double _t = double.NaN;
    /// <summary>The tug that pushes; -1: there is none.</summary>
    public int Tug { get; } = -1;
    public RampLeg? Push { get; }
    /// <summary>The seconds the tug and those on foot are at.</summary>
    public double Crewed { get; private set; }
    /// <summary>The aircraft has left the stand.</summary>
    public bool Gone { get; private set; }
    /// <summary>The push is over, at this second of <see cref="Crewed"/>; the tug sets out so much later.</summary>
    public double Pushed { get; private set; } = double.NaN;
    public const double Unhook = 14;
    /// <summary>Seconds after the last thing happens that it is still there.</summary>
    private const double After = 20;

    public RampLive(RampTurn turn, RampCrew crew)
    {
        (Turn, Crew) = (turn, crew);
        _paces = new RampPace[turn.Cars.Count];
        _at = new double[turn.Cars.Count];
        for (int i = 0; i < _paces.Length; i++)
        {
            _paces[i] = new RampPace();
            foreach (var l in turn.Cars[i].Legs) if (l.Job?.Task == RampTask.Push) (Tug, Push) = (i, l);
        }
    }

    /// <summary>The seconds a vehicle is at.</summary>
    public double At(int car) => _at[car];
    public double Lag(int car) => _paces[car].Lag;

    /// <param name="t">Seconds after on blocks, or before a lone departure's off blocks; before on blocks a guess (<see cref="Coming"/>).</param>
    /// <param name="left">Seconds since the aircraft left the stand; null: it is there, or still to come.</param>
    /// <param name="blocked">Whether somebody is in a vehicle's way.</param>
    public void Step(double t, double? left, Func<int, bool>? blocked = null)
    {
        double dt = double.IsNaN(_t) ? 0 : t - _t;
        _t = t;
        double off = Turn.OffAt ?? double.PositiveInfinity;
        Gone |= left != null;
        double crewed = left is { } since ? (double.IsFinite(off) ? off : t - since) + since : Math.Min(t, off);
        Crewed = crewed;
        for (int i = 0; i < _at.Length; i++)
        {
            if (i == Tug) { _at[i] = crewed; continue; }
            var car = Turn.Cars[i];
            if (car.Legs.Count == 0) { _at[i] = t; continue; }
            double had = _at[i];
            var leg = car.LegAt(had);
            bool drives = leg != null && had < leg.To;
            double next = double.PositiveInfinity;
            if (!drives) foreach (var l in car.Legs) if (l.From > had) { next = l.From; break; }
            // one about to set out looks first
            bool looks = drives || t >= next - 0.5;
            _at[i] = _paces[i].Step(t, dt, drives, looks && blocked != null && blocked(i), next);
        }
    }

    /// <summary>The push is over: the tug has a way home from here on.</summary>
    public void Finish(RampWay? home)
    {
        if (!double.IsNaN(Pushed)) return;
        Pushed = Crewed;
        if (home != null && Tug >= 0) Turn.Cars[Tug].Legs.Add(new RampLeg(Pushed + Unhook, home, null, null));
    }

    /// <summary>Everybody is home.</summary>
    public bool Over
    {
        get
        {
            if (!Gone || double.IsNaN(Pushed)) return false;
            for (int i = 0; i < _at.Length; i++)
                if (Turn.Cars[i].Legs is { Count: > 0 } legs && _at[i] < legs[^1].To) return false;
            return Crewed > Pushed + After;
        }
    }

    /// <summary>
    /// Those on foot before an aircraft is there: the second they are at, from how far it has to go and how fast it is; never back, and never so fast that
    /// one sees them hurry.
    /// </summary>
    public static double Coming(double had, double dt, double far, double speed)
    {
        double left = Math.Max(far / Math.Max(speed, 2.5) + Math.Min(speed, 6) / 1.4, 1);
        double want = -Math.Min(left, RampCrew.Before);
        if (double.IsNaN(had)) return want;
        dt = Math.Max(dt, 0);   // the clock is set right against the server's: it may go back a little
        return Math.Clamp(want, had + 0.2 * dt, had + 2.5 * dt);
    }

    /// <summary>
    /// The one who speaks with the pilots, while the aircraft is pushed: beside its nose, a step off the tug's bar, and out of the way when the tug goes.
    /// Null: he has got in.
    /// </summary>
    /// <param name="aircraft">Its main wheels, in the stand's frame.</param>
    public RampManPose? Escort(in RampPose aircraft, float speed, float gone)
    {
        if (!double.IsNaN(Pushed) && Crewed > Pushed + Unhook - 1) return null;
        var at = aircraft.Move(Crew.Speaks.Y, Crew.Speaks.X).At;
        bool walks = MathF.Abs(speed) > 0.15f;
        float facing = RampPose.Wrap(aircraft.Heading + (walks ? speed < 0 ? MathF.PI : 0 : -MathF.PI / 2));
        return new RampManPose(at, 0, facing, walks ? RampAct.Walk : RampAct.Headset, MathF.Abs(speed), gone);
    }
}
