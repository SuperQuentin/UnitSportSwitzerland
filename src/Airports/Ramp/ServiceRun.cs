using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What a service vehicle does while it stands, or (<see cref="Sweep"/>, <see cref="Lead"/>, <see cref="Watch"/>) while it drives.</summary>
public enum ServiceAct : byte { Wait, Board, Alight, Spray, Salute, Scare, Sweep, Lead, Watch, Alarm }

/// <summary>A drive and what follows it where it ends, until the next drive.</summary>
/// <param name="On">What it does on the way.</param>
/// <param name="Then">What it does once there.</param>
/// <param name="Pace">When it is where, if not as fast as it drives by itself: seconds after <paramref name="From"/> to metres.</param>
public sealed record ServiceLeg(double From, RampWay Way, ServiceAct On, ServiceAct Then, ServicePace? Pace = null)
{
    public double To => From + (Pace?.Seconds ?? Way.Seconds);
}

/// <summary>How far along at some moments, straight between them: a drive that keeps to somebody else's.</summary>
public sealed class ServicePace(double[] t, float[] s)
{
    public double Seconds => t[^1];
    /// <summary>The most between two of them, m/s.</summary>
    public float Fastest { get; } = Most(t, s);
    private static float Most(double[] t, float[] s)
    {
        float most = 0;
        for (int i = 1; i < t.Length; i++) if (s[i] != s[i - 1]) most = MathF.Max(most, t[i] <= t[i - 1] ? float.PositiveInfinity : MathF.Abs((float)((s[i] - s[i - 1]) / (t[i] - t[i - 1]))));
        return most;
    }
    public (float S, float V) After(double at)
    {
        if (at <= 0) return (s[0], 0);
        if (at >= t[^1]) return (s[^1], 0);
        int i = Array.BinarySearch(t, at);
        if (i < 0) i = ~i;
        i = Math.Clamp(i, 1, t.Length - 1);
        double d = t[i] - t[i - 1];
        if (d <= 0) return (s[i], 0);
        float v = (float)((s[i] - s[i - 1]) / d);
        return (s[i - 1] + v * (float)(at - t[i - 1]), v);
    }
}

/// <summary>Where a service vehicle is and what it does.</summary>
/// <param name="Rolled">Metres its wheels have turned.</param>
/// <param name="Doing">Seconds it has done <paramref name="Act"/>.</param>
public readonly record struct ServiceState(RampPose Pose, float V, float Bend, float Rolled, ServiceAct Act, double Doing);

/// <summary>
/// One outing of one of the airport's own vehicles (#2818): out of its place, about its work, and back. Times are seconds on the clock its
/// planner was given. The same on every peer.
/// </summary>
public sealed class ServiceRun
{
    public required RampVehicle Vehicle { get; init; }
    /// <summary>Which of its kind: two runs of the same one never overlap.</summary>
    public required int Number { get; init; }
    /// <summary>Whom it is for: a flight, a runway.</summary>
    public string For { get; init; } = "";
    /// <summary>When what it is out for happens: the aircraft it salutes passes.</summary>
    public double Moment { get; set; }
    /// <summary>How far its water goes, m; 0: as far as it can.</summary>
    public float Throw { get; init; }
    public readonly List<ServiceLeg> Legs = [];
    public double Begins => Legs[0].From;
    public double Ends => Legs[^1].To;

    /// <summary>Null: it is in its place.</summary>
    public ServiceState? At(double t)
    {
        if (Legs.Count == 0 || t < Begins || t > Ends) return null;
        float rolled = 0;
        int i = 0;
        for (; i + 1 < Legs.Count && Legs[i + 1].From <= t; i++) rolled += Legs[i].Way.Length;
        var leg = Legs[i];
        var (s, v) = leg.Pace?.After(t - leg.From) ?? leg.Way.After((float)(t - leg.From));
        bool there = t >= leg.To;
        return new(leg.Way.At(s), v, leg.Way.BendAt(s), rolled + s, there ? leg.Then : leg.On, t - (there ? leg.To : leg.From));
    }

    /// <summary>The most it ever does, m/s.</summary>
    internal float Fastest()
    {
        float most = 0;
        foreach (var l in Legs) most = MathF.Max(most, l.Pace?.Fastest ?? l.Way.Fastest);
        return most;
    }

    /// <summary>When it is in the strip of which runway.</summary>
    public List<(string Runway, double From, double To)> OnRunways(ServiceRoads roads)
    {
        var all = new List<(string, double, double)>();
        var since = new Dictionary<string, double>();
        for (double t = Begins; t <= Ends + 1; t += 1)
        {
            var there = At(t) is { } a ? roads.Strips(a.Pose.At).ToList() : [];
            foreach (string r in there) since.TryAdd(r, t);
            foreach (string r in since.Keys.Where(k => !there.Contains(k)).ToList()) { all.Add((r, since[r], t)); since.Remove(r); }
        }
        foreach (var (r, t) in since) all.Add((r, t, Ends));
        return all;
    }

