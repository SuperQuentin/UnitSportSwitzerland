using System.Globalization;
using System.Text;
using UnitSport.Airports.Flights;
using UnitSport.Terrain.Format;

namespace UnitSport.FlightService;

/// <summary>
/// One airport's live days. It keeps the reports of the last days, finds the movements in them as the recorder does, and lays them over
/// the timetable known so far (the recorded week that ships with the game): what has flown has its true times, what is due is
/// expected, what never came is cancelled, what nobody expected is added.
/// </summary>
/// <remarks>
/// Polls are minutes apart, so an aircraft is seen a few times on its way in or out, often never on the runway. A landing
/// or take-off is therefore also read from the last or first sight of it, further out than in the archive's dense tracks.
/// </remarks>
public sealed class LiveBoard(Watched at, FlightPack start, StandingData data, string? file = null)
{
    /// <summary>The timetable known so far: seven days that repeat. It starts as the recorded week and takes in each day that is over.</summary>
    public FlightPack Week { get; private set; } = start;
    private int[] _from = [];
    private DateOnly _learned;
    /// <summary>Yesterday, today and tomorrow.</summary>
    public const int Days = 3;
    /// <summary>What is looked at: an approach from this far takes about as long as the time between two looks without a key.</summary>
    private const double NearMetres = 80_000, HighFeet = 18_000;
    /// <summary>A flight expected and not seen this long after its time does not come, minutes. Long: a big delay is not a cancellation.</summary>
    private const int GivenUp = 240;
    private const double Keep = 2.5 * 86_400, Lost = 900, Gap = 1500;

    private readonly CivilZone _zone = FlightZones.Find(start.Zone) ?? CivilZone.Zurich;
    private readonly Dictionary<string, (string Type, List<Fix> Fixes, List<(double At, string Callsign)> Calls)> _planes = new(StringComparer.Ordinal);
    /// <summary>When the feed answered for this airport: a flight can be missed only while somebody looked.</summary>
    private readonly List<double> _looks = [];

    public Watched At => at;

    public void Add(IEnumerable<(string Hex, string Type, string Callsign, Fix Fix)> seen, double now)
    {
        _looks.Add(now);
        foreach (var (hex, type, call, fix) in seen)
        {
            if (hex.Length == 0 || !AircraftKind.Known(type) || at.Distance(fix.Lat, fix.Lon) > NearMetres || fix.Feet - at.ElevationFeet > HighFeet) continue;
            if (!_planes.TryGetValue(hex, out var p)) _planes[hex] = p = (type, [], []);
            if (p.Fixes.Count > 0 && fix.At <= p.Fixes[^1].At) continue;
            // an aircraft parked with its transponder on: its last report is enough
            if (p.Fixes.Count > 1 && fix.Feet is null && p.Fixes[^1].Feet is null && p.Fixes[^2].Feet is null && fix.Knots < 2 && p.Fixes[^1].Knots < 2) p.Fixes[^1] = fix;
            else p.Fixes.Add(fix);
            if (call.Length > 0 && (p.Calls.Count == 0 || p.Calls[^1].Callsign != call)) p.Calls.Add((fix.At, call));
        }
        _looks.RemoveAll(t => t < now - Keep);
        foreach (var (hex, p) in _planes.ToList())
        {
            p.Fixes.RemoveAll(f => f.At < now - Keep);
            if (p.Fixes.Count == 0) _planes.Remove(hex);
        }
    }

