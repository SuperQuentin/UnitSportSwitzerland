using UnitSport.Terrain.Format;
using UnitSport.World.Ropeways;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>#3383, R8: the crowd of cabins and of halls, at every real lift that has one: room for players, free doors, no jumps, through nothing.</summary>
public class LiftPeopleCabinTests(ITestOutputHelper log)
{
    private static readonly LiftCourse Normal = new(LiftRun.Normal, LiftWhy.None);
    private static LiftHours Still(double sim) => new(Normal, sim, 12, 0);

    private static IEnumerable<(string Name, RopewayLine Line)> Real(Func<RopewayInfo, bool> which)
    {
        foreach (var l in KnownLifts.All.Where(l => l.Type is not "magic_carpet" && which(l)))
        {
            var kind = l.Type switch { "gondola" or "cable_car" or "mixed_lift" => RopewayKind.Gondola, "chair_lift" => RopewayKind.Chair, _ => RopewayKind.TBar };
            float g0 = l.Ground0 ?? 1000, g1 = l.Ground1 ?? 1100;
            var line = new RopewayLine(kind, [l.E0, l.E1], [l.N0, l.N1], [g0 + 6, g1 + 6]);
            line.Apply(l);
            yield return ($"{l.Name} ({l.Type}, {l.Seats})", line);
        }
    }

    private static float Apart(LiftSpot a, LiftSpot b) => LiftPeopleWays.Apart(a, b);
    private static bool Cabin(RopewayInfo l) => l.Type is "gondola" or "cable_car" or "mixed_lift";
    private static bool Closed(RopewayInfo l) => l.Closed0 == true || l.Closed1 == true;

    [Fact]
    public void Every_cabin_lift_and_hall_has_people()
    {
        foreach (var (what, which) in new (string, Func<RopewayInfo, bool>)[] { ("cabins", Cabin), ("chairs with a hall", l => l.Type == "chair_lift" && Closed(l)) })
        {
            int all = 0;
            var none = new List<string>();
            var slow = new List<(double, string)>();
            foreach (var (name, line) in Real(which))
            {
                all++;
                LiftStationPlan.Of(line, false);
                LiftStationPlan.Of(line, true);
                // (the second time: without what the first call of anything costs)
                var crowd = new LiftPeopleCrowd(line);
                var clock = System.Diagnostics.Stopwatch.StartNew();
                crowd = new LiftPeopleCrowd(line);
                slow.Add((clock.Elapsed.TotalMilliseconds, name));
                if (crowd.Riders == 0) none.Add($"{name} hall {line.Hall(false)?.Width:F0}/{line.Hall(true)?.Width:F0} closed {line.Closed(false)}/{line.Closed(true)}");
            }
            slow.Sort();
            log.WriteLine($"{what}: {none.Count} of {all} without people; working one out takes {slow[slow.Count / 2].Item1:F1} ms, at most {string.Join(", ", slow.TakeLast(5))}\n{string.Join("\n", none)}");
            Assert.True(none.Count == 0, $"{what}: {none.Count} of {all}:\n{string.Join("\n", none.Take(30))}");
        }
    }

    /// <summary>However busy, half of a cabin is free, nobody stands before its door, and there is a body's room between them.</summary>
    [Fact]
    public void A_player_always_finds_room_in_a_cabin()
    {
        var seen = new HashSet<(CabinShape, int)>();
        foreach (var (name, line) in Real(Cabin))
        {
            var crowd = new LiftPeopleCrowd(line);
            var shape = CabinShape.Of(line, 0) with { DoorSide = 1 };
            if (!seen.Add((shape, crowd.Riders))) continue;
            Assert.True(crowd.Riders <= Math.Max(1, crowd.Seats / 2), $"{name}: {crowd.Riders} of {crowd.Seats}");
            var places = LiftPeopleCrowd.CabinPlaces(shape);
            for (int i = 0; i < crowd.Riders; i++)
            {
                var p = places[i];
                Assert.True(Math.Abs(p.Z) > shape.DoorHalf + 0.05f || p.Sits, $"{name}: {p} before the door");
                Assert.True(Math.Abs(p.X) < shape.HalfWidth - CabinShape.Wall - 0.2f && Math.Abs(p.Z) < shape.HalfLength - CabinShape.Wall - 0.15f, $"{name}: {p} in the wall");
                foreach (var pole in shape.Poles()) Assert.True(MathF.Sqrt((pole.X - p.X) * (pole.X - p.X) + (Math.Abs(pole.Y) - Math.Abs(p.Z)) * (Math.Abs(pole.Y) - Math.Abs(p.Z))) > 0.25f || line.Small, $"{name}: {p} in a pole");
                for (int k = 0; k < i; k++) Assert.True(Math.Abs(places[k].X - p.X) + Math.Abs(places[k].Z - p.Z) > 0.5f, $"{name}: {p} in {places[k]}");
            }
        }
        log.WriteLine($"{seen.Count} kinds of cabin");
    }

