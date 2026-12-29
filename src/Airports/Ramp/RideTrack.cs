using System.Collections.Generic;
using Godot;

namespace UnitSport.Airports.Ramp;

/// <summary>
/// Where somebody stood in a bus, second by second of the bus's own clock: what they say of themselves against what another peer saw (#3183).
/// Riders stagger as it brakes and turns, up to 1 m/s, and are seen a moment late (seconds, on a PC whose games stand still): only while they
/// stood still do the two have to be the same place, and then to the centimetre. A game that itself stood still round such a moment (a gap in
/// its track: up to 10 s with two clients on a PC short of memory) said or saw nothing then, so that moment does not count.
/// </summary>
public sealed class RideTrack
{
    public readonly record struct Spot(double T, Vector2 At);

    /// <summary>Still so long before a moment, and after it, s; still is within so much, m.</summary>
    public const double Before = 2, After = 1;
    public const float Slack = 0.03f;
    /// <summary>A game that took longer than this between two frames stood still, s.</summary>
    public const double Gap = 0.5;
    private const double Every = 0.1;
    private readonly List<Spot> _all = [];

    public IReadOnlyList<Spot> All => _all;

    public void Add(double t, Vector2 at)
    {
        if (_all.Count == 0 || t >= _all[^1].T + Every) _all.Add(new Spot(t, at));
    }

    /// <summary>At most so many moments, spread over the ride, round which they stood still.</summary>
    public List<Spot> Still(int most)
    {
        var found = new List<Spot>();
        if (_all.Count == 0) return found;
        for (double t = _all[0].T + Before; t + After <= _all[^1].T; t += 1)
        {
            Vector2? at = null;
            bool still = Whole(t);
            foreach (var s in _all)
            {
                if (s.T < t - Before || s.T > t + After) continue;
                at ??= s.At;
                if (s.At.DistanceTo(at.Value) > Slack) { still = false; break; }
            }
            if (still && at is { } its) found.Add(new Spot(t, its));
        }
        if (found.Count <= most) return found;
        var spread = new List<Spot>(most);
        for (int i = 0; i < most; i++) spread.Add(found[most == 1 ? 0 : (int)((long)i * (found.Count - 1) / (most - 1))]);
        return spread;
    }

    /// <summary>Whether this game ran on all the while round moment <paramref name="t"/>.</summary>
    private bool Whole(double t)
    {
        double last = double.NegativeInfinity;
        foreach (var s in _all)
        {
            if (s.T >= t - Before && s.T - last > Gap && last > double.NegativeInfinity) return false;
            last = s.T;
            if (s.T >= t + After) return true;
        }
        return last > t + After - Gap;
    }

    /// <summary>How far off this, what was seen, is at worst from the moments they stood still, m, which that was, and how many of those were seen.</summary>
    public (int Seen, float Worst, double WorstAt) Against(IReadOnlyList<Spot> still)
    {
        int seen = 0;
        float worst = 0;
        double worstAt = 0;
        foreach (var s in still)
        {
            if (!Whole(s.T)) continue;
            Spot? at = null;
            // (the latest: what stood still may have come only now)
            foreach (var mine in _all) if (mine.T >= s.T && mine.T <= s.T + After) at = mine;
            if (at is not { } there) continue;
            seen++;
            float off = there.At.DistanceTo(s.At);
            if (off > worst) (worst, worstAt) = (off, s.T);
        }
        return (seen, worst, worstAt);
    }
}