    /// <summary>The movements in what was seen: from sparse reports, the runway time by the distance and height left.</summary>
    public List<Movement> Moves(double now)
    {
        var l = new List<Movement>();
        foreach (var (hex, p) in _planes)
        {
            string Call(double t, bool leaves)
            {
                string best = "";
                foreach (var c in p.Calls) { if (c.At > t + (leaves ? 600 : 30)) break; best = c.Callsign; }
                return best;
            }
            double High(Fix f) => (f.Feet ?? at.ElevationFeet) - at.ElevationFeet;
            var f = p.Fixes;
            double? arrived = null;
            for (int i = 0; i < f.Count; i++)
            {
                bool first = i == 0 || f[i].At - f[i - 1].At > Gap, last = i + 1 == f.Count || f[i + 1].At - f[i].At > Gap;
                double away = at.Distance(f[i].Lat, f[i].Lon);
                if (f[i].Feet is null)
                {
                    // on the ground, in the air at the look before or after
                    if (!first && f[i - 1].Feet is not null) Arrive(Math.Min(f[i].At, f[i - 1].At + at.Distance(f[i - 1].Lat, f[i - 1].Lon) / 90), true);
                    if (!last && f[i + 1].Feet is not null) Leave(Math.Max(f[i].At, f[i + 1].At - Math.Max(High(f[i + 1]) / 1800 * 60, at.Distance(f[i + 1].Lat, f[i + 1].Lon) / 130)), true);
                    continue;
                }
                // out of sight low and coming in; the look must have come since, or it is still on its way
                bool inbound = !first && f[i - 1].Feet is not null ? away < at.Distance(f[i - 1].Lat, f[i - 1].Lon) && High(f[i - 1]) >= High(f[i]) - 200 : Toward(f[i]) > 0.5;
                if (last && inbound && away < 50_000 && High(f[i]) < away / 1000 * 220 + 2500 && now - f[i].At > Lost && _looks.Any(t => t > f[i].At + 300)) Arrive(f[i].At + away / (75 + away / 1400), false);
                if (first && Toward(f[i]) < -0.2 && High(f[i]) < away / 1000 * 330 + 3000 && (last || High(f[i + 1]) > High(f[i])))
                    Leave(f[i].At - Math.Max(High(f[i]) / 1800 * 60, away / 130), false);
            }
            void Arrive(double t, bool ground) { l.Add(new Movement(at.Icao, FlightDirection.Arrival, Call(t, false), hex, p.Type, t, null, ground, null, null)); arrived = t; }
            void Leave(double t, bool ground)
            {
                if (arrived is { } a && t - a < 480) { l.RemoveAt(l.Count - 1); arrived = null; return; }   // it went around
                l.Add(new Movement(at.Icao, FlightDirection.Departure, Call(t, true), hex, p.Type, t, null, ground, null, null));
            }
        }
        return l;
    }

    /// <summary>1: flies straight at the airport, -1: straight away from it.</summary>
    private double Toward(Fix f)
    {
        if (f.Track is not { } track) return 0;
        double bearing = Math.Atan2((at.Lon - f.Lon) * Math.Cos(at.Lat * Math.PI / 180), at.Lat - f.Lat);
        return Math.Cos(track * Math.PI / 180 - bearing);
    }

    /// <summary>The pack for the game, as of now.</summary>
    public FlightPack Pack(DateTime nowUtc)
    {
        Learn(nowUtc);
        return Build(nowUtc);
    }

