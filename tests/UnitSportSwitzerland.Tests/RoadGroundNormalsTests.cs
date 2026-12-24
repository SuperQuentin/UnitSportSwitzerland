using Godot;
using UnitSport.Terrain;
using Xunit;

namespace UnitSport.Tests;

/// <summary>RoadMeshBuilder.GroundNormals (#2674): the road mesh lit by the ground under it, kerb faces and decks by their facet.</summary>
public class RoadGroundNormalsTests
{
    // a flat square of two triangles, 4 m a side, at the given heights, wound to face up
    private static (Vector3[] Verts, int[] Indices) Square(Func<float, float, double> height, float above = 0f)
    {
        Vector3 At(float x, float z) => new(x, (float)height(x, z) + above, z);
        Vector3[] verts = [At(10, 10), At(14, 10), At(14, 14), At(10, 14)];
        return (verts, [0, 2, 1, 0, 3, 2]);
    }

    [Fact]
    public void Flat_ground_gives_straight_up()
    {
        Func<float, float, double> flat = (_, _) => 400.0;
        var (verts, idx) = Square(flat);
        foreach (var n in RoadMeshBuilder.GroundNormals(verts, idx, flat))
            Assert.True(n.IsEqualApprox(Vector3.Up), $"{n}");
    }

    [Theory]
    [InlineData(0.1f, 0f)]    // rising east
    [InlineData(-0.1f, 0f)]   // rising west
    [InlineData(0f, 0.1f)]    // rising south (tile-local z is south)
    [InlineData(0f, -0.1f)]   // rising north
    public void A_slope_leans_away_from_uphill_in_x_and_z(float dx, float dz)
    {
        Func<float, float, double> slope = (x, z) => 400.0 + dx * x + dz * z;
        var (verts, idx) = Square(slope);
        foreach (var n in RoadMeshBuilder.GroundNormals(verts, idx, slope))
        {
            var expected = new Vector3(-dx, 1f, -dz).Normalized();
            Assert.True(n.IsEqualApprox(expected), $"{n} for slope ({dx}, {dz}), expected {expected}");
        }
    }

    [Fact]
    public void A_kerb_face_stays_facet_lit()
    {
        Func<float, float, double> flat = (_, _) => 400.0;
        // an upright quad along x, 15 cm high
        Vector3[] verts = [new(10, 400, 10), new(14, 400, 10), new(14, 400.15f, 10), new(10, 400.15f, 10)];
        int[] idx = [0, 1, 2, 0, 2, 3];
        foreach (var n in RoadMeshBuilder.GroundNormals(verts, idx, flat))
            Assert.Equal(RoadMeshBuilder.FacetLit, n);
    }

    [Fact]
    public void A_deck_over_the_ground_stays_facet_lit()
    {
        Func<float, float, double> flat = (_, _) => 400.0;
        var (verts, idx) = Square(flat, above: 6f);
        foreach (var n in RoadMeshBuilder.GroundNormals(verts, idx, flat))
            Assert.Equal(RoadMeshBuilder.FacetLit, n);
    }

    [Fact]
    public void No_ground_stays_facet_lit()
    {
        Func<float, float, double> none = (_, _) => double.NaN;
        var (verts, idx) = Square((_, _) => 400.0);
        foreach (var n in RoadMeshBuilder.GroundNormals(verts, idx, none))
            Assert.Equal(RoadMeshBuilder.FacetLit, n);
    }
}
