using Godot;
using UnitSport.Terrain.Stadiums;
using Xunit;

namespace UnitSport.Tests;

/// <summary>How a bowl meets the ground (#3144): side modes, the floor, the grading, the gates' access and the street.</summary>
public class StadiumGroundTests
{
    private static StadiumGround.Shape Bowl() => new()
    {
        HalfU = 40, HalfV = 60, Corner = 4, Depths = [30, 30, 30, 30], SlabHeight = [6, 6, 6, 6], SlabFrom = [14, 14, 14, 14],
        Gates = [0, 2], GateWidth = 7, PillarDepth = 0.9f,
    };

    /// <summary>The pitch flat at 0, the ground <paramref name="h"/> high out past it.</summary>
    private static Func<Vector2, float> Around(float h) => uv => h * Mathf.SmoothStep(0f, 1f, Math.Max(Math.Abs(uv.X) - 40, Math.Abs(uv.Y) - 60) / 8f);

    [Theory]
    [InlineData(0f, StadiumGround.Mode.Level, StadiumGround.Access.Level)]
    [InlineData(-7f, StadiumGround.Mode.Raised, StadiumGround.Access.Raised)]
    [InlineData(7f, StadiumGround.Mode.Upper, StadiumGround.Access.Upper)]
    public void A_side_takes_its_mode_from_the_ground_outside(float h, StadiumGround.Mode mode, StadiumGround.Access access)
    {
        var plan = new StadiumGround(Bowl(), Around(h));
        Assert.All(plan.Modes, m => Assert.Equal(mode, m));
        Assert.All(plan.Gates, g => Assert.Equal(access, g.Access));
    }

    [Fact]
    public void A_street_far_over_the_club_level_keeps_one_way_in()
    {
        var plan = new StadiumGround(Bowl(), Around(10));
        Assert.All(plan.Modes, m => Assert.Equal(StadiumGround.Mode.Cut, m));
        Assert.Single(plan.Gates, g => g.Access != StadiumGround.Access.Closed && g.Forced);
    }

    [Fact]
    public void Each_run_of_a_raised_gate_ends_on_the_ground()
    {
        var plan = new StadiumGround(Bowl(), Around(-7));
        var gate = plan.Gates[0];
        Assert.Equal(2, gate.Runs.Length);
        foreach (var run in gate.Runs)
        {
            var foot = run.Profile[^1];
            Assert.InRange(foot.Y - plan.Raw(plan.ByGate(gate.Side, run.Sign * foot.X, plan.BandFrom(gate.Side) + gate.RunWidth / 2)), -0.05f, 0.05f);
            for (int i = 0; i + 1 < run.Profile.Length; i++)
            {
                var (a, b) = (run.Profile[i], run.Profile[i + 1]);
                Assert.True(b.X > a.X, "the profile runs outwards");
                Assert.InRange((a.Y - b.Y) / (b.X - a.X), -0.01f, 0.51f);
            }
        }
    }

    [Fact]
    public void The_pitch_is_flat_and_the_ground_lies_under_the_floor()
    {
        var plan = new StadiumGround(Bowl(), Around(2));
        Assert.Equal(0f, plan.Graded(Vector2.Zero, 3f));
        Assert.Equal(0f, plan.Graded(new Vector2(39, 0), -1f));
        Assert.True(float.IsNaN(plan.Graded(Vector2.Zero, float.NaN)));
        for (float u = 42; u < 69; u += 0.7f)
            Assert.True(plan.Graded(new Vector2(u, 0), 2f) < plan.Floor(new Vector2(u, 0)), $"at {u}");
        // far off, the ground as it was
        Assert.Equal(2f, plan.Graded(new Vector2(200, 0), 2f));
    }

    [Fact]
    public void The_floor_runs_from_the_pitch_to_the_sides_level()
    {
        var plan = new StadiumGround(Bowl(), Around(-2));
        Assert.Equal(-2f, plan.Levels[1], 2);
        Assert.Equal(0f, plan.Floor(new Vector2(40, 0)));
        Assert.Equal(0f, plan.Floor(new Vector2(40 + StadiumGround.Pin, 0)), 3);
        Assert.Equal(-2f, plan.Floor(new Vector2(69, 0)), 2);
    }

    [Fact]
    public void A_street_close_by_narrows_the_forecourt_and_the_landing()
    {
        // a carriageway's edge 4 m out from the facade, all round
        float Road(Vector2 p) => Math.Max(Math.Abs(p.X) - 70, Math.Abs(p.Y) - 90) is var d && d < 0 ? -d + 4 : 4 - d;
        var plan = new StadiumGround(Bowl(), Around(-3), Road);
        for (float v = -20; v <= 20; v += 5) Assert.InRange(plan.Width(new Vector2(70, v)), 0.6f, 3.01f);
        foreach (var gate in plan.Gates)
        {
            Assert.InRange(gate.Band, StadiumGround.LeastBand, 2.71f);
            Assert.True(plan.BandFrom(gate.Side) + gate.Band < 30 + 4, "the landing stops short of the street");
        }
    }

    /// <summary>A building filling a rectangle of the stadium frame: metres to it, 0 inside.</summary>
    private static Func<Vector2, float> Block(float u0, float u1, float v0, float v1) => p =>
        new Vector2(Math.Max(0, Math.Max(u0 - p.X, p.X - u1)), Math.Max(0, Math.Max(v0 - p.Y, p.Y - v1))).Length();

