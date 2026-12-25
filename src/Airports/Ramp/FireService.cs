using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Airfield;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// The airport's fire service (#2818): its engines in the bays of the station, a turnout to a runway's end once a day when the runway is
/// free, and now and then a salute of water over an aircraft. How many engines there are follows ICAO's categories.
/// </summary>
public sealed class FireService
{
    /// <summary>From the bell to the first wheel turning, s.</summary>
    public const double Turnout = 20;
    /// <summary>Within which the first engine is to be at any runway's end, s (ICAO annex 14: three minutes, two if possible).</summary>
    public const double Response = 180;
    /// <summary>Monitor on for so long at a drill.</summary>
    private const double Drill = 90;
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
            float pitch = MathF.Max(4.2f, (float)s.Width / s.Bays);
            // the middle bays first
            foreach (int i in Enumerable.Range(0, s.Bays))
                likely.Add((Math.Abs(2 * i - s.Bays + 1), front.Move(Engine.Rear + 1, (i - (s.Bays - 1) / 2f) * pitch)));
        }
        // one a station in turn, of the doors that an engine comes out of and gets to a runway from
        var goals = _site.Runways.Where(r => r.Surface == SiteSurface.Paved).OrderByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal).Take(1).SelectMany(r => new[] { AtEnd(r, r.A, 0), AtEnd(r, r.B, 0) }).ToList();
        foreach (var (_, door) in likely.OrderBy(l => l.Rank))
            if (Bays.Count < want && Enumerable.Range(0, 9).All(k => _roads.Hits(new RampBox(door.Move(k * 1.5f), Engine.Rear, Engine.Front, Engine.Width), Engine.Height, 0.35f) == null) &&
                (goals.Count == 0 || goals.Any(g => _roads.Way(Engine, door, g, 4, 10, ServiceReach.Runway, true) != null))) Bays.Add(door);
    }

    /// <summary>Behind its door.</summary>
    private const float Inside = 14;

    private RampWay? Out(int bay, RampPose to)
    {
        if (_ways.TryGetValue((bay, to, true), out var had)) return had;
        var way = _roads.Way(Engine, Bays[bay], to, 4, 10, ServiceReach.Runway, true);
        if (way == null) Why = _roads.Why;
        return _ways[(bay, to, true)] = way == null ? null : new RampWay(Bays[bay].Move(-Inside), RampRouter.Joined([new(Inside, 0, 1), .. way.Arcs]), Engine.Speed, true);
    }

    private RampWay? Home(int bay, RampPose from)
    {
        if (_ways.TryGetValue((bay, from, false), out var had)) return had;
        // in with its nose first, through another door where its own is hard to get into: behind them nobody sees it turn
        RampWay? way = null;
        foreach (int k in Enumerable.Range(0, Bays.Count).OrderBy(k => Math.Abs(k - bay)))
            if ((way = _roads.Way(Engine, from, Bays[k].Move(Engine.Front - Engine.Rear + 0.5f).Flipped(), 6, 6, ServiceReach.Runway, false, 9)) != null) break;
        if (way == null) Why = _roads.Why;
        return _ways[(bay, from, false)] = way == null ? null : new RampWay(from, RampRouter.Joined([.. way.Arcs, new(Inside + 1, 0, 1)]), 9);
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

    /// <summary>An outing of all engines to a runway's end, the bell at <paramref name="bell"/>.</summary>
    public List<ServiceRun> Turn(SiteRunway r, RunwayEnd end, double bell)
    {
        var plan = new ServicePlan();
        var goals = new List<(ServiceRun Run, RampPose At, int Bay)>();
        // the nearest to its door goes furthest: nobody has to pass
        for (int i = 0; i < Bays.Count; i++)
        {
            var at = AtEnd(r, end, Bays.Count - 1 - i);
            if (Out(i, at) is not { } way) continue;
            double t = plan.Free(RampVehicle.FireEngine, way, bell + Turnout + i * 4, 60, 30);
            if (double.IsNaN(t)) continue;
            var run = new ServiceRun { Vehicle = RampVehicle.FireEngine, Number = i, For = r.Id };
            run.Legs.Add(new(t, way, ServiceAct.Alarm, ServiceAct.Spray));
            plan.Runs.Add(run);
            goals.Add((run, at, i));
        }
        if (goals.Count == 0) return [];
        double done = goals.Max(g => g.Run.Ends) + Drill;
        // off in the order in which they stand
        foreach (var (run, at, bay) in Enumerable.Reverse(goals))
        {
            if (Home(bay, at) is not { } home) { plan.Runs.Remove(run); continue; }
            double t = plan.Free(RampVehicle.FireEngine, home, done, 0, 60, run);
            if (double.IsNaN(t)) t = done + 200;
            run.Legs.Add(new(t, home, ServiceAct.Wait, ServiceAct.Wait));
            done += 5;
        }
        return plan.Runs;
    }

    /// <summary>
    /// The day's drill: at an hour and to a runway's end that follow from the airport and the day; when no aircraft leaves the runway free
    /// long enough from then on, later that day, and at a busy airport in the early morning.
    /// </summary>
    /// <param name="midnight">When the day begins on the clock of <paramref name="uses"/>.</param>
    public List<ServiceRun> DrillOf(long day, double midnight, IReadOnlyList<RunwayUse> uses)
    {
        var ends = _site.Runways.Where(r => r.Surface == SiteSurface.Paved && r.Length > 600).OrderBy(r => r.Id, StringComparer.Ordinal).SelectMany(r => new[] { (R: r, E: r.A), (R: r, E: r.B) }).ToList();
        if (ends.Count == 0 || Bays.Count == 0) return [];
        int hash = FlightRules.Hash(FormattableString.Invariant($"drill {_site.Code} {day}"));
        for (int k = 0; k < ends.Count; k++)
        {
            var (r, e) = ends[(hash / 7 + k) % ends.Count];
            var runs = Turn(r, e, 0);
            if (runs.Count == 0) continue;
            double hour = 9 + hash % 480 / 60.0;
            foreach (var (from, most) in new[] { (hour, 4.0), (5.0, 1.0), (4.0, 1.0) })
                if (RunwayGaps.Delay(uses, runs.Select(x => x.Later(midnight + from * 3600)), _roads, most * 3600) is { } late)
                    return [.. runs.Select(x => x.Later(midnight + from * 3600 + late))];
        }
        return [];
    }

    // ---- the salute -----------------------------------------------------------------------------------

    /// <summary>One aircraft in so many is saluted.</summary>
    private const int Rare = 250;
    public static bool Salutes(string flight, bool people, AircraftCode size) => people && size >= AircraftCode.C && FlightRules.Hash("salute " + flight) % Rare == 0;

    /// <summary>
    /// Two engines, one on either side of a straight piece of an aircraft's way, their water meeting over it as it passes. Empty where there is no
    /// such place.
    /// </summary>
    public List<ServiceRun> Salute(string flight, TaxiTrack track, float span)
    {
        if (Bays.Count < 2) return [];
        float beside = span / 2 + 14;
        for (float s = track.Length * 0.35f; s < track.Length - 90; s += 25)
        {
            var (p, q) = (track.At(s), track.At(s + 60));
            if (s < 60 || MathF.Abs(RampPose.Wrap(p.Heading - q.Heading)) > 0.03f || MathF.Abs(RampPose.Wrap(p.Heading - track.At(s - 60).Heading)) > 0.03f || _roads.Strips(p.At).Any()) continue;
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
                double t = plan.Free(RampVehicle.FireEngine, way, passes - 150 - way.Seconds - i * 15, 200, 20);
                if (double.IsNaN(t) || t + way.Seconds > passes - 40) break;
                var run = new ServiceRun { Vehicle = RampVehicle.FireEngine, Number = bay, For = flight, Moment = passes };
                run.Legs.Add(new(t, way, ServiceAct.Wait, ServiceAct.Salute));
                plan.Runs.Add(run);
                double back = plan.Free(RampVehicle.FireEngine, home, passes + 60 + i * 20, 0, 60, run);
                if (double.IsNaN(back)) break;
                run.Legs.Add(new(back, home, ServiceAct.Wait, ServiceAct.Wait));
                runs.Add(run);
            }
            if (runs.Count == 2) return runs;
        }
        return [];
    }

    /// <summary>The water of a salute is on so long before and after the aircraft's nose is there, s.</summary>
    public const double Before = 35, After = 40;
}
