using Godot;
using UnitSport.Airports.Terminal;
using Xunit;

namespace UnitSport.Tests;

/// <summary>How a terminal looks from outside (#2965): glass on every storey, an even roof, walkways to the gates one storey high.</summary>
public class TerminalShapeTests
{
    private static TerminalShape Shape(string id) =>
        new(PlannedTerminals.Airport("LSZH").Terminals.Single(t => t.Place.Terminal.Id == id).Plan!);

    private static float Glass(IEnumerable<WallPiece> walls) => walls.Sum(w => w.Cuts.Sum(c => c.U1 - c.U0)) / walls.Sum(w => w.Wall.Length);

    [Theory]
    [InlineData("M1", 27)]    // a dock 21 m high with a walkway to every gate
    [InlineData("B20", 9)]
    [InlineData("A20", 0)]    // its gates are in its wall
    public void Walkways_to_the_gates_are_one_storey_high_and_the_roof_is_whole(string id, int arms)
    {
        var shape = Shape(id);
        var plan = shape.Plan;
        Assert.Equal(arms, shape.Mouths.Count());
        var (body, roofs) = shape.Roofs();
        Assert.Equal(arms, roofs.Count);
        Assert.Equal(plan.Outline.Area, body.Area + roofs.Sum(r => r.Floor.Area), plan.Outline.Area * 0.001f);
        foreach (var (hall, arm) in shape.Mouths)
        {
            Assert.InRange(arm.A.DistanceTo(arm.B), 1, TerminalArm.Widest);
            var side = (arm.B - arm.A).Normalized();
            Assert.All(arm.Floor.Outer, p => Assert.True(side.Cross(p - arm.A) > -0.03f));
            Assert.True(hall.Clear >= TerminalArm.Clear + 0.5f && plan.Height >= plan.Levels[hall.Level].Y + TerminalArm.Roof + TerminalArm.Step - 0.01f);
            // the wall goes round it at its own height, and the hall's beside it at the building's
            var round = shape.Walls.Where(w => w.Wall.Level == hall.Level && w.Wall.Other == TerminalWall.Outside && arm.Floor.Contains(w.Middle - w.Wall.Out * 0.2f)).ToList();
            Assert.True(round.Sum(w => w.Wall.Length) > 2 * TerminalArm.Deep);
            Assert.All(round, w => Assert.True(w.Roofed && Math.Abs(w.TopY - w.FromY - TerminalArm.Roof) < 0.01f));
            Assert.All(round, w => Assert.All(w.Cuts, c => Assert.True(c.Top < TerminalArm.Clear)));
        }
        // no wall is half in an arm: its two ends are on one side of every mouth (the floor under the gates has walls of its own height)
        int top = plan.Doors[plan.Gates[0].Door].Level;
        Assert.All(shape.Walls.Where(w => w.Wall.Level == top && w.Wall.Other == TerminalWall.Outside), w =>
            Assert.All(new[] { 0.3f, 0.7f }, k => Assert.Equal(plan.Zones[w.Wall.Zone].ClearAt(w.At(w.Wall.Length * k, -0.1f)) < plan.Zones[w.Wall.Zone].Clear, w.TopY < plan.Height - 0.01f)));
        // what hangs in an arm hangs under its ceiling
        Assert.All(plan.Anchors.Where(a => a.Kind is AnchorKind.Speaker or AnchorKind.Board), a => Assert.True(a.Y < plan.ClearAt(a.Zone, a.At)));
    }

    [Theory]
    [InlineData("M1")]
    [InlineData("A20")]
    [InlineData("B20")]
    [InlineData("way/4684660")]
    public void A_dock_is_glass_over_its_whole_length_on_every_storey(string id)
    {
        var shape = Shape(id);
        var plan = shape.Plan;
        var walls = shape.Walls.Where(w => w.Wall.Other == TerminalWall.Outside && w.Wall.Length > 2 && w.TopY >= plan.Height - 0.01f && !plan.AtTower(w.Middle, w.Wall.Out)).ToList();
        Assert.True(Glass(walls) > 0.9f, $"{id}: {Glass(walls):P0} glass");
        foreach (var w in walls)
        {
            // (each stretch of glass once)
            var cuts = w.Cuts.OrderBy(c => c.U0).ToList();
            for (int i = 1; i < cuts.Count; i++) Assert.True(cuts[i].U0 >= cuts[i - 1].U1 - 0.01f);
            // over the hall: storeys, up to the roof, or less than one
            float under = w.FromY + w.Clear + TerminalNorms.Slab;
            var over = shape.Storeys(under, w.TopY);
            if (over.Count == 0) { Assert.True(w.TopY - under < 2.8f); continue; }
            Assert.Equal((under, w.TopY), (over[0].From, over[^1].To));
            Assert.All(over, s => Assert.InRange(s.To - s.From, 2.8f, plan.Storey * 1.5f));
        }
    }

    [Fact]
    public void An_arm_is_narrow_as_long_as_it_goes_and_a_wing_is_none()
    {
        // a hall 60 x 20 with a walkway that widens at its end, a bay too shallow, a wing too wide and a passage to a neighbour
        var hall = new Region([new(0, 0), new(10, 0), new(10, -12), new(8, -12), new(8, -20), new(13, -20), new(13, 0), new(20, 0), new(20, -3), new(25, -3), new(25, 0),
            new(30, 0), new(30, -15), new(45, -15), new(45, 0), new(50, 0), new(50, -10), new(54, -10), new(54, 0), new(60, 0), new(60, 20), new(0, 20)]);
        var (body, arms) = TerminalArm.Of(hall, (a, b) => !((a.Y + b.Y) / 2 < -9.9f && a.X > 49 && a.X < 55));
        var arm = Assert.Single(arms);
        Assert.Equal(3 * 12 + 5 * 8, arm.Floor.Area, 0.1f);
        Assert.Equal(hall.Area, body.Area + arm.Floor.Area, 0.1f);
        Assert.Equal(3, arm.A.DistanceTo(arm.B), 0.01f);
        // the same from the other side of a mirror
        var seen = arm.Map(p => new Vector2(-p.X, p.Y), mirrored: true);
        Assert.True((seen.B - seen.A).Cross(seen.Floor.Outer[0] - seen.A + new Vector2(0, -0.1f)) > 0);
    }
}