    [Fact]
    public void The_forecourt_stops_at_a_neighbouring_building()
    {
        // 2 m out from the facade east (u = 70)
        var plan = new StadiumGround(Bowl(), Around(0), building: Block(72, 90, -20, 20));
        for (float v = -18; v <= 18; v += 3) Assert.InRange(plan.Width(new Vector2(70, v)), StadiumGround.WidthMin, 2f);
        Assert.Equal(StadiumGround.WidthMax, plan.Width(new Vector2(-70, 0)), 2);
    }

    [Fact]
    public void A_gate_a_building_stands_before_is_closed()
    {
        // across the north gate's mouth (facade at v = -90)
        var plan = new StadiumGround(Bowl(), Around(0), building: Block(-10, 10, -100, -90.5f));
        Assert.Equal(StadiumGround.Access.Closed, plan.Gates.Single(g => g.Side == 0).Access);
        Assert.Equal(StadiumGround.Access.Level, plan.Gates.Single(g => g.Side == 2).Access);
    }

    [Theory]
    [InlineData(0f, StadiumGround.Access.Level)]
    [InlineData(-3f, StadiumGround.Access.Steps)]
    [InlineData(6f, StadiumGround.Access.Upper)]
    [InlineData(14f, StadiumGround.Access.Closed)]
    public void A_side_door_is_a_way_through_at_the_outside_height_or_wall(float h, StadiumGround.Access access)
    {
        var plan = new StadiumGround(Bowl() with { Doors = [(1, -3, 3)] }, Around(h));
        var door = Assert.Single(plan.Doors);
        Assert.Equal(access, door.Access);
        if (!door.Split) return;
        // its own half of the segment, the floor inside at the facade at the outside ground
        Assert.Equal(0f, door.From);
        if (access == StadiumGround.Access.Steps) Assert.Equal(h, plan.DoorFloor(door, 30), 2);
    }

    [Fact]
    public void A_street_over_the_club_level_comes_in_onto_a_walkway()
    {
        var shape = Bowl() with { Walkways = [new(0, 13.9f, 20, 16.2f, 0.5f, 28)] };
        var plan = new StadiumGround(shape, Around(14));
        var gate = plan.Gates.Single(g => g.Side == 0);
        Assert.Equal(StadiumGround.Access.Upper, gate.Access);
        Assert.Equal(13.9f, gate.Target);
        Assert.Equal(20f, gate.Deck);
        // under a stand too low for a walker, none
        var low = new StadiumGround(shape with { Walkways = [new(0, 13.9f, 20, 15f, 0f, 28)] }, Around(14));
        Assert.True(float.IsNaN(low.Gates.Single(g => g.Side == 0).Deck));
    }

    [Fact]
    public void Higher_ground_outside_is_eased_up_to_and_the_forecourt_has_no_step()
    {
        // a bank that begins past the facade on the east, a drop of 3 m along the south
        float Bank(Vector2 uv) => 5 * Mathf.SmoothStep(0f, 1f, (uv.X - 72) / 3f) - (uv.Y > 90 && uv.X < 0 ? 3 : 0);
        var plan = new StadiumGround(Bowl() with { Gates = [1] }, Bank);
        float Surface(float d) => d <= plan.Width(new Vector2(70, 0)) ? plan.Apron(new Vector2(70 + d, 0), d / plan.Width(new Vector2(70, 0)))
            : plan.Graded(new Vector2(70 + d, 0), Bank(new Vector2(70 + d, 0)));
        for (float d = 0.5f; d < 30; d += 1)
            Assert.InRange(Surface(d + 1) - Surface(d), -0.3f, StadiumGround.Ease + 0.25f);
        Assert.Equal(5f, Surface(30), 2);
        for (float u = -30; u < 30; u += 1)
            Assert.InRange(plan.Apron(new Vector2(u + 1, 98), 1) - plan.Apron(new Vector2(u, 98), 1), -StadiumGround.Ease, StadiumGround.Ease);
        // a road keeps its ground
        var road = new StadiumGround(Bowl() with { Gates = [1] }, Bank, p => Math.Abs(p.X - 82) - 2);
        Assert.Equal(5f, road.Graded(new Vector2(82, 0), 5f));
    }

    [Fact]
    public void A_drop_round_a_corner_does_not_bend_the_flat_side_beside_it()
    {
        // the ground 8 m lower west of a step that lies well round the corner
        var plan = new StadiumGround(Bowl(), uv => uv.X < -60 ? -8 : 0);
        for (float u = -30; u <= 30; u += 2)
            Assert.InRange(plan.Apron(new Vector2(u, 90.05f), 0), -0.05f, 0.05f);
        for (float v = -50; v <= 50; v += 2)
            Assert.InRange(plan.Apron(new Vector2(-70.05f, v), 0), -8.05f, -7.95f);
    }

    [Fact]
    public void Locate_gives_the_distance_out_from_the_rounded_front()
    {
        var plan = new StadiumGround(Bowl(), _ => 0f);
        Assert.Equal(5f, plan.Locate(new Vector2(45, 10)).D, 3);
        Assert.Equal(-10f, plan.Locate(new Vector2(0, 50)).D, 3);
        var corner = plan.Locate(new Vector2(36 + 6, -56 - 8));
        // across the corner's chord, as the floor there lies
        Assert.InRange(corner.D, 5.9f, 6.15f);
        Assert.Equal(new Vector2(0.6f, -0.8f).X, corner.Normal.X, 3);
    }
}
