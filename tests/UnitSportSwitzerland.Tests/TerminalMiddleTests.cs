using Godot;
using UnitSport.Airports.Terminal;
using Xunit;
using Xunit.Abstractions;

namespace UnitSport.Tests;

/// <summary>What stands in the middle of a large lounge (#3374): a hall deeper than its edges can furnish is not a bare floor.</summary>
public class TerminalMiddleTests(ITestOutputHelper log)
{
    private const float Cell = 0.5f;

    /// <summary>The largest circle of a hall's floor with nothing on it: no wall, room, stairs or furniture.</summary>
    private static (float Radius, Vector2 At) Widest(TerminalPlan plan, TerminalWalk walk, TerminalZone hall)
    {
        var (min, max) = (hall.Pieces.Select(p => p.Min).Aggregate((a, b) => a.Min(b)) - new Vector2(1, 1), hall.Pieces.Select(p => p.Max).Aggregate((a, b) => a.Max(b)) + new Vector2(1, 1));
        int w = (int)((max.X - min.X) / Cell) + 1, h = (int)((max.Y - min.Y) / Cell) + 1;
        Vector2 At(int k) => min + new Vector2((k % w + 0.5f) * Cell, (k / w + 0.5f) * Cell);
        var far = new float[w * h];
        // (a shop's inside is floor to a walk, and its walls are thinner than a cell)
        var rooms = plan.Zones.Where(o => !o.IsHall && !o.Patch && o.Level == hall.Level).ToList();
        for (int k = 0; k < far.Length; k++) far[k] = hall.Holds(At(k)) && walk.Free(hall.Level, At(k)) && !rooms.Exists(o => o.Holds(At(k))) ? float.MaxValue : 0;
        // there and back over the cells, straight and across
        for (int k = 0; k < far.Length; k++) Step(k, -1);
        for (int k = far.Length - 1; k >= 0; k--) Step(k, 1);
        int best = Enumerable.Range(0, far.Length).MaxBy(k => far[k]);
        return (far[best], At(best));

        void Step(int k, int s)
        {
            int i = k % w, j = k / w;
            float d = far[k];
            foreach (var (x, y, l) in new[] { (s, 0, 1f), (0, s, 1), (s, s, 1.414f), (-s, s, 1.414f) })
                d = Math.Min(d, i + x < 0 || i + x >= w || j + y < 0 || j + y >= h ? 0 : far[(j + y) * w + i + x] + l * Cell);
            far[k] = d;
        }
    }

    /// <summary>
    /// The largest bare circle of every hall people wait in past security, over all buildings of three airports, a metre more than the rule's for the
    /// floor that is kept free: before a gate's door, a control, a cabin.
    /// </summary>
    [Fact]
    public void NoLoungeIsBareInItsMiddle()
    {
        var bare = new List<string>();
        foreach (string icao in new[] { "LSGG", "LSZH", "CYXU" })
            foreach (var (_, made) in PlannedTerminals.Airport(icao).Terminals)
            {
                if (made is not { } plan) continue;
                var walk = new TerminalWalk(plan);
                foreach (var z in plan.Zones.Where(z => z.IsHall && z.Access is Access.Airside or Access.International && z.Area > 200))
                {
                    bool lounge = z.Kind is not (ZoneKind.WayOut or ZoneKind.Security or ZoneKind.PassportOut or ZoneKind.PassportIn);
                    var (r, at) = Widest(plan, walk, z);
                    log.WriteLine(FormattableString.Invariant($"{plan.Key} level {z.Level} {z.Kind} {z.Access}, {z.Area:0} m2, {plan.Zones.Count(o => o.Parent == z.Id && !o.Patch)} rooms, {plan.Anchors.Count(a => a.Zone == z.Id && a.Kind == AnchorKind.Seat)} benches, {plan.Anchors.Count(a => a.Zone == z.Id && a.Kind == AnchorKind.Planter)} planters: {r:0.0} m round {at.X:0},{at.Y:0}"));
                    if (lounge && r > TerminalNorms.Middle + 1) bare.Add(FormattableString.Invariant($"{plan.Key} level {z.Level} {z.Kind}: {r:0.0} m round {at.X:0},{at.Y:0}"));
                }
            }
        Assert.True(bare.Count == 0, string.Join("; ", bare));
    }
}
