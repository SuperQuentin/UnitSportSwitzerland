using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The airside guard (#3006): when somebody has closed a taxiway or a runway a follow-me car drives there, asks them to leave, three times, and drives home:
/// a word, never a barrier. Whoever goes is thanked.
/// </summary>
public sealed partial class AirfieldPatrol
{
    /// <summary>From one word to the next, and how many, s: then it gives up.</summary>
    private const double Between = 13;
    private const int Words = 3;
    /// <summary>On the way to somebody whom aircraft wait for, m/s.</summary>
    private const float Fast = 20;
    private OffRoad? _off;

    /// <summary>The car that goes to a call; null where none gets there.</summary>
    /// <param name="others">What the cars do besides.</param>
    public ServiceRun? On(AirCall c, IReadOnlyList<ServiceRun> others)
    {
        if (c.Kind != AirCallKind.Blocked || Posts.Count == 0) return null;
        _off ??= new OffRoad(_roads);
        // beside them, out of the lane as far as may be: an aircraft goes past in the end
        var places = new List<(float Worth, RampPose At)>();
        foreach (float far in new[] { 9f, 13, 17 })
            for (int k = 0; k < 16; k++)
            {
                var at = new RampPose(c.At, RampPose.Wrap(k * MathF.Tau / 16)).Move(far).At;
                if (!_roads.Paved(at, ServiceReach.Runway)) continue;
                float lane = MathF.Min(_off.FromLane(at), 14);
                for (int h = 0; h < 8; h++)
                {
                    var p = new RampPose(at, RampPose.Wrap(h * MathF.Tau / 8));
                    if (OffRoad.Free(_roads, Car, p)) places.Add((far - 2 * lane + (_roads.Strips(at).Any() ? 10 : 0) + p.At.DistanceTo(Posts[0].At) * 0.05f, p));
                }
            }
        var cars = Enumerable.Range(0, Math.Max(1, Math.Min(Cars - 1, Posts.Count - 1))).Select(i => (Car: i, Free: others.Where(o => o.Vehicle == RampVehicle.FollowMe && o.Number == i).Select(o => o.Ends + 10).DefaultIfEmpty(double.NegativeInfinity).Max())).OrderBy(x => Math.Max(x.Free, c.Begins)).ThenBy(x => x.Car);
        foreach (var (car, free) in cars.Take(1))
            foreach (var (_, place) in places.OrderBy(p => p.Worth).ThenBy(p => p.At.At.X).ThenBy(p => p.At.Heading).Take(16))
            {
                if (_roads.Way(Car, Posts[car], place, 5, 5, ServiceReach.Runway, hurry: true, Fast) is not { } there || _roads.Way(Car, place, Posts[car], 5, 12, ServiceReach.Runway) is not { } home) continue;
                var run = new ServiceRun { Vehicle = RampVehicle.FollowMe, Number = car, For = FormattableString.Invariant($"call {c.Id}") };
                run.Legs.Add(new(Math.Max(free, c.Begins + 5), there, ServiceAct.Lead, ServiceAct.Lead));
                double at = run.Ends, gone = at + 2 + Words * Between;
                run.Legs.Add(new(c.Open ? gone : Math.Min(gone, Math.Max(at, c.Over) + 5), home, ServiceAct.Lead, ServiceAct.Wait));
                return run;
            }
        return null;
    }

    public bool OnRunway(Vector2 at) => _roads.Strips(at).Any() && _roads.Site.Runways.Any(r => SiteGeometry.Project(new SitePoint(at.X, at.Y), r.A.At, r.B.At).At.DistanceTo(new SitePoint(at.X, at.Y)) < r.Width / 2 + 8);
    /// <summary>Home from a place where a car has waited for nothing.</summary>
    public RampWay? Back(int car, RampPose from) => _roads.Way(Car, from, Posts[car], 5, 12, ServiceReach.Runway);

    /// <summary>What the car's driver says to them, and when.</summary>
    /// <param name="runway">Whether they stand on a runway.</param>
    public static List<(double At, string Text)> Says(AirCall c, ServiceRun run, bool runway)
    {
        double there = run.Legs[0].To + 2;
        string where = runway ? "a live runway" : "a live taxiway";
        var l = new List<(double, string)>
        {
            (there, $"Hello! This is {where}. Please leave it."),
            (there + Between, "Aircraft are waiting for you. Please move off to the side."),
            (there + 2 * Between, runway ? "Nobody can land while you stand here. Please go." : "They will have to go round you. Please go."),
        };
        if (c.Open) { l.Add((there + Words * Between - 2, "I have told the tower. Look out for yourself!")); return l; }
        l.RemoveAll(x => x.Item1 >= c.Over);
        if (l.Count > 0) l.Add((c.Over + 1, "Thank you. Have a good day!"));
        return l;
    }
}
