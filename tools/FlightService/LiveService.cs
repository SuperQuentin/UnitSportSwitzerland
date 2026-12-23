using System.Globalization;
using System.Reflection;
using UnitSport.Airports.Flights;

namespace UnitSport.FlightService;

public static class Settings
{
    public static string Env(string name, string fallback = "") => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    /// <summary>The airports watched: the list built in, or a file like it.</summary>
    public static List<Watched> Airports(string file)
    {
        using var r = file.Length > 0 ? new StreamReader(file) : new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("airports.csv")!);
        return Parse(r.ReadToEnd());
    }

    public static List<Watched> Parse(string csv)
    {
        var l = new List<Watched>();
        foreach (string line in csv.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] == '#') continue;
            var c = line.Split(',', StringSplitOptions.TrimEntries);
            double N(int i) => double.Parse(c[i], CultureInfo.InvariantCulture);
            if (c.Length != 5 || !FlightPack.IsIcao(c[0]) || FlightZones.Find(c[4]) is null) throw new FormatException($"airports: cannot read '{line}'");
            l.Add(new Watched(c[0], N(1), N(2), N(3), c[4]));
        }
        return l;
    }
}

/// <summary>When the next request may go: evenly over the day, later after an error, never sooner for having waited.</summary>
/// <remarks>The last request's time is kept on disk, so a service that restarts in a loop does not ask at each start.</remarks>
public sealed class Pace(TimeSpan between, string? file = null)
{
    private int _errors;
    public DateTime Next { get; private set; } = Read(file);

    public void Ok(DateTime now) { _errors = 0; Set(now + between); }

    /// <summary>Doubles from the usual wait up to two hours; what the service asks for when that is longer.</summary>
    public void Failed(DateTime now, TimeSpan? asked)
    {
        var wait = TimeSpan.FromSeconds(Math.Min(7200, between.TotalSeconds * Math.Pow(2, Math.Min(++_errors, 10))));
        Set(now + (asked > wait ? asked.Value : wait));
    }

    /// <summary>Just before a request: one that never comes back has been spent too.</summary>
    public void Spend(DateTime now) => Set(now + between);

    private void Set(DateTime t)
    {
        Next = t;
        if (file is not null) File.WriteAllText(file, t.ToString("O", CultureInfo.InvariantCulture));
    }

    private static DateTime Read(string? file) =>
        file is not null && File.Exists(file) && DateTime.TryParse(File.ReadAllText(file), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t : DateTime.MinValue;
}

public static class LiveService
{
    public static async Task<int> Run(List<Watched> airports, bool once, CancellationToken ct)
    {
        string outDir = Settings.Env("FLIGHTS_OUT", "./flights"), dir = Settings.Env("FLIGHTS_DATA", "./flights-data"), key = Settings.Env("FLIGHTS_KEY");
        int perDay = int.TryParse(Settings.Env("FLIGHTS_PER_DAY"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : key.Length > 0 ? LiveFeed.KeyedPerDay : LiveFeed.KeylessPerDay;
        static void Log(string msg) => Console.WriteLine($"{DateTime.UtcNow:HH:mm:ss}Z {msg}");
        Directory.CreateDirectory(dir);
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60), MaxResponseContentBufferSize = 32 << 20 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("GameFlightService/1.0");

        var data = await Standing(http, Path.Combine(dir, "standing-data.tar.gz"), airports, Log, ct);
        if (data is null) return 1;
        var library = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).ToDictionary(p => p.Airport.Icao);
        var boards = new Dictionary<string, LiveBoard>();
        foreach (var a in airports)
        {
            if (data.Airport(a.Icao) is not { } info) { Log($"{a.Icao}: not in the standing data, left out"); continue; }
            // an airport nobody recorded starts empty and learns its week
            var week = library.GetValueOrDefault(a.Icao) ?? new FlightPack(FlightPack.Format, info, a.Zone, FlightSource.Recorded, new DateOnly(2026, 12, 14), 7, null, 6, 14, FlightPack.Odbl, [], [], [], []);
            (boards[a.Icao] = new LiveBoard(a, week, data, Path.Combine(dir, a.Icao + ".seen"))).Load();
        }
        var rings = LiveFeed.Rings(airports.Where(a => boards.ContainsKey(a.Icao)).ToList());
        var between = LiveFeed.Between(perDay);
        var pace = new Pace(between, Path.Combine(dir, "next-request"));
        var feed = new LiveFeed(http, key);
        Log($"flight service: {boards.Count} airports in {rings.Count} circles, a request every {between.TotalSeconds:0} s ({86_400 / between.TotalSeconds:0} of {perDay} a day), key {(key.Length > 0 ? "yes" : "no")}, out {outDir}");

        int failed = 0;
        for (int turn = 0; rings.Count > 0 && !ct.IsCancellationRequested && !(once && turn >= rings.Count); turn++)
        {
            try
            {
                while (pace.Next - DateTime.UtcNow is { Ticks: > 0 } wait) await Task.Delay(wait > TimeSpan.FromMinutes(1) ? TimeSpan.FromMinutes(1) : wait, ct);
                var ring = rings[turn % rings.Count];
                pace.Spend(DateTime.UtcNow);
                var seen = await feed.Around(ring, ct);
                var now = DateTime.UtcNow;
                pace.Ok(now);
                foreach (var a in ring.Airports)
                {
                    boards[a.Icao].Add(seen, (now - DateTime.UnixEpoch).TotalSeconds);
                    boards[a.Icao].Save();
                }
                var packs = boards.Values.Select(b => b.Pack(now)).ToList();
                int written = PackWriter.Write(outDir, packs, now);
                Log($"{string.Join('+', ring.Airports.Select(a => a.Icao))}: {seen.Count} aircraft; {written} packs written; " + string.Join(", ", boards.Values.Select(b => $"{b.At.Icao} {b.Moves((now - DateTime.UnixEpoch).TotalSeconds).Count} movements")));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FeedException or IOException or UnauthorizedAccessException)
            {
                failed++;
                pace.Failed(DateTime.UtcNow, (e as FeedException)?.RetryAfter);
                Log($"failed: {e.Message}; next request at {pace.Next:HH:mm:ss}Z");
                if (once) break;
            }
        }
        return once && failed > 0 ? 1 : 0;
    }

    /// <summary>Airline, airport and route names: fetched when there are none or they are a week old, the old ones kept when that fails.</summary>
    private static async Task<StandingData?> Standing(HttpClient http, string file, List<Watched> airports, Action<string> log, CancellationToken ct)
    {
        if (!File.Exists(file) || DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(7))
        {
            try
            {
                using (var from = await http.GetStreamAsync(StandingData.Url, ct))
                using (var to = File.Create(file + ".part")) await from.CopyToAsync(to, ct);
                using (var s = File.OpenRead(file + ".part")) if (StandingData.Read(s, [.. airports.Select(a => a.Icao)]).Routes == 0) throw new InvalidDataException("no routes in it");
                File.Move(file + ".part", file, true);
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException) { log($"standing data: {e.Message}{(File.Exists(file) ? ", keeping the old" : "")}"); }
        }
        if (!File.Exists(file)) return null;
        using var r = File.OpenRead(file);
        return StandingData.Read(r, [.. airports.Select(a => a.Icao)]);
    }
}