    /// <summary>The same outing so much later.</summary>
    public ServiceRun Later(double by)
    {
        var r = new ServiceRun { Vehicle = Vehicle, Number = Number, For = For, Moment = Moment + by, Throw = Throw };
        foreach (var l in Legs) r.Legs.Add(l with { From = l.From + by });
        return r;
    }

    public RampBox? Box(double t)
    {
        if (At(t) is not { } a) return null;
        var z = RampKit.Of(Vehicle);
        return new RampBox(a.Pose, z.Rear, z.Front, z.WidthMost);
    }
}

/// <summary>A landing or a take-off: a runway is somebody's from a while before to a while after.</summary>
/// <param name="Runway">Its id; null: not known, all are.</param>
public readonly record struct RunwayUse(string? Runway, double At);

/// <summary>When a runway is free for those who work on it.</summary>
public static class RunwayGaps
{
    /// <summary>Kept clear before somebody lands or takes off, and after, s.</summary>
    public const double Before = 75, After = 45;

    /// <summary>The first moment from <paramref name="from"/> to <paramref name="until"/> when it is free for so long; null: none.</summary>
    /// <param name="uses">In the order of time.</param>
    public static double? First(IReadOnlyList<RunwayUse> uses, string runway, double from, double until, double need)
    {
        double at = from;
        foreach (var u in uses)
        {
            if (u.Runway != null && u.Runway != runway || u.At + After <= at) continue;
            if (u.At - Before >= at + need) break;
            at = u.At + After;
        }
        return at <= until ? at : null;
    }

    /// <summary>
    /// How much later an outing has to begin so that every runway is free while somebody of it is there; tried every ten seconds, null: not
    /// within <paramref name="most"/> seconds.
    /// </summary>
    public static double? Delay(IReadOnlyList<RunwayUse> uses, IEnumerable<ServiceRun> together, ServiceRoads roads, double most)
    {
        var on = together.SelectMany(r => r.OnRunways(roads)).ToList();
        for (double d = 0; d <= most; d += 10)
            if (on.All(o => Free(uses, o.Runway, o.From + d, o.To + d))) return d;
        return null;
    }

    /// <summary>Whether nobody uses it in that time.</summary>
    public static bool Free(IReadOnlyList<RunwayUse> uses, string runway, double from, double to) =>
        !uses.Any(u => (u.Runway == null || u.Runway == runway) && u.At + After > from && u.At - Before < to);
}

/// <summary>Runs that keep out of one another's way: a drive waits until it meets none of those planned before it.</summary>
public sealed class ServicePlan
{
    public readonly List<ServiceRun> Runs = [];
    /// <summary>Whoever has not begun or has ended stands there, and is in the way.</summary>
    public bool Stays { get; init; }

    /// <summary>The first moment from <paramref name="from"/> on when a drive meets nobody, three seconds later each try; NaN: none.</summary>
    /// <param name="stands">How long it then stands where it gets to.</param>
    public double Free(RampVehicle v, RampWay way, double from, double stands, int tries = 40, ServiceRun? but = null)
    {
        var z = RampKit.Of(v);
        for (int k = 0; k < tries; k++)
        {
            double at = from + k * 3;
            if (!Meets(z, way, at, stands, but)) return at;
        }
        return double.NaN;
    }

    /// <summary>Whether a whole outing, with all its waiting, meets nobody.</summary>
    public bool Fits(ServiceRun run)
    {
        var z = RampKit.Of(run.Vehicle);
        float fastest = run.Fastest();
        foreach (var o in Runs)
        {
            double end = Math.Min(run.Ends, o.Ends), t = Math.Ceiling(Math.Max(run.Begins, o.Begins));
            if (t > end) continue;
            var other = RampKit.Of(o.Vehicle);
            float reach = Round(z) + Round(other) + Spare, both = MathF.Max(0.1f, fastest + o.Fastest());
            for (; t <= end; t += 1)
            {
                if (run.At(t) is not { } a || o.At(t) is not { } b) continue;
                // (the last of them is looked at: they may meet before it is over)
                if (Idle(a.Pose.At, b.Pose.At, reach, both) is > 1 and var idle) { for (; idle > 2; idle--) t += 1; continue; }
                if (Box(z, a.Pose).Touches(Box(other, b.Pose), 0.2f)) return false;
                // near each other, between the seconds too: two that cross do metres in one (#3275)
                for (double part = t + 0.25; part < t + 1; part += 0.25)
                    if (run.At(part) is { } c && o.At(part) is { } d && Box(z, c.Pose).Touches(Box(other, d.Pose), 0.2f)) return false;
            }
        }
        return true;
    }

