using System;
using System.Collections.Generic;

namespace UnitSport.World.Ropeways;

/// <summary>
/// One carrier's round trip on a lift (#3383): how far round it is at each moment, as stretches of constant speed or
/// constant acceleration, so place, speed and "when is it there" are all exact. Every other carrier does the same, an equal
/// time later. Pure.
/// <list type="bullet">
/// <item>A loop is measured from the bottom end up the line (0 to <see cref="Length"/>), round the top bull wheel
/// (<see cref="Turn"/>), down the return side and round the bottom one. A detachable carrier leaves the cable in the
/// station, where it goes at <see cref="StationSpeed"/>; one with a fixed grip never changes speed.</item>
/// <item>A cable car's cabin goes up (0 to <see cref="Length"/>), waits, comes down (to twice that) and waits.</item>
/// </list>
/// </summary>
public sealed class LiftProfile
{
    /// <summary>One stretch: from <c>T</c> s and <c>Q</c> m, at speed <c>V</c> growing by <c>A</c> m/s each second.</summary>
    private readonly record struct Leg(double T, double Q, double V, double A);

    /// <summary>A detached carrier's acceleration on the station's tyres, and a cable car's, m/s².</summary>
    public const double StationAccel = 1.0, ShuttleAccel = 0.4;
    /// <summary>Seconds a cabin's doors take.</summary>
    public const double DoorTime = 1.5;

    private readonly Leg[] _legs;
    /// <summary>When the doors are open: two spans of the round trip, the second ending past it (the bottom station is at its start).</summary>
    private readonly (double From, double To)[] _doors;

    /// <summary>The line's length, m; round one bull wheel, m; the whole way round, m.</summary>
    public double Length { get; }
    public double Turn { get; }
    public double Round => 2 * (Length + Turn);
    /// <summary>One round trip, s.</summary>
    public double Period { get; private set; }
    /// <summary>From leaving the bottom end to the top one, s.</summary>
    public double RideTime { get; }
    /// <summary>The fastest it goes, and how fast it goes through a station, m/s.</summary>
    public double LineSpeed { get; }
    public double StationSpeed { get; }
    /// <summary>How far from each end, on either side, it goes at <see cref="StationSpeed"/>, m.</summary>
    public double Platform { get; }
    public int Count { get; }
    /// <summary>Seconds between two carriers.</summary>
    public double Interval => Period / Count;

    public LiftProfile(RopewayLine line)
    {
        Length = Math.Max(1, line.Length);
        var legs = new List<Leg>();
        double t = 0, q = 0;
        void Go(double distance, double from, double to)
        {
            if (distance <= 1e-9) return;
            legs.Add(new Leg(t, q, from, (to * to - from * from) / (2 * distance)));
            t += 2 * distance / (from + to);
            q += distance;
        }

        if (line.Shuttle)
        {
            LineSpeed = Math.Min(line.Speed, Math.Sqrt(ShuttleAccel * Length));   // a short one never gets to full speed
            double ramp = LineSpeed * LineSpeed / (2 * ShuttleAccel);
            for (int way = 0; way < 2; way++)
            {
                Go(ramp, 0, LineSpeed);
                Go(Length - 2 * ramp, LineSpeed, LineSpeed);
                Go(ramp, LineSpeed, 0);
                if (way == 0) RideTime = t;
                legs.Add(new Leg(t, q, 0, 0));
                t += RopewayMotion.Dwell;
            }
            Period = t;
            Count = 2;
            _doors = [(RideTime, RideTime + RopewayMotion.Dwell), (Period - RopewayMotion.Dwell, Period)];
            _legs = [.. legs];
            return;
        }

        Turn = Math.PI * line.Side / 2;
        double interval = line.Spacing / line.Speed;
        LineSpeed = StationSpeed = line.Speed;
        if (line.Detachable)
        {
            // slow, but never so slow that two carriers of the bunch would touch
            StationSpeed = Math.Min(line.Speed, Math.Max(line.Boarding, line.CarrierRoom / interval));
            Platform = Math.Min(line.Platform, Length / 4);
            double run = Length / 2 - Platform;
            LineSpeed = Math.Min(line.Speed, Math.Sqrt(StationSpeed * StationSpeed + 2 * StationAccel * run));
        }
        double speedUp = (LineSpeed * LineSpeed - StationSpeed * StationSpeed) / (2 * StationAccel);
        for (int way = 0; way < 2; way++)
        {
            Go(Platform, StationSpeed, StationSpeed);
            Go(speedUp, StationSpeed, LineSpeed);
            Go(Length - 2 * (Platform + speedUp), LineSpeed, LineSpeed);
            Go(speedUp, LineSpeed, StationSpeed);
            Go(Platform, StationSpeed, StationSpeed);
            if (way == 0) RideTime = t;
            Go(Turn, StationSpeed, StationSpeed);
        }
        Period = t;
        Count = Math.Max(2, (int)Math.Round(Period / interval));
        _legs = [.. legs];
        _doors = line.Cabin
            ? [(TimeAt(Length - Platform), TimeAt(Length + Turn + Platform)), (TimeAt(Round - Turn - Platform), Period + TimeAt(Platform))]
            : [];
    }

    private double Wrap(double t)
    {
        t %= Period;
        return t < 0 ? t + Period : t;
    }

    private Leg At(double t)
    {
        int lo = 0, hi = _legs.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_legs[mid].T <= t) lo = mid; else hi = mid - 1;
        }
        return _legs[lo];
    }

    /// <summary>How far round, m, <paramref name="t"/> s after leaving the bottom end, and how fast.</summary>
    public (double Q, double Speed) Where(double t)
    {
        t = Wrap(t);
        var leg = At(t);
        double d = t - leg.T;
        return (leg.Q + leg.V * d + leg.A * d * d / 2, Math.Max(0, leg.V + leg.A * d));
    }

    /// <summary>When a carrier is first <paramref name="q"/> m round, s after leaving the bottom end.</summary>
    public double TimeAt(double q)
    {
        q %= Round;
        if (q < 0) q += Round;
        for (int i = _legs.Length - 1; i >= 0; i--)
        {
            var leg = _legs[i];
            if (leg.Q > q || leg is { V: 0, A: 0 }) continue;
            double d = q - leg.Q;
            if (Math.Abs(leg.A) < 1e-12) return leg.T + d / leg.V;
            return leg.T + (Math.Sqrt(Math.Max(0, leg.V * leg.V + 2 * leg.A * d)) - leg.V) / leg.A;
        }
        return 0;
    }

    /// <summary>How far open a cabin's doors are, 0 to 1; always 0 on what has none.</summary>
    public float Doors(double t)
    {
        t = Wrap(t);
        double open = 0;
        foreach (var (from, to) in _doors)
        {
            double at = t < from ? t + Period : t;
            open = Math.Max(open, Math.Min(at - from, to - at) / DoorTime);
        }
        return (float)Math.Clamp(open, 0, 1);
    }
}
