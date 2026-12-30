using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>
/// Every room and place of a terminal that is there for passengers is somebody's to visit (#3228): a way that fails is dropped without a word,
/// so nothing else would tell. By what a plan has, never by how much of it.
/// </summary>
public class AirportPlacesReachedTests(ITestOutputHelper log)
{
    private const int Minute = CrowdFlight.Minute;

    public static IEnumerable<object[]> Samples() => AirportCrowdTests.Terminals();
    public static IEnumerable<object[]> Airports() => [["LSZH"], ["LSGG"], ["CYXU"]];

    [Theory]
    [MemberData(nameof(Samples))]
    public void ARecordedTerminalHasNoRoomWithoutVisitors(string name) => Check(name, PlannedTerminals.Sample(name));

    [Theory]
    [MemberData(nameof(Airports))]
    public void NoTerminalOfAnAirportHasARoomWithoutVisitors(string code)
    {
        foreach (var (_, plan) in PlannedTerminals.Airport(code).Terminals) if (plan != null) Check($"{code} {plan.Key}", plan);
    }

    private void Check(string name, TerminalPlan plan)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var all = new CrowdPlaces(plan);
        log.WriteLine($"{name}: places in {clock.ElapsedMilliseconds} ms, {all.Flows.Aside} flows of {all.Flows.All} for rooms aside, {all.Flows.Bytes / 1024} KB in all");
        var bad = new List<string>();
        foreach (var places in new[] { all, all.Other }.OfType<CrowdPlaces>())
        {
            int rooms = plan.Doors.Count(d => d.Kind == DoorKind.Room && d.To >= 0 && places.Mine(d.To));
            // no furnished hall without a gate, a desk or a cabin to it: nobody could ever come in (#3337)
            if (places.Gates.Length == 0 && places.Cabins.Length == 0 && places.DeskCount == 0 && ReferenceEquals(places, all)) bad.Add("any of it");
            foreach (var z in places.Unvisited())
            {
                // who lands goes straight to the belt and out, so what lies on that way alone has nobody yet
                bool landing = z.Access == Access.Arrived || z.Parent >= 0 && (plan.Zones[z.Parent].Access == Access.Arrived || plan.Zones[z.Parent].Kind == ZoneKind.WayOut);
                string what = $"{z.Kind} {z.Id} on {z.Level} ({z.Access})";
                if (landing || z.Access == Access.Staff) log.WriteLine($"{name}: {what}, not for who leaves"); else bad.Add(what);
            }
            // nobody goes through a wall to sit down or to a trolley stand
            foreach (var s in places.LandSeats.Values.SelectMany(l => l).Concat(places.Gates.SelectMany(g => g.Waits)).DistinctBy(p => p.Id))
                if (s.Seat is { } seat && places.Walk.Walled(s.Level, seat, s.At)) bad.Add($"the seat at {seat} but through a wall");
            foreach (var s in places.Trolleys)
                if (!plan.Of(AnchorKind.Trolleys).Any(a => a.Level == s.Level && a.At.DistanceTo(s.At) < a.D / 2 + 0.6f && places.SameSide(a, s.At))) bad.Add($"the trolleys at {s.At} but through a wall");
            int machines = plan.Of(AnchorKind.Kiosk).Count(a => places.Mine(a.Zone)), desks = plan.Of(AnchorKind.TicketDesk).Count(a => places.Mine(a.Zone)), rentals = plan.Of(AnchorKind.RentalDesk).Count(a => places.Mine(a.Zone));
            if (places.Kiosks.Length < machines) bad.Add($"{machines - places.Kiosks.Length} of {machines} check-in machines");
            if (places.Tickets.Length < desks) bad.Add($"{desks - places.Tickets.Length} of {desks} ticket desks");
            if (places.Rentals.Length < rentals) bad.Add($"{rentals - places.Rentals.Length} of {rentals} rental desks");
            log.WriteLine($"{name}: {places.Gates.SelectMany(g => g.Waits).DistinctBy(p => p.Id).Count()} seats at gates, {places.LandSeats.Values.Sum(l => l.Length)} before security");
            log.WriteLine($"{name}: {rooms} rooms, {machines} machines, {desks} ticket and {rentals} rental desks");
        }
        Assert.True(bad.Count == 0, $"{name}: nobody can come to {string.Join(", ", bad)}");
    }

    /// <summary>And they do go: to shops on another floor than the gates, and to the trolley stands on the floor of the street or of the belts.</summary>
    [Theory]
    [MemberData(nameof(Samples))]
    public void OtherFloorsAndTrolleyStandsAreUsed(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 5, 12);
        var visits = places.LandVisits.Concat(places.MidVisits).Concat(places.Gates.SelectMany(g => g.Visits)).Concat(places.Cabins.SelectMany(c => c.Visits)).DistinctBy(v => v.Zone).ToList();
        foreach (var level in visits.GroupBy(v => v.Spots[0].Level))
        {
            int there = Used(level.SelectMany(v => v.Spots));
            log.WriteLine($"{name}: {there} in {level.Count()} rooms of floor {level.Key}");
            // (one lonely room may stay empty for a morning)
            Assert.True(there > 0 || level.Count() < 3, $"{name}: nobody in {level.Count()} rooms of floor {level.Key}");
        }
        // who lands stops on their own way out (#3177)
        int landing = Used(places.OutVisits.SelectMany(v => v.Spots));
        log.WriteLine($"{name}: {landing} in {places.OutVisits.Length} rooms of the way out");
        Assert.True(landing > 0 || places.OutVisits.Length == 0, $"{name}: nobody in {places.OutVisits.Length} rooms of the way out");
        var streets = places.Doors.Select(d => d.In.Level).ToHashSet();
        var stands = places.Trolleys.Where(s => streets.Contains(s.Level) && plan.Zones[places.Walk.ZoneIn(s.Level, s.At)].Access == Access.Landside).ToList();
        log.WriteLine($"{name}: {Used(stands)} at {stands.Count} places of trolley stands");
        if (stands.Count > 0 && places.DeskCount > 0) Assert.True(Used(stands) > 0, $"{name}: no trolley is ever brought back");

        int Used(IEnumerable<CrowdSpot> spots)
        {
            var at = spots.Select(s => (plan.Levels[s.Level].Y, s.At)).ToList();
            return crowd.People.Count(p => p.Role != CrowdRole.Staff && Array.Exists(p.Track.Keys, k => k.Act is CrowdAct.Busy or CrowdAct.Stand or CrowdAct.Hidden
                && at.Exists(s => Math.Abs(s.Y - k.Y) < 0.05f && s.At.DistanceSquaredTo(new Vector2(k.X, k.Z)) < 0.0025f)));
        }
    }
}