    /// <summary>
    /// Once a day, in the morning: what flew yesterday is the timetable for that day of the week from now on. A flight that did not
    /// come is expected once more, then no longer. A day the feed was down for much of teaches nothing.
    /// </summary>
    private void Learn(DateTime nowUtc)
    {
        var local = _zone.ToLocal(nowUtc);
        var day = DateOnly.FromDateTime(local).AddDays(-1);
        if (local.Hour < 5 || _learned >= day) return;
        _learned = day;
        if (_looks.Select(t => _zone.ToLocal(DateTime.UnixEpoch.AddSeconds(t))).Where(t => DateOnly.FromDateTime(t) == day).Select(t => t.Hour).Distinct().Count() < 20) return;
        var p = Build(nowUtc);
        int w = WeekDay(day);
        var rows = Week.Rows.Select(r => r with { Days = [.. r.Days.Select((d, i) => i == w ? null : d)] }).ToList();
        var to = new int[p.Rows.Count];
        for (int i = 0; i < p.Rows.Count; i++)
        {
            to[i] = _from[i];
            if (p.Rows[i].Days[0] is not { } was || was.Cancelled && _from[i] >= 0 && Week.Rows[_from[i]].Days[w] is { Cancelled: true }) continue;
            if (to[i] < 0)
            {
                // the same flight on another day of the week, at about the same time
                to[i] = rows.FindIndex(r => r.Direction == p.Rows[i].Direction && r.Callsign == p.Rows[i].Callsign && r.Days[w] is null && Math.Abs(r.Scheduled - p.Rows[i].Scheduled) < 100);
                if (to[i] < 0) { to[i] = rows.Count; rows.Add(p.Rows[i] with { Days = new DayFlown?[7] }); }
                else was = was with { Delay = was.Delay + p.Rows[i].Scheduled - rows[to[i]].Scheduled };
            }
            rows[to[i]].Days[w] = was;
        }
        var links = Week.Links.Select(l => l with { Days = l.Days & ~(1u << w) }).ToList();
        foreach (var l in p.Links)
            if ((l.Days & 1) != 0 && to[l.Arrival] >= 0 && to[l.Departure] >= 0) links.Add(new TurnLink(to[l.Arrival], to[l.Departure], l.Offset, 1u << w));
        // the rows nothing is left of go, and the turns follow the ones that move up
        var kept = Enumerable.Range(0, rows.Count).Where(i => rows[i].Days.Any(d => d is not null)).ToList();
        var now = kept.Select((old, i) => (old, i)).ToDictionary(x => x.old, x => x.i);
        var turns = links.Where(l => l.Days != 0 && now.ContainsKey(l.Arrival) && now.ContainsKey(l.Departure)).Select(l => l with { Arrival = now[l.Arrival], Departure = now[l.Departure] })
            .GroupBy(l => (l.Arrival, l.Departure, l.Offset)).OrderBy(g => g.Key).Select(g => new TurnLink(g.Key.Arrival, g.Key.Departure, g.Key.Offset, g.Aggregate(0u, (a, l) => a | l.Days)));
        Week = new FlightPack(FlightPack.Format, Week.Airport, Week.Zone, FlightSource.Recorded, Week.FirstDay, 7, null, Week.TaxiIn, Week.TaxiOut, FlightPack.Odbl,
            p.Airlines, p.Airports, [.. kept.Select(i => FlightPack.Format1(rows[i]))], [.. turns.Select(FlightPack.Format1)]);
    }

