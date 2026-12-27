using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>Ways to a place beside the pavement and back (#3006): over the taxiways as far as they lead near it, the last piece over the grass.</summary>
public sealed class OffRoad
{
    private const float Step = 12;
    private readonly ServiceRoads _roads;
    /// <summary>The taxi lines, a place every few metres and where they lead.</summary>
    private readonly List<RampPose> _lanes = [];

    public OffRoad(ServiceRoads roads)
    {
        _roads = roads;
        var g = roads.Site.Taxi;
        foreach (var e in g.Edges)
        {
            if (e.Kind == TaxiEdgeKind.Runway) continue;
            var line = new List<SitePoint> { g.Nodes[e.A].At };
            line.AddRange(e.Via);
            line.Add(g.Nodes[e.B].At);
            for (int i = 1; i < line.Count; i++)
            {
                double all = line[i].DistanceTo(line[i - 1]);
                if (all < 0.5) continue;
                var from = ServiceRoads.Pose(line[i - 1], line[i - 1].HeadingTo(line[i]));
                for (float s = 0; s < all; s += Step) _lanes.Add(from.Move(s));
            }
        }
    }

    /// <summary>To the nearest taxi line, to a few metres.</summary>
    public float FromLane(Vector2 p)
    {
        float near = float.PositiveInfinity;
        foreach (var l in _lanes) near = MathF.Min(near, l.At.DistanceSquaredTo(p));
        return MathF.Sqrt(near);
    }

    public static bool Free(ServiceRoads roads, RampSize z, in RampPose p, float gap = 0.5f) => roads.Hits(new RampBox(p, z.Rear, z.Front, z.WidthMost), z.Height, gap) == null;

    private bool Clear(RampSize z, RampPose from, List<RampArc> arcs, ServiceReach reach)
    {
        foreach (var a in arcs)
        {
            for (float s = 0; s < a.Length; s += 2.5f)
            {
                var p = from.Drive(s, a.Bend);
                if (!Free(_roads, z, p) || reach != ServiceReach.Runway && _roads.Strips(p.At).Any()) return false;
            }
            from = from.Drive(a.Length, a.Bend);
        }
        return Free(_roads, z, from);
    }

    /// <summary>The shortest pieces between a taxi line and a place beside it, no two that leave it at nearly the same point.</summary>
    private IEnumerable<(RampPose Lane, List<RampArc> Arcs)> Across(RampSize z, RampPose place, bool to, ServiceReach reach)
    {
        var all = new List<(float Length, RampPose Lane, List<RampArc> Arcs)>();
        foreach (var l in _lanes)
        {
            if (l.At.DistanceSquaredTo(place.At) > 170 * 170 || !_roads.Paved(l.At, reach)) continue;
            foreach (var lane in new[] { l, l.Flipped() })
            {
                if ((to ? RampRouter.Onto(lane, place, z.Turn + 2) : RampRouter.Onto(place, lane, z.Turn + 2)) is not { } arcs) continue;
                float length = arcs.Sum(a => a.Length);
                if (length < 2.5f * l.At.DistanceTo(place.At) + 30) all.Add((length, lane, arcs));
            }
        }
        var had = new List<RampPose>();
        foreach (var (_, lane, arcs) in all.OrderBy(a => a.Length).ThenBy(a => a.Lane.At.X).ThenBy(a => a.Lane.Heading))
        {
            if (had.Exists(h => h.At.DistanceSquaredTo(lane.At) < 40 * 40 && MathF.Abs(RampPose.Wrap(h.Heading - lane.Heading)) < 1)) continue;
            if (!Clear(z, to ? lane : place, arcs, reach)) continue;
            had.Add(lane);
            yield return (lane, arcs);
            if (had.Count >= 6) yield break;
        }
    }

    public RampWay? To(RampSize z, RampPose from, RampPose place, float lead, ServiceReach reach, bool hurry, float speed = 0)
    {
        if (_roads.Paved(place.At, reach) && _roads.Way(z, from, place, lead, 5, reach, hurry, speed) is { } paved) return paved;
        foreach (var (lane, arcs) in Across(z, place, true, reach))
            if (_roads.Way(z, from, lane, lead, 5, reach, hurry, speed) is { } way)
                return new RampWay(from, RampRouter.Joined([.. way.Arcs, .. arcs]), speed > 0 ? speed : z.Speed, hurry);
        return null;
    }

    public RampWay? Back(RampSize z, RampPose place, RampPose to, float end, ServiceReach reach, float speed = 0)
    {
        if (_roads.Paved(place.At, reach) && _roads.Way(z, place, to, 5, end, reach, false, speed) is { } paved) return paved;
        foreach (var (lane, arcs) in Across(z, place, false, reach))
            if (_roads.Way(z, lane, to, 5, end, reach, false, speed) is { } way)
                return new RampWay(place, RampRouter.Joined([.. arcs, .. way.Arcs]), speed > 0 ? speed : z.Speed);
        return null;
    }
}
