using System.Globalization;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;

namespace UnitSport.FlightService;

/// <summary>Movements to a schedule: the timetable behind repeated days, each day's delay, and which departure an arrival leaves as. Pure.</summary>
public static class Recorder
{
    /// <summary>A flight with everything known: its movement, its other end and its blocks time (Unix seconds).</summary>
    public sealed record Seen(Movement Move, AirportInfo Other, double Blocks);

    public sealed record Report(int Movements, int Airline, int Named, int FromGround, int TaxiSeen, int Repeated, IReadOnlyList<string> Lost)
    {
        public override string ToString() => string.Create(CultureInfo.InvariantCulture,
            $"{Movements} movements, {Airline} by airlines in airliners, {Named} with a known other end; seen on the ground {FromGround}, taxi seen {TaxiSeen}; {Repeated} on 3 days or more");
    }

    /// <summary>The airlines' flights among movements, with their other end and blocks time. Light aircraft, helicopters and business jets are left out.</summary>
    public static (List<Seen> Flights, int TaxiIn, int TaxiOut, Report Report) Flights(IReadOnlyList<Movement> moves, StandingData data)
    {
        var line = moves.Where(m => AircraftKind.Known(m.Type) && data.AirlineOf(m.Callsign) is not null).ToList();
        int Taxi(FlightDirection way, int fallback)
        {
            var l = line.Where(m => m.Direction == way && m.Blocks is not null).Select(m => Math.Abs(m.Blocks!.Value - m.Runway) / 60).Where(t => t is > 1.5 and < 45).Order().ToList();
            return l.Count >= 5 ? (int)Math.Round(l[l.Count / 2]) : fallback;
        }
        int taxiIn = Taxi(FlightDirection.Arrival, 5), taxiOut = Taxi(FlightDirection.Departure, 11);
        var seen = new List<Seen>();
        var lost = new List<string>();
        // each flight's other end, with how sure it is: seen on the ground there, the callsign's published route, the course it flew
        const double ground = 1e6, route = 1e5;
        var ends = new Dictionary<Movement, (AirportInfo Other, double Sure)>(ReferenceEqualityComparer.Instance);
        var best = new Dictionary<(FlightDirection, string), (AirportInfo Other, double Sure)>();
        foreach (var m in line)
        {
            var here = data.Airport(m.Airport)!;
            var path = m.Far is { } f ? data.Nearest(f.Lat, f.Lon) : null;
            (AirportInfo, double)? end = path != null && path.Icao != m.Airport ? (path, ground)
                : data.OtherEnd(m.Callsign, m.Airport, m.Direction) is { } r ? (r, route)
                : m.Seen is { } g && data.OnCourse(m.Callsign[..3], here, g.Lat, g.Lon) is { } c ? (c, RuleSchedule.Distance(here, new AirportInfo("", "", "", "", "", g.Lat, g.Lon))) : null;
            if (end is not { } e) continue;
            ends[m] = e;
            var key = (m.Direction, m.Callsign);
            if (!best.TryGetValue(key, out var was) || e.Item2 > was.Sure) best[key] = e;
        }
        foreach (var m in line)
        {
            (AirportInfo Other, double Sure)? end = ends.TryGetValue(m, out var own) ? own : null;
            // no more than a course: another day's flight, or the way back (the number before or after), may be surer. An aircraft may
            // come from somewhere else than where it goes, so a course followed for 300 km only gives way to a longer one
            if (end is not { Sure: >= route })
            {
                void Try(FlightDirection way, string call, double below)
                {
                    if (best.TryGetValue((way, call), out var b) && (end is not { } e || b.Sure > e.Sure && (b.Sure < below || e.Sure < 300))) end = b;
                }
                Try(m.Direction, m.Callsign, double.PositiveInfinity);
                if (int.TryParse(m.Callsign.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int n))
                    foreach (int k in new[] { n - 1, n + 1 })
                        Try(m.Direction == FlightDirection.Arrival ? FlightDirection.Departure : FlightDirection.Arrival, m.Callsign[..3] + k.ToString(CultureInfo.InvariantCulture), route);
            }
            if (end is not { } known) { lost.Add($"{m.Callsign} {m.Type}"); continue; }
            // from the runway with the usual taxi: a stop on the way, a tow or a crew running its checks would move the gate time by an hour
            double usual = m.Runway + (m.Direction == FlightDirection.Arrival ? taxiIn : -taxiOut) * 60;
            seen.Add(new Seen(m, known.Other, m.Blocks is { } b2 && Math.Abs(b2 - usual) < 900 ? b2 : usual));
        }
        return (seen, taxiIn, taxiOut, new Report(moves.Count, line.Count, seen.Count, line.Count(m => m.FromGround), line.Count(m => m.Blocks is not null), 0, lost));
    }

