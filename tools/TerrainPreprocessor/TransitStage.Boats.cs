using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Boat lines in <c>--transit</c> (#379, the CGN steamers): GTFS <c>route_type</c> 4 / 1000-1099 / 1200, read over the whole
/// service day, each pattern's route over the lake from berth to berth (<see cref="BoatRoute"/>) on the region's water and its
/// landings (<c>landings.json</c>, #377). No OSM: a lake route is the water itself.
///
/// <para>
/// <b>The repeated period</b> (#72's Taktfahrplan, as the buses): the game's timetable runs on the simulation clock, while the
/// sky's day passes in 24 real minutes by default, so a real day's boats cannot be replayed by the sky. A boat line repeats at
/// its own headway instead (<see cref="TransitLine.PeriodS"/>: the median gap between the first direction's departures that
/// day, whole minutes), one trip per direction a period, the trips nearest midday (their times and the gap between the two
/// directions kept). Its service day on the sky's clock is the first departure to the last arrival
/// (<see cref="TransitLine.ServiceFromS"/>/<see cref="TransitLine.ServiceToS"/>).
/// </para>
/// </summary>
public static partial class TransitStage
{
    /// <summary>
    /// The day boat lines are read on when no <c>--gtfs-date</c> is given: a Tuesday in July 2026, in CGN's summer service (its
    /// winter timetable keeps few of the summer lines). The shots' date is July too (<c>--date 2027-07-15</c>).
    /// </summary>
    public const int BoatDate = 20260714;

    /// <summary>
    /// What the steamer (#303) keeps up between landings (m/s), the time it needs to get away and come alongside (s), and its
    /// least turnaround at a terminus (s): a trip is never timed shorter than it can run (<see cref="BuildBoatLine"/>).
    /// </summary>
    public const double SteamerServiceSpeed = 6.0, SteamerManoeuvreS = 240;
    public const int TurnaroundS = 180;

    /// <summary>One boat line from its day: its patterns' berths, the water routes between them, its trips; null (and why) when a berth or a path is missing.</summary>
    private static TransitLine? BuildBoatLine(Gtfs.LineKey key, Gtfs.LineFeed feed, Gtfs.HourResult day, List<List<(double E, double N)>> stopsLv95,
        IShoreSampler shore, List<Landing> landings, string source, Action<string> Log, out string? why)
    {
        why = null;
        var line = new TransitLine
        {
            Id = $"{BoatOperator(feed.Agency)}-{key.ShortName}", Number = key.ShortName, Operator = feed.Agency, Mode = TransitMode.Boat,
            Colour = feed.Colour, TextColour = feed.TextColour,
            Source = $"{source}; berths landings.json (swissTLM3D) or planned; route over the region's lake beds",
        };
        if (line.Colour.Length == 0) line.Colour = TransitColours.Normalise("#1E4A8C");   // CGN's navy, until the feed gives one
        for (int pi = 0; pi < day.Patterns.Count; pi++)
        {
            var hp = day.Patterns[pi];
            var berths = new List<BoatRoute.Berth>();
            for (int s = 0; s < hp.Stops.Count; s++)
            {
                var (e, n) = stopsLv95[pi][s];
                if (double.IsNaN(shore.Ground(e, n)))
                {
                    why = $"pattern {pi}: {hp.Stops[s].Name} ({e:F0}, {n:F0}) is outside the region's tiles";
                    return null;
                }
                if (BoatRoute.BerthFor(hp.Stops[s].Name, e, n, landings, shore) is not { } b)
                {
                    why = $"pattern {pi}: no water for a berth near {hp.Stops[s].Name} ({e:F0}, {n:F0})";
                    return null;
                }
                double off = Math.Sqrt((b.E - e) * (b.E - e) + (b.N - n) * (b.N - n));
                Log($"  {hp.Stops[s].Name}: berth ({b.E:F0}, {b.N:F0}) heading {b.Heading:F0}, {b.Source}, {off:F0} m from the GTFS stop, level {b.Level:F2}");
                berths.Add(b);
            }
            if (BoatRoute.Plan(berths, shore, Log) is not var (points, at))
            {
                why = $"pattern {pi}: no water path between its berths";
                return null;
            }
            // the route walked with the hull on it before anything sails it
            var check = BoatRoute.Check(points, at, shore);
            Log($"  route check: {(check.Ok ? "ok" : "FAILED")}: {check}");
            var pattern = new TransitPattern { Headsign = hp.Headsign };
            double d = 0;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (i > 0) d += Math.Sqrt((p.E - points[i - 1].E) * (p.E - points[i - 1].E) + (p.N - points[i - 1].N) * (p.N - points[i - 1].N));
                pattern.Route.Add(new TransitRoutePoint(SwissGeodesy.ToEcef(p.E, p.N, p.Z), Math.Round(d, 2)));
            }
            pattern.Spans = [new TransitRouteSpan(0, Math.Round(d, 2), TransitMatch.Matched)];
            for (int s = 0; s < hp.Stops.Count; s++)
            {
                var b = berths[s];
                pattern.Stops.Add(new TransitStop
                {
                    Id = hp.Stops[s].Place, Name = hp.Stops[s].Name, DistanceM = Math.Round(at[s] - at[0], 2),
                    Side = -1, Platform = hp.Stops[s].Platform, PlatformId = hp.Stops[s].Id,
                    Pos = SwissGeodesy.ToEcef(b.E, b.N, double.IsNaN(b.Level) ? SwissGeodesy.GroundH - 50 : b.Level),
                });
            }
            Log($"{key} pattern {pi} to {hp.Headsign}: {hp.Stops.Count} landings, {d:F0} m over the water, {points.Count} points; {hp.Trips.Count} boats that day "
                + $"(first {Clock(hp.Trips.Min(t => t.StartS))}, last {Clock(hp.Trips.Max(t => t.StartS))})");
            line.Patterns.Add(pattern);
            foreach (var t in hp.Trips)
                line.Trips.Add(new TransitTrip { Pattern = pi, StartS = t.StartS, ArriveS = t.ArriveS, DepartS = t.DepartS, GtfsTripId = t.Id, Headsign = t.Headsign });
        }
        // the repeated period: the first direction's median headway that day
        var starts0 = day.Patterns[0].Trips.Select(t => t.StartS).Order().ToList();
        var gaps = starts0.Zip(starts0.Skip(1), (a, b) => b - a).Where(g => g > 0).Order().ToList();
        int period = gaps.Count == 0 ? 3600 : Math.Max(600, (int)Math.Round(gaps[gaps.Count / 2] / 60.0) * 60);
        line.PeriodS = period;
        line.ServiceFromS = day.Patterns.SelectMany(p => p.Trips).Min(t => t.StartS);
        line.ServiceToS = day.Patterns.SelectMany(p => p.Trips).Max(t => t.StartS + t.ArriveS[^1]);
        // one trip a direction: a first-direction trip and, for each other direction, the trip leaving after it arrives (the
        // boat turning round) within a period; of those pairs, the one nearest midday
        TransitTrip? Next(TransitTrip t0, int pi) => line.Trips.Where(t => t.Pattern == pi && t.StartS >= t0.StartS + t0.ArriveS[^1]
            && t.StartS - (t0.StartS + t0.ArriveS[^1]) < period).OrderBy(t => t.StartS).FirstOrDefault();
        var firsts = line.Trips.Where(t => t.Pattern == 0).ToList();
        var day0 = firsts.Where(t => Enumerable.Range(1, line.Patterns.Count - 1).All(pi => Next(t, pi) != null))
            .OrderBy(t => Math.Abs(t.StartS - 12 * 3600)).FirstOrDefault()
            ?? firsts.OrderBy(t => Math.Abs(t.StartS - 12 * 3600)).First();
        var kept = new List<TransitTrip> { day0 };
        for (int pi = 1; pi < line.Patterns.Count; pi++)
            if ((Next(day0, pi) ?? line.Trips.Where(t => t.Pattern == pi).OrderBy(t => Math.Abs(t.StartS - day0.StartS)).FirstOrDefault()) is { } t1) kept.Add(t1);
        Log($"{key}: {line.Trips.Count} trips that day, {Clock(line.ServiceFromS)} to {Clock(line.ServiceToS)}; repeated every {period / 60} min "
            + $"(gaps {string.Join(" ", gaps.Select(g => g / 60))} min), the trips of {string.Join(", ", kept.Select(t => Clock(t.StartS)))}");
        // the steamer is slower than the line's real boats (CGN runs N4 with small motor boats): each trip runs at least as
        // long as the steamer needs (its route at 6 m/s and 4 min to get away and come in slowly), the stops' times stretched
        // alike; the next trip leaves at least 3 min after it arrives; the period grows only if the round no longer fits
        kept = kept.OrderBy(t => t.StartS).ToList();
        int clock = kept[0].StartS;
        for (int i = 0; i < kept.Count; i++)
        {
            var t = kept[i];
            double need = line.Patterns[t.Pattern].LengthM / SteamerServiceSpeed + SteamerManoeuvreS;
            int was = t.ArriveS[^1];
            if (was < need)
            {
                double k = need / Math.Max(1, was);
                t.ArriveS = t.ArriveS.Select(a => (int)Math.Round(a * k)).ToArray();
                t.DepartS = t.DepartS.Select((d, j) => Math.Max(t.ArriveS[j], (int)Math.Round(d * k))).ToArray();
                Log($"{key}: the {Clock(t.StartS)} trip stretched from {was / 60.0:F1} to {t.ArriveS[^1] / 60.0:F1} min for the steamer");
            }
            if (t.StartS < clock) { Log($"{key}: the {Clock(t.StartS)} trip leaves at {Clock(clock)}, after the steamer is in"); t.StartS = clock; }
            clock = t.StartS + t.ArriveS[^1] + TurnaroundS;
        }
        if (clock - kept[0].StartS > period)
        {
            int grown = (int)Math.Ceiling((clock - kept[0].StartS) / 60.0) * 60;
            Log($"{key}: the round takes {(clock - kept[0].StartS) / 60} min: repeated every {grown / 60} min instead of {period / 60}");
            line.PeriodS = period = grown;
        }
        foreach (var t in kept) t.StartS %= period;
        line.Trips = kept;
        line.Name = string.Join(" - ", line.Patterns.Select(p => p.Headsign).Reverse());
        line.Trips.Sort((a, b) => a.Pattern != b.Pattern ? a.Pattern.CompareTo(b.Pattern) : a.StartS.CompareTo(b.StartS));
        return line;
    }

    /// <summary>A boat operator's id part: its first word when it is an acronym (<c>CGN SA</c> → <c>cgn</c>), else <see cref="Gtfs.Slug"/>.</summary>
    private static string BoatOperator(string agency)
    {
        string first = agency.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        return first.Length >= 2 && first.All(char.IsUpper) ? first.ToLowerInvariant() : Gtfs.Slug(agency);
    }

    private static string Clock(int s) => $"{s / 3600:00}:{s / 60 % 60:00}";
}
