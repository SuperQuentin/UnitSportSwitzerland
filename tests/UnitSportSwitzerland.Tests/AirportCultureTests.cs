using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Info;
using UnitSport.Airports.Passenger;
using UnitSport.Airports.Radio;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Rental;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Format.Airports;
using UnitSportSwitzerland.Tests.Traffic;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// What an airport writes to a file or to the others, and what it works out from files, is the same on a PC of any language (#3148): a server
/// in French wrote a time with a comma and no client could read it (#3139). The jet bridges' orders are in <c>AircraftTrackTests</c>.
/// </summary>
public class AirportCultureTests
{
    private static readonly JsonSerializerOptions Fields = new() { IncludeFields = true };
    private const double T = 1815991234.25;

    /// <summary>French writes 1,5; Swedish also has a minus sign of its own.</summary>
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("fr-CH")]
    [InlineData("sv-SE")]
    public void An_airport_reads_and_writes_the_same_in_every_language(string culture)
    {
        var plain = Under(CultureInfo.InvariantCulture, Everything);
        var other = Under(new CultureInfo(culture), Everything);
        Assert.NotEqual("-1.5", Under(new CultureInfo(culture), () => (-1.5).ToString()));   // this PC has that language at all
        Assert.Equal(plain.Count, other.Count);
        foreach (var ((what, a), (_, b)) in plain.Zip(other)) Assert.True(a == b, $"{what} under {culture}: {Difference(a, b)}");
    }

    private static string Difference(string a, string b)
    {
        int i = 0;
        while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
        string Near(string s) => s[Math.Max(0, i - 40)..Math.Min(s.Length, i + 40)];
        return $"'{Near(a)}' became '{Near(b)}'";
    }

    private static R Under<R>(CultureInfo culture, Func<R> make)
    {
        var before = CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture = culture; return make(); }
        finally { CultureInfo.CurrentCulture = before; }
    }

    /// <summary>Each thing as written, read back and written again: both must be there, and both the same everywhere.</summary>
    private static List<(string What, string Text)> Everything()
    {
        var all = new List<(string, string)>();
        void Add(string what, string text) { Assert.NotEmpty(text); all.Add((what, text)); }
        void Twice(string what, string written, Func<string, string?> again) { Add(what, written); Assert.Equal(written, again(written)); }
        string Bytes(byte[] b) => Convert.ToHexString(b);

        // the timetables: the recorded weeks, what is live, where the parked aircraft are
        var recorded = FlightLibrary.Recorded(Assembly.GetExecutingAssembly()).ToList();
        Assert.NotEmpty(recorded);
        foreach (var p in recorded) Twice($"pack {p.Airport.Icao}", p.ToJson(), s => FlightPack.Parse(Encoding.UTF8.GetBytes(s))?.ToJson());
        Twice("index", new FlightIndex(FlightPack.Format, new DateTime(2027, 7, 15, 10, 0, 0, 250, DateTimeKind.Utc), new() { ["LSGG"] = "AB" }).ToJson(), s => FlightIndex.Parse(Encoding.UTF8.GetBytes(s))?.ToJson());
        var pins = new Dictionary<string, Placement> { ["a"] = new("12", null, "A3", 4), ["b"] = new(null, "B1", null, 0) };
        Twice("pins", string.Join('\n', FlightLibrary.WritePins(pins)), s => string.Join('\n', FlightLibrary.WritePins(FlightLibrary.ReadPins(s.Split('\n')))));

        // the networks, and the books made of both: the test airport's by rules, a recorded one's
        var lib = new FlightLibrary(recorded);
        foreach (string icao in (string[])["LSXX", "CYXU"])
        {
            var site = AirportTrafficTests.Site(icao);
            Twice($"site {icao}", site.ToJson(), s => AirportSite.FromJson(s).ToJson());
            Add($"sites with {icao}", AirportSitePack.FromBytes(AirportSitePack.ToBytes([site])).Single().ToJson());
            var made = SiteFacilities.Of(site, lib.FindAirport(icao))!;
            Add($"facilities {icao}", JsonSerializer.Serialize(made.Facilities, Fields));
            lib.SetSite(made.Airport, made.Zone, made.Facilities);
            var from = new DateTime(2027, 7, 15, 4, 0, 0, DateTimeKind.Utc);
            var flights = lib.Book(icao, new FlightClock(FlightClockMode.Real, null, new DateOnly(2027, 7, 15), []))!.Between(from, from.AddHours(18));
            Assert.True(flights.Count > 5, $"{icao}: {flights.Count} flights");
            Add($"book {icao}", string.Join('\n', flights.Select(f => FormattableString.Invariant($"{f.Id} {f.Scheduled:O} {f.Blocks:O} {f.Stand} {f.Gate} {f.Turn}"))));
        }

        // plans read from files
        var input = TerminalSamples.Read(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", "gva-t1-slope.txt"));
        Add("terminal", JsonSerializer.Serialize(input, Fields));
        Add("plan", JsonSerializer.Serialize(TerminalPlanner.Plan(input, out _)!.Anchors, Fields));
        var clip = new SpokenClip(default, "Gate 12", true, default);
        Twice("clips", ClipTable.Write("voice", [(clip, 1.25)]), s => ClipTable.Parse(s) is { } t ? ClipTable.Write(t.Voice, [(clip, t.Seconds(clip) ?? 0)]) : null);

        // told to the others: aircraft and what they are, their ways, what is called for and said
        var sample = new AircraftSample(T, -14321.5f, 812.25f, 640.5f, -71.3f, 22.1f, -3.4f, -2.9f, 0.13f, -0.4f, TrafficLook.Airborne, 0.5f, 5);
        Add("places", Bytes(AircraftWire.Write(3, 9, [((ushort)7, sample)], 0, 1)));
        Twice("cards", AircraftWire.WriteCards([new(1, "A20N", "SWR", "SWR12A"), new(2, "CRJ2", "", "XYZ7", null)]), s => AircraftWire.WriteCards(AircraftWire.ReadCards(s)));
        var leg = new FlightLeg(new FlightEnd(46.2352, -6.1075, 1900.5, -1.25, 120.5, 8.5), new FlightEnd(47.45, 8.55, 1500, 0.5, 90, -4.5), T, T + 3600.5, 9000, 2, 1500.5);
        Twice("way", JsonSerializer.Serialize(leg), s => JsonSerializer.Serialize(JsonSerializer.Deserialize<FlightLeg>(s)));
        var led = new TaxiCall(7, true, 35.8f, [new Vector2(-1.5f, 2.25f), new Vector2(100.75f, -20.5f)], T, 90.5);
        Twice("led", Bytes(led.Write()), s => Bytes(TaxiCall.Read(Convert.FromHexString(s))!.Write()));
        var call = new RadioCall(default, default, T, 1.5f, 7, "Swiss 1013", Runway: "22", WindFrom: -10, WindKnots: 12);
        Twice("call", Bytes(call.Write()), s => Bytes(RadioCall.Read(Convert.FromHexString(s))!.Write()));

        // kept of a player
        var passenger = new PassengerRecord { Airport = "LSGG", Time = "14:05", Seat = 12, Trip = new PassengerTrip { Lat = 46.2352, Lon = -6.1075, Due = T } };
        Twice("passenger", passenger.ToJson(), s => PassengerRecord.FromJson(s)?.ToJson());
        Twice("rental", new RentalRecord { Car = "car", Lat = 46.2352, Lon = -6.1075, Used = new DateTime(2027, 7, 15, 10, 0, 0, 250, DateTimeKind.Utc) }.ToJson(), s => RentalRecord.FromJson(s)?.ToJson());
        return all;
    }
}