    private sealed class Group
    {
        public required FlightDirection Way;
        public required string Callsign;
        public required int Scheduled;
        public List<(Seen Flight, int Day, int Delay)> Days = [];
    }

    /// <summary>
    /// A schedule from what was seen. With <paramref name="cyclic"/> the days are a week that repeats: what falls after its last
    /// midnight is its first day's.
    /// </summary>
    public static FlightPack Pack(AirportInfo airport, CivilZone zone, DateOnly firstDay, int days, bool cyclic, FlightSource source, DateTime? asOf,
        IReadOnlyList<Seen> flights, int taxiIn, int taxiOut, StandingData data, out int repeated)
    {
        double Local(double unix) => (zone.ToLocal(DateTime.UnixEpoch.AddSeconds(unix)) - firstDay.ToDateTime(TimeOnly.MinValue)).TotalMinutes;
        var groups = new List<Group>();
        foreach (var g in flights.GroupBy(f => (f.Move.Direction, f.Move.Callsign)).OrderBy(g => g.Key.Direction).ThenBy(g => g.Key.Callsign, StringComparer.Ordinal))
            groups.AddRange(Cluster(g.Select(f => (f, Local(f.Blocks))).ToList()).Select(c => ToGroup(g.Key.Direction, g.Key.Callsign, c)));
        // what a flight seen once or twice is late by, usually: the middle of those whose timetable is known
        var known = groups.Where(g => g.Days.Count >= 3).ToList();
        repeated = known.Count;
        foreach (var way in new[] { FlightDirection.Arrival, FlightDirection.Departure })
        {
            var delays = known.Where(g => g.Way == way).SelectMany(g => g.Days.Select(d => d.Delay)).Order().ToList();
            int usual = delays.Count >= 10 ? delays[delays.Count / 2] : way == FlightDirection.Departure ? 8 : 0;
            foreach (var g in groups.Where(g => g.Way == way && g.Days.Count < 3)) Move(g, usual);
        }

        var rows = new List<FlightRow>();
        var at = new Dictionary<Seen, (int Row, int Day)>(ReferenceEqualityComparer.Instance);
        foreach (var g in groups.OrderBy(g => g.Way).ThenBy(g => g.Scheduled).ThenBy(g => g.Callsign, StringComparer.Ordinal))
        {
            string type = g.Days.GroupBy(d => d.Flight.Move.Type).OrderByDescending(t => t.Count()).ThenBy(t => t.Key, StringComparer.Ordinal).First().Key;
            string other = g.Days.GroupBy(d => d.Flight.Other.Icao).OrderByDescending(t => t.Count()).ThenBy(t => t.Key, StringComparer.Ordinal).First().Key;
            var flown = new DayFlown?[days];
            int row = rows.Count;
            foreach (var (f, day, delay) in g.Days)
            {
                int d = cyclic ? (day % days + days) % days : day;
                if (d < 0 || d >= days || flown[d] is not null || delay is < -240 or > 1440) continue;
                flown[d] = new DayFlown(delay, f.Move.Type == type ? null : f.Move.Type, false);
                at[f] = (row, d);
            }
            if (flown.Any(d => d is not null)) rows.Add(new FlightRow(g.Way, g.Callsign, other, type, g.Scheduled, flown));
        }

        var links = new Dictionary<(int, int, int), uint>();
        foreach (var plane in flights.GroupBy(f => f.Move.Hex))
        {
            var l = plane.OrderBy(f => f.Move.Runway).ToList();
            for (int i = 0; i + 1 < l.Count; i++)
            {
                if (l[i].Move.Direction != FlightDirection.Arrival || l[i + 1].Move.Direction != FlightDirection.Departure) continue;
                if (!at.TryGetValue(l[i], out var a) || !at.TryGetValue(l[i + 1], out var d)) continue;
                int offset = d.Day - a.Day;
                if (offset < 0 && cyclic) offset += days;
                if (offset is < 0 or > 2) continue;
                var key = (a.Row, d.Row, offset);
                links[key] = links.GetValueOrDefault(key) | 1u << a.Day;
            }
        }
        var lines = new Dictionary<string, AirlineInfo>(StringComparer.Ordinal);
        foreach (string code in rows.Select(r => r.Callsign[..3]).SelectMany(c => new[] { c, FlightRules.Seller(c) }))
            if (data.ByCode(code) is { } line) lines.TryAdd(code, line);
        var ends = rows.Select(r => r.Other).Distinct().Order(StringComparer.Ordinal).Select(o => data.Airport(o)!).ToArray();
        return new FlightPack(FlightPack.Format, airport, zone.Iana, source, firstDay, days, asOf, taxiIn, taxiOut, FlightPack.Odbl,
            [.. lines.Values.OrderBy(l => l.Icao, StringComparer.Ordinal)], ends, [.. rows.Select(FlightPack.Format1)],
            [.. links.OrderBy(l => l.Key).Select(l => FlightPack.Format1(new TurnLink(l.Key.Item1, l.Key.Item2, l.Key.Item3, l.Value)))]);
    }

