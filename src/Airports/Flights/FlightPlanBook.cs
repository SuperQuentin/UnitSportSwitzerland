using System;
using System.Collections.Generic;
using System.Linq;

namespace UnitSport.Airports.Flights;

// Plain C# (linked into the unit tests and tools/FlightService).

/// <summary>Which clock an airport's flights follow (a server setting; #2581).</summary>
public enum FlightClockMode : byte
{
    /// <summary>The flights of this moment in the real world.</summary>
    Real,
    /// <summary>Flights of the sky's hour, still at real speed: with a 24-minute day the evening's flights are there in the evening.</summary>
    Game,
}

/// <summary>
/// The sky's clock from a moment on: at simulated minute <see cref="Sim"/> it read <see cref="Sky"/> (minutes, days counted),
/// a day lasting <see cref="MinutesPerDay"/> (0: stopped). Each <c>/time</c> adds one, so what was picked before it stays.
/// </summary>
public readonly record struct SkyAnchor(double Sim, double Sky, double MinutesPerDay);

/// <summary>Turns a schedule into flights with real instants. The same question always has the same answer.</summary>
public interface IFlightTimeline
{
    /// <summary>At least every flight with its blocks or its scheduled time in the span, in no order.</summary>
    IEnumerable<Flight> Around(DateTime from, DateTime to);

    /// <summary>The longest flight numbers there can be (<see cref="PackPlan.LongestNumbers"/>).</summary>
    IReadOnlyList<string> LongestNumbers { get; }
}

/// <summary>
/// An airport's flights as a function of the time asked for (#2581): the one schedule that boards, crowds, ground crews, aircraft
/// and air traffic control read. Two peers with the same packs, facilities and clock get the same answers, whatever they asked
/// before. Times are instants on the flights' own timeline: UTC under <see cref="FlightClockMode.Real"/>, simulated time since
/// 1970 under <see cref="FlightClockMode.Game"/>. Not thread safe (it caches).
/// </summary>
public sealed class FlightPlanBook(AirportInfo airport, AirportFacilities site, IFlightTimeline timeline)
{
    public AirportInfo Airport => airport;
    public AirportFacilities Site => site;
    /// <summary>The longest numbers the airport's flights can have, one an airline, digits as zeros: the same whatever the hour, so a board's columns stand still.</summary>
    public IReadOnlyList<string> LongestNumbers => timeline.LongestNumbers;

    /// <summary>Every flight with its blocks or its scheduled time in [from, to), by the time on the timetable.</summary>
    public List<Flight> Between(DateTime from, DateTime to) =>
        [.. timeline.Around(from, to).Where(f => f.Blocks >= from && f.Blocks < to || f.Scheduled >= from && f.Scheduled < to)
            .DistinctBy(f => f.Id).OrderBy(f => f.Scheduled).ThenBy(f => f.Id, StringComparer.Ordinal)];

    /// <summary>
    /// A board's lines: the next flights one way, by timetable, with those that left or landed up to <paramref name="keep"/> ago
    /// (default 10 min for departures, 30 for arrivals).
    /// </summary>
    public List<Flight> Board(FlightDirection way, DateTime now, int lines, TimeSpan? keep = null, bool cargo = false)
    {
        var kept = keep ?? TimeSpan.FromMinutes(way == FlightDirection.Arrival ? 30 : 10);
        for (int hours = 6; ; hours *= 2)
        {
            var found = Between(now.AddHours(-3), now.AddHours(hours)).Where(f => f.Direction == way && (cargo || !f.Cargo)
                && (f.Cancelled ? f.Scheduled : f.Blocks) >= now - kept).Take(lines).ToList();
            if (found.Count >= lines || hours >= 24) return found;
        }
    }

    /// <summary>What happens in [from, to), in order: ask from the last time asked to now, and nothing is missed or said twice.</summary>
    public List<FlightEvent> EventsBetween(DateTime from, DateTime to)
    {
        var l = new List<FlightEvent>();
        // the furthest an event is from its flight's blocks: check-in, three and a half hours before
        foreach (var f in timeline.Around(from.AddHours(-1.5), to.AddHours(4)).DistinctBy(f => f.Id))
            foreach (var k in Kinds)
                if (f.At(k) is { } at && at >= from && at < to) l.Add(new FlightEvent(k, at, f));
        return [.. l.OrderBy(e => e.At).ThenBy(e => e.Flight.Id, StringComparer.Ordinal).ThenBy(e => e.Kind)];
    }

