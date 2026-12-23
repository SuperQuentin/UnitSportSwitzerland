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
    private static readonly DateTime Day = new(2027, 7, 14, 22, 0, 0, DateTimeKind.Utc);
    private static readonly Dictionary<string, Lazy<(TerminalPlan Plan, CrowdPlaces Places)>> Made =
        new[] { "yxu", "gva-t1", "gva-east", "gva-sat30", "zrh-e", "zrh-b", "zrh-asc" }.ToDictionary(n => n, n => new Lazy<(TerminalPlan, CrowdPlaces)>(() =>
        {
            var plan = TerminalPlanner.Plan(TerminalSamples.Read(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", n + ".txt")), out string why) ?? throw new InvalidOperationException(why);
            return (plan, new CrowdPlaces(plan));
        }));

    public static IEnumerable<object[]> Terminals() => Made.Keys.Select(n => new object[] { n });

    private static FlightPlanBook Book(string name, TerminalPlan plan)
    {
        var library = new FlightLibrary(FlightLibrary.Recorded(Assembly.GetExecutingAssembly()));
        var airport = library.FindAirport(name[..3])!;
        int desks = plan.Anchors.Count(a => a.Kind is AnchorKind.Desk or AnchorKind.BagDrop), belts = plan.Of(AnchorKind.Belt).Count();
        library.SetSite(airport, name == "yxu" ? "America/Toronto" : "Europe/Zurich", new AirportFacilities(
            [.. plan.Gates.Select(g => new StandSpot(g.Stand, g.Seats > 200 ? StandSize.E : StandSize.C, g.Contact, plan.Key, [g.Ref]))],
            [.. plan.Gates.Select(g => new GateSpot(g.Ref, plan.Key, null, !g.Contact))], Math.Max(8, desks), Math.Max(1, belts), 3000));
        return library.Book(airport.Icao, new FlightClock(FlightClockMode.Real, null, DateOnly.FromDateTime(Day), []))!;
    }

    private static List<CrowdFlight> Flights(FlightPlanBook book, TerminalPlan plan, DateTime start, double hours) =>
        [.. book.Between(start.AddHours(-CrowdPlan.HoursBefore), start.AddHours(hours + CrowdPlan.HoursAfter - 2)).Select(f => CrowdFlight.Of(f, plan, start)).OfType<CrowdFlight>()];

    [Theory]
    [MemberData(nameof(Terminals))]
    public void ADayOfFlightsLeavesNobodyBehind(string name)
    {
        var (plan, places) = Made[name].Value;
        Assert.All(places.Gates, g => Assert.True(g.Reached && g.Leaves, $"{name}: gate {g.Gate.Ref} reached {g.Reached}, left {g.Leaves}"));
        var flights = Flights(Book(name, plan), plan, Day, 24);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var crowd = CrowdPlan.Of(places, flights, 24 * Hour);
        log.WriteLine($"{name}: {flights.Count} flights, {crowd.People.Length} people, {crowd.Props.Length} props, {watch.ElapsedMilliseconds} ms");
        var by = flights.ToDictionary(f => f.Id);
        var bad = new List<string>();
        int departed = 0, arrived = 0;
        foreach (var p in crowd.People.Where(p => p.Role != CrowdRole.Staff))
        {
            var f = by[p.Flight];
            var last = p.Track.Keys[^1];
            string where = $"{p.Role} of {f.Id} at {last.X:F1},{last.Z:F1} y {last.Y:F1} ({last.Act})";
            if (p.Role == CrowdRole.Departs && f.OffBlocks < 24 * Hour)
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

    [Theory]
    [MemberData(nameof(Terminals))]
    public void NobodyWalksThroughThingsOrFasterThanPeopleDo(string name)
    {
        var (plan, places) = Made[name].Value;
        var crowd = CrowdPlan.Of(places, Flights(Book(name, plan), plan, Day.AddHours(8), 3), 3 * Hour);
        var solids = plan.Anchors.SelectMany(a => TerminalFootprint.Solids(a).Select(r => (a.Kind, a.Level, F: a.Frame, R: r.Grow(-0.08f)))).ToList();
        var byLevel = Enumerable.Range(0, plan.Levels.Count).Select(l => solids.Where(s => s.Level == l).ToList()).ToList();
        var bad = new Dictionary<string, int>();
        void Bad(string s) => bad[s] = bad.GetValueOrDefault(s) + 1;
        var reclaim = plan.Zones.Where(z => z.Access == Access.Arrived).Select(z => z.Id).ToHashSet();
        long samples = 0;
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
                int n = (int)(len / 0.25f) + 1;
                for (int j = 0; j <= n; j++, samples++)
                {
                    var q = new Vector2(a.X, a.Z).Lerp(new Vector2(b.X, b.Z), (float)j / n);
                    foreach (var o in byLevel[level])
                        if (Math.Abs(o.F.Origin.X - q.X) < 30 && Math.Abs(o.F.Origin.Y - q.Y) < 30 && o.R.Holds(o.F.In(q)) && k[i - 1].Act is not CrowdAct.Sit && k[i].Act != CrowdAct.Sit && !(o.Kind == AnchorKind.Seat && len < 0.95f)) Bad($"{p.Role} through a {o.Kind}");
                    int zone = plan.ZoneAt(level, q, false);
                    if (p.Role == CrowdRole.Arrives && zone >= 0)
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
        var crowd = CrowdPlan.Of(places, Flights(Book(name, plan), plan, Day.AddHours(9), 2));
        int pairs = 0, met = 0;
        for (int t = 5 * Minute; t < 2 * Hour; t += 10 * Minute)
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

    [Fact]
    public void EveryPeerSeesTheSamePeopleWhateverItAskedBefore()
    {
        var (plan, places) = Made["gva-t1"].Value;
        var fresh = new CrowdPlaces(plan);
        var book = Book("gva-t1", plan);
        ulong At(CrowdPlaces p, int k, bool backwards)
        {
            var f = Flights(book, plan, Day.AddHours(2 * k), 2);
            if (backwards) f.Reverse();
            return CrowdPlan.Of(p, f).Fingerprint();
        }
        int[] chunks = [3, 4, 5];
        var forward = chunks.Select(k => At(places, k, false)).ToList();
        var back = chunks.Reverse().Select(k => At(fresh, k, true)).Reverse().ToList();
        Assert.Equal(forward, back);
        Assert.Equal(3, forward.Distinct().Count());
    }

    [Theory]
    [InlineData("yxu")]
    [InlineData("gva-t1")]
    public void WhereOneChunkEndsTheNextGoesOn(string name)
    {
        var (plan, places) = Made[name].Value;
        var book = Book(name, plan);
        int same = 0, moved = 0, only = 0;
        for (int k = 4; k < 6; k++)
        {
            var a = CrowdPlan.Of(places, Flights(book, plan, Day.AddHours(2 * k), 2));
            var b = CrowdPlan.Of(places, Flights(book, plan, Day.AddHours(2 * k + 2), 2));
            Dictionary<ulong, Vector3> Now(CrowdPlan c, int t)
            {
                var d = new Dictionary<ulong, Vector3>();
                foreach (var p in c.People) { int h = 0; if (p.Track.At(t, ref h, out var q)) d[p.Track.Id] = q.At; }
                return d;
            }
            var (x, y) = (Now(a, CrowdPlan.Length - 500), Now(b, 0));
            foreach (var (id, at) in x) if (!y.TryGetValue(id, out var to)) only++; else if (at.DistanceTo(to) < 2) same++; else moved++;
            only += y.Keys.Count(id => !x.ContainsKey(id));
        }
        log.WriteLine($"{name}: {same} the same, {moved} elsewhere, {only} only in one");
        Assert.True(moved + only <= same * 0.03f + 2, $"{moved} elsewhere, {only} only on one side, {same} the same");
    }
}