    // Looked at every second, two vehicles are mostly hundreds of metres apart: as many seconds are left out as they need at least to come near.

    /// <summary>What the rounding, and a way's half metres between two marks, may make of it, m.</summary>
    private const float Spare = 2;
    private static RampBox Box(in RampSize z, in RampPose p) => new(p, z.Rear, z.Front, z.WidthMost);
    /// <summary>No corner is further from the rear axle.</summary>
    private static float Round(in RampSize z) => MathF.Max(z.Rear, z.Front) + z.WidthMost / 2;
    private static int Idle(Vector2 a, Vector2 b, float reach, float both)
    {
        float far = a.DistanceTo(b) - reach;
        return far <= 0 ? 0 : 1 + (int)MathF.Min(far / both, 100000);
    }

    private bool Meets(RampSize z, RampWay way, double at, double stands, ServiceRun? but)
    {
        double end = at + way.Seconds + stands;
        // where it stands then, somebody may still have to pass
        if (Stays) foreach (var o in Runs) if (o != but) end = Math.Max(end, o.Ends);
        foreach (var o in Runs)
        {
            if (o == but || !Stays && (o.Ends < at || o.Begins > end)) continue;
            var other = RampKit.Of(o.Vehicle);
            float reach = Round(z) + Round(other) + Spare, both = MathF.Max(0.1f, way.Fastest + o.Fastest());
            double last = Stays ? end : Math.Min(end, o.Ends);
            for (double t = Stays ? at : Math.Max(at, o.Begins); t <= last; t += 1)
            {
                if (o.At(Math.Clamp(t, o.Begins, o.Ends)) is not { } theirs) continue;
                var mine = way.At(way.After((float)(t - at)).S);
                if (Idle(mine.At, theirs.Pose.At, reach, both) is > 0 and var idle) { for (; idle > 1; idle--) t += 1; continue; }
                if (Box(other, theirs.Pose).Touches(Box(z, mine), 0.5f)) return true;
            }
        }
        return false;
    }
}

/// <summary>
/// An aircraft's way over the ground with when its nose wheel is where: the places it comes by, and the seconds. Whoever knows the traffic gives
/// it; the follow-me car and the fire engines' salute go by it.
/// </summary>
public sealed class TaxiTrack
{
    public readonly List<Vector2> Line;
    public readonly double[] T;
    private readonly float[] _s;
    public float Length => _s[^1];

    public TaxiTrack(IEnumerable<(Vector2 At, double T)> marks)
    {
        var all = marks.ToList();
        (Line, T, _s) = ([.. all.Select(m => m.At)], [.. all.Select(m => m.T)], new float[all.Count]);
        for (int i = 1; i < _s.Length; i++) _s[i] = _s[i - 1] + Line[i].DistanceTo(Line[i - 1]);
    }

    /// <summary>The same speed all the way.</summary>
    public static TaxiTrack Even(IReadOnlyList<Vector2> line, double from, float speed)
    {
        var marks = new List<(Vector2, double)>();
        double t = from;
        for (int i = 0; i < line.Count; i++) { if (i > 0) t += line[i].DistanceTo(line[i - 1]) / speed; marks.Add((line[i], t)); }
        return new TaxiTrack(marks);
    }

    /// <summary>How far along it is.</summary>
    public float After(double t)
    {
        if (t <= T[0]) return 0;
        if (t >= T[^1]) return Length;
        int i = Array.BinarySearch(T, t);
        if (i < 0) i = ~i;
        double d = T[i] - T[i - 1];
        return d <= 0 ? _s[i] : _s[i - 1] + (_s[i] - _s[i - 1]) * (float)((t - T[i - 1]) / d);
    }

    /// <summary>When it is so far along.</summary>
    public double When(float s)
    {
        if (s <= 0) return T[0];
        for (int i = 1; i < _s.Length; i++)
            if (_s[i] >= s) return _s[i] <= _s[i - 1] ? T[i] : T[i - 1] + (T[i] - T[i - 1]) * (s - _s[i - 1]) / (_s[i] - _s[i - 1]);
        return T[^1];
    }

    public RampPose At(float s)
    {
        int i = 1;
        while (i < _s.Length - 1 && (_s[i] < s || Line[i] == Line[i - 1])) i++;
        var d = (Line[i] - Line[i - 1]).Normalized();
        return new RampPose(Line[i - 1] + d * Math.Clamp(s - _s[i - 1], 0, _s[i] - _s[i - 1]), Terminal.PlanMath.Atan2(d.X, d.Y));
    }

    /// <summary>Its line from one distance to another.</summary>
    public List<Vector2> Part(float from, float to)
    {
        var l = new List<Vector2> { At(from).At };
        for (int i = 0; i < _s.Length; i++) if (_s[i] > from + 0.5f && _s[i] < to - 0.5f) l.Add(Line[i]);
        l.Add(At(to).At);
        return l;
    }
}
