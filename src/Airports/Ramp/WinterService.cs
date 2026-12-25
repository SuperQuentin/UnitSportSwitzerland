using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format.Airports;
using UnitSport.World.Snow;

namespace UnitSport.Airports.Ramp;

// Plain C# (linked into the unit tests).

/// <summary>What the day's weather asks of an airport (#2818): when aircraft are de-iced, when its runways are ploughed.</summary>
public static class WinterNeeds
{
    /// <summary>Snow that lies melts on concrete warmer than so, °C; and falls as rain.</summary>
    private const float Lies = 1.5f;

    /// <summary>
    /// How long an aircraft is sprayed before it leaves, s; 0: not at all. After a night of frost until the sun has been at it, and from the
    /// first snow until it is over; longer against snow, and longer for a wide one.
    /// </summary>
    /// <param name="hour">Of the snow day, 6 to 30 (<see cref="SnowClock"/>).</param>
    public static double Deicing(in DayWeather w, double hour, float altitude, bool wide)
    {
        float t = w.TempAt(hour, altitude);
        bool snows = w.Snowing(hour) || w.Snowing(Math.Max(6, hour - 0.75)), lay = hour < 11 && w.NewSnowCm > 0.5f;
        if (t <= Lies && (snows || lay)) return wide ? 660 : 420;
        // hoar on the wings: a clear, cold night
        bool night = hour is < 9.5 or > 23;
        return t <= 0 && night && w.Cloud < 0.6f ? wide ? 420 : 270 : 0;
    }

    /// <summary>The hours of the snow day at which the runways are to be ploughed: early after a night's snow, and by day for every two centimetres.</summary>
    public static List<double> Ploughings(in DayWeather w, float altitude)
    {
        var at = new List<double>();
        if (w.NewSnowCm >= 1 && w.TempAt(6, altitude) <= Lies) at.Add(6);
        float gone = 0;
        for (double h = 6; h < 30; h += 0.05)
        {
            if (w.TempAt(h, altitude) > Lies) { gone = w.DaySnowSoFar(h); continue; }
            float lies = w.DaySnowSoFar(h) - gone;
            bool ends = lies > 0.4f && !w.Snowing(h);
            if (lies < 2 && !ends || at.Count > 0 && h - at[^1] < 0.75) continue;
            at.Add(Math.Round(h, 2));
            gone = w.DaySnowSoFar(h);
        }
        return at;
    }
}

/// <summary>
/// The ploughs (#2818): lorries with a blade and a brush in echelon, down one half of a runway and up the other, each a little behind and beside the one before.
/// Between two movements they do as long a piece of it as there is time for.
/// </summary>
public sealed class Ploughs
{
    private static readonly RampSize Lorry = RampKit.Of(RampVehicle.Plough);
    /// <summary>What each clears beside the one before, m; how far behind it drives, s.</summary>
    public const float Beside = 4;
    private const double Behind = 5;
    private const float Row = 17;
    private readonly ServiceRoads _roads;
    private readonly AirportSite _site;
    public readonly List<RampPose> Park = [];
    public readonly List<string> Left = [];

    /// <summary>So many that the widest runway is clear after one way down and one back.</summary>
    public static int Lorries(AirportSite site) =>
        site.Runways.Where(r => r.Surface == SiteSurface.Paved).Select(r => For(r)).DefaultIfEmpty(0).Max();
    private static int For(SiteRunway r) => Math.Clamp((int)Math.Ceiling((r.Width / 2 - 1) / Beside), 2, 8);

    public Ploughs(ServiceRoads roads, RampPose near, IReadOnlyList<RampBox> taken)
    {
        (_roads, _site) = (roads, roads.Site);
        var r = _site.Runways.Where(r => r.Surface == SiteSurface.Paved).MaxBy(r => r.Length);
        if (r == null) return;
        var work = ServiceRoads.Pose(r.A.At, r.A.At.HeadingTo(r.B.At)).Move((float)r.Length / 2);
        Park.AddRange(ServicePark.Rows(roads, Lorry, near.At, [near.Heading, .. _site.Stands.Select(s => ServiceRoads.Pose(s.At, s.Heading).Heading).Take(2)], Lorries(_site), taken, work, ServiceReach.Runway));
    }

    /// <summary>All of a clearing of a runway, or of a piece of it, that begins at nought; empty where it cannot be done.</summary>
    public List<ServiceRun> Clearing(SiteRunway r, float a, float b)
    {
        // where they stop close behind each other they may shut one another in: then further apart
        foreach (float apart in new[] { Row, 30, 45 })
            if (Clearing(r, a, b, apart) is { Count: > 0 } runs) return runs;
        return [];
    }

