using UnitSport.Terrain.Format;

namespace UnitSport.Tools.Preprocessor;

/// <summary>
/// Boat lines in <c>--transit</c> (#379, the CGN steamers): GTFS <c>route_type</c> 4 / 1000-1099 / 1200, the whole service
/// day (<see cref="TransitLine.DayS"/>), each pattern's route over the lake from berth to berth (<see cref="BoatRoute"/>) on
/// the region's water and its landings (<c>landings.json</c>, #377). No OSM: a lake route is the water itself.
/// </summary>
public static partial class TransitStage
{
    /// <summary>
    /// The day boat lines are read on when no <c>--gtfs-date</c> is given: a Tuesday in July 2026, in CGN's summer service (its
    /// winter timetable keeps few of the summer lines). The shots' date is July too (<c>--date 2027-07-15</c>).
    /// </summary>
    public const int BoatDate = 20260714;

    /// <summary>One boat line from its day: its patterns' berths, the water routes between them, its trips; null (and why) when a berth or a path is missing.</summary>
    private static TransitLine? BuildBoatLine(Gtfs.LineKey key, Gtfs.LineFeed feed, Gtfs.HourResult day, List<List<(double E, double N)>> stopsLv95,
        IShoreSampler shore, List<Landing> landings, string source, Action<string> Log, out string? why)
    {
        why = null;
        var line = new TransitLine
        {
            Id = $"{BoatOperator(feed.Agency)}-{key.ShortName}", Number = key.ShortName, Operator = feed.Agency, Mode = TransitMode.Boat,
            PeriodS = TransitLine.DayS, Colour = feed.Colour, TextColour = feed.TextColour,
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