    private static readonly FlightEventKind[] Kinds = Enum.GetValues<FlightEventKind>();

    /// <summary>The flight with this id, looked for round <paramref name="near"/> (a day each way).</summary>
    public Flight? Find(string id, DateTime near) => timeline.Around(near.AddDays(-1), near.AddDays(1)).FirstOrDefault(f => f.Id == id);

    /// <summary>
    /// The aircraft on the stands now: the flight that brought it, or the one it leaves as when that is all that is known.
    /// </summary>
    public List<Flight> OnStands(DateTime now)
    {
        var l = new List<Flight>();
        var all = timeline.Around(now.AddHours(-40), now.AddHours(40)).Where(f => f.Stand != null && !f.Cancelled).DistinctBy(f => f.Id).ToDictionary(f => f.Id);
        foreach (var f in all.Values)
        {
            var other = f.Turn is { } t ? all.GetValueOrDefault(t) : null;
            double alone = f.Aircraft.Turnaround + 10;
            var from = f.Arrives ? f.Blocks : other?.Blocks ?? f.Blocks.AddMinutes(-alone);
            var to = f.Arrives ? other?.Blocks ?? f.Blocks.AddMinutes(alone) : f.Blocks;
            if ((f.Arrives || other is null) && from <= now && now < to) l.Add(f);
        }
        return [.. l.OrderBy(f => f.Stand, StringComparer.Ordinal)];
    }
}

/// <summary>
/// The real clock: today's flights from the live pack where it has the day, else the same weekday of the recorded (or rule-made)
/// week, at the same local hour whatever the season.
/// </summary>
public sealed class RealTimeline(PackPlan week, PackPlan? live = null) : IFlightTimeline
{
    private readonly Dictionary<DateOnly, Flight[]> _days = [];
    public IReadOnlyList<string> LongestNumbers { get; } = live == null ? week.LongestNumbers : [.. week.LongestNumbers.Union(live.LongestNumbers, StringComparer.Ordinal)];

    public IEnumerable<Flight> Around(DateTime from, DateTime to)
    {
        // a day more each way: a flight of yesterday's timetable may come today
        var first = DateOnly.FromDateTime(week.Zone.ToLocal(from)).AddDays(-1);
        var last = DateOnly.FromDateTime(week.Zone.ToLocal(to)).AddDays(1);
        if (_days.Count > 40) _days.Clear();
        for (var d = first; d <= last; d = d.AddDays(1))
        {
            if (!_days.TryGetValue(d, out var l)) _days[d] = l = Day(d);
            foreach (var f in l) yield return f;
        }
    }

    private Flight[] Day(DateOnly date)
    {
        int ahead = live is { } v ? date.DayNumber - v.Pack.FirstDay.DayNumber : -1;
        var plan = live != null && ahead >= 0 && ahead < live.Pack.Days ? live : week;
        int day = plan == live ? ahead : ((date.DayNumber - week.Pack.FirstDay.DayNumber) % week.Pack.Days + week.Pack.Days) % week.Pack.Days;
        var l = new List<Flight>();
        for (int r = 0; r < plan.Pack.Rows.Count; r++)
        {
            if (plan.Pack.Rows[r].Days[day] is not { } flown) continue;
            var leg = new Leg(r, day);
            var scheduled = FlightZones.Utc(plan.Zone, date, plan.Pack.Rows[r].Scheduled);
            var turn = plan.TurnOf(leg);
            int apart = turn.Is ? turn.Day - day : 0;
            // over the circle's seam: an arrival's departure is always later, a departure's arrival earlier
            if (plan.Cyclic && turn.Is)
            {
                bool arrives = plan.Pack.Rows[r].Direction == FlightDirection.Arrival;
                if (arrives && apart < 0) apart += plan.Pack.Days;
                if (!arrives && apart > 0) apart -= plan.Pack.Days;
            }
            l.Add(plan.Make(leg, Id(plan, r, date), turn.Is ? Id(plan, turn.Row, date.AddDays(apart)) : null, scheduled, scheduled.AddMinutes(flown.Delay ?? 0), plan.PlacedAt(leg)));
        }
        return [.. l];
    }