    private List<ServiceRun> Clearing(SiteRunway r, float a, float b, float apart)
    {
        int n = Math.Min(For(r), Park.Count);
        if (n < 2 || b - a < 250) return [];
        var from = ServiceRoads.Pose(r.A.At, r.A.At.HeadingTo(r.B.At));
        // the foremost beside the middle, the others behind it further out; when all have turned the foremost is outermost on the other half
        float shift = Beside * n;
        var plan = new ServicePlan { Stays = true };
        var runs = new List<(ServiceRun Run, RampPose At, RampWay Sweep, int I)>();
        for (int i = 0; i < n; i++)
        {
            float x = Beside / 2 + Beside * i;
            var start = from.Move(a + 20 + (n - 1 - i) * Row, x);
            float down = b - 30 - (a + 20 + (n - 1 - i) * Row);
            List<RampArc> arcs = [new(down, 0, 1)];
            var turned = start.Move(down, -shift).Flipped();
            if (shift >= 2 * Lorry.Turn) arcs.Add(new(MathF.PI * shift / 2, -2 / shift, 1));
            else if (RampRouter.Onto(start.Move(down), turned, Lorry.Turn) is { } round) arcs.AddRange(round);
            else return [];
            // the foremost goes back furthest: nobody passes one that has stopped, for they overlap by a blade's edge
            arcs.Add(new(b - 30 - (a + 20 + i * apart), 0, 1));
            var sweep = new RampWay(start, RampRouter.Joined(arcs), Lorry.Speed);
            if (_roads.Way(Lorry, Park[i], start, 6, 6, ServiceReach.Runway) is not { } out_) { Why = $"lorry {i} out: {_roads.Why}"; return []; }
            // the foremost first: nobody has to pass one that stands
            double t = plan.Free(RampVehicle.Plough, out_, i * 6, 0, 80);
            if (double.IsNaN(t)) { Why = "the convoy finds no way out"; return []; }
            var run = new ServiceRun { Vehicle = RampVehicle.Plough, Number = i, For = r.Id };
            run.Legs.Add(new(t, out_, ServiceAct.Wait, ServiceAct.Wait));
            plan.Runs.Add(run);
            runs.Add((run, start, sweep, i));
        }
        double go = runs.Max(x => x.Run.Ends) + 5;
        foreach (var (run, _, sweep, i) in runs) run.Legs.Add(new(go + i * Behind, sweep, ServiceAct.Sweep, ServiceAct.Wait));
        // home one after the other, whoever is not shut in by those that still stand there
        var homes = new List<(ServiceRun Run, RampPose At, RampWay Way)>();
        foreach (var (run, _, sweep, i) in runs)
        {
            if (_roads.Way(Lorry, sweep.End, Park[i], 6, 14, ServiceReach.Runway) is not { } home) { Why = $"lorry {i} home: {_roads.Why}"; return []; }
            homes.Add((run, sweep.End, home));
        }
        double after = runs.Max(x => x.Run.Ends) + 2;
        var returns = new ServicePlan { Stays = true };
        while (homes.Count > 0)
        {
            double t = double.NaN;
            int k = homes.FindIndex(h => homes.All(o => o.Run == h.Run || !Passes(h.Way, o.At)) && !double.IsNaN(t = returns.Free(RampVehicle.Plough, h.Way, after, 0, 80)));
            if (k < 0) { Why = "the convoy shuts itself in"; return []; }
            var (run, _, home) = homes[k];
            homes.RemoveAt(k);
            var back = new ServiceRun { Vehicle = RampVehicle.Plough, Number = run.Number, For = r.Id };
            back.Legs.Add(new(t, home, ServiceAct.Wait, ServiceAct.Wait));
            returns.Runs.Add(back);
            run.Legs.Add(new(t, home, ServiceAct.Wait, ServiceAct.Wait));
        }
        return plan.Runs;
    }

    /// <summary>Whether a way goes through a lorry that stands.</summary>
    private static bool Passes(RampWay way, RampPose at)
    {
        var there = new RampBox(at, Lorry.Rear, Lorry.Front, Lorry.WidthMost);
        for (float s = 0; s <= way.Length; s += 1)
            if (there.Touches(new RampBox(way.At(s), Lorry.Rear, Lorry.Front, Lorry.WidthMost), 0.5f)) return true;
        return false;
    }

    public string Why { get; private set; } = "";
    private readonly Dictionary<(string, int, int), List<ServiceRun>> _made = new();

    /// <summary>
    /// A day's clearings: every runway at every hour the snow asks for, whole where the traffic leaves the time, else in two or three pieces; what
    /// finds none within three quarters of an hour is left, with the reason.
    /// </summary>
    /// <param name="hours">Seconds on the clock of <paramref name="uses"/>.</param>
    public List<ServiceRun> Day(IEnumerable<double> hours, IReadOnlyList<RunwayUse> uses)
    {
        var all = new List<ServiceRun>();
        Left.Clear();
        double free = double.NegativeInfinity;
        foreach (double hour in hours)
            foreach (var r in _site.Runways.Where(r => r.Surface == SiteSurface.Paved).OrderByDescending(r => r.Length).ThenBy(r => r.Id, StringComparer.Ordinal))
            {
                bool done = false;
                for (int parts = 1; parts <= 3 && !done; parts++)
                {
                    int some = 0;
                    for (int k = 0; k < parts; k++)
                    {
                        if (!_made.TryGetValue((r.Id, parts, k), out var runs))
                            _made[(r.Id, parts, k)] = runs = Clearing(r, (float)r.Length * k / parts, (float)r.Length * (k + 1) / parts);
                        if (runs.Count == 0) continue;
                        double begins = Math.Max(hour, free);
                        if (RunwayGaps.Delay(uses, runs.Select(x => x.Later(begins)), _roads, 2700) is not { } late) continue;
                        all.AddRange(runs.Select(x => x.Later(begins + late)));
                        free = begins + late + runs.Max(x => x.Ends) + 30;
                        some++;
                    }
                    done = some == parts || some > 0 && parts == 3;
                    if (some > 0) break;
                }
                if (!done) Left.Add(FormattableString.Invariant($"{r.A.Designator}/{r.B.Designator} at {hour:0}: {(Why.Length > 0 ? Why : "no time between the aircraft")}"));
            }
        return all;
    }
}
