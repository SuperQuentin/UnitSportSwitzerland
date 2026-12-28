using Godot;
using UnitSport.Airports.People;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>Who lands uses what lies on their way out, and people wait for some of them before the door out of customs (#3251).</summary>
public class AirportArrivalsHallTests(ITestOutputHelper log)
{
    private const int Minute = CrowdFlight.Minute;

    public static IEnumerable<object[]> Terminals() => AirportCrowdTests.Terminals();

    private static bool At(TerminalPlan plan, CrowdSpot s, in CrowdKey k) =>
        Math.Abs(plan.Levels[s.Level].Y - k.Y) < 0.05f && s.At.DistanceSquaredTo(new Vector2(k.X, k.Z)) < 0.0025f;

    [Theory]
    [MemberData(nameof(Terminals))]
    public void SomeWhoLandedStopOnTheirWayOut(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 6, 12);
        var spots = places.WayVisits.SelectMany(v => v.Spots.Select(s => (v.Kind, Spot: s))).ToList();
        var by = crowd.People.Where(p => p.Role == CrowdRole.Arrives)
            .SelectMany(p => spots.Where(s => Array.Exists(p.Track.Keys, k => k.Act != CrowdAct.Walk && At(plan, s.Spot, k))).Select(s => s.Kind).Distinct()).GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
        log.WriteLine($"{name}: {places.WayVisits.Length} rooms on the way out ({string.Join(", ", places.WayVisits.Select(v => v.Kind).Distinct())}); {string.Join(", ", by.Select(b => $"{b.Value} {b.Key}"))}");
        if (spots.Count > 0) Assert.NotEmpty(by);
    }

    [Theory]
    [MemberData(nameof(Terminals))]
    public void PeopleWaitBeforeCustomsAndLeaveWithWhomTheyMeet(string name)
    {
        var (plan, places, crowd) = AirportCrowdTests.For(name, 6, 12);
        if (places.Landed is not { } landed) { Assert.DoesNotContain(plan.Doors, d => d.Ref == "arrivals"); return; }
        Assert.True(places.Meetings.Length >= 4, $"{places.Meetings.Length} places to wait");
        Assert.All(places.Meetings, m =>
        {
            var to = landed.At - m.At.At;
            Assert.True(Math.Abs(Mathf.Wrap(m.At.Yaw - Turn.Facing(to), -MathF.PI, MathF.PI)) < 0.01f, "looks at the way out");
            Assert.InRange(m.Theirs.Length, 2, 4);
        });
        var flights = AirportCrowdTests.FlightsOf(name, 12).ToDictionary(f => f.Id);
        var landers = crowd.People.Where(p => p.Role == CrowdRole.Arrives).ToLookup(p => p.Flight);
        var waiters = crowd.People.Where(p => p.Role == CrowdRole.Meets).ToList();
        int met = 0, boards = 0, most = 0;
        var waited = new List<int>();
        foreach (var w in waiters)
        {
            var f = flights[w.Flight];
            Assert.True(f.Arrives);
            var k = w.Track.Keys;
            if (k.Any(q => q.Carry == CrowdCarry.Board)) boards++;
            // whole within the part
            if (k[0].T <= 6 * 60 * Minute || f.DoorsOpen > 10 * 60 * Minute) continue;
            Assert.True(w.Done, $"{w.Flight}: still waits {(12 * 60 * Minute - f.DoorsOpen) / Minute} min after landing");
            var place = Assert.Single(places.Meetings, m => Array.Exists(k, q => q.Act == CrowdAct.Stand && At(plan, m.At, q)));
            waited.Add((w.Until - k[0].T) / Minute);
            // somebody of the flight stood before them, and went out with them
            Assert.Contains(landers[w.Flight], p => p.Done && Math.Abs(p.Until - w.Until) < 45_000 && place.Theirs.Any(t => Array.Exists(p.Track.Keys, q => q.Act == CrowdAct.Stand && At(plan, t, q))));
            met++;
        }
        for (int t = 6 * 60 * Minute; t < 12 * 60 * Minute; t += 5 * Minute) most = Math.Max(most, waiters.Count(w => w.Track.From <= t && w.Track.To >= t));
        waited.Sort();
        log.WriteLine($"{name}: {places.Meetings.Length} places, {waiters.Count} came for {crowd.People.Count(p => p.Role == CrowdRole.Arrives)} who landed, {met} met theirs, {boards} with a board, at most {most} at once, {(waited.Count > 0 ? waited[waited.Count / 2] : 0)} min in the middle, {waited.LastOrDefault()} at most");
        Assert.True(met > 0, "nobody was met");
    }

    /// <summary>Who comes out with nobody waiting has the way to the street to themself.</summary>
    [Theory]
    [MemberData(nameof(Terminals))]
    public void NobodyWaitsInTheWayOut(string name)
    {
        var (plan, places, _) = AirportCrowdTests.For(name, 6, 12);
        if (places.Landed is not { } landed) return;
        float y = plan.Levels[landed.Level].Y;
        foreach (var e in places.Exits)
        {
            if (places.Way(e.Flow, landed, e.In) is not { } way) continue;
            for (int i = 1; i < way.Count; i++)
            {
                if (way[i].Y != y || way[i - 1].Y != y) continue;
                foreach (var m in places.Meetings)
                {
                    float off = Off(m.At.At, way[i - 1].At, way[i].At);
                    Assert.True(off > 1.2f, $"{off:F2} m from the way out");
                }
            }
        }

        static float Off(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a;
            float t = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp((p - a).Dot(d) / d.LengthSquared(), 0, 1);
            return p.DistanceTo(a + d * t);
        }
    }
}
