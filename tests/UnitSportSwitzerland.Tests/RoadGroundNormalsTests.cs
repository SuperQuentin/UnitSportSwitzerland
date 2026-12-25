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
            // heights kept as floats: a few thousandths of a degree at 400 m
            Assert.True(Mathf.RadToDeg(n.AngleTo(expected)) < 0.05f, $"{n} for slope ({dx}, {dz}), expected {expected}");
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
    public void On_curved_ground_the_lattice_agrees_with_sampling_each_vertex()
    {
        // a hill up to 17° (steeper counts as upright): the lattice's corners 2 m apart against five samples at the vertex itself, within a degree
        Func<float, float, double> hill = (x, z) => 400.0 + 12.0 * Math.Sin(x / 40.0) * Math.Cos(z / 55.0);
        var verts = new List<Vector3>();
        var idx = new List<int>();
        for (int k = 0; k < 60; k++)
        {
            float x = 7.3f + k * 3.7f, z = 11.1f + (k % 9) * 4.3f;
            int b = verts.Count;
            foreach (var (dx, dz) in new[] { (0f, 0f), (0.5f, 0f), (0.5f, 0.5f) })
                verts.Add(new Vector3(x + dx, (float)hill(x + dx, z + dz), z + dz));
            idx.AddRange([b, b + 2, b + 1]);
        }
        var got = RoadMeshBuilder.GroundNormals([.. verts], [.. idx], hill);
        for (int i = 0; i < verts.Count; i++)
        {
            var v = verts[i];
            var want = new Vector3((float)(hill(v.X - 2, v.Z) - hill(v.X + 2, v.Z)) / 4f, 1f, (float)(hill(v.X, v.Z - 2) - hill(v.X, v.Z + 2)) / 4f).Normalized();
            Assert.True(Mathf.RadToDeg(got[i].AngleTo(want)) < 1f, $"{got[i]} against {want} at {v}");
        }
    }

    [Fact]
    public void Two_meshes_meeting_at_an_edge_light_it_alike()
    {
        // the lattice is the ground's, not the mesh's: a vertex on a shared edge gets one normal whatever else each mesh holds
        Func<float, float, double> hill = (x, z) => 400.0 + 6.0 * Math.Sin(x / 33.0) + 3.0 * Math.Cos(z / 21.0);
        Vector3 At(float x, float z) => new(x, (float)hill(x, z), z);
        Vector3[] west = [At(996.3f, 507.9f), At(1000f, 500.7f), At(1000f, 506.3f)];
        Vector3[] east = [At(1000f, 500.7f), At(1003.1f, 499.2f), At(1000f, 506.3f)];
        var a = RoadMeshBuilder.GroundNormals(west, [0, 2, 1], hill);
        var b = RoadMeshBuilder.GroundNormals(east, [0, 2, 1], hill);
        Assert.NotEqual(RoadMeshBuilder.FacetLit, a[1]);
        Assert.Equal(a[1], b[0]);
        Assert.Equal(a[2], b[2]);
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
