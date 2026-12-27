using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Village;
using UnitSport.Terrain.Vineyard;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The realistic styles' stone and garden trees (#2885): where Cartoon's pieces stand, and nothing of them in the other styles.</summary>
public class RealDressingTests
{
    private static DressItem Item(DressKind kind, float length = 4f, int variant = 0) => new(kind, new Vector2(120, 340), 500, 0.7f, length, variant);

    private static VillagePieces.Geo Emit(DressItem it, RealGeo? real)
    {
        var g = new VillagePieces.Geo { Collision = false, Real = real };
        VillagePieces.Emit(g, it, "VD");
        return g;
    }

    [Theory]
    [InlineData(DressKind.StoneWall, 0)]
    [InlineData(DressKind.StoneWall, 1)]
    [InlineData(DressKind.RetainingWall, 180 | 2048 + 60 << 12)]
    [InlineData(DressKind.Steps, 120 | 120 << 12)]
    public void Stone_goes_to_the_masonry_and_fills_the_same_box(DressKind kind, int variant)
    {
        var cartoon = Emit(Item(kind, 4f, variant), null);
        var real = new RealGeo();
        var prop = Emit(Item(kind, 4f, variant), real);
        Assert.Empty(prop.Indices);
        Assert.True(real.Triangles.Masonry > 0);
        var (lo, hi) = real.Bounds;
        Vector3 min = cartoon.Vertices.Aggregate((a, b) => a.Min(b)), max = cartoon.Vertices.Aggregate((a, b) => a.Max(b));
        Assert.True((lo - min).Length() < 0.2f, $"{lo} {min}");
        Assert.True((hi - max).Length() < 0.2f, $"{hi} {max}");
        Assert.All(real.StoneNormals, n => Assert.InRange(n.Length(), 0.99f, 1.01f));
    }

    [Theory]
    [InlineData(DressKind.PicketFence)]
    [InlineData(DressKind.Bench)]
    [InlineData(DressKind.Woodpile)]
    public void A_piece_with_no_realistic_version_is_the_same(DressKind kind)
    {
        var real = new RealGeo();
        Assert.Equal(Emit(Item(kind), null).Vertices, Emit(Item(kind), real).Vertices);
        Assert.True(real.Empty);
    }

    [Fact]
    public void Garden_trees_are_trees_of_the_tile()
    {
        foreach (var kind in Enum.GetValues<DressKind>())
        {
            var tree = VillagePieces.RealTree(Item(kind));
            Assert.Equal(kind is DressKind.FruitTree or DressKind.Linden, tree != null);
            if (tree is not { } t) continue;
            Assert.Equal((120f, 500f, 340f), (t.X, t.Y, t.Z));
            Assert.Equal(kind == DressKind.Linden ? TreeSpecies.Lime : TreeSpecies.Fruit, TreeKinds.Of(t));
            Assert.Empty(Emit(Item(kind), new RealGeo()).Indices);
        }
    }

    [Fact]
    public void A_terrace_wall_covers_its_face_and_its_top()
    {
        Vector2[] front = [new(10, 5), new(12, 5), new(14, 5.4f)], back = [new(10, 3.5f), new(12, 3.5f), new(14, 3.9f)];
        var wall = new TerraceWall(front, back, [100, 100.1f, 100.2f], [102, 102.1f, 102.2f]);
        var real = new RealGeo();
        VineyardPieces.RealWall(real, wall, valais: false);
        var (lo, hi) = real.Bounds;
        Assert.Equal(100 - VineyardPieces.Sink, lo.Y, 3);
        Assert.Equal(102.25f, hi.Y, 3);
        Assert.Equal(3.5f, lo.Z, 3);
        Assert.InRange(hi.Z, 5.4f, 5.45f);
        // two stretches of face, coping (front and top) and earth, and an end each side
        Assert.Equal(2 * 8 + 2, real.Triangles.Masonry);
        Assert.All(real.StoneNormals, n => Assert.InRange(n.Length(), 0.99f, 1.01f));
    }
}
