using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The road blend at a tunnel's mouth (#2515): a motorway runs north at the ground into a tube under a 10 m hill. The tube's
/// first piece is 2 m long, as a line cut at a portal often leaves it.
/// </summary>
public class TunnelMouthBlendTests
{
    private const int N = ChunkFormat.GridSize;
    private const float Hill = 10f;

    /// <summary>The approach from z 400 to the mouth at z 300, then the tube on north (z falling) to z 250.</summary>
    private static RoadTile Tile() => new()
    {
        Segments =
        [
            new RoadSegment
            {
                Class = RoadClass.Motorway, Width = 11f, Attributes = new RoadAttributes(OneWay: 1),
                Points = [300f, 0f, 400f, 300f, 0f, 300f],
            },
            new RoadSegment
            {
                Class = RoadClass.Motorway, Flags = RoadFlags.Tunnel, Width = 11f, Attributes = new RoadAttributes(OneWay: 1),
                Points = [300f, 0f, 300f, 300f, 0f, 298f, 300f, 0f, 250f],
            },
        ],
    };

    private static float[] Blended()
    {
        var map = new float[N * N];
        Array.Fill(map, Hill);
        TerrainMeshBuilder.ApplyRoadBlend(map, TerrainMeshBuilder.ComputeRoadBlend(Tile()), 0);
        return map;
    }

    [Fact]
    public void Nothing_past_the_mouth_is_lifted_to_the_crown()
    {
        // the tube's second piece rounded its own start out through the mouth: the approach's shoulders stood at the crown
        var map = Blended();
        float crown = RoadFormat.TunnelHeight(RoadClass.Motorway);
        for (int r = 301; r <= 303; r++)
            for (int c = 293; c <= 307; c++)
                Assert.True(map[r * N + c] < crown, $"({c}, {r}) stands at {map[r * N + c]:0.00} m, the crown is {crown} m");
    }

    [Fact]
    public void The_hill_beside_the_tube_keeps_its_height()
    {
        // the approach's round end scooped a bowl out of the hill round the portal
        var map = Blended();
        Assert.Equal(Hill, map[295 * N + 309]);
        Assert.Equal(Hill, map[296 * N + 290]);
    }
}
