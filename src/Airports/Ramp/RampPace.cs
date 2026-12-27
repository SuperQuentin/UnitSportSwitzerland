using System;
using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Something a vehicle stops for: a round place in the vehicle's own plane.</summary>
/// <param name="Wide">An aircraft on the move: whoever is in its way already goes on out of it.</param>
public readonly record struct RampHurdle(Vector2 At, float Radius, bool Wide = false);

/// <summary>
/// A vehicle's own clock (#2818): behind the turnaround's by as long as somebody stood in its way. It catches up by driving a little faster and standing
/// less, so every peer has it in the same place again soon, though each looks at who is in the way by itself.
/// </summary>
public sealed class RampPace
{
    /// <summary>It waits so long, then it goes on, s: nobody shuts an apron by standing on it.</summary>
    public const double Patience = 90;
    private const double Brake = 0.7, Faster = 1.25, Shorter = 4;

    public double Lag { get; private set; }
    /// <summary>How fast its clock goes, 1: as planned.</summary>
    public double Rate { get; private set; } = 1;
    public double Held { get; private set; }
    private double _clear = 99;

    /// <summary>Its clock after <paramref name="dt"/> seconds more of the turnaround's, which is at <paramref name="t"/> now.</summary>
    /// <param name="next">When it sets out again, while it stands: it does not catch up beyond that at once.</param>
    public double Step(double t, double dt, bool drives, bool blocked, double next = double.PositiveInfinity)
    {
        if (!(dt > 0)) return t - Lag;
        // the clock jumped
        if (dt > 30) { Lag = 0; return t; }
        _clear = blocked ? 0 : _clear + dt;
        bool stops = drives && blocked && Held < Patience;
        if (drives && blocked) Held += dt;
        else if (_clear > 4) Held = 0;
        double want = stops ? 0 : Lag <= 0 ? 1 : drives ? Faster : Shorter;
        // it brakes and gathers speed; what stands is not seen to
        Rate = drives ? Rate < want ? Math.Min(want, Math.Min(Rate, Faster) + Brake * dt) : Math.Max(want, Rate - Brake * dt) : want;
        double had = t - dt - Lag, at = Math.Min(t, had + Rate * dt);
        if (!drives && at > next) at = Math.Max(had, Math.Min(t, next));
        Lag = t - at;
        if (Lag < 1e-6) Lag = 0;
        return t - Lag;
    }

    /// <summary>
    /// Whether it is time to look who is in the way: at the same moments of the clock on every peer, for what one of them sees a little sooner may let a
    /// lorry through that waits on another.
    /// </summary>
    public static bool Due(double now, ref long tick)
    {
        long at = (long)Math.Floor(now * 10);
        if (at == tick) return false;
        tick = at;
        return true;
    }

    /// <summary>How far ahead a vehicle looks at a speed: what it needs to stop, and a little, m.</summary>
    public static float Looks(float v) => 3 + v * 1.1f + v * v * 0.12f;

    /// <summary>Whether somebody is on the next metres of a way.</summary>
    public static bool Blocked(RampWay way, float s, float v, RampSize size, IReadOnlyList<RampHurdle> hurdles)
    {
        if (hurdles.Count == 0 || s >= way.Length) return false;
        float looks = Looks(v), reach = size.Length + looks + 2;
        var here = way.At(s);
        foreach (var h in hurdles)
        {
            if (h.At.DistanceSquaredTo(here.At) > (reach + h.Radius) * (reach + h.Radius)) continue;
            float gap = h.Wide ? h.Radius : h.Radius + 0.5f;
            if (h.Wide && Away(here, size, h.At) < gap) continue;
            float now = Away(here, size, h.At);
            for (float d = 1; d <= looks; d += 1)
            {
                float far = Away(way.At(Math.Min(way.Length, s + d)), size, h.At);
                // whoever it draws away from is not in its way
                if (far < gap && far < now - 0.05f) return true;
                if (s + d >= way.Length) break;
            }
        }
        return false;
    }

    /// <summary>From a vehicle's outline to a place, m; 0 inside.</summary>
    public static float Away(in RampPose p, RampSize z, Vector2 at)
    {
        var d = at - p.At;
        float along = d.Dot(p.Ahead), side = MathF.Abs(d.Dot(p.Right)) - z.Width / 2;
        float over = MathF.Max(along - z.Front, -z.Rear - along);
        return new Vector2(MathF.Max(0, over), MathF.Max(0, side)).Length();
    }
}
