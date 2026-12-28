using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Fleet;
using UnitSport.Airports.Flights;
using UnitSport.Airports.Ramp;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Core;
using UnitSport.Terrain.Format.Airports;

namespace UnitSport.Airports.People;

public partial class TerminalPeopleCheck
{
    /// <summary>
    /// <c>--airportpeoplebuses [site.json.gz]</c> (#3154): the day's buses of an airport's flights, and what their people cost at the moment most of them
    /// are on their feet: all of the airport's at once, as if one stood near each. Headless too: our own work, not the drawing.
    /// </summary>
    private async Task Buses(string file, (double Middle, double Most, double Worst) hall)
    {
        AirportSite site;
        await using (var gz = new GZipStream(File.OpenRead(ProjectSettings.GlobalizePath("res://" + file)), CompressionMode.Decompress))
        {
            using var text = new StreamReader(gz);
            site = TerminalFit.Settle(AirportSite.FromJson(await text.ReadToEndAsync()));
        }
        var airport = AirportFlights.Airports.First(a => a.Icao == site.Code);
        var bridges = SiteBridges.Of(site);
        var fac = SiteFacilities.Of(site, airport, null, bridges)!;
        AirportFlights.SetSite(fac.Airport, fac.Zone, fac.Facilities);
        double day = RampPool.DayOf(RampVisit.Seconds(AirportFlights.Now));
        var flights = AirportFlights.Book(airport.Icao)!.Between(AirTraffic.At(day).AddHours(-2), AirTraffic.At(day).AddHours(26));
        RampStand Gives(SiteStand s) => bridges.ByStand.ContainsKey(s.Id) ? new RampStand(true, true) : new RampStand(false, false);
        var buses = new ApronBuses(new ServiceRoads(site), bridges.BusDoors);
        RampPool.Of(new ServiceRoads(site), flights, day, Gives, bridges.Standing(), buses);
        var visits = new List<BusVisit>();
        foreach (var f in flights)
        {
            double at = RampVisit.Seconds(f.Blocks);
            if (f.Cancelled || f.Cargo || f.Stand is not { } id || at < day || at >= day + 86400 || site.Stands.Find(s => s.Id == id) is not { } stand || !buses.NeedsBus(stand)) continue;
            var type = AircraftTypes.For(f.Aircraft);
            visits.Add(new BusVisit(f.Id, id, type, (int)(RampStay.Of(type, null).Seats * 0.82), at, f.Arrives));
        }
        visits.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : string.CompareOrdinal(a.Flight, b.Flight));
        buses.Plan(visits);
        // the four walks between them: into the bus and out of it, at the building and at stairs up to a cabin
        var walks = new List<(RampPose Bus, int Side, Vector2 End, bool Into, int People, (double From, double To) At, StairsWay? Up)>();
        foreach (var t in buses.Trips)
        {
            if (t.People == 0) continue;
            var leave = (t.Out.From, t.Out.From + (t.Out.To - t.Out.From) * 0.7);
            foreach (var (bus, side, into, at, stairs) in new[] { (t.From, t.First, true, t.In, t.Visit.Arrives), (t.To, t.Second, false, leave, !t.Visit.Arrives) })
            {
                var foot = bus.Move(0, side * 12);
                var away = (foot.At - bus.At).Normalized();
                Vector3 On(float far, float high) => new(foot.At.X + away.X * far, high, -(foot.At.Y + away.Y * far));
                walks.Add((bus, side, foot.At, into, t.People, at, stairs ? new StairsWay(On(0, 0), On(0.4f, 0), On(7.1f, 3.5f), On(9.1f, 3.5f), On(10.3f, 3.4f)) : null));
            }
        }
        var root = new Node3D { Name = "Apron" };
        AddChild(root);
        var crowd = new BusCrowd(root, _ => 0);
        var players = new List<Vector2>();
        int now = 0;
        (double Wall, double Own) Walk(double t)
        {
            long from = Stopwatch.GetTimestamp(), own = CpuClock.Now();
            crowd.Begin();
            now = 0;
            foreach (var w in walks)
            {
                if (t < w.At.From - 60 || t > w.At.To + 60) continue;
                now++;
                crowd.Walk(w.Bus, w.Side, w.End, w.Into, w.People, w.At, t, now * 5, players, w.Up);
            }
            crowd.End();
            return (Stopwatch.GetElapsedTime(from).TotalMilliseconds, CpuClock.Us(CpuClock.Now() - own) / 1000);
        }
        double best = day;
        int most = -1, stops = 0, climb = 0;
        for (double t = day; t < day + 86400; t += 10)
        {
            Walk(t);
            if (crowd.Shown <= most) continue;
            (best, most, stops, climb) = (t, crowd.Shown, now, crowd.OnStairs);
        }
        var cost = new StepCost();
        for (int i = 0; i < 600; i++) { await Frames(1); var (wall, its) = Walk(best + i / 60.0); cost.Add(wall, its, default); }
        var own = cost.Own;
        Say(string.Create(CultureInfo.InvariantCulture, $"{site.Code}: {visits.Select(v => v.Flight).Distinct().Count()} flights by bus, {buses.Trips.Count} trips; most on their feet at {AirTraffic.At(best):HH:mm:ss} UTC: {most} at {stops} stops, {climb} of them on stairs"));
        Expect(most > 0, "somebody walks to a bus");
        Judge("the buses' people", cost);
        var (middle, slow) = (hall.Middle + own.Middle, hall.Most + own.Most);
        Expect(middle <= StepCost.UsualMs && slow <= StepCost.UsualMs, string.Create(CultureInfo.InvariantCulture, $"with the fullest place of the hall: middle {middle:F2} ms of the thread's own time a frame, 95 % {slow:F2}, at most {StepCost.UsualMs:F0}"));
        crowd.Free();
    }
}
