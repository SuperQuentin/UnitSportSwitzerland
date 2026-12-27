using System.Globalization;
using UnitSport.Airports.Flights;
using UnitSport.FlightService;

// The flight worker (#2581). See docs/notes/world/airport-flights.md.
//   --extract <out.gz>                        a day of adsb.lol's archive, a tar on stdin, down to what came near the airports
//   --record <standing.tar.gz> <first day> <out dir> <day.gz>...   the recorded week, one pack per airport
//   --replay <standing.tar.gz> <seconds> <day.gz>...   how well looks that far apart do, against the same days seen whole
//   (nothing) / --once                        poll adsb.lol and publish the live packs, for ever / one look at each airport
// Settings of the polling come from the environment:
//   FLIGHTS_OUT       where the packs go (default ./flights): the web server serves index.json and <ICAO>.json from there
//   FLIGHTS_DATA      the service's own folder (default ./flights-data): what was seen, the timetable it learns, standing data
//   FLIGHTS_KEY       a free adsb.lol key; without it the service runs too, looking half as often
//   FLIGHTS_PER_DAY   requests a day it may count on (default 500, 1000 with a key); it uses four fifths of them
//   FLIGHTS_AIRPORTS  a file like airports.csv, for other airports than the ones built in
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
var airports = Settings.Airports(Settings.Env("FLIGHTS_AIRPORTS"));

if (args is ["--extract", var file])
{
    var (n, k) = await ArchiveExtract.Run(Console.OpenStandardInput(), file, airports, 4, default);
    Console.WriteLine($"{n} files, {k} kept");
    return n > 0 ? 0 : 1;
}
if (args is ["--record", var standing, var first, var dir, .. var files])
{
    StandingData data;
    using (var s = File.OpenRead(standing)) data = StandingData.Read(s, airports.Select(a => a.Icao).ToList());
    var days = files.SelectMany(ArchiveExtract.ReadFile).ToList();
    Directory.CreateDirectory(dir);
    foreach (var a in airports)
    {
        var moves = days.Where(d => d.Icao == a.Icao).GroupBy(d => d.Hex).SelectMany(g => Movements.Find(a, g.ToList())).ToList();
        var (flights, taxiIn, taxiOut, report) = Recorder.Flights(moves, data);
        var info = data.Airport(a.Icao)!;
        var zone = FlightZones.Find(a.Zone)!;
        var pack = Recorder.Pack(info, zone, DateOnly.Parse(first, CultureInfo.InvariantCulture), 7, true, FlightSource.Recorded, null, flights, taxiIn, taxiOut, data, out int repeated);
        byte[] zip = FlightPack.Zip(System.Text.Encoding.UTF8.GetBytes(pack.ToJson()));
        File.WriteAllBytes(Path.Combine(dir, a.Icao + ".json.gz"), zip);
        Console.WriteLine($"{a.Icao}: {report with { Repeated = repeated }}; taxi {taxiIn}/{taxiOut} min; {pack.Rows.Count} rows, {pack.Links.Count} turns, {zip.Length} bytes");
        Console.WriteLine($"  no other end: {string.Join(", ", report.Lost.Take(30))}");
    }
    return 0;
}
if (args is ["--replay", var names, var step, .. var replayed])
{
    StandingData data;
    using (var s = File.OpenRead(names)) data = StandingData.Read(s, airports.Select(a => a.Icao).ToList());
    Replay.Run(airports, data, int.Parse(step, CultureInfo.InvariantCulture), replayed.SelectMany(ArchiveExtract.ReadFile).ToList(), Console.WriteLine);
    return 0;
}
if (args is not ([] or ["--once"])) { Console.Error.WriteLine("usage: FlightService [--once | --extract <out.gz> | --record <standing.tar.gz> <first day> <out dir> <day.gz>...]"); return 2; }
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
return await LiveService.Run(airports, args.Length > 0, stop.Token);
