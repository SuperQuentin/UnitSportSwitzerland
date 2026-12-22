using System.Formats.Tar;
using System.IO.Compression;
using System.Text;
using UnitSport.Airports.Flights;
using UnitSport.FlightService;
using Xunit;

namespace UnitSportSwitzerland.Tests.Flights;

/// <summary>The flight worker (#2581): positions become movements, movements a live pack, and the free limits are kept.</summary>
public class FlightServiceTests
{
    static readonly Watched Field = new("LSXX", 46.5, 7, 1000);
    static readonly DateOnly Monday = new(2026, 12, 14);
    static double Unix(int day, int hour, int min) => (new DateTime(2026, 12, day, hour, min, 0, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalSeconds;
    static DateTime Utc(int day, int hour, int min) => new(2026, 12, day, hour, min, 0, DateTimeKind.Utc);

    static StandingData Names()
    {
        var ms = new MemoryStream();
        using (var tar = new TarWriter(new GZipStream(ms, CompressionMode.Compress, true)))
            foreach (var (name, text) in new[] {
                ("s/airlines/a.csv", "Code,Name,ICAO,IATA\nSWR,Swiss,SWR,LX\nBAW,British Airways,BAW,BA\n"),
                ("s/airports/a.csv", "Code,Name,ICAO,IATA,Location,CountryISO2,Latitude,Longitude,AltitudeFeet\nLSXX,Test,LSXX,XXH,Test,CH,46.5,7,1000\nLFPG,\"Paris, CDG\",LFPG,CDG,Paris,FR,49,2.5,392\nEGLL,Heathrow,EGLL,LHR,London,GB,51.5,-0.5,83\n"),
                ("s/routes/a.csv", "Callsign,Code,Number,AirlineCode,AirportCodes\nSWR12,SWR,12,SWR,LFPG-LSXX\nSWR13,SWR,13,SWR,LSXX-LFPG\nBAW7,BAW,7,BAW,EGLL-LSXX\n") })
                tar.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(text)) });
        ms.Position = 0;
        return StandingData.Read(ms, ["LSXX"]);
    }

    static FlightPack Week(params string[] rows)
    {
        var d = Names();
        return new(FlightPack.Format, d.Airport("LSXX")!, "Europe/Zurich", FlightSource.Recorded, Monday, 7, null, 5, 10, FlightPack.Odbl, [d.ByCode("SWR")!], [d.Airport("LFPG")!], rows, []);
    }

    /// <summary>A look at one aircraft: this far north of the field, flying south to it or north from it.</summary>
    static (string, string, string, Fix) At(double t, string call, double km, double? feet, bool inbound, string hex = "abc123") =>
        (hex, "A320", call, new Fix(t, Field.Lat + km / 111.2, Field.Lon, feet, feet is null ? 10 : 200, inbound ? 180 : 0));

    static LiveBoard Watching(FlightPack week, double from, double to, Func<double, (string, string, string, Fix)?> sky, string? file = null)
    {
        var b = new LiveBoard(Field, week, Names(), file);
        for (double t = from; t <= to; t += 420) b.Add(sky(t) is { } s ? [s] : [], t);
        return b;
    }

    static string Flown(FlightPack p, string call, int day) => p.Flights.Single(f => f.Contains("|" + call + "|")).Split('|')[^1].Split(',')[day];

    [Fact]
    public void The_free_limits_are_kept_with_a_margin()
    {
        Assert.Equal(400, 86_400 / LiveFeed.Between(LiveFeed.KeylessPerDay).TotalSeconds, 3);
        Assert.Equal(800, 86_400 / LiveFeed.Between(LiveFeed.KeyedPerDay).TotalSeconds, 3);
        Assert.Equal(30, LiveFeed.Between(1_000_000).TotalSeconds);
        Assert.True(LiveFeed.Between(0) >= TimeSpan.FromDays(1));
    }

    [Fact]
    public void Errors_double_the_wait_and_what_is_asked_for_is_waited()
    {
        var now = Utc(21, 12, 0);
        var p = new Pace(TimeSpan.FromSeconds(200));
        p.Failed(now, null);
        Assert.Equal(400, (p.Next - now).TotalSeconds);
        p.Failed(now, null);
        Assert.Equal(800, (p.Next - now).TotalSeconds);
        p.Failed(now, TimeSpan.FromHours(5));
        Assert.Equal(5, (p.Next - now).TotalHours);
        for (int i = 0; i < 40; i++) p.Failed(now, TimeSpan.FromSeconds(1));
        Assert.Equal(7200, (p.Next - now).TotalSeconds);
        p.Ok(now);
        Assert.Equal(200, (p.Next - now).TotalSeconds);
    }

    [Fact]
    public void A_restart_does_not_ask_sooner()
    {
        string file = Path.GetTempFileName();
        try
        {
            new Pace(TimeSpan.FromSeconds(200), file).Spend(Utc(21, 12, 0));
            Assert.Equal(Utc(21, 12, 0).AddSeconds(200), new Pace(TimeSpan.FromSeconds(200), file).Next);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Near_airports_share_a_request()
    {
        var l = Settings.Airports("");
        var rings = LiveFeed.Rings(l);
        Assert.True(rings.Count < l.Count);
        Assert.Equal(l.Count, rings.Sum(r => r.Airports.Count));
        Assert.All(rings, r => Assert.True(r.Radius <= 250 && r.Airports.All(a => a.Distance(r.Lat, r.Lon) + 40 * 1852 <= (r.Radius + 1) * 1852)));
    }

    [Theory]
    [InlineData("LSXX,46.5,7,1000")]
    [InlineData("LSXX,46.5,7,1000,Mars/Olympus")]
    [InlineData("LSXX,north,7,1000,Europe/Zurich")]
    public void An_airport_that_cannot_be_read_stops_the_service(string line) => Assert.Throws<FormatException>(() => Settings.Parse(line));

    [Fact]
    public void The_answer_is_read_and_a_strange_one_is_an_error()
    {
        var l = LiveFeed.Parse("""{"now":1797969096002,"ac":[{"hex":"4b1","flight":"SWR12  ","t":"A320","alt_baro":"ground","gs":3.5,"lat":46.5,"lon":7.1,"seen_pos":2},{"hex":"4b2","t":"A320","alt_baro":3000,"lat":46,"lon":7,"track":90},{"hex":"4b3"}]}"""u8.ToArray());
        Assert.Equal(2, l.Count);
        Assert.Equal(("4b1", "A320", "SWR12"), (l[0].Hex, l[0].Type, l[0].Callsign));
        Assert.Null(l[0].Fix.Feet);
        Assert.Equal(1797969094.002, l[0].Fix.At, 3);
        Assert.Equal(3000, l[1].Fix.Feet);
        foreach (string bad in new[] { "", "<html>", "{}", "[]", """{"now":1,"ac":7}""" }) Assert.Throws<FeedException>(() => LiveFeed.Parse(Encoding.UTF8.GetBytes(bad)));
    }

    [Fact]
    public void An_arrival_seen_twice_on_its_way_in_has_landed()
    {
        // 40 km out at 10:00, 12 km out at 10:07, then nothing: down about 10:09, on its stand 5 minutes later; due 10:50 local, so 24 late
        double ten = Unix(21, 10, 0);
        var b = Watching(Week("A|SWR12|LFPG|A320|650|0,,,,,,"), Unix(21, 8, 0), Unix(21, 11, 0),
            t => t == ten - ten % 1 + 0 || Math.Abs(t - ten) < 200 ? At(t, "SWR12", 40, 9000, true) : Math.Abs(t - ten - 420) < 200 ? At(t, "SWR12", 12, 3500, true) : null);
        var m = Assert.Single(b.Moves(Unix(21, 11, 0)));
        Assert.Equal(FlightDirection.Arrival, m.Direction);
        var p = b.Pack(Utc(21, 11, 0));
        Assert.Equal(FlightSource.Live, p.Source);
        Assert.Equal(new DateOnly(2026, 12, 20), p.FirstDay);
        Assert.InRange(int.Parse(Flown(p, "SWR12", 1)), 20, 28);
    }

    [Fact]
    public void A_departure_seen_climbing_has_left_and_one_nobody_expected_is_added()
    {
        double at = Unix(21, 10, 0);
        var b = Watching(Week(), Unix(21, 8, 0), Unix(21, 11, 0), t => Math.Abs(t - at) < 200 ? At(t, "SWR13", 15, 7000, false) : null);
        var row = Assert.Single(b.Pack(Utc(21, 11, 0)).Rows);
        Assert.Equal((FlightDirection.Departure, "SWR13", "LFPG"), (row.Direction, row.Callsign, row.Other));
        Assert.NotNull(row.Days[1]!.Value.Delay);
        Assert.Equal(0, row.Scheduled % 5);
    }

    [Fact]
    public void An_aircraft_passing_over_is_no_flight_here()
    {
        double at = Unix(21, 10, 0);
        var b = Watching(Week(), Unix(21, 8, 0), Unix(21, 11, 0), t => Math.Abs(t - at) < 200 ? At(t, "BAW99", 5, 16_000, true) : null);
        Assert.Empty(b.Pack(Utc(21, 11, 0)).Rows);
    }

    [Fact]
    public void A_flight_that_does_not_come_is_late_then_cancelled()
    {
        // due 11:00 local on Mondays and Tuesdays
        var week = Week("A|SWR12|LFPG|A320|660|0,0,,,,,");
        string After(int hour, int min) => Flown(Watching(week, Unix(21, 8, 0), Unix(21, hour, min), _ => null).Pack(Utc(21, hour, min)), "SWR12", 1);
        Assert.Equal("?", After(9, 30));
        Assert.Equal("?", After(10, 5));
        Assert.InRange(int.Parse(After(11, 0)), 50, 65);
        Assert.Equal("x", After(15, 0));
        // tomorrow's is still expected
        Assert.Equal("?", Flown(Watching(week, Unix(21, 8, 0), Unix(21, 15, 0), _ => null).Pack(Utc(21, 15, 0)), "SWR12", 2));
    }

    [Fact]
    public void While_the_feed_is_down_the_timetable_stands()
    {
        var b = Watching(Week("A|SWR12|LFPG|A320|660|0,0,,,,,"), Unix(21, 6, 0), Unix(21, 7, 0), _ => null);
        Assert.Equal("0", Flown(b.Pack(Utc(21, 15, 0)), "SWR12", 1));
    }

    [Fact]
    public void A_day_that_is_over_becomes_the_timetable_and_a_flight_missing_twice_goes()
    {
        double t0 = Unix(21, 10, 0);
        var b = new LiveBoard(Field, Week("A|BAW7|EGLL|A320|660|0,0,,,,,"), Names());
        for (int week = 0; week < 2; week++)
        {
            double off = week * 7 * 86_400;
            for (double t = Unix(20, 22, 0) + off; t < Unix(22, 6, 0) + off; t += 420)
                b.Add(Math.Abs(t - t0 - off) < 200 ? [At(t, "SWR13", 15, 7000, false)] : [], t);
            b.Pack(Utc(22, 6, 0).AddDays(week * 7));
            // SWR13 was seen on a Monday; BAW7 did not come, is kept once as cancelled and then gone from Mondays
            Assert.NotNull(b.Week.Rows.Single(r => r.Callsign == "SWR13").Days[0]);
            var baw = b.Week.Rows.Single(r => r.Callsign == "BAW7");
            Assert.Equal(week == 0, baw.Days[0] is { Cancelled: true });
            Assert.NotNull(baw.Days[1]);
        }
    }

    [Fact]
    public void What_was_seen_survives_a_restart()
    {
        string dir = Directory.CreateTempSubdirectory().FullName, file = Path.Combine(dir, "LSXX.seen");
        try
        {
            double at = Unix(21, 10, 0);
            var b = Watching(Week(), Unix(21, 8, 0), Unix(21, 11, 0), t => Math.Abs(t - at) < 200 ? At(t, "SWR13", 15, 7000, false) : null, file);
            string before = b.Pack(Utc(21, 11, 0)).ToJson();
            b.Save();
            var again = new LiveBoard(Field, Week(), Names(), file);
            again.Load();
            Assert.Equal(before, again.Pack(Utc(21, 11, 0)).ToJson());
            File.WriteAllText(file, "rubbish");
            var broken = new LiveBoard(Field, Week(), Names(), file);
            broken.Load();
            Assert.Empty(broken.Moves(Unix(21, 11, 0)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_pack_on_disk_is_the_one_its_index_names()
    {
        string dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var p = Week("A|SWR12|LFPG|A320|660|0,0,,,,,");
            Assert.Equal(1, PackWriter.Write(dir, [p], Utc(21, 11, 0)));
            Assert.Equal(0, PackWriter.Write(dir, [p], Utc(21, 11, 5)));
            var index = FlightIndex.Parse(File.ReadAllBytes(Path.Combine(dir, FlightIndex.FileName)))!;
            Assert.Equal(FlightIndex.Hash(File.ReadAllBytes(Path.Combine(dir, "LSXX.json"))), index.Packs["LSXX"]);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_dense_track_gives_one_landing_and_one_take_off_and_a_go_around_neither()
    {
        var l = new List<Fix>();
        double t = Unix(21, 10, 0);
        for (int s = 0; s <= 300; s += 10) l.Add(new Fix(t + s, Field.Lat + (300 - s) * 0.07 / 111.2, Field.Lon, 1000 + (300 - s) * 12, 140, 180));
        for (int s = 310; s <= 600; s += 10) l.Add(new Fix(t + s, Field.Lat, Field.Lon, null, 12, 180));
        for (int s = 3000; s <= 3300; s += 10) l.Add(new Fix(t + s, Field.Lat, Field.Lon, null, 12, 180));
        for (int s = 3310; s <= 3600; s += 10) l.Add(new Fix(t + s, Field.Lat - (s - 3300) * 0.08 / 111.2, Field.Lon, 1000 + (s - 3300) * 30, 160, 180));
        var m = Movements.Find(Field, [new NearDay("LSXX", "abc", "A320", l, [(t, "SWR12"), (t + 2900, "SWR13")], [])]);
        Assert.Equal([(FlightDirection.Arrival, "SWR12"), (FlightDirection.Departure, "SWR13")], m.Select(x => (x.Direction, x.Callsign)));
        Assert.All(m, x => Assert.True(x.FromGround));
        Assert.InRange(m[0].Runway - t, 290, 320);
        var around = l.Take(28).Concat(l.Take(28).Select((f, i) => new Fix(t + 290 + i * 10, Field.Lat - i * 0.07 / 111.2, Field.Lon, 1300 + i * 120, 150, 180))).ToList();
        Assert.Empty(Movements.Find(Field, [new NearDay("LSXX", "abc", "A320", around, [(t, "SWR12")], [])]));
    }
}
