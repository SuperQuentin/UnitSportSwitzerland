using UnitSport.Airports.Ramp;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Traffic;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>Runways lent to the ploughs and the bird control (#3006): nobody meets them there, and the timetable bears it.</summary>
public partial class AirportTrafficTests
{
    /// <summary>A morning; with snow every hour and the birds, or without. Who came in, who went off, and how late, minutes.</summary>
    private static (Dictionary<string, double> Late, int Diverts, List<RunwayWork> Works) Morning(string icao, bool snow, bool birds, double hours, int from = 6)
    {
        var f = Open(icao, At(from));
        f.Traffic.Daylight = birds;
        var late = new Dictionary<string, double>();
        var works = new List<RunwayWork>();
        int diverts = 0;
        var end = At(from).AddHours(hours);
        while (f.Traffic.Now < end)
        {
            var now = f.Traffic.Now.AddSeconds(0.5);
            f.Traffic.SnowDue = snow ? (long)(now - At(from)).TotalHours + 1 : 0;
            f.Traffic.Step(now, Nothing);
            works.AddRange(f.Traffic.DrainWorks());
            foreach (var e in f.Traffic.Drain())
                if (e.Kind == TrafficEventKind.Diverts) diverts++;
                else if (e.Kind is TrafficEventKind.OnBlocks or TrafficEventKind.Airborne && f.Book.Find(e.Flight, now) is { } flight)
                    late[e.Flight] = (e.At - (flight.Arrives ? flight.Blocks : flight.Runway)).TotalMinutes;
            double t = (now - DateTime.UnixEpoch).TotalSeconds;
            foreach (var w in works)
            {
                if (t < w.From || t > w.Until) continue;
                var r = f.Facilities.Map.Site.Runways[w.Runway];
                foreach (var a in f.Traffic.Aircraft)
                {
                    var p = a.Pose;
                    var (along, side) = AirfieldMap.On(r.A, r.B, new(p.X, p.Y));
                    // where the lorries are, and a wing beside it; over the threshold at fifteen metres
                    Assert.False(p.H < 30 && Math.Abs(side) < r.Width / 2 + 15 && along > -200 && along < r.Length + 200, $"{now:HH:mm:ss} #{a.Number} {a.Phase} on {r.Id} at {along:F0} m, {w}");
                }
            }
        }
        return (late, diverts, works);
    }

    [Theory]
    [InlineData("LSXX", 6, 3)]
    [InlineData("CYXU", 14, 3)]
    [InlineData("LSGG", 6, 5)]
    [InlineData("LSZH", 6, 4)]
    public void The_timetable_bears_the_ploughs(string icao, int from, double hours)
    {
        var without = Morning(icao, false, false, hours, from);
        var with = Morning(icao, true, true, hours, from);
        double Most(Dictionary<string, double> l) => l.Count == 0 ? 0 : l.Values.Max();
        double Mean(Dictionary<string, double> l) => l.Count == 0 ? 0 : l.Values.Average();
        log.WriteLine($"{icao}: {without.Late.Count} flights without, {Mean(without.Late):F1} min late, most {Most(without.Late):F1}, {without.Diverts} elsewhere; with {with.Late.Count}, {Mean(with.Late):F1}, {Most(with.Late):F1}, {with.Diverts}");
        foreach (var (id, l) in with.Late.OrderByDescending(x => x.Value).Take(6)) log.WriteLine($"  late: {id} {l:F1}, without {without.Late.GetValueOrDefault(id, -1):F1}");
        foreach (var w in with.Works) log.WriteLine($"  {w.Task} {w.Runway}/{w.Turn} said {DateTime.UnixEpoch.AddSeconds(w.Said):HH:mm:ss}, from {DateTime.UnixEpoch.AddSeconds(w.From):HH:mm:ss} to {DateTime.UnixEpoch.AddSeconds(w.Until):HH:mm:ss}");
        Assert.Contains(with.Works, w => w.Task == RunwayTask.Plough);
        Assert.Equal(without.Diverts, with.Diverts);
        // nobody given up, but who comes just after the end; nobody much later than a runway is shut for
        Assert.True(with.Late.Count >= without.Late.Count - 8, $"{with.Late.Count} of {without.Late.Count}");
        Assert.True(Most(with.Late) < Math.Max(25, Most(without.Late) + 15));
        foreach (var w in with.Works) Assert.True(w.From >= w.Said + RunwayWork.Lead(w.Task) - 1 && w.Until > w.From);
    }

    [Fact]
    public void The_birds_are_looked_for_by_day_only()
    {
        var night = Morning("LSXX", false, false, 3);
        Assert.Empty(night.Works);
        var day = Morning("LSXX", false, true, 3.5);
        Assert.InRange(day.Works.Count, 2, 3);
        Assert.All(day.Works, w => Assert.Equal(RunwayTask.Birds, w.Task));
    }

    /// <summary>One that comes from elsewhere with a player aboard (#2935) has its landing long before: it and the ploughs keep apart, whoever was first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void One_that_is_expected_and_the_ploughs_keep_apart(bool ploughsFirst)
    {
        var f = Open("LSXX", At(14));
        var kind = AircraftKind.Of("A320");
        var its = f.Book.Between(At(14), At(14).AddHours(20)).First(x => x is { Arrives: true, Cancelled: false, Stand: not null } && !x.Cargo && x.Blocks > At(14, 40)) with { Aircraft = kind };
        var works = new List<RunwayWork>();
        Slot? slot = null;
        Expected? coming = null;
        for (int i = 0; i < 2 * 3600 * 2 && (slot == null || works.Count == 0); i++)
        {
            if (!ploughsFirst || works.Count > 0) coming ??= new Expected(1, kind, its, (_, _, _) => works.Count > 0 ? DateTime.UnixEpoch.AddSeconds(works[0].From - 200) : At(14, 12), f.Traffic.Now);
            if (coming != null) f.Traffic.Expect([coming]);
            if (ploughsFirst || slot != null) f.Traffic.SnowDue = 1;
            f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), Nothing);
            works.AddRange(f.Traffic.DrainWorks());
            foreach (var x in f.Traffic.Slots()) slot ??= x;
        }
        Assert.NotNull(slot);
        var w = Assert.Single(works);
        var a = f.Traffic.Aircraft.Single(x => x.Number == slot.Value.Number);
        double over = (a.ThresholdAt - DateTime.UnixEpoch).TotalSeconds, off = over + a.Rail!.TimeBetween(a.Rail.Threshold, a.Rail.Vacated);
        log.WriteLine($"lent {DateTime.UnixEpoch.AddSeconds(w.From):HH:mm:ss} to {DateTime.UnixEpoch.AddSeconds(w.Until):HH:mm:ss}, over the threshold {a.ThresholdAt:HH:mm:ss}");
        Assert.True(off < w.From || over > w.Until, "both on the runway");
    }

    /// <summary>From the moment an arrival is announced: the engines must get to a place beside its way in time (#3006).</summary>
    [Theory]
    [InlineData("LSGG", true)]
    [InlineData("LSZH", false)]
    public void Some_arrivals_can_be_saluted(string icao, bool must)
    {
        var f = Open(icao, At(8));
        var (site, field) = UnitSport.Tests.Ramp.ServiceTests.Airport(icao);
        // the vehicles that wait in their rows stand in the way, as in the game
        var roads = new ServiceRoads(site);
        roads.Block(UnitSport.Tests.Ramp.RampPoolTests.Rows(icao));
        var fire = new FireService(roads, field);
        int all = 0, can = 0;
        double notice = 0;
        while (f.Traffic.Now < At(10))
        {
            f.Traffic.Step(f.Traffic.Now.AddSeconds(0.5), Nothing);
            foreach (var e in f.Traffic.Drain())
            {
                if (e.Kind != TrafficEventKind.Inbound || f.Traffic.Aircraft.FirstOrDefault(x => x.Number == e.Aircraft) is not { Arrival: { } flight, Rail: { } rail } a || flight.Cargo) continue;
                double now = (f.Traffic.Now - DateTime.UnixEpoch).TotalSeconds, taxis = rail.Length - rail.Vacated;
                if (taxis < 200) continue;
                var way = TaxiCall.Read(TaxiCall.Of(a, now, true).Write())!;
                all++;
                notice += way.From - now;
                if (fire.Salute(e.Flight, way.Track(), way.Span, now + 3).Count == 2) can++;
            }
        }
        log.WriteLine($"{icao}: {can} of {all} could be saluted, told {notice / Math.Max(1, all):F0} s before they are off the runway");
        Assert.True(!must || can > 0);
    }
}