    private static string Id(PackPlan plan, int row, DateOnly date)
    {
        var r = plan.Pack.Rows[row];
        return FormattableString.Invariant($"{plan.Pack.Airport.Icao}-{date:yyyyMMdd}-{(r.Direction == FlightDirection.Arrival ? 'A' : 'D')}-{r.Callsign}-{r.Scheduled:0000}");
    }
}

/// <summary>
/// The game's clock (#2581): real time is cut in slots of two minutes, and each brings the two minutes of the week's schedule that
/// belong to the sky's hour then. So there are as many aircraft as at that hour in reality, each at real speed, and a day of
/// 24 minutes does not squeeze a day's traffic into it. An aircraft stays its real time on the ground, so its departure keeps its
/// printed time while the sky has moved on: a board in this mode says the minutes left.
/// </summary>
public sealed class GameTimeline : IFlightTimeline
{
    public const int SlotMinutes = 2;
    /// <summary>Longer on the ground than this and the arrival and the departure are two separate visits.</summary>
    private const double LongestTurn = 180;
    private const int MostDelay = 60, MostEarly = -20;

    private readonly PackPlan _week;
    public IReadOnlyList<string> LongestNumbers => _week.LongestNumbers;
    private readonly SkyAnchor[] _sky;
    private readonly double _toLocal;
    private readonly List<Stay>[] _buckets;
    private readonly StandPlanner _planner;
    private readonly Dictionary<long, Flight[]> _slots = [];
    private long _next;

    /// <param name="sky">In order of <see cref="SkyAnchor.Sim"/>; the first is where the history starts.</param>
    /// <param name="skyToLocal">Minutes from the sky's (Swiss) hour to the airport's wall.</param>
    public GameTimeline(PackPlan week, IReadOnlyList<SkyAnchor> sky, double skyToLocal)
    {
        if (!week.Cyclic) throw new ArgumentException("the game's clock takes a week that repeats", nameof(week));
        _week = week;
        _sky = [.. sky];
        _toLocal = skyToLocal;
        int span = week.Pack.Days * 1440;
        _buckets = Enumerable.Range(0, span / SlotMinutes).Select(_ => new List<Stay>()).ToArray();
        foreach (var s in week.AllStays)
        {
            // a stay goes by its arrival's timetable; one that is too long becomes two
            bool split = s.In.Is && s.Out.Is && s.Job.To - s.Job.From > LongestTurn;
            if (s.In.Is) _buckets[Minute(s.In) / SlotMinutes].Add(split ? s with { Out = Leg.None } : s);
            if (s.Out.Is && (split || !s.In.Is)) _buckets[Minute(s.Out) / SlotMinutes].Add(s with { In = Leg.None });
        }
        _planner = new StandPlanner(week.Site);
        // four hours of flights before the start, so that the world does not begin with an empty field
        _next = SlotOf(_sky[0].Sim) - 240 / SlotMinutes;
    }

    public static DateTime Instant(double simMinutes) => DateTime.UnixEpoch.AddMinutes(simMinutes);

    private static long SlotOf(double simMinutes) => (long)Math.Floor(simMinutes / SlotMinutes);

    private int Minute(Leg l) => l.Day * 1440 + _week.Pack.Rows[l.Row].Scheduled;

