using System.Reflection;
using Godot;
using UnitSport.Airports.Flights;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>The people in the terminals (#2609): a day of flights played without a picture, on real outlines with recorded weeks.</summary>
public class AirportCrowdTests(ITestOutputHelper log)
{
    private const int Minute = CrowdFlight.Minute, Hour = 60 * Minute;
    private static readonly DateTime Day = new(2027, 7, 15, 2, 0, 0, DateTimeKind.Utc);
    private static readonly Dictionary<string, Lazy<(TerminalPlan Plan, CrowdPlaces Places)>> Made =
        new[] { "yxu", "gva-t1", "gva-east", "gva-sat30", "zrh-e", "zrh-b", "zrh-asc" }.ToDictionary(n => n, n => new Lazy<(TerminalPlan, CrowdPlaces)>(() =>
        {
            var plan = PlannedTerminals.Sample(n);
            return (plan, new CrowdPlaces(plan));
        }));

    public static IEnumerable<object[]> Terminals() => Made.Keys.Select(n => new object[] { n });

    private static FlightPlanBook Book(string name, TerminalPlan plan, bool byRule = false)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(name[..3])!;
        if (byRule) airport = airport with { Icao = "LSXX", Iata = "XXX" };
        int desks = plan.Anchors.Count(a => a.Kind is AnchorKind.Desk or AnchorKind.BagDrop), belts = plan.Of(AnchorKind.Belt).Count();
        library.SetSite(airport, name == "yxu" ? "America/Toronto" : "Europe/Zurich", new AirportFacilities(
            [.. plan.Gates.Select(g => new StandSpot(g.Stand, g.Seats > 200 ? StandSize.E : StandSize.C, g.Contact, plan.Key, [g.Ref]))],
            [.. plan.Gates.Select(g => new GateSpot(g.Ref, plan.Key, null, !g.Contact))], Math.Max(8, desks), Math.Max(1, belts), 3000));
        return library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!;
    }

    /// <summary>The flights a part of the day that ends then is worked out from.</summary>
    private static List<CrowdFlight> Flights(FlightPlanBook book, TerminalPlan plan, int to, int later = 0, bool waits = true) =>
        [.. book.Between(Day.AddHours(-CrowdPlan.HoursBefore), Day.AddMilliseconds(to).AddHours(CrowdPlan.HoursAfter))
            .Select(f => CrowdFlight.Of(f, plan, Day, _ => later, waits && f is { Arrives: false, Turn: { } t } ? book.Find(t, f.Blocks) : null)).OfType<CrowdFlight>()];

    private static CrowdPlan Crowd(string name, CrowdPlaces places, FlightPlanBook book, double from, double to) =>
        CrowdPlan.Of(places, Flights(book, Made[name].Value.Plan, (int)(to * Hour)), (int)(from * Hour), (int)(to * Hour));

    internal static (TerminalPlan Plan, CrowdPlaces Places, CrowdPlan Crowd) For(string name, double from, double to)
    {
        var (plan, places) = Made[name].Value;
        return (plan, places, Crowd(name, places, Book(name, plan), from, to));
    }

    internal static List<CrowdFlight> FlightsOf(string name, double to) => Flights(Book(name, Made[name].Value.Plan), Made[name].Value.Plan, (int)(to * Hour));

    /// <summary>Who goes through its gates if all are walked from (<see cref="GateWay.Later"/>), and if none waits for those who came. With flights made by rule: those turn round in as little as 35 min.</summary>
    internal static BridgeWalker[] Afoot(string name, double from, double to, int later, bool waits)
    {
        var (plan, places) = Made[name].Value;
        return CrowdPlan.Of(places, Flights(Book(name, plan, byRule: true), plan, (int)(to * Hour), later, waits), (int)(from * Hour), (int)(to * Hour)).Walkers;
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void ADayOfFlightsLeavesNobodyBehind(string name)
    {
        var (plan, places) = Made[name].Value;
        Assert.All(places.Gates, g => Assert.True(g.Reached && g.Leaves, $"{name}: gate {g.Gate.Ref} reached {g.Reached}, left {g.Leaves}"));
        var flights = Flights(Book(name, plan), plan, 24 * Hour);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var crowd = CrowdPlan.Of(places, flights, 0, 24 * Hour);
        log.WriteLine($"{name}: {flights.Count} flights, {crowd.People.Length} people, {crowd.Props.Length} props, {watch.ElapsedMilliseconds} ms");
        var by = flights.ToDictionary(f => f.Id);
        var bad = new List<string>();
        int departed = 0, arrived = 0;
        foreach (var p in crowd.People.Where(p => p.Role != CrowdRole.Staff))
        {
            var f = by[p.Flight];
            var last = p.Track.Keys[^1];
            string where = $"{p.Role} of {f.Id} at {last.X:F1},{last.Z:F1} y {last.Y:F1} ({last.Act})";
            if (p.Role == CrowdRole.Departs && f.OffBlocks < 24 * Hour && f.From > 0)
            {
                departed++;
                if (!p.Done || p.Until > f.OffBlocks) bad.Add($"{where}: done {p.Done}, {(p.Until - f.OffBlocks) / 1000} s after the doors");
            }
            else if (p.Role == CrowdRole.Arrives && f.DoorsOpen < 22 * Hour)
            {
                arrived++;
                if (!p.Done || p.Until > f.DoorsOpen + 80 * Minute) bad.Add($"{where}: done {p.Done}, out {(p.Until - f.DoorsOpen) / Minute} min after landing");
            }
        }
        log.WriteLine($"{departed} left, {arrived} came, {bad.Count} wrong");
        Assert.True(bad.Count == 0, $"{bad.Count} of {departed + arrived}: {string.Join("\n", bad.Take(12))}");
        Assert.True(departed + arrived > 100, $"{departed} and {arrived}");
    }

    /// <summary>A building with a cabin and no gate (#3007): its shops are kept, and who has time before a flight comes over and is back for it.</summary>
    [Fact]
    public void AHallOfShopsHasPeopleInItAndLetsThemGoInTime()
    {
        var (site, made) = PlannedTerminals.Airport("LSZH");
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport("zrh")!;
        var fac = UnitSport.Airports.Traffic.SiteFacilities.Of(site, airport)!;
        library.SetSite(airport, fac.Zone, fac.Facilities);
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!;
        var halls = made.Where(t => t.Plan is { Gates.Count: 0, Stations.Count: 1, Role: TerminalRole.Satellite }).ToList();
        Assert.Equal(2, halls.Count);
        foreach (var hall in halls.Select(h => h.Plan!))
        {
            // (a small one between two others too, #3337: as full for its floor, not as many)
            float floor = hall.Outline.Area;
            if (floor > 2500) Assert.Contains(hall.Anchors, a => a.Kind == AnchorKind.Board && a.Ref == "departures");
            var places = new CrowdPlaces(hall);
            var flights = Flights(book, hall, 12 * Hour);
            var by = flights.ToDictionary(f => f.Id);
            var crowd = CrowdPlan.Of(places, flights, 4 * Hour, 12 * Hour);
            var guests = crowd.People.Where(p => p.Role == CrowdRole.Departs).ToList();
            int At(int t) => guests.Count(p => p.Track.From <= t && p.Track.To > t);
            var each = Enumerable.Range(5, 6).Select(h => At(h * Hour)).ToList();
            log.WriteLine($"{hall.Key}, {floor:F0} m2: {flights.Count} flights, {guests.Count} guests, {crowd.People.Length - guests.Count} staff, by the hour {string.Join(" ", each)}, {places.MidVisits.Length} rooms, {places.MidSeats.Length} seats");
            Assert.True(crowd.People.Length - guests.Count > floor / 700, $"{hall.Key}: nobody keeps the shops");
            Assert.InRange(each.Sum(), 5 * floor / 350, 5 * floor / 23);
            Assert.All(each, n => Assert.InRange(n, floor > 2500 ? 40 : 0, Math.Max(20, floor / 23)));
            var late = guests.Where(p => by[p.Flight].OffBlocks < 12 * Hour && (!p.Done || p.Until > by[p.Flight].Boarding)).ToList();
            Assert.True(late.Count == 0, $"{late.Count} of {guests.Count} late, the first {late.FirstOrDefault()?.Flight}");
        }
    }

    /// <summary>An airport of several buildings (#2977): who flies from a dock checks in, is searched and claims the bag in its terminal.</summary>
    [Theory]
    [InlineData("LSZH", "B", "M1")]
    [InlineData("LSZH", "A", "A20")]
    [InlineData("LSGG", "way/14363362", "way/1005852124")]
    [InlineData("LSGG", "way/14363362", "way/14363411")]
    public void TheDocksPassengersCheckInAtTheirTerminal(string code, string terminal, string dock)
    {
        var (site, made) = PlannedTerminals.Airport(code);
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(code == "LSZH" ? "zrh" : "gva")!;
        var fac = UnitSport.Airports.Traffic.SiteFacilities.Of(site, airport)!;
        library.SetSite(airport, fac.Zone, fac.Facilities);
        var book = library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!;
        var home = made.Single(t => t.Place.Terminal.Id == terminal).Plan!;
        var away = made.Single(t => t.Place.Terminal.Id == dock).Plan!;
        int cabin = home.Stations.FindIndex(s => s.Way.To == dock);
        var (here, there) = (Flights(book, home, 12 * Hour), Flights(book, away, 12 * Hour).Select(f => f.Id).ToHashSet());
        Assert.True(here.Count(f => f.Cabin == cabin) > 10, $"{here.Count(f => f.Cabin == cabin)} of {here.Count}");
        Assert.All(here.Where(f => f.Cabin == cabin), f => Assert.Contains(f.Id, there));
        foreach (var plan in new[] { home, away })
        {
            var places = new CrowdPlaces(plan);
            Assert.All(places.Cabins, c => Assert.True(c.Reached && c.Leaves && c.Waits.Length > 5, $"{c.Way.Name}: reached {c.Reached}, left {c.Leaves}, {c.Waits.Length} places"));
            var flights = Flights(book, plan, 12 * Hour);
            var by = flights.ToDictionary(f => f.Id);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var crowd = CrowdPlan.Of(places, flights, 4 * Hour, 12 * Hour);
            var bad = new List<string>();
            int departed = 0, arrived = 0, rode = 0;
            foreach (var p in crowd.People.Where(p => p.Role != CrowdRole.Staff))
            {
                var f = by[p.Flight];
                var last = p.Track.Keys[^1];
                string where = $"{p.Role} of {f.Id} at {last.X:F1},{last.Z:F1} y {last.Y:F1} ({last.Act})";
                if (p.Role == CrowdRole.Departs && f.OffBlocks < 12 * Hour && f.From > 0)
                {
                    departed++;
                    // in the terminal in time to walk to the gate over there
                    int late = f.Cabin >= 0 ? f.OffBlocks - 8 * Minute : f.OffBlocks;
                    if (!p.Done || p.Until > late) bad.Add($"{where}: done {p.Done}, {(p.Until - late) / 1000} s late");
                }
                else if (p.Role == CrowdRole.Arrives && f.DoorsOpen > 4 * Hour && f.DoorsOpen < 10 * Hour)
                {
                    arrived++;
                    if (!p.Done || p.Until > f.DoorsOpen + 90 * Minute) bad.Add($"{where}: done {p.Done}, {(p.Until - f.DoorsOpen) / Minute} min after landing");
                }
                else continue;
                if (f.Cabin >= 0 || plan == away) rode++;
            }
            log.WriteLine($"{code} {plan.Key}: {flights.Count} flights, {departed} left, {arrived} came, {rode} by cabin, {bad.Count} wrong, {watch.ElapsedMilliseconds} ms");
            Assert.True(bad.Count * 200 < departed + arrived, $"{bad.Count} of {departed + arrived}: {string.Join("\n", bad.Take(12))}");
            Assert.True(rode > 500, $"{rode}");
        }
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void NobodyWalksThroughThingsOrFasterThanPeopleDo(string name)
    {
        var (plan, places) = Made[name].Value;
        var crowd = For(name, 5, 8).Crowd;
        var solids = plan.Anchors.SelectMany(a => TerminalFootprint.Solids(a).Select(r => (a.Kind, a.Level, F: a.Frame, R: r.Grow(-0.08f)))).ToList();
        // what stands in each four metres' square
        var near = new Dictionary<(int, int, int), List<(AnchorKind Kind, Turn F, Rect R)>>();
        foreach (var (kind, level, f, r) in solids)
        {
            Vector2[] c = [f.Out(new(r.X0, r.Z0)), f.Out(new(r.X1, r.Z0)), f.Out(new(r.X1, r.Z1)), f.Out(new(r.X0, r.Z1))];
            for (int i = (int)MathF.Floor(c.Min(q => q.X) / 4); i <= (int)MathF.Floor(c.Max(q => q.X) / 4); i++)
                for (int j = (int)MathF.Floor(c.Min(q => q.Y) / 4); j <= (int)MathF.Floor(c.Max(q => q.Y) / 4); j++)
                {
                    if (!near.TryGetValue((level, i, j), out var l)) near[(level, i, j)] = l = [];
                    l.Add((kind, f, r));
                }
        }
        var bad = new Dictionary<string, int>();
        void Bad(string s) => bad[s] = bad.GetValueOrDefault(s) + 1;
        var reclaim = plan.Zones.Where(z => z.Kind is ZoneKind.Reclaim or ZoneKind.Customs).Select(z => z.Id).ToHashSet();
        long samples = 0;
        // who finds a control's lines full waits near them, and in no wall
        foreach (var hold in places.Holds.Values.SelectMany(h => h).Where(h => h.Seat == null)) if (places.Walk.AtWall(hold.Level, hold.At)) Bad("a place to wait in a wall");
        foreach (var p in crowd.People)
        {
            var k = p.Track.Keys;
            bool claimed = false;
            for (int i = 1; i < k.Length; i++)
            {
                if (k[i].T < k[i - 1].T) Bad("time goes back");
                var (a, b) = (new Vector3(k[i - 1].X, k[i - 1].Y, k[i - 1].Z), new Vector3(k[i].X, k[i].Y, k[i].Z));
                float s = (k[i].T - k[i - 1].T) / 1000f, len = a.DistanceTo(b);
                if (len > 0.05f && len / Math.Max(s, 0.001f) > 2.4f) Bad($"{p.Role} {len / s:F0} m/s doing {k[i - 1].Act}");
                if (p.Role == CrowdRole.Staff || len < 0.3f || Math.Abs(a.Y - b.Y) > 0.01f) continue;
                int level = plan.Levels.FindIndex(l => Math.Abs(l.Y - a.Y) < 0.02f);
                if (level < 0) continue;
                if (places.Walk.Walled(level, new Vector2(a.X, a.Z), new Vector2(b.X, b.Z)))
                {
                    if (!bad.ContainsKey("through a wall")) log.WriteLine(FormattableString.Invariant($"{p.Role} through a wall, floor {level}: ({a.X:F2}, {a.Z:F2}) {k[i - 1].Act} to ({b.X:F2}, {b.Z:F2}) {k[i].Act}"));
                    Bad("through a wall");
                }
                int n = (int)(len / 0.25f) + 1;
                for (int j = 0; j <= n; j++, samples++)
                {
                    var q = new Vector2(a.X, a.Z).Lerp(new Vector2(b.X, b.Z), (float)j / n);
                    if (k[i - 1].Act != CrowdAct.Sit && k[i].Act != CrowdAct.Sit && near.TryGetValue((level, (int)MathF.Floor(q.X / 4), (int)MathF.Floor(q.Y / 4)), out var here))
                        foreach (var o in here)
                            // (up from a seat; up to a belt at its round end, inside its square)
                            if (o.R.Holds(o.F.In(q)) && !(o.Kind is AnchorKind.Seat or AnchorKind.Belt && len < 0.95f)) Bad($"{p.Role} through a {o.Kind}");
                    if (p.Role != CrowdRole.Arrives) continue;
                    int zone = plan.ZoneAt(level, q, false);
                    if (zone >= 0)
                    {
                        if (reclaim.Contains(zone)) claimed = true;
                        else if (claimed && plan.Zones[zone].Access is Access.Airside or Access.International) Bad("back airside after the reclaim");
                    }
                }
            }
        }
        log.WriteLine($"{name}: {crowd.People.Length} people, {samples} points; {string.Join(", ", bad.Select(b => $"{b.Value} {b.Key}"))}");
        Assert.True(bad.Count == 0, string.Join("\n", bad.Take(12).Select(b => $"{b.Value} times {b.Key}")));
    }

    [Theory]
    [InlineData("yxu")]
    [InlineData("gva-t1")]
    public void NoTwoStandInOnePlace(string name)
    {
        var (plan, places) = Made[name].Value;
        var crowd = For(name, 6, 8).Crowd;
        int pairs = 0, met = 0;
        for (int t = 6 * Hour + 5 * Minute; t < 8 * Hour; t += 10 * Minute)
        {
            var still = new List<Vector3>();
            foreach (var p in crowd.People)
            {
                int hint = 0;
                if (p.Track.At(t, ref hint, out var q) && q.Speed < 0.05f && q.Act != CrowdAct.Hidden) still.Add(q.At);
            }
            for (int i = 0; i < still.Count; i++)
                for (int j = i + 1; j < still.Count; j++, pairs++)
                    if (still[i].DistanceTo(still[j]) < 0.4f) met++;
            log.WriteLine($"{name} {t / Minute} min: {still.Count} standing or sitting");
        }
        Assert.True(met <= 4, $"{met} pairs stand in each other");
    }

    /// <summary>Who waits or sits beside somebody does not look like them: one pair in eighteen would by chance.</summary>
    [Fact]
    public void NeighboursDoNotLookAlike()
    {
        var (_, _, crowd) = For("gva-t1", 4, 6);
        int pairs = 0, alike = 0;
        for (int t = 2 * CrowdPlan.Length + 1; t < 3 * CrowdPlan.Length; t += 10 * CrowdFlight.Minute)
        {
            var at = new List<(Vector3 At, int Look)>();
            foreach (var p in crowd.People)
            {
                int h = 0;
                if (p.Role != CrowdRole.Staff && p.Track.At(t, ref h, out var c) && c.Act is CrowdAct.Queue or CrowdAct.Sit or CrowdAct.Stand) at.Add((c.At, p.Look));
            }
            for (int i = 0; i < at.Count; i++)
                for (int k = 0; k < i; k++)
                    if (at[i].At.DistanceTo(at[k].At) < 1.1f) { pairs++; if (at[i].Look == at[k].Look) alike++; }
        }
        log.WriteLine($"{alike} of {pairs} pairs alike");
        Assert.True(pairs > 300 && alike * 100 < pairs, $"{alike} of {pairs} pairs alike");
        Assert.Contains(crowd.People, p => p is { Role: CrowdRole.Staff, Post: null });
    }

    [Fact]
    public void EveryPeerSeesTheSamePeopleWhateverItAskedBefore()
    {
        var (plan, places) = Made["gva-t1"].Value;
        var fresh = new CrowdPlaces(plan);
        var book = Book("gva-t1", plan);
        ulong At(CrowdPlaces p, int k, bool backwards)
        {
            var f = Flights(book, plan, (k + 1) * CrowdPlan.Length);
            if (backwards) f.Reverse();
            return CrowdPlan.Of(p, f, k * CrowdPlan.Length, (k + 1) * CrowdPlan.Length).Fingerprint();
        }
        int[] chunks = [2, 3, 4];
        var forward = chunks.Select(k => At(places, k, false)).ToList();
        var back = chunks.Reverse().Select(k => At(fresh, k, true)).Reverse().ToList();
        Assert.Equal(forward, back);
        Assert.Equal(3, forward.Distinct().Count());
    }

    [Theory]
    [InlineData("yxu")]
    [InlineData("gva-t1")]
    public void WhereOnePartOfTheDayEndsTheNextGoesOn(string name)
    {
        var (plan, places) = Made[name].Value;
        var book = Book(name, plan);
        for (int k = 1; k < 4; k++)
        {
            int at = 2 * k * Hour;
            var a = Now(Crowd(name, places, book, 2 * k - 2, 2 * k), at - 1);
            var b = Now(Crowd(name, places, book, 2 * k, 2 * k + 2), at + 1);
            var gone = a.Where(p => !b.TryGetValue(p.Key, out var to) || to.DistanceTo(p.Value) > 0.05f).ToList();
            log.WriteLine($"{name} {2 * k} h: {a.Count} people, {gone.Count} elsewhere, {b.Keys.Count(id => !a.ContainsKey(id))} new");
            // somebody may just have left, or come
            Assert.True(gone.Count <= 1 && b.Count <= a.Count + 1, $"{gone.Count} of {a.Count} elsewhere, {b.Count} after; {string.Join(", ", gone.Take(3).Select(p => $"{p.Value} to {(b.TryGetValue(p.Key, out var q) ? q : null)}"))}");
        }

        static Dictionary<ulong, Vector3> Now(CrowdPlan c, int t)
        {
            var d = new Dictionary<ulong, Vector3>();
            foreach (var p in c.People) { int h = 0; if (p.Role != CrowdRole.Staff && p.Track.At(t, ref h, out var q)) d[p.Track.Id * 31 + (ulong)p.Look] = q.At; }
            return d;
        }
    }

    [Fact]
    public void ADayStartsWhenATerminalIsEmpty()
    {
        // Geneva at noon in summer: the day began at three by the sun, 2:36 UTC
        var (day, part) = CrowdPlan.When(new DateTime(2027, 7, 15, 10, 0, 0, DateTimeKind.Utc), 6.1);
        Assert.Equal(new DateTime(2027, 7, 15, 2, 36, 0, DateTimeKind.Utc), day);
        Assert.Equal(3, part);
        Assert.Equal((day, 0), CrowdPlan.When(day, 6.1));
        Assert.Equal((day.AddDays(-1), 11), CrowdPlan.When(day.AddMilliseconds(-1), 6.1));
    }
}