    /// <summary>One by one from the queue through the cabin and out of the top station: never a jump, never through a wall, a rail or a post.</summary>
    [Fact]
    public void Nobody_jumps_or_walks_through_anything()
    {
        var wrong = new List<string>();
        var one = new List<string>();
        int lifts = 0, off = 0, aboard = 0;
        foreach (var (name, line) in Real(l => Cabin(l) || l.Type == "chair_lift" && Closed(l)))
        {
            var crowd = new LiftPeopleCrowd(line);
            if (crowd.Riders == 0) continue;
            lifts++;
            // each of a cable car's two cabins, from its own platform
            int cabins = 0;
            foreach (int cabin in line.Shuttle ? new[] { 0, 1 } : [0])
            {
                long trip = 1000 + cabin, step = line.Shuttle ? 2 : 1;
                while (crowd.RidersOf(trip, Still(0)) == 0 && trip < 1200) trip += step;
                if (trip >= 1200) continue;
                cabins++;
                double at = crowd.Leaves(trip);
                foreach (var (top, from, to) in new[] { (false, at - 45, at + 8), (true, at + crowd.Ride - 8, at + crowd.Ride + 45) })
                {
                    var bad = Follow(line, crowd, top, from, to, ref off, ref aboard);
                    if (bad != null) wrong.Add($"{name} cabin {crowd.CarrierOf(trip)} {(top ? "top" : "bottom")}: {bad}");
                }
            }
            if (cabins == 0) wrong.Add($"{name}: nobody rides");
            if (line.Shuttle && line.Only == null && cabins == 1) one.Add(name);
        }
        log.WriteLine($"{lifts} lifts, {aboard} moments aboard, {off} on the way out; {wrong.Count} wrong\n{string.Join("\n", wrong)}");
        log.WriteLine($"{one.Count} with a cabin the crowd does not get to: {string.Join(", ", one)}");
        Assert.True(aboard > 1000 && off > 1000);
        Assert.True(one.Count < 15, $"{one.Count}");
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {lifts} lifts:\n{string.Join("\n", wrong.Take(40))}");
    }

