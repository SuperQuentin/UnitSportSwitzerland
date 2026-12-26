using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground a leaf raises over a tunnel (#2970): over a shallow one, never up to one that runs above the ground.</summary>
public class TunnelRoofTests
{
    /// <summary>Flat ground at 0 and a tunnel <paramref name="up"/> metres over it; with a street at the ground crossing under it if asked.</summary>
    private static float Raised(float up, float x, float z, bool street = false)
    {
        var leaf = CubeKey.FromLatLon(47.4527, 8.5635, 14);
        var tile = new RoadTile
        {
            Segments = [new RoadSegment { Class = RoadClass.Major, Flags = RoadFlags.Tunnel, Width = 5, Points = [-60, up, 0, 60, up, 0] }],
        };
        if (street) tile.Segments.Add(new RoadSegment { Class = RoadClass.Minor, Width = 5, Points = [0, 0.5f, -60, 0, 0.5f, 60] });
        float[] v = [x, 0, z];
        LeafRoadBlend.Apply(v, LeafRoadBlend.For(leaf, tile, null)!, 0);
        return v[1];
    }

    [Fact]
    public void AShallowTunnelIsCovered() => Assert.InRange(Raised(-3, 30, 0), 1, 5);

    [Fact]
    public void AMouthInAFlatStreetIsRoofed() => Assert.InRange(Raised(0, 30, 0), 4, LeafRoadBlend.MostRoof);

    [Fact]
    public void ATunnelThroughABuildingLeavesTheGroundAlone() => Assert.Equal(0, Raised(8, 30, 0));

    [Fact]
    public void AStreetUnderItKeepsItsOwnGround() => Assert.Equal(0.5f, Raised(8, 0, 0, street: true), 2);

    /// <summary>A street along the tube's edge: between its slope's cells and the roof's no point stands up as a spike.</summary>
    [Fact]
    public void NoSpikesAlongItsEdge()
    {
        var leaf = CubeKey.FromLatLon(47.4527, 8.5635, 14);
        var tile = new RoadTile
        {
            Segments =
            [
                new RoadSegment { Class = RoadClass.Major, Flags = RoadFlags.Tunnel, Width = 5, Points = [-60, 8, 0, 60, 8, 7] },
                new RoadSegment { Class = RoadClass.Minor, Width = 5, Points = [-60, 0.5f, 7, 60, 0.5f, 7] },
            ],
        };
        var v = new List<float>();
        for (float z = -10; z <= 20; z += 1.19f)
            for (float x = -50; x <= 50; x += 1.19f) v.AddRange([x, 0, z]);
        float[] ground = [.. v];
        LeafRoadBlend.Apply(ground, LeafRoadBlend.For(leaf, tile, null)!, 0);
        Assert.InRange(ground.Where((_, i) => i % 3 == 1).Max(), 0, 0.6f);
    }
}
