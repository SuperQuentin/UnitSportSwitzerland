using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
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
    /// <summary>A clearing begins at most so much later than the snow asks for, s.</summary>
    private const double Late = 2700;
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
        // where they stop close behind each other they may shut one another in: further apart, from the other end, or with their places in the row
        // the other way round; where all of them find no order, fewer, who clear the middle of it
        int all = Math.Min(For(r), Park.Count);
        foreach (int n in new[] { all, all * 2 / 3, all / 2 }.Distinct())
        foreach (bool column in new[] { false, true })
            foreach (float apart in new[] { Row, 30 })
                foreach (bool fromB in new[] { false, true })
                    foreach (bool swap in new[] { false, true })
                        if ((fromB ? Clearing(r, (float)r.Length - b, (float)r.Length - a, n, apart, true, swap, column) : Clearing(r, a, b, n, apart, false, swap, column)) is { Count: > 0 } runs) return runs;
        return [];
    }

    /// <summary>
    /// In which order they drive so that nobody passes through one that stands: not yet gone (<paramref name="from"/>) or already there
    /// (<paramref name="to"/>). Null: there is none.
    /// </summary>
    private static List<int>? Order(IReadOnlyList<RampWay> ways, IReadOnlyList<RampPose> from, IReadOnlyList<RampPose> to)
    {
        int n = ways.Count;
        // first[i, j]: i has to go before j
        var first = new bool[n, n];
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
                if (i != j)
                {
                    if (Passes(ways[i], from[j])) first[j, i] = true;
                    if (Passes(ways[i], to[j])) first[i, j] = true;
                }
        var order = new List<int>();
        while (order.Count < n)
        {
            int next = Enumerable.Range(0, n).FirstOrDefault(i => !order.Contains(i) && Enumerable.Range(0, n).All(j => order.Contains(j) || !first[j, i]), -1);
            if (next < 0) return null;
            order.Add(next);
        }
        return order;
    }

    private List<ServiceRun> Clearing(SiteRunway r, float a, float b, int n, float apart, bool fromB, bool swap, bool column)
    {
        if (n < 2 || b - a < 250) return [];
        var from = fromB ? ServiceRoads.Pose(r.B.At, r.B.At.HeadingTo(r.A.At)) : ServiceRoads.Pose(r.A.At, r.A.At.HeadingTo(r.B.At));
        // the foremost beside the middle, the others behind it further out; when all have turned the foremost is outermost on the other half
        float shift = Beside * n;
        var (places, outs, sweeps, homes) = (new List<RampPose>(), new List<RampWay>(), new List<RampWay>(), new List<RampWay>());
        int Slot(int i) => swap ? n - 1 - i : i;
        RampPose? gather = null, part = null;
        for (int i = 0; i < n; i++)
        {
            float begins = a + 20 + (n - 1 - i) * apart, down = b - 30 - begins;
            var start = from.Move(begins, Beside / 2 + Beside * i);
            List<RampArc> arcs = [new(down, 0, 1)];
            var turned = start.Move(down, -shift).Flipped();
            if (shift >= 2 * Lorry.Turn) arcs.Add(new(MathF.PI * shift / 2, -2 / shift, 1));
            else if (RampRouter.Onto(start.Move(down), turned, Lorry.Turn) is { } round) arcs.AddRange(round);
            else return [];
            // the foremost goes back furthest: nobody passes one that has stopped, for they overlap by a blade's edge
            arcs.Add(new(b - 30 - (a + 20 + i * apart), 0, 1));
            var sweep = new RampWay(start, RampRouter.Joined(arcs), Lorry.Speed);
            // straight out of the row as far as there is room, or its blade meets the next one's
            RampWay? out_ = null, home = null;
            if (column) (out_, home) = (By(ref gather, Park[Slot(i)], start, 80, i), By(ref part, sweep.End, Park[Slot(i)], -80, i));
            if ((out_ ??= _roads.Way(Lorry, Park[Slot(i)], start, 13, 6, ServiceReach.Runway) ?? _roads.Way(Lorry, Park[Slot(i)], start, 6, 6, ServiceReach.Runway)) == null) { Why = $"lorry {i} out: {_roads.Why}"; return []; }
            if ((home ??= _roads.Way(Lorry, sweep.End, Park[Slot(i)], 6, 14, ServiceReach.Runway)) == null) { Why = $"lorry {i} home: {_roads.Why}"; return []; }
            places.Add(Park[Slot(i)]);
            outs.Add(out_);
            sweeps.Add(sweep);
            homes.Add(home);
        }
        var (go, back) = (Order(outs, places, [.. sweeps.Select(w => w.Start)]), Order(homes, [.. sweeps.Select(w => w.End)], places));
        if (back == null || go == null && !column) { Why = $"the convoy shuts itself in ({(back == null ? "home" : "out")})"; return []; }
        var runs = Enumerable.Range(0, n).Select(i => new ServiceRun { Vehicle = RampVehicle.Plough, Number = Slot(i), For = r.Id }).ToList();
        if (go != null)
        {
            if (!Drive(go, outs, 0)) return [];
            double begin = runs.Max(x => x.Ends) + 5;
            for (int i = 0; i < n; i++) runs[i].Legs.Add(new(begin + i * Behind, sweeps[i], ServiceAct.Sweep, ServiceAct.Watch));
        }
        else if (!Flying()) { Why = "the convoy shuts itself in (out, in a column)"; return []; }
        return Drive(back, homes, runs.Max(x => x.Ends) + 2) ? runs : [];

        // all by the same way: from the first one's a little out of the row, to the first one's a little before it
        RampWay? By(ref RampPose? over, RampPose from, RampPose to, float at, int i)
        {
            // round those that still stand in the row as it leaves, or are back in it as it comes
            bool Free(RampBox box)
            {
                for (int j = at > 0 ? i + 1 : 0; j < (at > 0 ? n : i); j++)
                    if (new RampBox(Park[Slot(j)], Lorry.Rear, Lorry.Front, Lorry.WidthMost).Touches(box, 0.6f)) return false;
                return true;
            }
            if (over is not { } q)
            {
                if (_roads.Way(Lorry, from, to, 6, 14, ServiceReach.Runway, also: Free) is not { } first || first.Length < 200) return null;
                over = first.At(at > 0 ? at : first.Length + at);
                return first;
            }
            if (_roads.Way(Lorry, from, q, 6, 0, ServiceReach.Runway, also: Free) is not { } one || _roads.Way(Lorry, q, to, 0, at > 0 ? 6 : 14, ServiceReach.Runway, also: Free) is not { } two) return null;
            return new RampWay(from, RampRouter.Joined([.. one.Arcs, .. two.Arcs]), Lorry.Speed);
        }

        // nobody waits at the runway for the others: each comes there as it is its turn, and sweeps on
        bool Flying()
        {
            foreach (double gap in new[] { Behind, 9, 14, 20 })
            {
                double begin = outs.Max(w => w.Seconds) + 5;
                var plan = new ServicePlan();
                for (int i = 0; i < n; i++)
                {
                    double at = begin + i * gap, leaves = at - outs[i].Seconds - 1;
                    var one = new ServiceRun { Vehicle = RampVehicle.Plough, Number = Slot(i), For = r.Id };
                    one.Legs.Add(new(leaves, outs[i], ServiceAct.Watch, ServiceAct.Watch));
                    one.Legs.Add(new(at, sweeps[i], ServiceAct.Sweep, ServiceAct.Watch));
                    // who still stands in the row must have gone before somebody comes through there
                    bool clear = plan.Fits(one);
                    for (int j = 0; j < n && clear; j++)
                        if (j != i && Passes(outs[i], places[j]) && begin + j * gap - outs[j].Seconds - 1 + 8 > leaves) clear = false;
                    if (!clear) break;
                    plan.Runs.Add(one);
                }
                if (plan.Runs.Count < n) continue;
                for (int i = 0; i < n; i++) runs[i].Legs.AddRange(plan.Runs[i].Legs);
                return true;
            }
            return false;
        }

        // one after the other, as soon as each meets none of those before it
        bool Drive(List<int> order, List<RampWay> ways, double earliest)
        {
            var plan = new ServicePlan { Stays = true };
            foreach (int i in order)
            {
                double t = plan.Free(RampVehicle.Plough, ways[i], earliest, 0, 80);
                if (double.IsNaN(t)) { Why = "the convoy meets itself"; return false; }
                // its lamps on
                var leg = new ServiceLeg(t, ways[i], ServiceAct.Watch, ServiceAct.Watch);
                var one = new ServiceRun { Vehicle = RampVehicle.Plough, Number = i };
                one.Legs.Add(leg);
                plan.Runs.Add(one);
                runs[i].Legs.Add(leg);
                // who goes later begins no sooner: it stands in nobody's way until then
                earliest = t;
            }
            return true;
        }
    }

    /// <summary>Whether a way goes through a lorry that stands.</summary>
    private static bool Passes(RampWay way, RampPose at)
    {
        var there = new RampBox(at, Lorry.Rear, Lorry.Front, Lorry.WidthMost);
        // no corner of either is further than this from its rear axle: what is further off needs so many metres to come near
        const float spare = 2;
        float reach = 2 * (MathF.Max(Lorry.Rear, Lorry.Front) + Lorry.WidthMost / 2) + spare;
        for (float s = 0; s <= way.Length; s += 1)
        {
            var p = way.At(s);
            for (float idle = p.At.DistanceTo(at.At) - reach; idle > 1; idle--) s += 1;
            if (s > way.Length) break;
            if (there.Touches(new RampBox(way.At(s), Lorry.Rear, Lorry.Front, Lorry.WidthMost), 0.5f)) return true;
        }
        return false;
    }

    private readonly Dictionary<(string, int, int, int), List<ServiceRun>> _lent = new();

    /// <summary>
    /// The clearing of a runway lent to them (#3006): the piece whose turn it is, as much of it as there is time for, the first of them on the runway when it
    /// is theirs, all off it when it is given back. Empty where they cannot.
    /// </summary>
    /// <param name="others">Who is out by then: they leave so late that they meet nobody.</param>
    public List<ServiceRun> On(RunwayWork w, IReadOnlyList<ServiceRun> others)
    {
        if (w.Runway < 0 || w.Runway >= _site.Runways.Count || Park.Count == 0) return [];
        var r = _site.Runways[w.Runway];
        int parts = RunwayWork.Pieces(r.Length);
        // a piece they cannot get to: rather another one again than nothing
        for (int k = 0; k < parts * 4; k++)
        {
            int turn = (w.Turn + k / 4) % parts, less = k % 4;
            float from = (float)r.Length * turn / parts, whole = (float)r.Length / parts;
            if (!_lent.TryGetValue((r.Id, parts, turn, less), out var runs)) _lent[(r.Id, parts, turn, less)] = runs = Clearing(r, from, from + whole * (1 - 0.2f * less));
            if (runs.Count == 0) { Why = $"{r.Id}, piece {turn + 1} of {parts}, {less}: {Why}"; continue; }
            if (RunwayWindow.Put(runs, w, r.Id, _roads, others, out string why) is { } at) return at;
            Why = $"{r.Id}, piece {turn + 1} of {parts}, {less}: {why}";
        }
        return [];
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
                        double begins = Math.Max(hour, free);
                        // no gap as long as the sweep alone: nothing to plan
                        double sweep = (2 * (r.Length / parts - 50) - 7 * 30) / Lorry.Speed;
                        if (sweep > 0 && RunwayGaps.First(uses, r.Id, begins, begins + Late + 7200, sweep) == null) continue;
                        if (!_made.TryGetValue((r.Id, parts, k), out var runs))
                            _made[(r.Id, parts, k)] = runs = Clearing(r, (float)r.Length * k / parts, (float)r.Length * (k + 1) / parts);
                        if (runs.Count == 0) continue;
                        if (RunwayGaps.Delay(uses, runs.Select(x => x.Later(begins)), _roads, Late) is not { } late) continue;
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