    private FlightPack Build(DateTime nowUtc)
    {
        double now = (nowUtc - DateTime.UnixEpoch).TotalSeconds;
        var first = DateOnly.FromDateTime(_zone.ToLocal(nowUtc)).AddDays(-1);
        double nowLocal = (_zone.ToLocal(nowUtc) - first.ToDateTime(TimeOnly.MinValue)).TotalMinutes;
        double Local(double unix) => (_zone.ToLocal(DateTime.UnixEpoch.AddSeconds(unix)) - first.ToDateTime(TimeOnly.MinValue)).TotalMinutes;

        // what the timetable expects these three days
        var rows = new List<FlightRow>();
        var from = new List<int>();
        for (int r = 0; r < Week.Rows.Count; r++)
        {
            var days = new DayFlown?[Days];
            for (int d = 0; d < Days; d++)
                if (Week.Rows[r].Days[WeekDay(first.AddDays(d))] is { } was) days[d] = new DayFlown(null, was.Type, false);
            if (days.All(d => d is null)) continue;
            rows.Add(Week.Rows[r] with { Days = days });
            from.Add(r);
        }

        // what was seen, on the row it belongs to
        var moves = Moves(now).Where(m => data.AirlineOf(m.Callsign) is not null).OrderBy(m => m.Runway).ToList();
        var known = rows.SelectMany((r, i) => Enumerable.Range(0, Days).Where(d => r.Days[d] is not null).Select(d => (Row: i, Day: d))).ToList();
        var placed = new Dictionary<Movement, (int Row, int Day)>(ReferenceEqualityComparer.Instance);
        var taken = new HashSet<(int, int)>();
        foreach (var m in moves)
        {
            bool arrives = m.Direction == FlightDirection.Arrival;
            double blocks = Local(m.Runway) + (arrives ? Week.TaxiIn : -Week.TaxiOut);
            (int Row, int Day)? best = null;
            double bestOff = 300;
            foreach (var k in known)
            {
                if (rows[k.Row].Direction != m.Direction || rows[k.Row].Callsign != m.Callsign || taken.Contains(k)) continue;
                double off = Math.Abs(blocks - (k.Day * 1440 + rows[k.Row].Scheduled));
                if (off < bestOff) (best, bestOff) = (k, off);
            }
            if (best is null)
            {
                // nobody expected it: its timetable is what a flight seen once gets
                if (data.OtherEnd(m.Callsign, at.Icao, m.Direction) is not { } other) continue;
                int s = (int)Math.Round((blocks - (arrives ? 0 : 5)) / 5) * 5, day = (int)Math.Floor(s / 1440.0);
                if (day is < 0 or >= Days) continue;
                rows.Add(new FlightRow(m.Direction, m.Callsign, other.Icao, m.Type, s - day * 1440, new DayFlown?[Days]));
                from.Add(-1);
                best = (rows.Count - 1, day);
            }
            var (row, d) = best.Value;
            int delay = Math.Clamp((int)Math.Round(blocks - (d * 1440 + rows[row].Scheduled)), -240, 1440);
            rows[row].Days[d] = new DayFlown(delay, m.Type == rows[row].Type ? null : m.Type, false);
            taken.Add((row, d));
            placed[m] = (row, d);
        }

        var calls = _planes.Values.SelectMany(p => p.Calls).Select(c => (c.Callsign, Day: (int)Math.Floor(Local(c.At) / 1440))).ToHashSet();
        // what was expected and has not been seen: late by the minute, and after a long while not coming, if somebody was looking
        for (int r = 0; r < rows.Count; r++)
            for (int d = 0; d < Days; d++)
            {
                if (rows[r].Days[d] is not { Delay: null } due) continue;
                double at0 = d * 1440 + rows[r].Scheduled, late = nowLocal - at0;
                // seen on the runway some taxi and a few polls after it left or before it is in
                double unseen = rows[r].Direction == FlightDirection.Departure ? Week.TaxiOut + 15 : 15;
                if (late < unseen) continue;
                int looks = _looks.Count(t => Local(t) > at0 - 30 && Local(t) < at0 + GivenUp);
                if (looks < 4) rows[r].Days[d] = due with { Delay = 0 };   // the feed was down: as the timetable says
                else if (calls.Contains((rows[r].Callsign, d))) rows[r].Days[d] = due with { Delay = 0 };   // it was about, its landing or take-off was missed
                else if (late > GivenUp || Seldom(from[r])) rows[r].Days[d] = due with { Cancelled = true };
                else rows[r].Days[d] = due with { Delay = (int)Math.Ceiling(late - unseen + 5) };
            }
        // a flight recorded on one day of the week only was perhaps never one of this week: it is not "cancelled", it is not there
        for (int r = 0; r < rows.Count; r++)
            for (int d = 0; d < Days; d++)
                if (from[r] >= 0 && Seldom(from[r]) && rows[r].Days[d] is { Cancelled: true }) rows[r].Days[d] = null;

        _from = [.. from];

        // turns: the aircraft that were seen both ways, then the timetable's for what is still to come
        var links = new Dictionary<(int, int, int), uint>();
        var paired = new HashSet<(int, int)>();
        void Link((int Row, int Day) a, (int Row, int Day) o)
        {
            if (o.Day < a.Day || !paired.Add(a)) return;
            if (!paired.Add(o)) { paired.Remove(a); return; }
            var key = (a.Row, o.Row, o.Day - a.Day);
            links[key] = links.GetValueOrDefault(key) | 1u << a.Day;
        }
        foreach (var plane in moves.GroupBy(m => m.Hex))
        {
            var l = plane.ToList();
            for (int i = 0; i + 1 < l.Count; i++)
                if (l[i].Direction == FlightDirection.Arrival && l[i + 1].Direction == FlightDirection.Departure && placed.TryGetValue(l[i], out var a) && placed.TryGetValue(l[i + 1], out var o)) Link(a, o);
        }
        var back = from.Select((w, i) => (w, i)).Where(x => x.w >= 0).ToDictionary(x => x.w, x => x.i);
        foreach (var l in Week.Links)
            for (int d = 0; d < Days; d++)
                if ((l.Days >> WeekDay(first.AddDays(d)) & 1) != 0 && d + l.Offset < Days && back.TryGetValue(l.Arrival, out int a) && back.TryGetValue(l.Departure, out int o)
                    && rows[a].Days[d] is { Cancelled: false } && rows[o].Days[d + l.Offset] is { Cancelled: false } && !taken.Contains((o, d + l.Offset))) Link((a, d), (o, d + l.Offset));

        var lines = Week.Airlines.ToDictionary(x => x.Icao);
        foreach (string code in rows.Select(r => r.Callsign[..3]).SelectMany(c => new[] { c, FlightRules.Seller(c) })) if (data.ByCode(code) is { } line) lines.TryAdd(code, line);
        var ends = Week.Airports.ToDictionary(x => x.Icao);
        foreach (var r in rows) if (data.Airport(r.Other) is { } o) ends.TryAdd(r.Other, o);
        return new FlightPack(FlightPack.Format, Week.Airport, Week.Zone, FlightSource.Live, first, Days, nowUtc, Week.TaxiIn, Week.TaxiOut, FlightPack.Odbl,
            [.. lines.Values.OrderBy(x => x.Icao, StringComparer.Ordinal)], [.. ends.Values.OrderBy(x => x.Icao, StringComparer.Ordinal)],
            [.. rows.Select(FlightPack.Format1)], [.. links.OrderBy(l => l.Key).Select(l => FlightPack.Format1(new TurnLink(l.Key.Item1, l.Key.Item2, l.Key.Item3, l.Value)))]);
    }

