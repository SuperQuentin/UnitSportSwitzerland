using System.Formats.Tar;
using System.Globalization;
using System.IO.Compression;
using UnitSport.Airports.Flights;

namespace UnitSport.FlightService;

/// <summary>
/// Airlines, airports and routes from <c>vradarserver/standing-data</c> (CC0), read from the repository's tar.gz without unpacking
/// it. Only the routes that touch the watched airports are kept.
/// </summary>
public sealed class StandingData
{
    public const string Url = "https://codeload.github.com/vradarserver/standing-data/tar.gz/refs/heads/main";
    private readonly Dictionary<string, string[]> _routes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AirlineInfo> _airlines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, AirportInfo> _airports = new(StringComparer.Ordinal);

    private readonly HashSet<(string Here, string Airline, string Other)> _ends = [];

    public int Routes => _routes.Count;

    public static StandingData Read(Stream tarGz, IReadOnlyCollection<string> watched)
    {
        var s = new StandingData();
        using var tar = new TarReader(new GZipStream(tarGz, CompressionMode.Decompress));
        while (tar.GetNextEntry() is { } e)
        {
            if (e.DataStream is not { } data || !e.Name.EndsWith(".csv", StringComparison.Ordinal)) continue;
            Action<List<string>>? take = e.Name.Contains("/airlines/", StringComparison.Ordinal) ? s.Airline
                : e.Name.Contains("/airports/", StringComparison.Ordinal) ? s.TakeAirport
                : e.Name.Contains("/routes/", StringComparison.Ordinal) ? c => s.Route(c, watched) : null;
            if (take is null) continue;
            using var r = new StreamReader(data, leaveOpen: true);
            r.ReadLine();
            while (r.ReadLine() is { } line) take(Csv(line));
        }
        if (s._airports.Count == 0 || s._airlines.Count == 0) throw new InvalidDataException("no standing data in the archive");
        return s;
    }

    private void Airline(List<string> c)
    {
        if (c.Count >= 4 && c[2].Length == 3) _airlines.TryAdd(c[2], new AirlineInfo(c[2], c[3].Length == 2 ? c[3] : "", c[1]));
    }

    private void TakeAirport(List<string> c)
    {
        // Code,Name,ICAO,IATA,Location,CountryISO2,Latitude,Longitude,AltitudeFeet: those with an IATA code are where airlines go
        if (c.Count < 8 || c[2].Length != 4 || c[3].Length != 3) return;
        _airports.TryAdd(c[2], new AirportInfo(c[2], c[3], c[1], c[4].Length > 0 ? c[4] : c[1], c[5],
            double.Parse(c[6], CultureInfo.InvariantCulture), double.Parse(c[7], CultureInfo.InvariantCulture)));
    }

    private void Route(List<string> c, IReadOnlyCollection<string> watched)
    {
        if (c.Count < 5 || !watched.Any(w => c[4].Contains(w, StringComparison.Ordinal))) return;
        var stops = c[4].Split('-');
        _routes.TryAdd(c[0], stops);
        for (int i = 0; i < stops.Length; i++)
            if (watched.Contains(stops[i]))
                foreach (int o in new[] { i - 1, i + 1 })
                    if (o >= 0 && o < stops.Length && stops[o] != stops[i]) _ends.Add((stops[i], c[3], stops[o]));
    }

    /// <summary>A line of CSV with quoted fields.</summary>
    private static List<string> Csv(string line)
    {
        var l = new List<string>();
        var cell = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted) { if (ch != '"') cell.Append(ch); else if (i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { l.Add(cell.ToString()); cell.Clear(); }
            else cell.Append(ch);
        }
        l.Add(cell.ToString());
        return l;
    }

    public AirlineInfo? AirlineOf(string callsign) =>
        callsign.Length >= 4 && callsign[..3].All(char.IsAsciiLetterUpper) && callsign.Any(char.IsAsciiDigit) ? _airlines.GetValueOrDefault(callsign[..3]) : null;

    public AirlineInfo? ByCode(string icao) => _airlines.GetValueOrDefault(icao);
    public AirportInfo? Airport(string icao) => _airports.GetValueOrDefault(icao);

    /// <summary>The other end of a callsign's route: where it was before this airport, or goes after it.</summary>
    public AirportInfo? OtherEnd(string callsign, string here, FlightDirection way)
    {
        if (!_routes.TryGetValue(callsign, out var stops)) return null;
        for (int i = 0; i < stops.Length; i++)
        {
            int o = way == FlightDirection.Arrival ? i - 1 : i + 1;
            if (stops[i] == here && o >= 0 && o < stops.Length && stops[o] != here) return Airport(stops[o]);
        }
        return null;
    }

    /// <summary>
    /// The likeliest other end of a flight without a published route (a charter): of the places its airline flies from here, else
    /// any airline does, the one that lies on its course, at least as far as it was followed.
    /// </summary>
    public AirportInfo? OnCourse(string airline, AirportInfo here, double lat, double lon)
    {
        var seen = new AirportInfo("", "", "", "", "", lat, lon);
        double far = RuleSchedule.Distance(here, seen);
        if (far < 150) return null;
        foreach (bool own in new[] { true, false })
        {
            AirportInfo? best = null;
            double bestOff = 12;
            foreach (var (h, a, o) in _ends)
            {
                if (h != here.Icao || own && a != airline && FlightRules.Seller(a) != FlightRules.Seller(airline) || Airport(o) is not { } to || RuleSchedule.Distance(here, to) < far * 0.95) continue;
                double off = Math.Abs((Bearing(here, to) - Bearing(here, seen) + 540) % 360 - 180);
                if (off < bestOff || off == bestOff && string.CompareOrdinal(to.Icao, best?.Icao) < 0) (best, bestOff) = (to, off);
            }
            if (best != null) return best;
        }
        return null;
    }

    private static double Bearing(AirportInfo a, AirportInfo b)
    {
        const double d = Math.PI / 180;
        double l = (b.Lon - a.Lon) * d;
        return (Math.Atan2(Math.Sin(l) * Math.Cos(b.Lat * d), Math.Cos(a.Lat * d) * Math.Sin(b.Lat * d) - Math.Sin(a.Lat * d) * Math.Cos(b.Lat * d) * Math.Cos(l)) / d + 360) % 360;
    }

    /// <summary>The airport with airline service nearest a point, within 25 km.</summary>
    public AirportInfo? Nearest(double lat, double lon)
    {
        AirportInfo? best = null;
        double bestKm = 25;
        var p = new AirportInfo("", "", "", "", "", lat, lon);
        foreach (var a in _airports.Values)
        {
            if (Math.Abs(a.Lat - lat) > 0.3) continue;
            double km = RuleSchedule.Distance(p, a);
            if (km < bestKm) (best, bestKm) = (a, km);
        }
        return best;
    }
}
