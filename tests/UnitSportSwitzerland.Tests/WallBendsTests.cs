using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class WallBendsTests
{
    /// <summary>A chain of 10 m walls, each turned by the next angle (degrees) from the one before; both corners of each wall, foot and head.</summary>
    private static int[] Chain(params float[] turns)
    {
        var along = new List<(float, float)>();
        var ends = new List<(int, int, float, float)>();
        float x = 1200f, z = -340f, a = 0f;
        for (int i = 0; i <= turns.Length; i++)
        {
            var (dx, dz) = (MathF.Cos(a), MathF.Sin(a));
            along.Add((dx, dz));
            for (int storey = 0; storey < 2; storey++)
            {
                ends.Add((i, 1, x, z));
                ends.Add((i, 2, x + 10f * dx, z + 10f * dz));
            }
            x += 10f * dx; z += 10f * dz;
            if (i < turns.Length) a += turns[i] * MathF.PI / 180f;
        }
        return WallBends.Of(along, ends);
    }

    [Fact]
    public void A_corner_of_ninety_degrees_is_none_and_a_blunt_one_is()
    {
        Assert.Equal([0, 0], Chain(90f));
        Assert.Equal([0, 0], Chain(-90f));
        Assert.Equal([0, 0], Chain(60f));
        // Lausanne's Palud: a front bent by some 35 degrees
        Assert.Equal([2, 1], Chain(35f));
        Assert.Equal([2, 1], Chain(-35f));
        // a bend, then a corner: the middle wall keeps its stones at the far end; a round front has none in between
        Assert.Equal([2, 1, 0], Chain(35f, 90f));
        Assert.Equal([2, 3, 3, 1], Chain(20f, 20f, 20f));
    }

    [Fact]
    public void Walls_that_do_not_touch_or_run_the_other_way()
    {
        Assert.Equal([0, 0], WallBends.Of([(1f, 0f), (1f, 0f)], [(0, 2, 10f, 0f), (1, 1, 10.5f, 0f)]));
        // the runs' directions are turned by the plan's centre, not head to tail
        Assert.Equal([1, 1], WallBends.Of([(1f, 0f), (-0.9f, 0.436f)], [(0, 1, 0f, 0f), (1, 1, 0f, 0f)]));
    }
}
