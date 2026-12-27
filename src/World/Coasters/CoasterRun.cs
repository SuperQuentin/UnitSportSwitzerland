using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.World.Coasters;

/// <summary>What pushes or holds a train on a stretch of track.</summary>
public enum CoasterDrive
{
    /// <summary>Linear motors: they push until the speed is reached, whatever the track does.</summary>
    Launch,
    /// <summary>Brakes: they only slow, down to the speed.</summary>
    Brake,
    /// <summary>Drive tyres: they bring the train to the speed from either side.</summary>
    Tyres,
}

/// <summary>A driven stretch, metres of heartline (it may run over the circuit's end), its speed (m/s) and its push (m/s²).</summary>
public readonly record struct CoasterZone(CoasterDrive Drive, double From, double To, double Speed, double Push);

/// <summary>A train: cars on one path. The mass only matters against the air.</summary>
public sealed record CoasterTrainSpec(int Cars, float CarPitch, float RowPitch, float Mass, float DragArea, float RollingFriction)
{
    public int Rows => Cars * 2;
    public int Seats => Cars * 4;

    /// <summary>How far car <paramref name="car"/>'s middle is ahead of the train's, m.</summary>
    public float CarOffset(int car) => ((Cars - 1) * 0.5f - car) * CarPitch;

    /// <summary>How far row <paramref name="row"/> (0 in front) is ahead of the train's middle, m.</summary>
    public float RowOffset(int row) => CarOffset(row / 2) + (row % 2 == 0 ? 0.5f : -0.5f) * RowPitch;

    public float Length => Cars * CarPitch;
}

/// <summary>What a rider feels, g: up the spine, to the right, and into the backrest.</summary>
public readonly record struct FeltG(float Vertical, float Lateral, float Forward);

/// <summary>
/// One lap of a train, by physics (#2585): from standing in the station, round, and back to standing there. The forces
/// are gravity along the track summed over the cars, rolling friction under the load on the wheels, air drag, and the
/// <see cref="CoasterZone"/>s. Run once at a fixed step into a table of distance over time, then only looked up, so
/// every peer has the same train at the same time and nothing about it is sent. The load is always the same full
/// train: riders getting on do not change the lap.
/// </summary>
public sealed class CoasterRun
{
    public const double Gravity = 9.81, AirDensity = 1.2;

    /// <summary>The physics step and the table's, s.</summary>
    private const double Dt = 1.0 / 480, TableDt = 1.0 / 60;

    public CoasterTrack Track { get; }
    public CoasterTrainSpec Train { get; }

    /// <summary>Where the train's middle stands in the station, m.</summary>
    public double Station { get; }

    /// <summary>From leaving the station to standing in it again, s.</summary>
    public double Duration => (_distance.Length - 1) * TableDt;

    /// <summary>When the launch fires, s after leaving.</summary>
    public double LaunchAt { get; }

    private readonly double[] _distance, _speed;

