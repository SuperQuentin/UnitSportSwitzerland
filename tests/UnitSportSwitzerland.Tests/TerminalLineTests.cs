using System.Collections.Concurrent;
using System.Globalization;
using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Terrain.Fixture;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Every line a person is led along in a terminal has room for them (#2995): between the street and every gate, both ways, off the
/// furniture, the walls beside the doors, the rooms and the escalators, as the game builds them.
/// </summary>
[Collection(UnitSport.Tests.FixtureWorld.Collection)]
public class TerminalLineTests
{
    /// <summary>Half as wide as a player's body (<c>FootPlayer.BodyRadius</c>), metres.</summary>
    private const float Body = 0.32f;

    private static IEnumerable<TerminalPlan> Plans(string icao) => icao == "LSXX"
        ? TerminalPlace.Of(FixtureAirport.Site(CoursePlace.Flat(2600000, 1200000))).Select(p => TerminalPlanner.Plan(p.Input, out _)!)
        : PlannedTerminals.Airport(icao).Terminals.Where(t => t.Plan != null).Select(t => t.Plan!);

    private readonly record struct Thing(string What, int Level, Vector2 A, Vector2 B, Turn Frame, Rect Box, bool Wall)
    {
        public float From(Vector2 p)
        {
            if (Wall) return A.Lerp(B, Math.Clamp((p - A).Dot(B - A) / (B - A).LengthSquared(), 0, 1)).DistanceTo(p) - TerminalShape.Inset;
            var q = Frame.In(p);
            float dx = Math.Max(0, Math.Max(Box.X0 - q.X, q.X - Box.X1)), dz = Math.Max(0, Math.Max(Box.Z0 - q.Y, q.Y - Box.Z1));
            return MathF.Sqrt(dx * dx + dz * dz);
        }
    }

    private static List<Thing> Things(TerminalPlan plan)
    {
        var o = new List<Thing>();
        foreach (var a in plan.Anchors)
            foreach (var r in TerminalFootprint.Solids(a)) o.Add(new($"{a.Kind} {a.Ref} at {a.At}", a.Level, default, default, a.Frame, r, false));
        // a room's walls, open where its doors are (a shop's front may be all door)
        foreach (var z in plan.Zones.Where(z => !z.IsHall && !z.Patch))
        {
            var r = z.Room!.Value;
            Vector2[] c = [z.Frame.Out(new(r.X0, r.Z0)), z.Frame.Out(new(r.X1, r.Z0)), z.Frame.Out(new(r.X1, r.Z1)), z.Frame.Out(new(r.X0, r.Z1))];
            for (int i = 0; i < 4; i++)
            {
                var (a, b) = (c[i], c[(i + 1) % 4]);
                var along = (b - a).Normalized();
                float from = 0, length = a.DistanceTo(b);
                foreach (var (u0, u1) in plan.Doors.Where(d => d.Level == z.Level && (d.From == z.Id || d.To == z.Id) && Math.Abs((d.At - a).Cross(along)) < 0.1f && Math.Abs(d.Out.Dot(along)) < 0.1f)
                    .Select(d => ((d.At - a).Dot(along) - d.Width / 2, (d.At - a).Dot(along) + d.Width / 2)).Order().Append((length, length)))
                {
                    if (u0 - from > 0.02f) o.Add(new($"the wall of {z.Kind} {z.Id}", z.Level, a + along * from, a + along * u0, default, default, true));
                    from = u1;
                }
            }
        }
        foreach (var l in plan.Links)
            foreach (int level in new[] { l.LowerLevel, l.UpperLevel }.Distinct())
                if (l.Kind == LinkKind.Travelator)
                {
                    // (ridden along its middle: what stops a body is its two sides)
                    foreach (float x in new[] { -l.Width / 2, l.Width / 2 - 0.22f }) o.Add(new($"the side of a {l.Kind} at {l.Frame.Out(Vector2.Zero)}", level, default, default, l.Frame, new Rect(x, 0, x + 0.22f, l.Run), false));
                }
                else if (level == l.LowerLevel || l.Hole) o.Add(new($"{l.Kind} at {l.Frame.Out(Vector2.Zero)}", level, default, default, l.Frame, new Rect(-l.Width / 2, 0, l.Width / 2, l.Run), false));
        foreach (var w in new TerminalShape(plan).Walls)
        {
            float from = 0;
            foreach (var c in w.Cuts.Where(c => c.Kind == WallCutKind.Door).OrderBy(c => c.U0).Append(new WallCut(w.Wall.Length, w.Wall.Length, 0, 0, WallCutKind.Door)))
            {
                if (c.U0 - from > 0.02f) o.Add(new($"wall {w.At(from, 0)}-{w.At(c.U0, 0)}", w.Wall.Level, w.At(from, 0), w.At(c.U0, 0), default, default, true));
                from = c.U1;
            }
        }
        return o;
    }

    [Theory]
    [InlineData("LSXX")]
    [InlineData("CYXU")]
    [InlineData("LSGG")]
    [InlineData("LSZH")]
    public void Every_line_between_the_street_and_the_gates_has_room_for_a_person(string icao)
    {
        var bad = new ConcurrentBag<string>();
        int legs = 0, terminals = 0;
        foreach (var plan in Plans(icao))
        {
            terminals++;
            var walk = new TerminalWalk(plan, lifts: false);
            var things = Things(plan).ToLookup(t => t.Level);
            var street = plan.Doors.Where(d => d.Kind == DoorKind.Entrance || d.Ref == "link").ToList();
            static Vector2 In(TerminalDoor d) => d.At - d.Out * 1.1f;
            var ways = new ConcurrentBag<List<(int Level, Vector2 At)>>();
            var gates = plan.Gates.Select(g => plan.Doors[g.Door]).ToList();
            Parallel.ForEach(street, new ParallelOptions { MaxDegreeOfParallelism = 3 }, e => { var f = walk.From(e.Level, In(e)); foreach (var g in gates) ways.Add(f.Path(g.Level, In(g))); });
            Parallel.ForEach(gates, new ParallelOptions { MaxDegreeOfParallelism = 3 }, g => { var f = walk.From(g.Level, In(g)); foreach (var e in street) ways.Add(f.Path(e.Level, In(e))); });
            var done = new HashSet<(int, Vector2, Vector2)>();
            foreach (var way in ways)
                for (int i = 1; i < way.Count; i++)
                {
                    var (a, b) = (way[i - 1].At, way[i].At);
                    // (an escalator leads whoever rides it)
                    if (way[i].Level != way[i - 1].Level) continue;
                    if (!done.Add((way[i].Level, a, b))) continue;
                    legs++;
                    int n = Math.Max(1, (int)(a.DistanceTo(b) / 0.1f));
                    var (lo, hi) = (a.Min(b), a.Max(b));
                    foreach (var t in things[way[i].Level])
                    {
                        var worst = (D: Body - 0.01f, At: default(Vector2));
                        for (int s = 0; s <= n; s++)
                            if (a.Lerp(b, (float)s / n) is var p && t.From(p) is var d && d < worst.D) worst = (d, p);
                        if (worst.D < Body - 0.01f) bad.Add(string.Create(CultureInfo.InvariantCulture, $"{plan.Key} level {t.Level}: {worst.D:F2} m from {t.What} at {worst.At}, on the way {a} to {b}"));
                    }
                }
        }
        Assert.True(terminals > 0 && legs > 20, $"{icao}: {terminals} terminals, {legs} legs");
        Assert.True(bad.IsEmpty, $"{icao}: {bad.Count} of {legs} legs too narrow:\n{string.Join("\n", bad.Order().Take(60))}");
    }
}
