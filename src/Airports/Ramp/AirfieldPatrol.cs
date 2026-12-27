using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>An aircraft that comes in, for the follow-me car.</summary>
public sealed record FollowVisit(string Flight, TaxiTrack Track, ApronUse Use);

/// <summary>
/// The airport's two kinds of cars out on the field (#2818): the follow-me car that drives before some of the aircraft that come in, and
/// the bird control's, which drives along the runways between two movements, looks at them, and scares birds beside them.
/// </summary>
public sealed class AirfieldPatrol
{
    private static readonly RampSize Car = RampKit.Of(RampVehicle.FollowMe);
    /// <summary>Between the car and the nose wheel behind it, m.</summary>
    public const float Lead = 45;
    private readonly ServiceRoads _roads;
    private readonly AirportSite _site;
    /// <summary>Where they wait: the last one is the bird control's.</summary>
    public readonly List<RampPose> Posts = [];
    private const int Cars = 3;

    /// <param name="near">What they wait near: the fire station, the tower.</param>
    public AirfieldPatrol(ServiceRoads roads, RampPose near, IReadOnlyList<RampBox> taken)
    {
        (_roads, _site) = (roads, roads.Site);
        var hub = Ends().Select(e => e.Pose).FirstOrDefault();
        if (_site.Runways.Count == 0) return;
        Posts.AddRange(ServicePark.Rows(roads, Car, near.At, [near.Heading, .. _site.Stands.Select(s => ServiceRoads.Pose(s.At, s.Heading).Heading).Take(2)], Cars, taken, hub, ServiceReach.Runway));
    }

    // ---- follow me ------------------------------------------------------------------------------------

    /// <summary>Whoever is not at home here is led in: visitors to the general aviation's stands, and one airliner in eight.</summary>
    public static bool Follows(FollowVisit v) => v.Use == ApronUse.General || FlightRules.Hash("follow " + v.Flight) % 8 == 0;

    public ServicePlan Follow(IEnumerable<FollowVisit> visits)
    {
        var plan = new ServicePlan();
        int cars = Math.Min(Cars - 1, Posts.Count);
        var free = new double[Math.Max(0, cars)];
        Array.Fill(free, double.NegativeInfinity);
        foreach (var v in visits.Where(Follows).OrderBy(v => v.Track.T[0]).ThenBy(v => v.Flight, StringComparer.Ordinal))
            for (int c = 0; c < cars; c++)
            {
                if (Led(plan, v, c, free[c]) is not { } run) continue;
                plan.Runs.Add(run);
                free[c] = run.Ends + 20;
                break;
            }
        return plan;
    }

    private ServiceRun? Led(ServicePlan plan, FollowVisit v, int car, double free)
    {
        var track = v.Track;
        // out of the runway's strip it waits for it
        float join = -1;
        for (float s = 0; s < track.Length - 150; s += 10)
            if (!_roads.Strips(track.At(s).At).Any() && !_roads.Strips(track.At(s + Lead).At).Any()) { join = s + Lead; break; }
        if (join < 0) return null;
        // it lets it go where it turns into its stand
        float last = track.Length - 35;
        float into = track.At(track.Length - 1).Heading;
        while (last > join + 60 && MathF.Abs(RampPose.Wrap(track.At(last).Heading - into)) < 0.35f) last -= 5;
        if (last <= join + 60) last = track.Length - 90;
        if (last <= join + 60) return null;
        foreach (float ends in new[] { last, last - 20, last - 45, last - 70 })
        {
            if (ends < join + 60 || ServiceRoads.Follow(Car, track.Part(join, ends)) is not { } along) continue;
            var (waits, leaves) = (along.Start, along.End);
            if (_roads.Way(Car, Posts[car], waits, 5, 10, ServiceReach.Runway) is not { } out_) return null;
            if (_roads.Way(Car, leaves, Posts[car], 4, 12, ServiceReach.Runway) is not { } home) continue;
            // off when the aircraft has come up to it
            double moves = track.When(join - Lead), arrives = moves - 40;
            double go = arrives - out_.Seconds;
            if (go < free) return null;
            var at = new List<double> { 0 };
            var far = new List<float> { 0 };
            float scale = along.Length / MathF.Max(1, ends - join);
            for (double t = moves + 1; ; t += 1)
            {
                float s = Math.Clamp((track.After(t) + Lead - join) * scale, 0, along.Length);
                at.Add(t - moves);
                far.Add(s);
                if (s >= along.Length || t > track.T[^1] + 5) break;
            }
            if (far[^1] < along.Length - 0.5f) return null;
            var run = new ServiceRun { Vehicle = RampVehicle.FollowMe, Number = car, For = v.Flight };
            run.Legs.Add(new(go, out_, ServiceAct.Wait, ServiceAct.Lead));
            run.Legs.Add(new(moves, along, ServiceAct.Lead, ServiceAct.Lead, new ServicePace([.. at], [.. far])));
            run.Legs.Add(new(run.Ends, home, ServiceAct.Wait, ServiceAct.Wait));
            return run;
        }
        return null;
    }

    // ---- birds ----------------------------------------------------------------------------------------