    /// <param name="hold">Where the train stops before the launch, m, and for how long, s.</param>
    /// <exception cref="InvalidOperationException">The train does not get round.</exception>
    public CoasterRun(CoasterTrack track, CoasterTrainSpec train, IReadOnlyList<CoasterZone> zones, double station, (double At, double For) hold)
    {
        (Track, Train, Station) = (track, train, station);
        double goal = station + track.Length;
        double holdAt = hold.At <= station ? hold.At + track.Length : hold.At;
        var distance = new List<double> { station };
        var speed = new List<double> { 0 };
        double s = station, v = 0, t = 0, held = 0;
        for (int step = 1; ; step++)
        {
            double a = Coast(s, v), next = v + a * Dt;
            foreach (var z in zones)
            {
                double into = track.Wrap(s - z.From);
                if (into > track.Wrap(z.To - z.From)) continue;
                double want = z.Speed;
                // the tyres stop the train at the hold and in the station
                if (z.Drive == CoasterDrive.Tyres)
                    foreach (double stop in stackalloc[] { held < hold.For ? holdAt : double.MaxValue, goal })
                        if (stop >= s - 0.01) want = Math.Min(want, Math.Sqrt(2 * 0.7 * z.Push * Math.Max(0, stop - s)));
                next = z.Drive switch
                {
                    CoasterDrive.Launch => next < want ? Math.Max(next, Math.Min(want, v + z.Push * Dt)) : next,
                    CoasterDrive.Brake => next > want ? Math.Max(want, v - z.Push * Dt) : next,
                    _ => Math.Clamp(want, v - z.Push * Dt, v + z.Push * Dt),
                };
            }
            v = next;
            if (held < hold.For && s >= holdAt - 0.03 && v < 0.2)
            {
                (s, v) = (holdAt, 0);
                held += Dt;
                if (held >= hold.For) LaunchAt = t;
            }
            s += v * Dt;
            t += Dt;
            bool home = s >= goal - 0.03 && v < 0.2;
            if (home) (s, v) = (goal, 0);
            if (step % (int)Math.Round(TableDt / Dt) == 0 || home) { distance.Add(s); speed.Add(v); }
            if (home) break;
            if (v < -0.5 || t > 600) throw new InvalidOperationException(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"the train does not get round: {v:F1} m/s at {track.Wrap(s):F0} m after {t:F0} s"));
        }
        (_distance, _speed) = (distance.ToArray(), speed.ToArray());
    }

    /// <summary>The train's acceleration with nothing driving it, m/s²: gravity over all its cars, friction, air.</summary>
    public double Coast(double s, double v)
    {
        double slope = 0, load = 0;
        for (int c = 0; c < Train.Cars; c++)
        {
            var f = Track.At(s + Train.CarOffset(c));
            slope += f.Forward.Y;
            load += (f.Curve * (float)(v * v) + Across(f)).Length();
        }
        double drag = 0.5 * AirDensity * Train.DragArea / Train.Mass * v * v + Train.RollingFriction * load / Train.Cars;
        return -Gravity * slope / Train.Cars - (v > 0 ? drag : 0);
    }

    /// <summary>The push against gravity across the track, m/s².</summary>
    private static Vector3 Across(in CoasterTrack.Frame f) => (Vector3.Up - f.Forward * f.Forward.Y) * (float)Gravity;

    /// <summary>The train's middle (metres of heartline, past the circuit's end as it comes home) and speed, <paramref name="t"/> s after leaving.</summary>
    public (double S, double Speed) At(double t)
    {
        double k = Math.Clamp(t / TableDt, 0, _distance.Length - 1);
        int i = Math.Min((int)k, _distance.Length - 2);
        double f = k - i;
        return (_distance[i] + (_distance[i + 1] - _distance[i]) * f, _speed[i] + (_speed[i + 1] - _speed[i]) * f);
    }

    /// <summary>What row <paramref name="row"/> feels at the chest, <paramref name="t"/> s after leaving.</summary>
    public FeltG Felt(double t, int row)
    {
        var (s, v) = At(t);
        double along = (At(t + 0.05).Speed - At(t - 0.05).Speed) / 0.1;
        var f = Track.At(s + Train.RowOffset(row));
        var felt = (f.Curve * (float)(v * v) + f.Forward * (float)along + Vector3.Up * (float)Gravity) / (float)Gravity;
        return new FeltG(felt.Dot(f.Up), felt.Dot(f.Right), felt.Dot(f.Forward));
    }
}

/// <summary>
/// Trains sharing a circuit on the clock: <see cref="Trains"/> of them, evenly spread over a cycle of a lap and a stop in the station.
/// </summary>
public sealed class CoasterTimetable
{
    public CoasterRun Run { get; }
    public int Trains { get; }

    /// <summary>How long a train stands in the station, s.</summary>
    public double Dwell { get; }

    public double Cycle => Run.Duration + Dwell;

    public CoasterTimetable(CoasterRun run, int trains, double dwell) => (Run, Trains, Dwell) = (run, trains, dwell);

    /// <summary>Seconds into the cycle: under <see cref="Dwell"/> the train stands in the station, then it runs.</summary>
    public double Phase(int train, double now)
    {
        double p = (now + train * Cycle / Trains) % Cycle;
        return p < 0 ? p + Cycle : p;
    }

    public bool InStation(int train, double now) => Phase(train, now) < Dwell;

    /// <summary>Which of its laps a train is on: it changes as the train comes to a stand in the station.</summary>
    public long Lap(int train, double now) => (long)Math.Floor((now + train * Cycle / Trains) / Cycle);

    public (double S, double Speed) At(int train, double now) =>
        Phase(train, now) is var p && p < Dwell ? (Run.Station, 0) : Run.At(p - Dwell);

    /// <summary>The train standing in the station and the seconds until it leaves; -1 and the seconds until the next one stands there.</summary>
    public (int Train, double Seconds) Next(double now)
    {
        double soonest = double.MaxValue;
        for (int i = 0; i < Trains; i++)
        {
            double p = Phase(i, now);
            if (p < Dwell) return (i, Dwell - p);
            soonest = Math.Min(soonest, Cycle - p);
        }
        return (-1, soonest);
    }
}
