using System;
using System.Collections.Generic;

namespace UnitSport.Npc.Talk;

/// <summary>
/// Which NPCs get their greeting prepared (#2345): the one or two nearest within <see cref="RangeM"/> that a player has stayed near for
/// <see cref="Dwell"/> seconds, not while the player is going faster than <see cref="MaxSpeed"/> (a car passing every giver on the road),
/// and no more than <see cref="MaxWarm"/> NPCs warm for one player. Plain C#, fed once a second by the game.
/// </summary>
public sealed class TalkPlanner
{
    public const double RangeM = 50, Dwell = 1.2, MaxSpeed = 6;
    public const int PerPlayer = 2, MaxWarm = 3;

    private readonly Dictionary<(long, string), double> _since = [];
    private readonly List<(long, string)> _gone = [];
    private readonly HashSet<(long, string)> _seen = [];

    /// <summary>The NPCs to prepare now for <paramref name="peer"/>. <paramref name="near"/> are the NPCs within range with their distance, any order; <paramref name="warm"/> how many are warm for this player already.</summary>
    public List<string> Plan(long peer, double now, double speed, IReadOnlyList<(string Npc, double Distance)> near, int warm)
    {
        var plan = new List<string>();
        var sorted = new List<(string Npc, double Distance)>(near);
        sorted.Sort((a, b) => a.Distance.CompareTo(b.Distance));
        _seen.Clear();
        int taken = 0;
        foreach (var (npc, distance) in sorted)
        {
            if (distance > RangeM || taken >= PerPlayer) break;
            taken++;
            var key = (peer, npc);
            _seen.Add(key);
            if (!_since.TryGetValue(key, out double since)) { _since[key] = now; continue; }
            if (now - since < Dwell || speed > MaxSpeed || warm + plan.Count >= MaxWarm) continue;
            plan.Add(npc);
        }
        // whoever is no longer one of the two nearest starts again when it comes back
        _gone.Clear();
        foreach (var key in _since.Keys) if (key.Item1 == peer && !_seen.Contains(key)) _gone.Add(key);
        foreach (var key in _gone) _since.Remove(key);
        return plan;
    }

    public void PeerGone(long peer)
    {
        foreach (var key in new List<(long, string)>(_since.Keys)) if (key.Item1 == peer) _since.Remove(key);
    }
}
