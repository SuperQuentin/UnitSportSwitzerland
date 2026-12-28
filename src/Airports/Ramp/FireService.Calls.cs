using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>
/// When the engines drive out (#3006): some times a day, by the clock, one of them or all to a place beside a runway; to wait there for an aircraft that comes
/// in with something wrong; and to a wreck, which they put out. Beside a runway they stand outside its strip and off the taxi lines, so nobody has to wait for them.
/// </summary>
public sealed partial class FireService
{
    /// <summary>How long they stay at the least and at the most, s: at a wreck, and where they wait for an aircraft.</summary>
    private const double StayLeast = 30, StayMost = 300, WaitMost = 1200;
    /// <summary>From their front to a wreck, m.</summary>
    private const float FromWreck = 17;
    /// <summary>From a taxi line to where they wait: the widest wing goes past, m.</summary>
    private const float FromLane = 38;
    /// <summary>A place reached within this is not looked for any better, s.</summary>
    private const float Soon = 170;

    private OffRoad? _off;
    private OffRoad Off => _off ??= new OffRoad(_roads);

    // ---- places ---------------------------------------------------------------------------------------

    private readonly Dictionary<(string, string), List<RampPose>> _waits = new();

    /// <summary>Where they wait for an aircraft that lands at a runway's end: beside it, one behind the other, looking the way it rolls. The first of them only so far as an engine gets there.</summary>
    public List<RampPose> Waits(SiteRunway r, RunwayEnd end)
    {
        if (_waits.TryGetValue((r.Id, end.Designator), out var had)) return had;
        var other = end == r.A ? r.B : r.A;
        var from = ServiceRoads.Pose(end.At, end.At.HeadingTo(other.At));
        var home = Bays.Count > 0 ? Bays[0].At : from.At;
        // the side of the station, about where it touches down
        var spots = new List<(float Worth, RampPose At)>();
        for (float s = 150; s < Math.Min(r.Length - 100, 1800); s += 50)
            for (int side = -1; side <= 1; side += 2)
                for (float off = 88; off <= 148; off += 15)
                {
                    var p = from.Move(s, side * off);
                    if (Stands(p)) spots.Add((MathF.Abs(s - 450) * 0.5f + off + p.At.DistanceTo(home) * 0.3f, p));
                }
        // the first that is soon reached; else, of those looked at, the one that is reached first
        (float Takes, RampPose At)? best = null;
        int looked = 0;
        foreach (var (_, p) in spots.OrderBy(s => s.Worth).ThenBy(s => s.At.At.X))
        {
            if (best is { Takes: < Soon } || looked >= 16) break;
            if (best is { } b && b.At.At.DistanceTo(p.At) < 120) continue;
            looked++;
            if (Out(0, p, ServiceReach.Apron) is { } way && way.Seconds < (best?.Takes ?? float.PositiveInfinity) && Back(0, p, ServiceReach.Apron) != null) best = (way.Seconds, p);
        }
        var row = new List<RampPose>();
        if (best is { } found) for (int i = 0; i < Bays.Count && Stands(found.At.Move(-17 * i)); i++) row.Add(found.At.Move(-17 * i));
        return _waits[(r.Id, end.Designator)] = row;
    }

    private bool Stands(RampPose p) => !_roads.Strips(p.At).Any() && !_roads.Strips(p.Move(Engine.Front).At).Any() && OffRoad.Free(_roads, Engine, p, 3) && Off.FromLane(p.At) > FromLane && Off.FromLane(p.At) < 140;

    /// <summary>Where they stand round a wreck, looking at it, the nearest to the station first.</summary>
    private List<RampPose> Round(Vector2 at)
    {
        var l = new List<(float Far, RampPose P)>();
        foreach (float far in new[] { FromWreck, FromWreck + 7 })
            for (int k = 0; k < 16; k++)
            {
                float h = RampPose.Wrap(k * MathF.Tau / 16);
                var p = new RampPose(at, h).Move(-far - Engine.Front);
                if (OffRoad.Free(_roads, Engine, p)) l.Add((p.At.DistanceTo(Bays[0].At) + (far > FromWreck ? 25 : 0) + (_roads.Paved(p.At, ServiceReach.Runway) ? 0 : 60), p));
            }
        return [.. l.OrderBy(x => x.Far).ThenBy(x => x.P.Heading).Select(x => x.P)];
    }

