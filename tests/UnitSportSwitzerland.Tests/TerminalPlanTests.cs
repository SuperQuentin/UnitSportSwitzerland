using Godot;
using UnitSport.Airports.Terminal;
using Xunit;
using AccessTo = UnitSport.Airports.Terminal.Access;

namespace UnitSport.Tests;

/// <summary>The airport terminal planner (#2579): the same rules hold for every outline, real or made up.</summary>
public class TerminalPlanTests
{
    private static TerminalPlan Plan(TerminalInput input)
    {
        var plan = TerminalPlanner.Plan(input, out string why);
        Assert.True(plan != null, $"{input.Key}: {why}");
        return plan!;
    }

    private static TerminalInput Real(string name) => TerminalSamples.Read(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", name + ".txt"));

    public static IEnumerable<object[]> RealOnes() => new[] { "yxu", "gva-t1", "gva-east", "gva-sat30", "zrh-e", "zrh-b", "zrh-asc" }.Select(n => new object[] { n });
    public static IEnumerable<object[]> Seeds() => Enumerable.Range(0, 8).Select(k => new object[] { k });

    private static void Sound(TerminalInput input)
    {
        var plan = Plan(input);
        var problems = TerminalCheck.Problems(plan);
        Assert.True(problems.Count == 0, $"{input.Key}: {string.Join("; ", problems.Take(8))}");
        Assert.True(TerminalCheck.Used(plan) > 0.93f, $"{input.Key}: only {TerminalCheck.Used(plan):P0} of the floor has a use");
        // every stand is served by a gate, every gate by a door in the building's outside wall
        Assert.Equal(input.Stands.Count, plan.Gates.Count);
        foreach (var g in plan.Gates)
        {
            var d = plan.Doors[g.Door];
            Assert.True(d.Kind is DoorKind.Gate or DoorKind.Apron && d.To == TerminalDoor.Outside);
            Assert.True(plan.Outline.EdgeDistance(d.At) < 0.05f, $"{input.Key}: gate {g.Ref} is not in the outside wall");
            Assert.True(plan.Anchors.Any(a => a.Kind is AnchorKind.BridgeDoor or AnchorKind.BusDoor && a.At.DistanceTo(d.At) < 0.01f));
        }
        // the shell is the outline, each floor of it once round
        float round = plan.Outline.Edges().Sum(e => e.A.DistanceTo(e.B));
        foreach (var level in plan.Levels.Where(l => !l.Mezzanine))
        {
            float shell = TerminalWall.Of(plan, level.Index).Where(w => w.Other == TerminalWall.Outside).Sum(w => w.Length);
            Assert.True(Math.Abs(shell - round) < 0.02f * round, $"{input.Key} level {level.Index}: {shell:F1} m of outside wall, the outline has {round:F1}");
        }
    }

    [Theory]
    [MemberData(nameof(RealOnes))]
    public void ARealOutlineMakesASoundPlan(string name) => Sound(Real(name));

    // eight batches, so xunit runs them beside other classes' tests and one failure names its seeds
    [Theory]
    [MemberData(nameof(Seeds))]
    public void AnyOutlineMakesASoundPlan(int batch)
    {
        Parallel.For(0, 5, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i => Sound(TerminalSamples.Random(batch * 5 + i)));
    }

    [Fact]
    public void TheSameInputGivesTheSamePlan()
    {
        var (a, b) = (Plan(Real("yxu")), Plan(Real("yxu")));
        Assert.Equal(a.Doors, b.Doors);
        Assert.Equal(a.Links, b.Links);
        Assert.Equal(a.Anchors, b.Anchors);
        Assert.Equal(a.Gates, b.Gates);
        Assert.Equal(a.Zones.Select(z => (z.Kind, z.Access, z.Level, z.Room, z.Frame)), b.Zones.Select(z => (z.Kind, z.Access, z.Level, z.Room, z.Frame)));
    }

    [Fact]
    public void AnAirportHasEveryStepOfTheJourney()
    {
        foreach (string name in new[] { "yxu", "gva-t1" })
        {
            var p = Plan(Real(name));
            foreach (var kind in new[] { ZoneKind.CheckIn, ZoneKind.Security, ZoneKind.PassportOut, ZoneKind.PassportIn, ZoneKind.Reclaim, ZoneKind.Customs, ZoneKind.ArrivalsHall, ZoneKind.GateLounge, ZoneKind.DutyFree, ZoneKind.Shop, ZoneKind.Food, ZoneKind.Toilets, ZoneKind.TicketOffice, ZoneKind.CarRental, ZoneKind.BaggageHall, ZoneKind.Staff })
                Assert.True(p.Zones.Any(z => z.Kind == kind), $"{name} has no {kind}");
            foreach (var kind in new[] { AnchorKind.Desk, AnchorKind.BagDrop, AnchorKind.Kiosk, AnchorKind.Lane, AnchorKind.Queue, AnchorKind.Seat, AnchorKind.GateDesk, AnchorKind.GateReader, AnchorKind.Belt, AnchorKind.PassportBooth, AnchorKind.EGate, AnchorKind.Board, AnchorKind.Sign, AnchorKind.Speaker, AnchorKind.InfoDesk })
                Assert.True(p.Of(kind).Any(), $"{name} has no {kind}");
        }
    }

    [Fact]
    public void TwoFloorsPutArrivalsUnderDepartures()
    {
        var p = Plan(Real("gva-t1"));
        Assert.Equal(1, p.Zones.First(z => z.Kind == ZoneKind.CheckIn).Level);
        Assert.Equal(0, p.Zones.First(z => z.Kind == ZoneKind.Reclaim).Level);
        Assert.Equal(0, p.Zones.First(z => z.Kind == ZoneKind.ArrivalsHall).Level);
        Assert.Contains(p.Links, l => l.Kind == LinkKind.Lift);
        Assert.Contains(p.Links, l => l.Kind == LinkKind.EscalatorUp);
        // a level's height leaves the headroom of the one below and its slab
        for (int i = 1; i < p.Levels.Count; i++) Assert.True(p.Levels[i].Y >= 4, $"level {i} at {p.Levels[i].Y}");
    }

    [Fact]
    public void WhereTheBorderIsCrossedFollowsTheCountry()
    {
        var geneva = Plan(Real("gva-t1"));
        var london = Plan(Real("yxu"));
        Assert.Equal(BorderRule.ControlThenLounge, geneva.Border);
        Assert.Equal(BorderRule.ClaimFirst, london.Border);
        // Schengen: from the passport check into the common lounge, or, where who lands has a floor of their own (#3177), on down to the belts; North America: straight
        // to reclaim
        var back = geneva.Doors.Single(d => d.OneWay && geneva.Zones[d.From].Kind == ZoneKind.PassportIn);
        Assert.Equal(geneva.Zones.Exists(z => z.Kind == ZoneKind.WayOut) ? AccessTo.Arrived : AccessTo.Airside, geneva.Zones[back.To].Access);
        var claim = london.Doors.Single(d => d.OneWay && london.Zones[d.From].Kind == ZoneKind.PassportIn);
        Assert.Equal(ZoneKind.Reclaim, london.Zones[claim.To].Kind);
    }

    [Fact]
    public void TheCheckSeesAWayRoundSecurity()
    {
        var p = Plan(Real("yxu"));
        Assert.Empty(TerminalCheck.Problems(p));
        // the arrivals' one-way doors made ordinary ones: the street walks in through customs and the reclaim hall
        var open = p.Doors.Select(d => d with { OneWay = d.OneWay && p.Zones[d.From].Kind == ZoneKind.Security }).ToList();
        var bad = new TerminalPlan { Key = "broken", Outline = p.Outline, Levels = p.Levels, Zones = p.Zones, Doors = open, Links = p.Links, Anchors = p.Anchors, Gates = p.Gates };
        var found = TerminalCheck.Problems(bad);
        Assert.Contains(found, s => s.Contains("round security"));
        Assert.Contains(found, s => s.StartsWith("from reclaim back"));
    }

    [Fact]
    public void AWalkGoesThroughSecurityAndComesOutThroughCustoms()
    {
        var p = Plan(Real("gva-t1"));
        var walk = new TerminalWalk(p);
        var door = p.Doors.First(d => d.Kind == DoorKind.Entrance);
        var gate = p.Doors[p.Gates.First(g => g.Contact && g.Side == AccessTo.International).Door];
        Vector2 In(TerminalDoor d) => d.At - d.Out * 0.9f;
        var route = walk.From(door.Level, In(door)).Path(gate.Level, In(gate));
        List<ZoneKind> Met(List<(int Level, Vector2 At)> way)
        {
            var o = new List<ZoneKind>();
            for (int i = 0; i + 1 < way.Count; i++)
                for (float t = 0; t <= 1; t += 0.05f)
                    if (way[i].Level == way[i + 1].Level && p.ZoneAt(way[i].Level, way[i].At.Lerp(way[i + 1].At, t), patches: false) is >= 0 and var z && (o.Count == 0 || o[^1] != p.Zones[z].Kind)) o.Add(p.Zones[z].Kind);
            return o;
        }
        var there = Met(route);
        Assert.True(there.IndexOf(ZoneKind.Security) >= 0 && there.IndexOf(ZoneKind.PassportOut) > there.IndexOf(ZoneKind.Security), string.Join(" ", there));
        var back = Met(walk.From(gate.Level, In(gate)).Path(door.Level, In(door)));
        Assert.True(back.IndexOf(ZoneKind.Reclaim) > back.IndexOf(ZoneKind.PassportIn) && back.IndexOf(ZoneKind.Customs) > back.IndexOf(ZoneKind.Reclaim), string.Join(" ", back));
        Assert.DoesNotContain(ZoneKind.Security, back);
    }

    [Fact]
    public void CuttingARegionKeepsItsAreaAndItsHoles()
    {
        var r = new Region([new(0, 0), new(60, 0), new(60, 40), new(0, 40)], [[new(20, 15), new(30, 15), new(30, 25), new(20, 25)]]);
        Assert.Equal(2300, r.Area, 1);
        for (float x = 5; x < 60; x += 5.5f)
        {
            var (a, b) = (r.ClipHalf(new Vector2(1, 0), x), r.ClipHalf(new Vector2(-1, 0), -x));
            Assert.Equal(2300, a.Sum(p => p.Area) + b.Sum(p => p.Area), 0);
        }
        // a cut through the courtyard along a slant, and a rectangle that leaves two parts
        var n = new Vector2(1, 0.4f).Normalized();
        Assert.Equal(2300, r.ClipHalf(n, 28).Sum(p => p.Area) + r.ClipHalf(-n, -28).Sum(p => p.Area), 0);
        Assert.Equal(2, r.ClipRect(new Rect(22, 0, 28, 40)).Count);
        Assert.Equal(2300, TriangleArea(r), 0);
    }

    private static float TriangleArea(Region r)
    {
        var t = r.Triangles();
        float sum = 0;
        for (int i = 0; i + 2 < t.Count; i += 3) sum += Math.Abs((t[i + 1] - t[i]).Cross(t[i + 2] - t[i])) / 2;
        return sum;
    }

    [Fact]
    public void ABuildingTooSmallStaysAnOrdinaryOne()
    {
        var hut = new TerminalInput { Key = "hut", Outline = [new(0, 0), new(12, 0), new(12, 9), new(0, 9)], RoofY = 5 };
        Assert.Null(TerminalPlanner.Plan(hut, out string why));
        Assert.NotEmpty(why);
    }

    /// <summary>A way on the plan's cells is one a body walks: it never cuts through furniture, nor brushes past it.</summary>
    [Theory]
    [MemberData(nameof(RealOnes))]
    public void ABodyFitsEveryWayBetweenTheStreetAndTheGates(string name)
    {
        var plan = Plan(Real(name));
        var walk = new TerminalWalk(plan, lifts: false);
        var solids = plan.Anchors.SelectMany(a => TerminalFootprint.Solids(a).Select(r => (a, a.Frame, R: r))).ToList();
        const float body = 0.32f;
        var street = plan.Doors.First(d => d.Kind == DoorKind.Entrance || d.Ref == "link");
        static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;
        var ways = new List<List<(int Level, Vector2 At)>>();
        var there = walk.From(street.Level, In(street));
        foreach (var g in plan.Gates.Select(g => plan.Doors[g.Door]))
        {
            ways.Add(there.Path(g.Level, In(g)));
            ways.Add(walk.From(g.Level, In(g)).Path(street.Level, In(street)));
        }
        // (each leg once: the ways share most of theirs)
        var done = new HashSet<(Vector2, Vector2)>();
        foreach (var way in ways)
            for (int i = 1; i < way.Count; i++)
            {
                if (!done.Add((way[i - 1].At, way[i].At))) continue;
                if (way[i].Level != way[i - 1].Level) continue;
                var (a, b) = (way[i - 1].At, way[i].At);
                int n = Math.Max(1, (int)(a.DistanceTo(b) / 0.1f));
                for (int s = 0; s <= n; s++)
                {
                    var p = a.Lerp(b, (float)s / n);
                    foreach (var (thing, f, r) in solids)
                    {
                        if (thing.Level != way[i].Level) continue;
                        var q = f.In(p);
                        float dx = Math.Max(0, Math.Max(r.X0 - q.X, q.X - r.X1)), dz = Math.Max(0, Math.Max(r.Z0 - q.Y, q.Y - r.Z1));
                        if (dx * dx + dz * dz < body * body - 1e-3f) Assert.Fail($"{name}: {thing.Kind} {thing.Ref} at {thing.At} is brushed at {p}");
                    }
                }
            }
    }

    [Fact]
    public void LongPiersHaveTravelatorsBothWays()
    {
        var plan = Plan(Real("zrh-e"));
        var belts = plan.Links.Where(l => l.Kind == LinkKind.Travelator).ToList();
        Assert.True(belts.Count >= 4);
        Assert.Equal(0, belts.Count % 2);
        // one each way, but under the gates, where everybody leaves
        foreach (var pair in belts.Chunk(2)) Assert.Equal(plan.Zones[pair[0].LowerZone].Kind == ZoneKind.WayOut ? 1 : -1, pair[0].Frame.AxisZ.Dot(pair[1].Frame.AxisZ), 0.01f);
        Assert.Contains(belts, l => plan.Zones[l.LowerZone].Kind == ZoneKind.WayOut);
        // a hall of a hundred metres and less is walked
        Assert.DoesNotContain(Plan(Real("gva-sat30")).Links, l => l.Kind == LinkKind.Travelator);
    }

    [Fact]
    public void ALiftStopsOnBothFloorsWithItsDoorsOpenAndNeverMovesWithThemOpen()
    {
        const float rise = 6.5f;
        float period = TerminalMotion.LiftPeriod(rise);
        bool low = false, high = false;
        float before = TerminalMotion.Lift(0, rise, 1).Y;
        for (double t = 0; t < period * 2; t += 0.05)
        {
            var (y, open) = TerminalMotion.Lift(t, rise, 1);
            Assert.InRange(y, 0, rise);
            Assert.InRange(open, 0, 1);
            Assert.True(Math.Abs(y - before) < 0.05 * TerminalMotion.LiftSpeed * 1.6f, $"{y} after {before}");
            if (open > 0) Assert.True(y == 0 || y == rise);
            low |= open == 1 && y == 0;
            high |= open == 1 && y == rise;
            before = y;
        }
        Assert.True(low && high);
        // and again the same a period later
        Assert.InRange(TerminalMotion.Lift(12345.6 + period, rise, 2).Y - TerminalMotion.Lift(12345.6, rise, 2).Y, -0.01f, 0.01f);
    }

    /// <summary>
    /// A Linux server and a Windows client plan the same terminal, to the last bit: these numbers are the same on both (made on
    /// Windows, checked on Ubuntu with <c>tools/TerminalPlans</c>, which prints them). A change of the planner changes them:
    /// take the new ones from that tool, on both. A difference between two machines is a bug (<see cref="PlanMath"/>).
    /// </summary>
    [Theory]
    [InlineData("yxu", 0xd35557620e54477a)]
    [InlineData("gva-east", 0x1a9dea685e3de5ad)]
    [InlineData("gva-sat30", 0x0107fe4a0dca42d3)]
    [InlineData("zrh-asc", 0x1db8af7c814ca3b1)]
    [InlineData("zrh-e", 0xcf8dd47c3ef0e0b9)]
    public void EveryMachineMakesTheSamePlan(string name, ulong fingerprint)
    {
        ulong is_ = Plan(Real(name)).Fingerprint();
        Assert.True(is_ == fingerprint, $"{name}: {is_:x16}");
    }

    [Trait("Reads", "Repo")]
    [Fact]
    public void ItsAnglesAreItsOwn()
    {
        for (float a = -12; a < 12; a += 0.0137f)
        {
            Assert.Equal(MathF.Sin(a), PlanMath.Sin(a), 1e-6f);
            Assert.Equal(MathF.Cos(a), PlanMath.Cos(a), 1e-6f);
            Assert.Equal(Math.Atan2(MathF.Sin(a), MathF.Cos(a)), PlanMath.Atan2(MathF.Sin(a), MathF.Cos(a)), 1e-6);
            Assert.Equal(1, PlanMath.Exp(a) / MathF.Exp(a), 1e-6f);
        }
        // the platform's own may differ in the last bit from machine to machine
        var library = new System.Text.RegularExpressions.Regex(@"\b(Math|MathF|Mathf)\.(Sin|Cos|Tan|Asin|Acos|Atan|Atan2|SinCos|Exp|Pow|Log\w*|Cbrt)\(|\.Rotated\(|\.Angle(To)?\(|GetHashCode\(");
        string folder = Path.Combine(RepoRoot(), "src", "Airports", "Terminal");
        foreach (string file in Directory.GetFiles(folder, "*.cs").Append(Path.Combine(RepoRoot(), "src", "Interiors", "RoomShapes.cs")))
        {
            int n = 0;
            foreach (string line in File.ReadLines(file))
                Assert.False(++n > 0 && library.IsMatch(line), $"{Path.GetFileName(file)}:{n} uses the platform's maths library: PlanMath instead");
        }
    }

    private static string RepoRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (at != null && !File.Exists(Path.Combine(at.FullName, "project.godot"))) at = at.Parent;
        return at!.FullName;
    }
}