    /// <summary>Parts one callsign's times into flights at about the same time of day (a callsign may fly twice a day).</summary>
    private static List<List<(Seen, double)>> Cluster(List<(Seen Flight, double At)> l)
    {
        const double gap = 100;
        double Of(double at) => (at % 1440 + 1440) % 1440;
        var order = l.OrderBy(x => Of(x.At)).ToList();
        // a circle again: start after the widest gap, so that a flight about midnight stays one
        int start = 0;
        double widest = -1;
        for (int i = 0; i < order.Count; i++)
        {
            double g = (Of(order[i].At) - Of(order[(i + order.Count - 1) % order.Count].At) + 1440) % 1440;
            if (order.Count == 1) g = 1440;
            if (g > widest) (widest, start) = (g, i);
        }
        var sets = new List<List<(Seen, double)>>();
        double last = double.NaN;
        for (int i = 0; i < order.Count; i++)
        {
            var x = order[(start + i) % order.Count];
            if (sets.Count == 0 || (Of(x.At) - last + 1440) % 1440 > gap) sets.Add([]);
            sets[^1].Add(x);
            last = Of(x.At);
        }
        return sets;
    }

    private static Group ToGroup(FlightDirection way, string callsign, List<(Seen Flight, double At)> l)
    {
        // minutes of the day unwrapped round the first, so 23:50 and 00:10 are twenty minutes apart
        double first = l[0].At % 1440;
        var day = l.Select(x => first + ((x.At % 1440 - first + 720) % 1440 + 1440) % 1440 - 720).Order().ToList();
        // aircraft leave late more than early: the timetable is near the early end of what is seen, arrivals are padded and nearer the middle
        double q = day[(int)Math.Floor((day.Count - 1) * (way == FlightDirection.Departure ? 0.25 : 0.4))];
        var g = new Group { Way = way, Callsign = callsign, Scheduled = Wrap(Round5(q)) };
        foreach (var (f, at) in l) g.Days.Add(On(g.Scheduled, f, at));
        return g;
    }

    private static (Seen, int, int) On(int scheduled, Seen f, double at)
    {
        int d = (int)Math.Round((at - scheduled) / 1440);
        return (f, d, (int)Math.Round(at - scheduled - d * 1440));
    }

    /// <summary>Puts the timetable of a flight seen too seldom the usual delay before it.</summary>
    private static void Move(Group g, int usual)
    {
        var at = g.Days.Select(d => (d.Flight, At: d.Day * 1440.0 + g.Scheduled + d.Delay)).ToList();
        g.Scheduled = Wrap(Round5(g.Scheduled + g.Days.Min(d => d.Delay) - usual));
        g.Days = [.. at.Select(x => On(g.Scheduled, x.Flight, x.At))];
    }

    private static int Round5(double m) => (int)Math.Round(m / 5, MidpointRounding.AwayFromZero) * 5;
    private static int Wrap(int m) => (m % 1440 + 1440) % 1440;
}
