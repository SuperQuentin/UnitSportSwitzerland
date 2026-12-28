using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Fleet;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// Whether a bus that stops somewhere serves the airport's stands (#3082): from a few of them, far apart, it gets there and back. The
/// nearest one alone says little: many a corner between parked aircraft is left one way only.
/// </summary>
internal sealed class BusReach
{
    private const int Most = 4;
    private static readonly RampSize Bus = RampKit.Of(RampVehicle.Bus);
    private readonly ServiceRoads _roads;
    private readonly Dictionary<(RampPose, RampPose), bool> _ways = new();
    /// <summary>The stands on ground that hangs together, by the lanes behind them; and those of them that are asked for.</summary>
    private readonly List<(Vector2 At, List<RampPose[]> Stands)> _grounds;
    private readonly ConcurrentDictionary<int, Lazy<List<RampPose[]>>> _asked;

    /// <param name="stands">Those that need a bus.</param>
    public BusReach(ServiceRoads roads, IEnumerable<SiteStand> stands)
    {
        (_roads, _grounds, _asked) = (roads, [], new());
        foreach (var hubs in stands.Select(s => ApronBuses.Hubs(s).ToArray()))
            if (Ground(hubs[0].At) is >= 0 and var i) _grounds[i].Stands.Add(hubs);
            else _grounds.Add((hubs[0].At, [hubs]));
    }

    /// <summary>The same for another worker, on a copy of the same roads: which stands are asked for is found once for all.</summary>
    public BusReach(ServiceRoads copy, BusReach o) => (_roads, _grounds, _asked) = (copy, o._grounds, o._asked);

    private int Ground(Vector2 at) => _grounds.FindIndex(g => _roads.Line(g.At, at) != null);

    private bool Way(RampPose a, RampPose b)
    {
        if (_ways.TryGetValue((a, b), out bool had)) return had;
        return _ways[(a, b)] = (_roads.Way(Bus, a, b, 6, 8) ?? _roads.Way(Bus, a, b, 2, 3)) != null;
    }
    private bool Joined(RampPose p, RampPose[] hubs) => hubs.Any(h => Way(p, h)) && hubs.Any(h => Way(h, p));

    /// <summary>Whether a bus that stands so gets to those stands and comes from them. The nearest is asked first: it takes all of them, and a no is found soonest where the way is short.</summary>
    public bool Serves(RampPose p) => Ground(p.At) is >= 0 and var i && Asked(i) is { Count: > 0 } asked && asked.OrderBy(h => h[0].At.DistanceSquaredTo(p.At)).All(h => Joined(p, h));

    /// <summary>One in the middle that others are joined with, and of those the furthest from all that were taken before.</summary>
    private List<RampPose[]> Asked(int ground) => _asked.GetOrAdd(ground, g => new(() => Choose(g))).Value;

    private List<RampPose[]> Choose(int ground)
    {
        var all = _grounds[ground].Stands;
        var middle = all.Aggregate(Vector2.Zero, (m, h) => m + h[0].At / all.Count);
        if (all.Count == 1) return [.. all];
        foreach (var first in all.OrderBy(h => (int)h[0].At.DistanceTo(middle)).Take(6))
        {
            var taken = new List<RampPose[]> { first };
            var left = all.Where(h => h != first).ToList();
            for (int tries = 0; tries < 10 && taken.Count < Most && left.Count > 0; tries++)
            {
                var next = left.MaxBy(h => (int)taken.Min(t => t[0].At.DistanceTo(h[0].At)))!;
                left.Remove(next);
                if (first.Any(h => Joined(h, next))) taken.Add(next);
            }
            if (taken.Count > 1) return taken;
        }
        return [];
    }
}