    private static string? Follow(RopewayLine line, LiftPeopleCrowd crowd, bool top, double from, double to, ref int off, ref int aboard)
    {
        const double step = 0.2;
        var plan = LiftStationPlan.Of(line, top);
        // a hair less than the way keeps
        var solid = LiftPeopleWays.Solid(plan).Select(r => r.Grown(-0.12f)).ToList();
        var was = new Dictionary<ulong, LiftSpot>();
        var people = new List<LiftPerson>();
        var inside = new List<LiftInside>();
        for (double t = from; t < to; t += step)
        {
            var now = new Dictionary<ulong, LiftSpot>();
            var rides = new HashSet<ulong>();
            if (top) crowd.Leaving(Still(t), false, people);
            else crowd.Queue(Still(t), people);
            foreach (var p in people)
            {
                if (!now.TryAdd(p.Id, p.Spot)) return $"{t - from:F1} s: twice there";
                if (top) off++;
                if (line.Shuttle)
                {
                    var (x0, x1, back, front) = plan.Portal;
                    foreach (float x in new[] { x0, x1 })
                        foreach (float up in new[] { back, front })
                            if (new LiftRect(x, up, x, up).Grown(0.5f).Contains(p.Spot.Right, p.Spot.Up)) return $"{t - from:F1} s: {p.Act} in the portal's column at {p.Spot.Right:F1}, {p.Spot.Up:F1}";
                }
                bool queues = !top && plan.Queue!.Area.Grown(0.5f).Contains(p.Spot.Right, p.Spot.Up);
                if (!queues && solid.Exists(s => s.Contains(p.Spot.Right, p.Spot.Up))) return $"{t - from:F1} s: {p.Act} through something at {p.Spot.Right:F1}, {p.Spot.Up:F1}";
                if (plan.Hall is { } hall && !hall.Inside.Contains(p.Spot.Right, p.Spot.Up) && hall.Area.Contains(p.Spot.Right, p.Spot.Up)
                    && !hall.Doors.Any(d => Math.Abs((p.Spot.Right - d.Sill.Right) * d.Sill.FaceUp) + Math.Abs((p.Spot.Up - d.Sill.Up) * d.Sill.FaceRight) < d.Width / 2)) return $"{t - from:F1} s: {p.Act} in a wall at {p.Spot.Right:F1}, {p.Spot.Up:F1}";
            }
            crowd.Inside(Still(t), inside);
            foreach (var r in inside)
            {
                var way = plan.Way(RopewayMotion.Loop(line, r.Carrier, t));
                if (line.Shuttle && r.Carrier == 1) way = way.Moved(-line.Side, 0);
                if (Math.Abs(way.Up) > 20) continue;
                aboard++;
                if (!now.TryAdd(r.Id, way.Moved(way.FaceUp * r.X - way.FaceRight * r.Z, -way.FaceRight * r.X - way.FaceUp * r.Z))) return $"{t - from:F1} s: in the cabin and out of it";
                if (r.Speed == 0) rides.Add(r.Id);   // (carried off, as fast as the cabin goes)
                var shape = CabinShape.Of(line, r.Carrier);
                // through the door only while it is open
                if (Math.Abs(r.X) > shape.HalfWidth - 0.1f && RopewayMotion.Doors(line, r.Carrier, t) < CabinShape.Passable) return $"{t - from:F1} s: through a shut door";
                if (r.Speed == 0 && !r.Sits && Math.Abs(r.Z) < shape.DoorHalf) return "stands before the door";
            }
            foreach (var (id, spot) in now)
                if (!rides.Contains(id) && was.TryGetValue(id, out var before) && Apart(before, spot) > (line.Cabin ? 2.2f : 5f) * step + 0.12f) return $"{t - from:F1} s: {Apart(before, spot):F1} m in {step} s, from {before.Right:F1}, {before.Up:F1} to {spot.Right:F1}, {spot.Up:F1}";
            foreach (var (id, spot) in was)
                if (line.Cabin && !now.ContainsKey(id) && Math.Abs(spot.Up) + Math.Abs(spot.Right) < 17) return $"{t - from:F1} s: gone at {spot.Right:F1}, {spot.Up:F1}";
            was = now;
        }
        return null;
    }

    /// <summary>A closing sends home who still queues, through the hall's door; who is on the way into the cabin still goes with it.</summary>
    [Theory]
    [InlineData("gondola")]
    [InlineData("cable_car")]
    public void A_closing_empties_a_hall_through_its_door(string type)
    {
        var (_, line) = Real(l => l.Type == type && l.Closed0 == true).First(l => new LiftPeopleCrowd(l.Line).Riders > 2);
        var crowd = new LiftPeopleCrowd(line);
        long trip = 1000;
        while (crowd.RidersOf(trip, Still(0)) == 0) trip++;
        double shut = crowd.Leaves(trip) - 6;
        var people = new List<LiftPerson>();
        crowd.Queue(Still(shut), people);
        var before = people.ToDictionary(p => p.Id, p => p.Spot);
        Assert.NotEmpty(before);
        var course = LiftCourse.After(null, LiftRun.Normal.Then(shut, 1, false), LiftWhy.Hand);
        for (double t = shut + 0.2; t < shut + 200; t += 0.2)
        {
            crowd.Queue(new LiftHours(course, t, 12, 0), people);
            foreach (var p in people)
                if (before.TryGetValue(p.Id, out var was)) Assert.True(Apart(was, p.Spot) < 0.9f, $"{t - shut:F1}: {p.Act} {was} to {p.Spot}");
            before = people.ToDictionary(p => p.Id, p => p.Spot);
        }
        Assert.Empty(before);
    }
}