    /// <summary>The place in the week's schedule a slot takes its flights from.</summary>
    public int BucketOf(long slot)
    {
        double sim = slot * SlotMinutes;
        var a = _sky[0];
        foreach (var x in _sky) if (x.Sim <= sim) a = x;
        double minute;
        if (Math.Abs(a.MinutesPerDay - 1440) < 1e-6) minute = a.Sky + (sim - a.Sim) + _toLocal;
        else
        {
            // the sky's hour, walked through at real speed: minute by minute of that hour, and the next weekday's after half an hour of slots
            // read somewhere within the slot, elsewhere each time: at its start, a day of two minutes would show the same hour for ever
            double within = slot * 0.6180339887498949;
            within = (within - Math.Floor(within)) * SlotMinutes;
            double sky = a.Sky + _toLocal + (a.MinutesPerDay > 0 ? (sim + within - a.Sim) * 1440 / a.MinutesPerDay : 0);
            const int perHour = 60 / SlotMinutes;
            long hour = (long)Math.Floor(sky / 60), round = (long)Math.Floor(slot / (double)perHour);
            // a day of 24 minutes brings each slot of the hour back to the same sky hours: turned a little every round, or a quiet
            // airport's few flights would all lie in the minutes never taken
            long turn = ((slot - round * perHour + round * 11) % perHour + perHour) % perHour;
            minute = (hour + round * 24) * 60.0 + turn * SlotMinutes;
        }
        long b = (long)Math.Floor(minute / SlotMinutes + 1e-6);
        return (int)((b % _buckets.Length + _buckets.Length) % _buckets.Length);
    }

    public IEnumerable<Flight> Around(DateTime from, DateTime to)
    {
        long first = SlotOf((from - DateTime.UnixEpoch).TotalMinutes - LongestTurn - MostDelay), last = SlotOf((to - DateTime.UnixEpoch).TotalMinutes - MostEarly);
        for (; _next <= last; _next++) _slots[_next] = Fill(_next);
        for (long s = first; s <= last; s++)
            if (_slots.TryGetValue(s, out var l))
                foreach (var f in l) yield return f;
    }

    /// <summary>A slot's flights. Stands are given slot after slot from the start of the history, so every peer gives the same.</summary>
    private Flight[] Fill(long slot)
    {
        if (slot % 60 == 0)
        {
            _planner.Forget(slot * SlotMinutes - 300);
            foreach (long old in _slots.Keys.Where(k => k < slot - 3000 / SlotMinutes).ToList()) _slots.Remove(old);
        }
        int bucket = BucketOf(slot);
        var l = new List<Flight>();
        foreach (var s in _buckets[bucket])
        {
            var lead = s.In.Is ? s.In : s.Out;
            double at = slot * SlotMinutes + Minute(lead) - bucket * SlotMinutes;
            double Late(Leg g) => Math.Clamp(_week.Pack.Rows[g.Row].Days[g.Day]!.Value.Delay ?? 0, MostEarly, MostDelay);
            double inAt = at, outAt = at;
            if (s.In.Is && s.Out.Is) outAt = at + ((Minute(s.Out) - Minute(s.In)) % (_week.Pack.Days * 1440) + _week.Pack.Days * 1440) % (_week.Pack.Days * 1440);
            double inBlocks = inAt + (s.In.Is ? Late(s.In) : 0), outBlocks = outAt + (s.Out.Is ? Late(s.Out) : 0);
            // the clamp may have brought a late arrival's departure too near
            if (s.In.Is && s.Out.Is) outBlocks = Math.Max(outBlocks, inBlocks + 15);
            double alone = AircraftKind.Of(Type(lead)).Turnaround + 10;
            string? inId = s.In.Is ? Id(slot, s.In) : null, outId = s.Out.Is ? Id(slot, s.Out) : null;
            var p = _planner.Place(s.Job with
            {
                Key = inId ?? outId!, From = s.In.Is ? inBlocks : outBlocks - alone, To = s.Out.Is ? outBlocks : inBlocks + alone,
                In = s.In.Is ? s.Job.In : null, Out = s.Out.Is ? s.Job.Out : null,
            });
            if (s.In.Is) l.Add(_week.Make(s.In, inId!, outId, Instant(inAt), Instant(inBlocks), p with { Gate = p.ArrivalGate }));
            if (s.Out.Is) l.Add(_week.Make(s.Out, outId!, inId, Instant(outAt), Instant(outBlocks), p with { Belt = 0 }));
        }
        return [.. l];
    }

    private string Type(Leg l) => _week.Pack.Rows[l.Row].Days[l.Day]!.Value.Type ?? _week.Pack.Rows[l.Row].Type;

    private string Id(long slot, Leg l)
    {
        var r = _week.Pack.Rows[l.Row];
        return FormattableString.Invariant($"{_week.Pack.Airport.Icao}-g{slot}-{(r.Direction == FlightDirection.Arrival ? 'A' : 'D')}-{r.Callsign}-{r.Scheduled:0000}");
    }
}
