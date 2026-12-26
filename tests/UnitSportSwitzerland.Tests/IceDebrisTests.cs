using UnitSport.Terrain;
using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The bare stones on and beside a glacier (#2732, <see cref="IceDebris"/>).</summary>
public class IceDebrisTests
{
    [Fact]
    public void StonesByTheIceAreBareAndFartherOnesAsMapped()
    {
        const int n = 301;
        var cover = new byte[n * n];
        for (int k = 0; k < cover.Length; k++) cover[k] = (byte)(k % n < 100 ? CoverClass.Glacier : CoverClass.Scree);
        var d = IceDebris.Distances(cover, n)!;
        float At(int i) => IceDebris.Of(CoverClass.Scree, d[150 * n + i]);
        Assert.Equal(3, d[150 * n + 100]);
        Assert.Equal(1f, At(100 + IceDebris.Bare - 2));
        Assert.InRange(At(165), 0.3f, 0.7f);
        Assert.Equal(0f, At(99 + IceDebris.Reach));
        Assert.Equal(0f, IceDebris.Of(CoverClass.Forest, 3));
        Assert.Equal(1f, IceDebris.Of(CoverClass.Rock, 3));
        Assert.Equal(0f, IceDebris.Of(CoverClass.Water, 3));
        Assert.Null(IceDebris.Distances(new byte[n * n], n));
        Assert.Null(IceDebris.Distances(null, n));
    }

    [Fact]
    public void NoCoverHasTheMarksRed()
    {
        foreach (var c in System.Enum.GetValues<CoverClass>())
            foreach (float alt in new[] { 400f, 1800f, 2300f, 2700f })
            {
                var p = CoverPalette.ColorFor(c, alt, 0.5f);
                // the shader's test begins at 0.040, and only for stone: dry ground (red over blue from 0.19) and what is bluer than
                // red by 0.12, as a test world's purple border, are taken out before it
                if (p.R - p.B is > -0.12f and < 0.19f) Assert.True(p.R - p.G <= 0.0401f, $"{c} at {alt}: {p}");
            }
        Assert.True(IceDebris.Mark.R - IceDebris.Mark.G > 0.055f && IceDebris.Mark.R - IceDebris.Mark.B < 0.09f);
    }
}
