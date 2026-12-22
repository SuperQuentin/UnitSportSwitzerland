using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The road blend beside a transition (#2563): a street in a cutting whose left side widens by a turn lane. The bank follows the
/// edge; it used to step aside by the taper's width from one piece to the next, a face the terrain shader drew as a slab of rock.
/// </summary>
public class TransitionBlendTests
{
    private const int N = ChunkFormat.GridSize;
    private const float Hill = 20f;

    /// <summary>The up component of a normal the terrain shader starts to draw rock below (terrain.gdshaderinc, <c>rockiness</c>).</summary>
    private const double RockBelow = 0.62;

    /// <summary>A street along z 340 to 300 at x 300 (its left the west), 3 m wider on the left between 10 and 25 m along.</summary>
    private static float[] Blended()
    {
        var seg = new RoadSegment
        {
            Class = RoadClass.Road, Width = 6f, Attributes = new RoadAttributes(Flags: RoadAttrFlags.InTransition),
            Points = [300f, 0f, 340f, 300f, 0f, 330f, 300f, 0f, 315f, 300f, 0f, 300f],
        };
        var transition = new RoadTransition
        {
            Segment = seg, Stations = [0, 10, 25, 40], Centre = [0, 0, 0, 0], Anchor = 2,
            Strips =
            [
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 1, Travel = -1, Widths = [0, 0, 3, 3] },
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 2, Travel = -1, Widths = [3, 3, 3, 3] },
                new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 3, Travel = 1, Widths = [3, 3, 3, 3] },
            ],
        };
        var map = new float[N * N];
        Array.Fill(map, Hill);
        TerrainMeshBuilder.ApplyRoadBlend(map, TerrainMeshBuilder.ComputeRoadBlend(new RoadTile { Segments = [seg], Transitions = [transition] }), 0);
        return map;
    }

    [Fact]
    public void The_bank_beside_a_widening_is_nowhere_steep_enough_for_rock()
    {
        var map = Blended();
        // the west bank between the road's widest edge and the slope's reach from its narrowest
        for (int r = 303; r <= 337; r++)
            for (int c = 291; c <= 292; c++)
            {
                double dx = map[r * N + c + 1] - map[r * N + c], dz = map[(r + 1) * N + c] - map[r * N + c];
                double up = 1 / Math.Sqrt(1 + dx * dx + dz * dz);
                Assert.True(up > RockBelow, $"({c}, {r}): the ground's normal is {up:0.00} up (rock below {RockBelow}), {dz:0.00} m along the road");
            }
    }

    [Fact]
    public void The_ground_under_the_widened_carriageway_stays_the_roads()
    {
        var map = Blended();
        for (int r = 301; r <= 339; r++)
        {
            double along = 340 - r, left = 3 + 3 * Math.Clamp((along - 10) / 15, 0, 1);
            for (int c = (int)Math.Ceiling(300 - left); c <= 303; c++)
                Assert.True(Math.Abs(map[r * N + c]) < 1e-4, $"({c}, {r}) stands at {map[r * N + c]:0.00} m under the road");
        }
    }
}