    // ---- ways -----------------------------------------------------------------------------------------

    private readonly Dictionary<(int, RampPose, ServiceReach, bool), RampWay?> _off_ = new();

    private RampWay? Out(int bay, RampPose to, ServiceReach reach)
    {
        if (_off_.TryGetValue((bay, to, reach, true), out var had)) return had;
        var way = Off.To(Engine, Bays[bay], to, 4, reach, hurry: true);
        return _off_[(bay, to, reach, true)] = way == null ? null : new RampWay(Home(bay), RampRouter.Joined([new(_inside[Bays[bay]], 0, 1), .. way.Arcs]), Engine.Speed, true);
    }

    private RampWay? Back(int bay, RampPose from, ServiceReach reach) =>
        _off_.TryGetValue((bay, from, reach, false), out var had) ? had : _off_[(bay, from, reach, false)] = In(bay, (to, end) => Off.Back(Engine, from, to, end, reach, Slow));

    // ---- outings --------------------------------------------------------------------------------------

    /// <summary>
    /// Some engines out to places and back; the bell at <paramref name="bell"/>, and they leave at <paramref name="leaves"/> of when the first of them is there.
    /// An engine that is out already goes once it is back; one that finds no way stays at home.
    /// </summary>
    private List<ServiceRun> Send(string what, IReadOnlyList<RampPose> places, IReadOnlyList<int> engines, double bell, Func<double, double> leaves, ServiceReach reach, ServiceAct on, ServiceAct then, float water, IReadOnlyList<ServiceRun> others)
    {
        var plan = new ServicePlan();
        plan.Runs.AddRange(others);
        var goals = new List<(ServiceRun Run, RampWay Home)>();
        var taken = new List<RampBox>();
        int next = 0;
        foreach (int bay in engines)
        {
            double free = bell + Turnout + goals.Count * 4;
            // out already, or before it would be back; what it does later in the day is no reason to wait
            foreach (var o in others.Where(o => o.Vehicle == RampVehicle.FireEngine && o.Number == bay).OrderBy(o => o.Begins)) if (o.Begins < free + Outing) free = Math.Max(free, o.Ends + 10);
            for (int tries = 0; next < places.Count && tries < 8; next++, tries++)
            {
                var place = places[next];
                var box = new RampBox(place, Engine.Rear, Engine.Front, Engine.Width);
                if (taken.Exists(t => t.Touches(box, 1.5f)) || Out(bay, place, reach) is not { } way || Through(way, taken) || Back(bay, place, reach) is not { } home) continue;
                double t = plan.Free(RampVehicle.FireEngine, way, free, 30, 30);
                if (double.IsNaN(t)) t = free;
                var run = new ServiceRun { Vehicle = RampVehicle.FireEngine, Number = bay, For = what, Throw = water };
                run.Legs.Add(new(t, way, on, then));
                plan.Runs.Add(run);
                goals.Add((run, home));
                taken.Add(box);
                next++;
                break;
            }
        }
        if (goals.Count == 0) return [];
        double done = leaves(goals.Min(g => g.Run.Legs[0].To));
        // whoever does not have to pass another one first
        var left = goals.ToList();
        while (left.Count > 0)
        {
            int i = Math.Max(0, left.FindIndex(g => !Through(g.Home, [.. left.Where(o => o.Run != g.Run).Select(o => new RampBox(o.Run.Legs[0].Way.End, Engine.Rear, Engine.Front, Engine.Width))])));
            var (run, home) = left[i];
            left.RemoveAt(i);
            double from = Math.Max(done, run.Legs[0].To + 5), t = plan.Free(RampVehicle.FireEngine, home, from, 0, 60, run);
            run.Legs.Add(new(double.IsNaN(t) ? from + 180 : t, home, ServiceAct.Wait, ServiceAct.Wait));
            done = Math.Max(done, run.Legs[1].From) + 6;
        }
        return [.. goals.Select(g => g.Run)];
    }

