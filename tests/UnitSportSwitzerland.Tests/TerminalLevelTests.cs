using System.IO.Compression;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A terminal's floors meet its kerb and its apron (#2653), over real networks with their ground: Geneva on its slope, Zurich, London.
/// </summary>
public class TerminalLevelTests
{
    /// <summary>What the ground before a door may still take up, metres.</summary>
    private const double Step = 1.2;

    private static AirportSite Site(string icao)
    {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "airports", $"airport_ground_{icao}.json.gz"));
        using var text = new StreamReader(new GZipStream(file, CompressionMode.Decompress));
        return AirportSite.FromJson(text.ReadToEnd());
    }

    private static TerminalPlan? Plan(TerminalPlace p) => TerminalPlanner.Plan(p.Input, out _);

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void DoorsMeetTheGroundOnTheirSide(string icao)
    {
        var site = Site(icao);
        Assert.False(SiteLevels.Missing(site));
        int planned = 0;
        foreach (var p in TerminalPlace.Of(site))
        {
            if (Plan(p) is not { } plan) continue;
            planned++;
            Assert.Empty(TerminalCheck.Problems(plan));
            double floor = p.Floor - site.Origin.H;
            string name = $"{p.Key} {p.Terminal.Name}";
            var kerb = site.Landside.Kerbs.Where(k => k.Terminal == p.Terminal.Id).OrderBy(k => k.Layer).FirstOrDefault();
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Entrance))
                Assert.True(Math.Abs(floor + plan.Levels[d.Level].Y - kerb!.Ground) <= Step, $"{name}: a street door at {floor + plan.Levels[d.Level].Y:F2}, the kerb at {kerb.Ground:F2}");
            double apron = TerminalLevelling.Apron(site, p.Terminal, kerb);
            // the floor that is the apron's: the gates' own, or the one under them
            double at = floor + (p.Input.Uphill == UphillSide.Apron ? plan.Levels[1].Y : 0);
            Assert.True(Math.Abs(at - apron) <= Step, $"{name}: its floor at the apron at {at:F2}, the apron at {apron:F2}");
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Apron && plan.Uphill == UphillSide.Apron)) Assert.Equal(1, d.Level);
            // and each such door the ground at its own stretch of wall
            foreach (var d in plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Kind == DoorKind.Apron && (plan.Levels.Count == 1 || plan.Uphill == UphillSide.Apron)))
            {
                float own = plan.Rim.MinBy(r => r.At.DistanceTo(d.At)).Y, y = plan.Levels[d.Level].Y;
                Assert.True(Math.Abs(own - y) <= 2.2f, $"{name}: {d.Kind} {d.Ref} at {y:F2}, the ground outside at {own:F2}");
                Assert.True(Math.Abs(new TerminalApron(plan).HeightAt(d.At + d.Out) - y) < 0.3f, $"{name}: a step at {d.Kind} {d.Ref}");
            }
            // every gate from the street, and back
            var walk = new TerminalWalk(plan, lifts: false);
            var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
            static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;
            foreach (var g in plan.Gates.GroupBy(g => g.Door).Select(g => plan.Doors[g.Key]))
            {
                Assert.True(street.Any(e => walk.From(e.Level, In(e)).Path(g.Level, In(g)).Count > 1), $"{name}: no way to gate {g.Ref}");
                Assert.True(street.Any(e => walk.From(g.Level, In(g)).Path(e.Level, In(e)).Count > 1), $"{name}: no way back from gate {g.Ref}");
            }
        }
        Assert.True(planned > 0);
    }

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void TheApronKeepsItsHeightAtTheStands(string icao)
    {
        var site = Site(icao);
        int kept = 0, atDoors = 0;
        foreach (var p in TerminalPlace.Of(site))
        {
            if (Plan(p) is not { } plan) continue;
            var apron = new TerminalApron(plan);
            foreach (var s in site.Stands.Where(s => s.Terminal == p.Terminal.Id && double.IsFinite(s.Ground)))
            {
                float own = (float)(s.Ground - (p.Floor - site.Origin.H));
                var at = plan.Frame.In(p.In(s.At));
                if (p.Outline.Contains(p.In(s.At)) || apron.Ground(at, own) is not { } laid) continue;
                // a nose mapped a few metres from a door on the ground stands on that door's level
                if (Math.Abs(laid - own) < 0.6f) kept++;
                else if (plan.Doors.Any(d => d.To == TerminalDoor.Outside && d.At.DistanceTo(at) < 8 && Math.Abs(plan.Levels[d.Level].Y - own) < 2.5f)) atDoors++;
                else Assert.Fail($"{p.Key} stand {s.Ref}: {own:F2} m over the floor, laid at {laid:F2}");
            }
        }
        Assert.True(atDoors * 5 <= kept, $"{atDoors} stands at a door's level, {kept} at their own");
    }

    [Theory]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    [InlineData("CYXU")]
    public void NoLowGroundIsLeftOpenAtAWall(string icao)
    {
        foreach (var p in TerminalPlace.Of(Site(icao)))
        {
            if (Plan(p) is not { } plan) continue;
            var apron = new TerminalApron(plan);
            var strips = apron.Strips().Select(s => (S: s, R: apron.Reach(s))).ToList();
            int open = 0, seen = 0;
            var worst = Vector2.Zero;
            foreach (var (s, _) in strips.Where(s => s.S.A != s.S.B))
                foreach (float u in new[] { 0.1f, 0.5f, 0.9f })
                {
                    // where the ground is held down under the floor and wanted higher
                    var at = s.A.Lerp(s.B, u) + s.OutA * 1.2f;
                    if (plan.Outline.Contains(at) || apron.Ground(at, 0) == null || apron.HeightAt(at) < 0.1f) continue;
                    seen++;
                    if (strips.Any(o => Over(o.S, o.R, at))) continue;
                    open++;
                    worst = at;
                }
            Assert.True(open * 200 <= seen, $"{p.Key}: {open} of {seen} places open, one at {worst}");
        }
        static bool Over(TerminalApron.Strip s, (float A, float B) r, Vector2 at) =>
            UnitSport.Interiors.RoomShapes.Contains([s.A, s.B, s.B + s.OutB * r.B, s.A + s.OutA * r.A], at);
    }

    [Fact]
    public void GenevasUpperFloorIsItsAprons()
    {
        var site = Site("LSGG");
        var p = TerminalPlace.Of(site).Single(p => p.Terminal.Name == "Terminal 1");
        Assert.Equal(UphillSide.Apron, p.Input.Uphill);
        var plan = Plan(p)!;
        Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Entrance), d => Assert.Equal(0, d.Level));
        Assert.All(plan.Doors.Where(d => d.Kind is DoorKind.Gate or DoorKind.Apron), d => Assert.Equal(1, d.Level));
        // at the airside wall the slab is the apron's height, while the ground under it is under the lower floor
        var apron = new TerminalApron(plan);
        var gate = plan.Doors.First(d => d.Kind == DoorKind.Gate);
        Assert.InRange(apron.HeightAt(gate.At + gate.Out), plan.Levels[1].Y - 0.1f, plan.Levels[1].Y + 0.1f);
        Assert.True(apron.Covers(gate.At + gate.Out));
        Assert.False(apron.Covers(gate.At + gate.Out * 2.5f));
    }

    [Theory]
    [InlineData(UphillSide.Apron)]
    [InlineData(UphillSide.Street)]
    public void ASlopeMakesASoundPlanWhateverTheOutline(UphillSide uphill)
    {
        int stacked = 0;
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            var flat = TerminalSamples.Random(i);
            if (!TerminalPlanner.Stacks(flat, flat.RoofY, 5)) return;
            Interlocked.Increment(ref stacked);
            var plan = TerminalPlanner.Plan(flat with { Uphill = uphill, Storey = 5 }, out string why);
            Assert.True(plan != null, why);
            var problems = TerminalCheck.Problems(plan!);
            Assert.True(problems.Count == 0, $"{flat.Key}: {string.Join("; ", problems.Take(5))}");
            Assert.Equal(5, plan!.Levels[1].Y);
            Assert.All(plan.Doors.Where(d => d.Kind == DoorKind.Entrance), d => Assert.Equal(uphill == UphillSide.Street ? 1 : 0, d.Level));
            if (uphill == UphillSide.Apron) Assert.DoesNotContain(plan.Doors, d => d.Kind == DoorKind.Apron && d.Level == 0);
        });
        Assert.True(stacked > 3, $"{stacked} could have two floors");
    }

    [Fact]
    public void WithoutTheGroundTheFloorIsWhereItWas()
    {
        var site = Site("CYXU");
        foreach (var k in site.Landside.Kerbs) k.Ground = double.NaN;
        foreach (var s in site.Stands) s.Ground = double.NaN;
        foreach (var t in site.Terminals) t.Round.Clear();
        var p = TerminalPlace.Of(site)[0];
        Assert.Equal(site.Origin.H + p.Terminal.Base, p.Floor, 3);
        Assert.Empty(p.Input.Rim);
        Assert.Equal(0, new TerminalApron(Plan(p)!).HeightAt(new Vector2(0, 500)));
    }
}
