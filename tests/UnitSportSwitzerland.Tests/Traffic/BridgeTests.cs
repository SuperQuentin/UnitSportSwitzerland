using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using Godot;
using UnitSport.Airports.Bridges;
using UnitSport.Airports.Terminal;
using UnitSport.Airports.Traffic;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

/// <summary>
/// The jet bridges' rule and motion (#424) on the test world's airport and the real networks of London (Ontario), Geneva and Zurich, with their ground:
/// where one can stand, that it reaches the door at a walkable slope, and that its floors are one floor wherever it is.
/// </summary>
public class BridgeTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<(AirportSite Site, SiteBridges All)>> Made = new();

    private static (AirportSite Site, SiteBridges All) Get(string code) => Made.GetOrAdd(code, c => new(() =>
    {
        var site = Read(c);
        return (site, SiteBridges.Of(site));
    })).Value;

    private static AirportSite Read(string code, Action<JsonNode>? change = null)
    {
        if (code == "LSXX") return FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000));
        using var gz = new GZipStream(File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_ground_{code}.json.gz")), CompressionMode.Decompress);
        var site = UnitSport.Airports.Terminal.TerminalFit.Settle(AirportSite.FromJson(Changed(new StreamReader(gz).ReadToEnd())));
        return site;

        string Changed(string text)
        {
            if (change == null) return text;
            var node = JsonNode.Parse(text)!;
            change(node);
            return node.ToJsonString();
        }
    }

    public static TheoryData<string, int> Airports => new() { { "LSXX", 4 }, { "CYXU", 4 }, { "LSGG", 17 }, { "LSZH", 42 } };

    [Theory]
    [MemberData(nameof(Airports))]
    public void Gates_with_a_bridge_in_the_network_get_one_where_it_can_stand(string code, int atLeast)
    {
        var (site, all) = Get(code);
        Assert.InRange(all.ByStand.Count, atLeast, site.JetBridges.Count);
        // the same again: every peer works it out for itself
        var again = SiteBridges.Of(Read(code));
        Assert.Equal(all.ByStand.Values.Select(b => b.Bridge), again.ByStand.Values.Select(b => b.Bridge));
        foreach (var b in all.ByStand.Values)
        {
            Assert.Contains(site.JetBridges, j => j.Stand == b.Stand.Id);
            Assert.InRange(BridgeMotion.Seconds(b.Bridge), 20, 100);
            Assert.InRange(MathF.Abs(b.Bridge.Rise), 0, 6);
        }
    }

    /// <summary>
    /// The same stands have theirs when the whole airport lies a few centimetres aside (#3413): what is mapped is no better than that, and
    /// a file made anew has it elsewhere by as much. Zurich's tests once counted seven more than its own file gave.
    /// </summary>
    [Theory]
    [InlineData("LSGG", 0.05, -0.03)]
    [InlineData("LSZH", 0.03, 0.07)]
    [InlineData("LSZH", -0.05, -0.05)]
    public void A_site_a_few_centimetres_aside_has_the_same_bridges(string code, double x, double y)
    {
        var there = SiteBridges.Of(Read(code, n => Aside(n, x, y)));
        Assert.Equal(Get(code).Bridges.ByStand.Keys.Order(), there.ByStand.Keys.Order());
    }

    /// <summary>Every place in the file, moved: a pair of numbers that are no floors.</summary>
    private static void Aside(JsonNode? node, double x, double y)
    {
        if (node is JsonArray { Count: 2 } p && p.All(v => v?.GetValueKind() == JsonValueKind.Number)) (p[0], p[1]) = (p[0]!.GetValue<double>() + x, p[1]!.GetValue<double>() + y);
        else if (node is JsonArray list) foreach (var v in list) Aside(v, x, y);
        else if (node is JsonObject o) foreach (var (name, v) in o) if (name != "levels") Aside(v, x, y);
    }

    /// <summary>No floodlight mast stands in a bridge's way (#3346): not in its fixed part, nor in its tunnel and cab wherever they go between waiting and the door.</summary>
    [Theory]
    [MemberData(nameof(Airports))]
    public void No_mast_stands_in_ones_way(string code, int _)
    {
        var (site, all) = Get(code);
        var masts = UnitSport.Airports.Airfield.AirfieldLights.MastsOf(site);
        var met = new List<string>();
        foreach (var b in all.ByStand.Values)
        {
            var p = b.Bridge;
            foreach (var m in masts)
            {
                float room = MathF.Min(From(p.DoorAt, p.FlightAt), From(p.FlightAt, p.Rotunda)) - BridgeSize.Walk - 0.2f;
                room = MathF.Min(room, From(p.Rotunda, p.Rotunda) - BridgeSize.Drum);
                var poses = Enumerable.Range(0, 17).Select(i => BridgeMotion.Between(p.Parked, p.Usual.Off, i / 16f)).Append(p.Usual.At);
                foreach (var at in poses)
                    room = MathF.Min(room, MathF.Min(From(p.Rotunda, p.Rotunda + at.Along * at.Length) - BridgeSize.Outside, From(p.Rotunda + at.Along * at.Length, p.Rotunda + at.Along * at.Length) - BridgeSize.Drum));
                if (room < 5) output.WriteLine($"{code} stand {b.Stand.Id}: a mast {room:F1} m from its bridge");
                if (room < 1) met.Add($"{b.Stand.Id} ({room:F1} m)");

                float From(Vector2 from, Vector2 to)
                {
                    SitePoint a = b.OnSite(from), d = b.OnSite(to) - a;
                    double l = d.X * d.X + d.Y * d.Y;
                    var w = m.At - a;
                    return (float)(a + d * (l < 1e-6 ? 0 : Math.Clamp((w.X * d.X + w.Y * d.Y) / l, 0, 1))).DistanceTo(m.At);
                }
            }
        }
        Assert.True(met.Count == 0, $"{code}: a mast in the way of the bridges at {string.Join(", ", met)}");
    }

    /// <summary>
    /// The gates with a bridge in the network, with one or without (then why): the floor each starts from follows the apron (#2653), and a
    /// link never goes down into the ground.
    /// </summary>
    [Theory]
    [MemberData(nameof(Airports))]
    public void Each_starts_over_its_apron(string code, int _)
    {
        var site = Read(code);
        foreach (var place in TerminalPlace.Of(site))
        {
            var (clock, bytes) = (System.Diagnostics.Stopwatch.StartNew(), GC.GetAllocatedBytesForCurrentThread());
            if (TerminalPlanner.Plan(place.Input, out string _) is not { } plan) continue;
            var (planMs, planMb) = (clock.ElapsedMilliseconds, (GC.GetAllocatedBytesForCurrentThread() - bytes) >> 20);
            var none = new List<string>();
            bytes = GC.GetAllocatedBytesForCurrentThread();
            clock.Restart();
            var made = BridgeRule.Of(place, plan, none.Add);
            output.WriteLine($"{place.Key}: planned in {planMs} ms with {planMb} MB, its bridges in {clock.ElapsedMilliseconds} ms with {(GC.GetAllocatedBytesForCurrentThread() - bytes) >> 20} MB");
            if (made.Count + none.Count == 0) continue;
            output.WriteLine($"{place.Key} {place.Terminal.Name}: levels {string.Join(" ", plan.Levels.Select(l => $"{l.Y:F1}"))}, uphill {plan.Uphill}, {made.Count} with, {none.Count} without");
            foreach (var p in made)
                output.WriteLine($"  gate {plan.Gates[p.Gate].Ref} stand {p.Stand}: ground {p.Ground:F1} door {p.DoorY:F1} rotunda {p.RotundaY:F1} usual {p.Usual.At.Y:F1}, run {p.Run:F1} turn {p.Turn} level {p.Level}");
            foreach (string s in none) output.WriteLine($"  none: {s}");
            // (a long building has one floor on an apron that falls along it: 3.3 m at Zurich's Dock E)
            var apron = new TerminalApron(plan);
            foreach (var p in made)
            {
                var way = LinkWay(p);
                for (int i = 1; i < way.Length; i++)
                    for (float u = 0; u <= 1; u += 0.02f)
                    {
                        var q = way[i - 1].Lerp(way[i], u);
                        // before the door's own sill there is the building
                        if (new Vector2(q.X, q.Z).DistanceTo(p.DoorAt) < 0.3f) continue;
                        float top = apron.Top(new Vector2(q.X, q.Z), p.Ground);
                        Assert.True(top < q.Y + 0.03f, $"{code} {p.Stand}: {top - q.Y:F2} m of ground over its link's floor, {new Vector2(q.X, q.Z).DistanceTo(p.DoorAt):F1} m from the door");
                    }
                Assert.True(p.RotundaY > p.Ground + BridgeSize.OverApron - 0.01f, $"{code} {p.Stand}: its rotunda at {p.RotundaY:F1}, the apron at {p.Ground:F1}");
            }
        }
    }

    /// <summary>The middle of a link's floor: the door, the corner where it has one, the flight's foot and head, the rotunda.</summary>
    private static Vector3[] LinkWay(BridgePlan p)
    {
        var head = p.FlightAt + p.LinkOut * p.Run;
        return
        [
            BridgeParts.At(p.DoorAt, p.DoorY), BridgeParts.At(p.Turn == 0 ? p.FlightAt : p.DoorAt + p.DoorOut * p.Off, p.DoorY),
            BridgeParts.At(p.FlightAt, p.DoorY), BridgeParts.At(head, p.RotundaY), BridgeParts.At(p.Rotunda, p.RotundaY),
        ];
    }

    [Theory]
    [MemberData(nameof(Airports))]
    public void It_moves_smoothly_and_its_floors_stay_one(string code, int _)
    {
        foreach (var b in Get(code).All.ByStand.Values)
        {
            var p = b.Bridge;
            var dock = Assert.NotNull(b.Dock(AirFrame.For(b.Stand.Size)));
            float all = BridgeMotion.Seconds(p);
            Assert.Equal(p.Parked, BridgeMotion.At(p, dock, null, 0));
            Assert.Equal(dock.At with { Flap = 1, Hood = 1, Door = 1 }, BridgeMotion.At(p, dock, true, all));
            var was = p.Parked;
            for (float t = 0; t <= all + 1; t += 0.1f)
            {
                var at = BridgeMotion.At(p, dock, true, t);
                string where = $"{code} {p.Stand} at {t:F1} s";
                var back = BridgeMotion.At(p, dock, false, all - t);
                Assert.True(BridgeParts.CabAt(p, at).DistanceTo(BridgeParts.CabAt(p, back)) < 0.001f && MathF.Abs(back.Flap + back.Hood + back.Door - at.Flap - at.Hood - at.Door) < 0.001f, where);
                if (t > 0) Assert.True(BridgeParts.CabAt(p, at).DistanceTo(BridgeParts.CabAt(p, was)) < 0.11f, $"{where}: the cab goes {BridgeParts.CabAt(p, at).DistanceTo(BridgeParts.CabAt(p, was)) * 10:F2} m/s");
                was = at;
                Assert.InRange(at.Length, p.Shortest - 0.01f, p.Longest + 0.01f);
                Assert.True(MathF.Abs(at.Y - p.RotundaY) / (at.Length - 2 * BridgeSize.Hinge) < 0.13f, $"{where}: {(at.Y - p.RotundaY) / (at.Length - 2 * BridgeSize.Hinge):F3} steep");
                Assert.True(MathF.Abs(BridgeMotion.Wrap(at.Yaw - Turn.Facing(p.LinkOut))) <= BridgeSize.Swing + 0.01f, $"{where}: the rotunda turned too far");
                Assert.True(MathF.Abs(BridgeMotion.Wrap(at.CabYaw - at.Yaw)) <= BridgeSize.CabSwing + 0.01f, $"{where}: the cab turned too far");
                // the first tunnel begins at the rotunda's floor, the last ends at the cab's, and each lies in the next
                var first = BridgeParts.Tunnel(p, at, 0);
                Assert.True(first.Origin.DistanceTo(BridgeParts.At(p.Rotunda + at.Along * BridgeSize.Hinge, p.RotundaY)) < 0.002f, where);
                var end = BridgeParts.Tunnel(p, at, p.Tunnels - 1) * new Vector3(0, 0, p.Tunnel);
                Assert.True(end.DistanceTo(BridgeParts.At(BridgeParts.CabAt(p, at) - at.Along * BridgeSize.Hinge, at.Y)) < 0.005f, where);
                for (int i = 1; i < p.Tunnels; i++)
                {
                    var next = first.AffineInverse() * BridgeParts.Tunnel(p, at, i).Origin;
                    Assert.True(MathF.Abs(next.Y) < 0.002f && MathF.Abs(next.X) < 0.002f, where);
                    float from = (BridgeParts.Tunnel(p, at, i - 1).AffineInverse() * BridgeParts.Tunnel(p, at, i).Origin).Z;
                    Assert.InRange(from, 0.1f, p.Tunnel - BridgeSize.Overlap + 0.1f);
                }
            }
        }
    }

    [Theory]
    [MemberData(nameof(Airports))]
    public void One_can_stand_on_every_metre_from_the_gate_to_the_door(string code, int _)
    {
        foreach (var b in Get(code).All.ByStand.Values)
        {
            var p = b.Bridge;
            var dock = b.Dock(AirFrame.For(b.Stand.Size))!.Value;
            foreach (float t in new[] { 0, 10, 20, BridgeMotion.Seconds(p) })
            {
                var at = BridgeMotion.At(p, dock, true, t);
                var parts = new List<BridgePart>();
                var way = BridgeWay.Points(p, at);
                for (int i = 1; i < way.Count; i++)
                {
                    int n = (int)MathF.Ceiling(way[i].DistanceTo(way[i - 1]) / 0.1f) + 1;
                    for (int k = 0; k < n; k++)
                    {
                        var q = way[i - 1].Lerp(way[i], (float)k / n);
                        var part = BridgeParts.Where(p, at, q);
                        Assert.True(part != BridgePart.None, $"{code} {p.Stand} at {t} s: nothing under {q}, {i} of {way.Count}");
                        if (parts.Count == 0 || parts[^1] != part) parts.Add(part);
                    }
                }
                Assert.Equal([BridgePart.Link, BridgePart.Rotunda, .. Enumerable.Range(0, p.Tunnels).Select(i => BridgePart.Tunnel + i), BridgePart.Cab, BridgePart.Doorway], parts);
            }
        }
    }

    /// <summary>Whoever stands anywhere in a bridge is still in it, on its floor, after it went to the aircraft and back.</summary>
    [Theory]
    [MemberData(nameof(Airports))]
    public void Who_stands_in_it_goes_with_it(string code, int _)
    {
        foreach (var b in Get(code).All.ByStand.Values.Take(12))
        {
            var p = b.Bridge;
            var dock = b.Dock(AirFrame.For(b.Stand.Size))!.Value;
            float all = BridgeMotion.Seconds(p);
            var at = BridgeWay.Points(p, p.Parked).Skip(3).SkipLast(1).ToList();
            // between the points too, and to the sides
            var on = at.Zip(at.Skip(1)).SelectMany(s => new[] { 0f, 0.25f, 0.5f, 0.75f }.Select(u => s.First.Lerp(s.Second, u)))
                .SelectMany(q => new[] { new Vector3(-0.35f, 0, 0), default, new Vector3(0.3f, 0, 0.2f) }.Select(o => q + o)).ToArray();
            foreach (bool outward in new[] { true, false })
            {
                var was = BridgeMotion.At(p, dock, outward, 0);
                for (float t = 0.05f; t <= all; t += 0.05f)
                {
                    var now = BridgeMotion.At(p, dock, outward, t);
                    for (int i = 0; i < on.Length; i++)
                    {
                        var to = BridgeParts.Carry(p, was, now, on[i]) * on[i];
                        Assert.True(to.DistanceTo(on[i]) < 0.09f, $"{code} {p.Stand} at {t:F1} s: thrown {to.DistanceTo(on[i]):F2} m");
                        on[i] = to;
                        Assert.True(BridgeParts.Where(p, now, to) != BridgePart.None, $"{code} {p.Stand} at {t:F1} s: number {i} has nothing under it at {to}");
                    }
                    was = now;
                }
            }
        }
    }

    /// <summary>A bridge that waits is in nobody's way: neither its own aircraft's nor anyone's who passes.</summary>
    [Theory]
    [InlineData("LSXX")]
    [InlineData("CYXU")]
    public void Nobody_rolls_into_a_bridge_that_waits(string code)
    {
        var (site, all) = Get(code);
        var fac = SiteFacilities.Of(site, null)!;
        var planner = new RailPlanner(fac.Map);
        var posts = new List<(string Stand, SitePoint At)>();
        foreach (var b in all.ByStand.Values)
            for (float s = 0; s <= b.Bridge.Parked.Length; s += 1.5f) posts.Add((b.Stand.Id, b.OnSite(b.Bridge.Rotunda + b.Bridge.Parked.Along * s)));
        foreach (var stand in site.Stands.Where(s => fac.Usable.Contains(s.Id)))
            for (int r = 0; r < fac.Map.Runways.Count; r++)
                foreach (var end in new[] { fac.Map.Runways[r].A, fac.Map.Runways[r].B })
                {
                    var frame = AirFrame.For(stand.Size);
                    foreach (var rail in planner.Arrivals(frame, r, end, stand).Append(planner.Departure(frame, stand, r, end)!))
                        for (double s = 0; s < rail.Length; s += 1)
                        {
                            var at = rail.At(s);
                            if (at.H > 0.5) { s += 20; continue; }
                            foreach (var (of, post) in posts) Assert.False(Touches(frame, at, post, BridgeSize.Drum), $"{code}: on the way to or from {stand.Id} it meets the bridge of {of}, {rail.Length - s:F0} m before the end of {rail.Length:F0}, heading {(at.Heading * 57.3 - stand.Heading) % 360:F0} off the stand's");
                        }
                }
    }

    [Theory]
    [MemberData(nameof(Airports))]
    public void The_types_of_its_stand_are_reached(string code, int _)
    {
        // a bridge is laid out for the longest of its letter; the others' doors are a metre or two off and up to one lower
        var said = new List<string>();
        foreach (var t in UnitSport.Airports.Fleet.AircraftTypes.All)
        {
            var fits = Get(code).All.ByStand.Values.Where(b => (int)t.Size <= (int)b.Stand.Size).ToList();
            int reached = fits.Count(b => b.Dock(AirFrame.For(t)) != null);
            said.Add($"{t.Code} {reached}/{fits.Count}");
            if (t.Walkable) Assert.True(reached >= fits.Count * 0.7, $"{code}: {t.Code} at {reached} of {fits.Count}");
        }
        output.WriteLine($"{code}: {string.Join(", ", said)}");
    }

    /// <summary>Whether something round touches the fuselage, the engines or the wing of an aircraft on the ground.</summary>
    private static bool Touches(AirFrame f, RailPose p, SitePoint q, double r)
    {
        double dx = q.X - p.X, dy = q.Y - p.Y, s = Math.Sin(p.Heading), c = Math.Cos(p.Heading), k = f.Length / 37.57;
        double along = dx * s + dy * c, aside = Math.Abs(dx * c - dy * s);
        return aside < 2 * k + r && along > -f.Tail - r && along < f.Nose + r || aside < 7.2 * k + r && along > -4 * k - r && along < 8.4 * k + r
            || aside < f.Span / 2 + r && along > -4.5 * k - r && along < 3 * k + r;
    }

    [Fact]
    public void An_aircraft_that_leaves_at_once_gets_none_and_a_door_out_of_reach_neither()
    {
        var (_, all) = Get("LSXX");
        var b = all.ByStand.Values.First();
        Assert.Null(all.Seconds("11", AirFrame.For(AircraftCode.C)));
        // four metres higher than anything on such a stand
        var sill = BridgeRule.SillOn(b.Place, b.Plan, b.Stand, AirFrame.For(AircraftCode.C));
        Assert.NotNull(BridgeMotion.Dock(b.Bridge, sill));
        Assert.Null(BridgeMotion.Dock(b.Bridge, sill with { Y = sill.Y + 4 }, 1));
        // facing away: round the nose
        Assert.Null(BridgeMotion.Dock(b.Bridge, sill with { Out = -sill.Out }, 1));
    }
}
