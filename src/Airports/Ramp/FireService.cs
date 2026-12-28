using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The airport's fire service (#2818): its engines in the bays of the station, and now and then a salute of water over an aircraft. How many engines there
/// are follows ICAO's categories. When they drive out: <c>FireService.Calls.cs</c>.
/// </summary>
public sealed partial class FireService
{
    /// <summary>From the bell to the first wheel turning, s.</summary>
    public const double Turnout = 20;
    /// <summary>Within which the first engine is to be at any runway's end, s (ICAO annex 14: three minutes, two if possible).</summary>
    public const double Response = 180;
    private static readonly RampSize Engine = RampKit.Of(RampVehicle.FireEngine);

    private readonly ServiceRoads _roads;
    private readonly AirportSite _site;
    /// <summary>The bays with an engine: before its door, looking out.</summary>
    public readonly List<RampPose> Bays = [];
    private readonly Dictionary<(int, RampPose, bool), RampWay?> _ways = new();
    public string Why { get; private set; } = "";

    /// <summary>One engine, two from the size of an A319, three from a B767's.</summary>
    public static int Engines(AirportSite site)
    {
        var most = site.Stands.Where(s => s.Use is ApronUse.Passenger or ApronUse.Cargo).Select(s => s.Size).DefaultIfEmpty(AircraftCode.A).Max();
        return most >= AircraftCode.D ? 3 : most == AircraftCode.C ? 2 : 1;
    }

