using System.Numerics;
using UnitSport.Build;
using Xunit;

namespace UnitSport.Tests;

public class BuildAimLogicTests
{
    private const float Deg = MathF.PI / 180;

    [Fact]
    public void Held_yaw_step_is_kept_until_clearly_past_its_border()
    {
        float held = BuildAimLogic.SnapAngle(2 * Deg, BuildAimLogic.YawStep, null, BuildAimLogic.YawMargin);
        Assert.Equal(0f, held);
        Assert.Equal(0f, BuildAimLogic.SnapAngle(11 * Deg, BuildAimLogic.YawStep, held, BuildAimLogic.YawMargin), 3);
        Assert.Equal(15 * Deg, BuildAimLogic.SnapAngle(12 * Deg, BuildAimLogic.YawStep, held, BuildAimLogic.YawMargin), 3);
        // across the wrap: 179 and -179 degrees are two apart
        Assert.Equal(179 * Deg, BuildAimLogic.SnapAngle(-179 * Deg, BuildAimLogic.YawStep, 179 * Deg, BuildAimLogic.YawMargin), 3);
    }

    [Theory]
    [InlineData(0, -4, 0)]
    [InlineData(4, 0, 1)]
    [InlineData(0, 4, 2)]
    [InlineData(-4, 0, 3)]
    public void Stairs_face_away_from_the_player(float x, float z, int dir) =>
        Assert.Equal(dir, BuildAimLogic.Facing(new Vector2(x, z), new Vector2(0, -1), null));

    [Fact]
    public void Near_the_cell_the_view_decides() =>
        Assert.Equal(1, BuildAimLogic.Facing(new Vector2(0, -0.5f), new Vector2(1, 0), null));

    [Fact]
    public void A_lap_round_a_cell_turns_four_times_one_way()
    {
        // a player walking round the cell, jittering a little: one quarter turn at each diagonal, never back
        int? held = null;
        var changes = new List<int>();
        for (int a = 0; a <= 360; a++)
        {
            float t = (a + (a % 2 == 0 ? 3 : -3)) * Deg;
            var toCell = new Vector2(-MathF.Sin(t), -MathF.Cos(t)) * 4f;
            int dir = BuildAimLogic.Facing(toCell, toCell, held);
            if (held is { } h && h != dir) changes.Add((dir - h) & 3);
            held = dir;
        }
        Assert.Equal(4, changes.Count);
        Assert.Single(changes.Distinct());
    }

    [Theory]
    [InlineData(1.2f, 0.1f, 0)]
    [InlineData(2.3f, 1.2f, 1)]
    [InlineData(1.2f, 2.3f, 2)]
    [InlineData(0.1f, 1.2f, 3)]
    public void Aimed_near_an_edge_takes_it(float fx, float fz, int side)
    {
        Assert.Equal(side, BuildAimLogic.EdgeSide(fx, fz, false, new Vector2(0, -4), new Vector2(0, -1), null, out int facing));
        Assert.Equal(-1, facing);
    }

    [Fact]
    public void In_the_middle_from_outside_the_wall_takes_the_near_edge()
    {
        // the cell is toward -Z: its near edge is the +Z one
        Assert.Equal(2, BuildAimLogic.EdgeSide(1.2f, 1.2f, false, new Vector2(0, -4), new Vector2(0, -1), null, out int facing));
        Assert.Equal(0, facing);
    }

    [Fact]
    public void In_the_middle_of_the_cell_stood_in_the_wall_goes_in_front() =>
        Assert.Equal(1, BuildAimLogic.EdgeSide(1.2f, 1.2f, true, new Vector2(0, -0.3f), new Vector2(1, 0), null, out _));
}