    private bool Seldom(int row) => row >= 0 && Week.Rows[row].Days.Count(d => d is not null) < 2;

    private int WeekDay(DateOnly d) => ((d.DayNumber - Week.FirstDay.DayNumber) % 7 + 7) % 7;

    // ---- between two runs of the service ----

    public void Save()
    {
        if (file is null) return;
        File.WriteAllText(file + ".week", Week.ToJson());
        var s = new StringBuilder($"learned {_learned.DayNumber}\nlooks " + string.Join(' ', _looks.Select(t => t.ToString("0", CultureInfo.InvariantCulture)))).Append('\n');
        foreach (var (hex, p) in _planes) s.Append(ArchiveExtract.Write(new NearDay(at.Icao, hex, p.Type, p.Fixes, p.Calls, []))).Append('\n');
        File.WriteAllText(file + ".part", s.ToString());
        File.Move(file + ".part", file, true);
    }

    /// <summary>A missing or broken file is a start from nothing.</summary>
    public void Load()
    {
        if (file is null || !File.Exists(file)) return;
        try
        {
            if (File.Exists(file + ".week") && FlightPack.Parse(File.ReadAllBytes(file + ".week"), at.Icao) is { Days: 7 } w && w.Zone == Week.Zone) Week = w;
            foreach (string line in File.ReadLines(file))
            {
                if (line.StartsWith("learned ", StringComparison.Ordinal)) { _learned = DateOnly.FromDayNumber(int.Parse(line[8..], CultureInfo.InvariantCulture)); continue; }
                if (line.StartsWith("looks ", StringComparison.Ordinal)) { _looks.AddRange(line[6..].Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(t => double.Parse(t, CultureInfo.InvariantCulture))); continue; }
                var d = ArchiveExtract.Parse(line);
                _planes[d.Hex] = (d.Type, d.Fixes, d.Calls);
            }
        }
        catch (Exception e) when (e is IOException or FormatException or IndexOutOfRangeException or ArgumentException) { _planes.Clear(); _looks.Clear(); }
    }
}

/// <summary>The packs and their index on disk, for a web server: a file is written only when it changed, the index last.</summary>
public static class PackWriter
{
    public static int Write(string dir, IReadOnlyList<FlightPack> packs, DateTime now)
    {
        Directory.CreateDirectory(dir);
        int written = 0;
        var index = new Dictionary<string, string>();
        foreach (var p in packs)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(p.ToJson());
            index[p.Airport.Icao] = FlightIndex.Hash(bytes);
            written += Put(Path.Combine(dir, p.Airport.Icao + ".json"), bytes);
        }
        if (written > 0) Put(Path.Combine(dir, FlightIndex.FileName), Encoding.UTF8.GetBytes(new FlightIndex(FlightPack.Format, now, index).ToJson()));
        return written;
    }

    private static int Put(string path, byte[] bytes)
    {
        if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes)) return 0;
        File.WriteAllBytes(path + ".part", bytes);
        File.Move(path + ".part", path, true);
        return 1;
    }
}
