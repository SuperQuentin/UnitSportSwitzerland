using Godot;
using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What an unpaved path runs through, for the realistic styles' edges (#2732, <see cref="PathBeside"/>).</summary>
public class PathBesideTests
{
    [Fact]
    public void NothingIsLushHighUpAndScreeIsStones()
    {
        Assert.Equal(PathBeside.Meadow, PathBeside.Of(CoverClass.Open, 800));
        Assert.Equal(PathBeside.Turf, PathBeside.Of(CoverClass.Open, 2100));
        Assert.Equal(PathBeside.Stones, PathBeside.Of(CoverClass.Open, 2700));
        Assert.Equal(PathBeside.Stones, PathBeside.Of(CoverClass.Scree, 800));
        Assert.Equal(PathBeside.Stones, PathBeside.Of(CoverClass.Rock, 2300));
        Assert.Equal(PathBeside.Woods, PathBeside.Of(CoverClass.Forest, 1200));
    }

    [Fact]
    public void APathVertexTakesTheCoverUnderIt()
    {
        var key = LeafFrames.LeafAt(46.5, 7.5);
        var t = LeafFrames.Swiss.TransformOf(key);
        int n = t.Cells + 1;
        var cells = new byte[n * n];
        // woods in the leaf's first half, scree in the other
        for (int k = 0; k < cells.Length; k++) cells[k] = (byte)(k % n < n / 2 ? CoverClass.Forest : CoverClass.Scree);
        var shift = new Vector3(-500, 0, -500);
        Vector3 At(double i, double j)
        {
            var (x, y, z) = t.LatticeToLocal(i, j, 700);
            return new Vector3((float)x, (float)y, (float)z) - shift;
        }
        var earth = new Color(0.62f, 0.53f, 0.39f).SrgbToLinear();
        var asphalt = new Color(0.34f, 0.34f, 0.33f).SrgbToLinear();
        Vector3[] vertices = [At(40, 100), At(n - 40, 100), At(40, 100), At(n + 5, 300)];   // the last past the leaf's edge
        Color[] colours = [earth, earth, asphalt, earth];
        PathBeside.Bake(vertices, colours, cells, n, t, shift);
        Assert.Equal([PathBeside.Woods, PathBeside.Stones, 1f, PathBeside.Stones], colours.Select(c => c.A));
        Assert.Equal((earth.R, earth.G, earth.B), (colours[0].R, colours[0].G, colours[0].B));
    }
}