    public FireService(ServiceRoads roads, AirfieldPlan field)
    {
        (_roads, _site) = (roads, roads.Site);
        int want = Engines(_site);
        var likely = new List<(int Rank, RampPose Door)>();
        foreach (var s in field.FireStations)
        {
            var front = ServiceRoads.Pose(s.At, s.Heading);
            if (s.Building < 0) roads.Block(new RampBox(front.Move(-(float)s.Depth / 2 - 0.3f).At, front.Ahead, (float)s.Depth / 2, (float)s.Width / 2));
            roads.Join(front, (float)s.Width / 2);
            float pitch = (float)s.Pitch;
            // the middle bays first
            foreach (int i in Enumerable.Range(0, s.Bays))
            {
                var door = front.Move(Engine.Rear + 1, (i - (s.Bays - 1) / 2f) * pitch);
                likely.Add((Math.Abs(2 * i - s.Bays + 1), door));
                _inside[door] = s.Building < 0 ? 14 : Nose;
            }
        }
        // one a station in turn, of the doors that an engine comes out of and gets to a runway from
        var goals = _site.Runways.Where(r => r.Surface == SiteSurface.Paved).OrderByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal).Take(1).SelectMany(r => new[] { AtEnd(r, r.A, 0), AtEnd(r, r.B, 0) }).ToList();
        foreach (var (_, door) in likely.OrderBy(l => l.Rank))
            if (Bays.Count < want && Enumerable.Range(0, 9).All(k => _roads.Hits(new RampBox(door.Move(k * 1.5f), Engine.Rear, Engine.Front, Engine.Width), Engine.Height, 0.35f) == null) &&
                (goals.Count == 0 || goals.Any(g => _roads.Way(Engine, door, g, 4, 10, ServiceReach.Runway, true) != null))) Bays.Add(door);
    }

    /// <summary>How far behind the place before its door an engine stands: in a hall of the airport's own; in a mapped building, which has no inside, its nose is out by a metre.</summary>
    private static readonly float Nose = Engine.Front + Engine.Rear;
    private readonly Dictionary<RampPose, float> _inside = new();
    /// <summary>Where an engine stands when nobody needs it.</summary>
    public RampPose Home(int bay) => Bays[bay].Move(-_inside[Bays[bay]]);

    private RampWay? Out(int bay, RampPose to)
    {
        if (_ways.TryGetValue((bay, to, true), out var had)) return had;
        var way = _roads.Way(Engine, Bays[bay], to, 4, 10, ServiceReach.Runway, true);
        if (way == null) Why = _roads.Why;
        return _ways[(bay, to, true)] = way == null ? null : new RampWay(Home(bay), RampRouter.Joined([new(_inside[Bays[bay]], 0, 1), .. way.Arcs]), Engine.Speed, true);
    }

    private RampWay? Home(int bay, RampPose from)
    {
        if (_ways.TryGetValue((bay, from, false), out var had)) return had;
        var way = In(bay, (to, end) => _roads.Way(Engine, from, to, 6, end, ServiceReach.Runway, false, Slow));
        if (way == null) Why = _roads.Why;
        return _ways[(bay, from, false)] = way;
    }

    /// <summary>On the way back nobody hurries, m/s.</summary>
    private const float Slow = 11;

    /// <summary>
    /// Home by a way to its door: past the doors and backwards in, ready for the next time; where the forecourt has no room for that, nose first through its
    /// door or another, and it stands the other way round until it is called.
    /// </summary>
    /// <param name="way">A way to a pose, the last metres straight.</param>
    private RampWay? In(int bay, Func<RampPose, float, RampWay?> way)
    {
        var door = Bays[bay];
        float turn = Engine.Turn + 1, quarter = turn * MathF.PI / 2;
        foreach (float ahead in new[] { 1f, 5, 9 })
            foreach (int side in new[] { 1, -1 })
            {
                var from = door.Move(ahead).Drive(quarter, side / turn);
                if (!Enumerable.Range(0, 9).All(k => OffRoad.Free(_roads, Engine, door.Move(ahead).Drive(quarter * k / 8, side / turn), 0.3f)) || way(from, 6) is not { } there) continue;
                return new RampWay(there.Start, RampRouter.Joined([.. there.Arcs, new(quarter, side / turn, -1), new(ahead + _inside[door], 0, -1)]), Slow);
            }
        foreach (int k in Enumerable.Range(0, Bays.Count).OrderBy(k => Math.Abs(k - bay)))
            if (way(Bays[k].Move(Engine.Front - Engine.Rear + 0.5f).Flipped(), 6) is { } nose)
                return new RampWay(nose.Start, RampRouter.Joined([.. nose.Arcs, new(_inside[Bays[k]] + 0.5f, 0, 1)]), Slow);
        return null;
    }

    /// <summary>Where the engines stand at a runway's end: one behind the other beside its middle, looking down the runway.</summary>
    private static RampPose AtEnd(SiteRunway r, RunwayEnd end, int i)
    {
        var other = end == r.A ? r.B : r.A;
        return ServiceRoads.Pose(end.At, end.At.HeadingTo(other.At)).Move(70 + 24 * i, (float)Math.Min(8, r.Width / 5) * (i % 2 == 0 ? 1 : -1));
    }

    /// <summary>How long the first engine takes to a runway's end from the bell on; null: it does not get there.</summary>
    public double? To(SiteRunway r, RunwayEnd end) =>
        Enumerable.Range(0, Bays.Count).Select(b => Out(b, AtEnd(r, end, 0))).Where(w => w != null).Select(w => (double?)(Turnout + w!.Seconds)).Min();

    // ---- the salute -----------------------------------------------------------------------------------

    /// <summary>One aircraft in so many is saluted.</summary>
    private static int Rare = 250;
    public static bool Salutes(string flight, bool people, AircraftCode size) => people && size >= AircraftCode.C && FlightRules.Hash("salute " + flight) % Rare == 0;

    /// <summary>
    /// Two engines, one on either side of a straight piece of an aircraft's way, their water meeting over it as it passes. Empty where there is no
    /// such place, or none that they get to in time from <paramref name="now"/>.
    /// </summary>
    public List<ServiceRun> Salute(string flight, TaxiTrack track, float span, double now = double.NegativeInfinity)
    {
        if (Bays.Count < 2) return [];
        float beside = span / 2 + 14;
        for (float s = track.Length * 0.35f; s < track.Length - 90; s += 25)
        {
            var (p, q) = (track.At(s), track.At(s + 60));
            if (s < 60 || _roads.Strips(p.At).Any()) continue;
            // straight: by where it is and not by how it points there, for a way comes in steps of a quarter of a metre
            var (come, go) = (p.At - track.At(s - 60).At, q.At - p.At);
            if (come.Length() < 58 || go.Length() < 58 || MathF.Abs(RampPose.Wrap(PlanMath.Atan2(come.X, come.Y) - PlanMath.Atan2(go.X, go.Y))) > 0.03f) continue;
            p = new RampPose(p.At, PlanMath.Atan2(q.At.X - track.At(s - 60).At.X, q.At.Y - track.At(s - 60).At.Y));
            var runs = new List<ServiceRun>();
            var plan = new ServicePlan();
            var sent = new HashSet<int>();
            double passes = track.When(s);
            for (int i = 0; i < 2; i++)
            {
                // looking at the aircraft's way, its front as far from the wing's tip as the water carries
                var there = p.Move(0, (i == 0 ? 1 : -1) * (beside + Engine.Front));
                there = new RampPose(there.At, RampPose.Wrap(p.Heading + (i == 0 ? -1 : 1) * MathF.PI / 2));
                if (_roads.Hits(new RampBox(there, Engine.Rear, Engine.Front, Engine.Width), Engine.Height, 0.5f) != null || !_roads.Paved(there.At)) break;
                int bay = Enumerable.Range(0, Bays.Count).FirstOrDefault(b => !sent.Contains(b) && Out(b, there) != null && Home(b, there) != null, -1);
                if (bay < 0) break;
                sent.Add(bay);
                var (way, home) = (Out(bay, there)!, Home(bay, there)!);
                double t = plan.Free(RampVehicle.FireEngine, way, Math.Max(now + 5 + i * 5, passes - 150 - way.Seconds - i * 15), 200, 20);
                if (double.IsNaN(t) || t + way.Seconds > passes - 15) break;
                var run = new ServiceRun { Vehicle = RampVehicle.FireEngine, Number = bay, For = flight, Moment = passes };
                run.Legs.Add(new(t, way, ServiceAct.Wait, ServiceAct.Salute));
                plan.Runs.Add(run);
                double back = plan.Free(RampVehicle.FireEngine, home, passes + 60 + i * 20, 0, 60, run);
                if (double.IsNaN(back)) break;
                run.Legs.Add(new(back, home, ServiceAct.Wait, ServiceAct.Wait));
                runs.Add(run);
            }
            if (runs.Count == 2 && !Crosses(runs, track, span)) return runs;
        }
        return [];
    }

    /// <summary>Whether one of them would be before the aircraft on its way there or back.</summary>
    private static bool Crosses(List<ServiceRun> runs, TaxiTrack track, float span)
    {
        for (double t = Math.Max(track.T[0], runs.Min(r => r.Begins)); t <= track.T[^1]; t += 1)
        {
            var wings = new RampBox(track.At(track.After(t)), span, 25, span);
            foreach (var r in runs) if (r.Box(t) is { } b && b.Touches(wings, 2)) return true;
        }
        return false;
    }

    /// <summary>The water of a salute is on so long before and after the aircraft's nose is there, s.</summary>
    public const double Before = 35, After = 40;
}