    private static bool Through(RampWay way, List<RampBox> standing)
    {
        if (standing.Count > 0)
            for (float s = 0; s < way.Length; s += 2)
            {
                var box = new RampBox(way.At(s), Engine.Rear, Engine.Front, Engine.Width);
                foreach (var o in standing) if (o.Touches(box, 0.4f)) return true;
            }
        return false;
    }

    /// <summary>So long an outing takes at most, about, s.</summary>
    private const double Outing = 900;

    /// <summary>Whether a drive of the day is left out for a call: it would begin while the engines are out.</summary>
    public static bool GivesWay(ServiceRun drive, AirCall c) => drive.For is "drive" or "drill" && drive.Begins >= c.Begins && drive.Begins < c.Begins + 2 * Outing;

    /// <summary>Who drives out on a call, and when they are back. The same call later, over by then, has the same way out.</summary>
    /// <param name="others">What the engines do besides.</param>
    public List<ServiceRun> On(AirCall c, IReadOnlyList<ServiceRun> others)
    {
        if (Bays.Count == 0) return [];
        // a call comes before the drives of the day that have not begun
        others = [.. others.Where(o => !GivesWay(o, c))];
        double Leaves(double there, double most) => c.Open ? there + most : Math.Min(there + most, Math.Max(there + StayLeast, c.Over + 10));
        string name = FormattableString.Invariant($"call {c.Id}");
        if (c.Kind == AirCallKind.Crash)
            return Send(name, Round(c.At), Everybody(2), c.Begins, t => Leaves(t, StayMost), ServiceReach.Runway, ServiceAct.Alarm, ServiceAct.Spray, FromWreck + 1, others);
        if (c.Kind != AirCallKind.Trouble) return [];
        var (r, e) = Ends().MinBy(x => x.End.At.DistanceTo(new SitePoint(c.At.X, c.At.Y)));
        return r == null ? [] : Send(name, Waits(r, e), Everybody(3), c.Begins, t => Leaves(t, WaitMost), ServiceReach.Apron, ServiceAct.Alarm, ServiceAct.Alarm, 0, others);
    }

    private int[] Everybody(int most) => [.. Enumerable.Range(0, Math.Min(most, Bays.Count))];
    private List<(SiteRunway R, RunwayEnd End)> Ends() =>
        [.. _site.Runways.Where(r => r.Surface == SiteSurface.Paved && r.Length > 600).OrderBy(r => r.Id, StringComparer.Ordinal).SelectMany(r => new[] { (R: r, End: r.A), (R: r, End: r.B) })];

    /// <summary>
    /// The day's own drives, the same on every peer: about every two hours in daylight one engine to a place beside a runway and back, and once a day all of them, with water.
    /// </summary>
    /// <param name="midnight">When the day begins there, on the clock.</param>
    public List<ServiceRun> Day(long day, double midnight)
    {
        var all = new List<ServiceRun>();
        var ends = Ends();
        if (ends.Count == 0 || Bays.Count == 0) return all;
        int drill = FlightRules.Hash(FormattableString.Invariant($"drill {_site.Code} {day}")) % 5;
        for (int k = 0; k < 5; k++)
        {
            int hash = FlightRules.Hash(FormattableString.Invariant($"engine {_site.Code} {day} {k}"));
            double bell = midnight + (8 + 2 * k) * 3600 + hash % 4800;
            for (int i = 0; i < ends.Count; i++)
            {
                var (r, e) = ends[(hash / 7 + i) % ends.Count];
                if (Waits(r, e) is not { Count: > 0 } places) continue;
                all.AddRange(k == drill
                    ? Send("drill", places, Everybody(3), bell, t => t + 110, ServiceReach.Apron, ServiceAct.Alarm, ServiceAct.Spray, 0, all)
                    : Send("drive", places, [hash % Bays.Count], bell, t => t + 75, ServiceReach.Apron, ServiceAct.Wait, ServiceAct.Wait, 0, all));
                break;
            }
        }
        return all;
    }

    /// <summary>One arrival in so many comes in with something wrong: a light in the cockpit, mostly.</summary>
    private static int Seldom = 400;
    /// <summary>For the checks: every few of them, and a salute for every airliner that passes a place for it.</summary>
    internal static void Often() => (Seldom, Rare) = (7, 1);
    public static bool Troubled(string flight) => FlightRules.Hash("trouble " + flight) % Seldom == 0;
}