    /// <summary>The places on runways where a taxiway joins, looking along it either way.</summary>
    private IEnumerable<(SiteRunway Runway, float Along, RampPose Pose)> Ends()
    {
        foreach (var r in _site.Runways.OrderByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            var from = ServiceRoads.Pose(r.A.At, r.A.At.HeadingTo(r.B.At));
            foreach (float s in Joints(_site, r)) yield return (r, s, from.Move(s));
        }
    }

    /// <summary>How far along a runway from its end A the taxiways join it, no two within 150 m.</summary>
    public static List<float> Joints(AirportSite site, SiteRunway r)
    {
        var u = (r.B.At - r.A.At) * (1 / Math.Max(1, r.Length));
        var all = site.Taxi.Nodes.Where(n => n.Kind == TaxiNodeKind.Runway && n.Runway == r.Id).Select(n => (float)Math.Round(SiteGeometry.Dot(n.At - r.A.At, u), 1)).Where(s => s >= -5 && s <= r.Length + 5).OrderBy(s => s).ToList();
        var some = new List<float>();
        foreach (float s in all) if (some.Count == 0 || s - some[^1] > 150) some.Add(s);
        return some;
    }

    /// <summary>
    /// The day's rounds between sunrise and sunset, one about every hour and a half: each along a piece of a runway as long as the time between two
    /// movements allows, the pieces in turn, then a stop beside the runway to scare birds.
    /// </summary>
    public List<ServiceRun> Birds(long day, double sunrise, double sunset, IReadOnlyList<RunwayUse> uses)
    {
        var runs = new List<ServiceRun>();
        if (Posts.Count == 0) return runs;
        var post = Posts[^1];
        var pieces = new List<(SiteRunway R, float A, float B)>();
        foreach (var r in _site.Runways.Where(r => r.Surface == SiteSurface.Paved).OrderByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal))
        {
            var j = Joints(_site, r);
            // the whole of a runway, its halves; where there is less time from one taxiway to the next
            for (int step = j.Count - 1; step >= 1; step = step == 1 ? 0 : Math.Max(1, step / 2))
                for (int a = 0; a + step < j.Count; a += step) if (j[a + step] - j[a] > 250) pieces.Add((r, j[a], j[a + step]));
        }
        if (pieces.Count == 0) return runs;
        int hash = FlightRules.Hash(FormattableString.Invariant($"birds {_site.Code} {day}")), next = 0;
        var made = new Dictionary<int, ServiceRun?>();
        double free = 0;
        for (double t = sunrise + hash % 1200; t < sunset; t += 5400)
        {
            for (int k = 0; k < pieces.Count; k++)
            {
                int i = (next + k) % pieces.Count;
                if (!made.TryGetValue(i, out var round)) made[i] = round = Round(post, pieces[i].R, pieces[i].A, pieces[i].B);
                if (round == null) continue;
                double begins = Math.Max(t, free);
                if (RunwayGaps.Delay(uses, [round.Later(begins)], _roads, 1500) is not { } late) continue;
                runs.Add(round.Later(begins + late));
                free = runs[^1].Ends + 60;
                next = i + 1;
                break;
            }
        }
        return runs;
    }

    private ServiceRun? Round(RampPose post, SiteRunway r, float a, float b)
    {
        var size = RampKit.Of(RampVehicle.BirdCar);
        var from = ServiceRoads.Pose(r.A.At, r.A.At.HeadingTo(r.B.At));
        var (on, off) = (from.Move(Math.Min(a + 25, b - 120), 5), from.Move(b - 45, 5));
        if (_roads.Way(size, post, on, 5, 8, ServiceReach.Runway) is not { } out_ || _roads.Way(size, off, post, 6, 12, ServiceReach.Runway) is not { } home) return null;
        var run = new ServiceRun { Vehicle = RampVehicle.BirdCar, Number = 0, For = r.Id };
        run.Legs.Add(new(0, out_, ServiceAct.Wait, ServiceAct.Watch));
        run.Legs.Add(new(run.Ends + 2, new RampWay(on, [new(on.At.DistanceTo(off.At), 0, 1)], size.Speed), ServiceAct.Watch, ServiceAct.Watch));
        // on the way home the first place clear of the strip: there it stops
        float stop = -1;
        for (float s = 20; s < home.Length - 20; s += 5) if (!_roads.Strips(home.At(s).At).Any()) { stop = s; break; }
        double at = run.Ends + 1;
        if (stop < 0) run.Legs.Add(new(at, home, ServiceAct.Wait, ServiceAct.Wait));
        else
        {
            var (first, second) = Cut(home, stop, size.Speed);
            run.Legs.Add(new(at, first, ServiceAct.Watch, ServiceAct.Scare));
            run.Legs.Add(new(run.Ends + 45, second, ServiceAct.Wait, ServiceAct.Wait));
        }
        return run;
    }

    /// <summary>A way in two, with a stop between.</summary>
    internal static (RampWay, RampWay) Cut(RampWay way, float at, float speed)
    {
        var (a, b) = (new List<RampArc>(), new List<RampArc>());
        float s = 0;
        foreach (var arc in way.Arcs)
        {
            float first = Math.Clamp(at - s, 0, arc.Length);
            if (first > 0.001f) a.Add(arc with { Length = first });
            if (arc.Length - first > 0.001f) b.Add(arc with { Length = arc.Length - first });
            s += arc.Length;
        }
        var one = new RampWay(way.Start, a, speed);
        return (one, new RampWay(one.End, b, speed));
    }
}
