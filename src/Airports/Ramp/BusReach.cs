using System;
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
    private readonly List<(Vector2 At, List<RampPose[]> Stands)> _grounds = [];
    private readonly Dictionary<int, List<RampPose[]>> _asked = new();

    /// <param name="stands">Those that need a bus.</param>
    public BusReach(ServiceRoads roads, IEnumerable<SiteStand> stands)
    {
        _roads = roads;
        foreach (var hubs in stands.Select(s => ApronBuses.Hubs(s).ToArray()))
            if (Ground(hubs[0].At) is >= 0 and var i) _grounds[i].Stands.Add(hubs);
            else _grounds.Add((hubs[0].At, [hubs]));
    }

    private int Ground(Vector2 at) => _grounds.FindIndex(g => _roads.Line(g.At, at) != null);

    private bool Way(RampPose a, RampPose b)
    {
        if (_ways.TryGetValue((a, b), out bool had)) return had;
        return _ways[(a, b)] = (_roads.Way(Bus, a, b, 6, 8) ?? _roads.Way(Bus, a, b, 2, 3)) != null;
    }
    private bool Joined(RampPose p, RampPose[] hubs) => hubs.Any(h => Way(p, h)) && hubs.Any(h => Way(h, p));

    /// <summary>Whether a bus that stands so gets to those stands and comes from them.</summary>
    public bool Serves(RampPose p) => Ground(p.At) is >= 0 and var i && Asked(i) is { Count: > 0 } asked && asked.TrueForAll(h => Joined(p, h));

    /// <summary>One in the middle that others are joined with, and of those the furthest from all that were taken before.</summary>
    private List<RampPose[]> Asked(int ground)
    {
        if (_asked.TryGetValue(ground, out var had)) return had;
        var all = _grounds[ground].Stands;
        var middle = all.Aggregate(Vector2.Zero, (m, h) => m + h[0].At / all.Count);
        if (all.Count == 1) return _asked[ground] = [.. all];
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
            if (taken.Count > 1) return _asked[ground] = taken;
        }
        return _asked[ground] = [];
    }
}
