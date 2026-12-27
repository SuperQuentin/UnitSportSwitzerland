using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A Swiss bathing ground is lawn and beach, a basin elsewhere stays a basin (#2732, <see cref="BathingGround"/>).</summary>
public class BathingGroundTests
{
    private const int N = 65;

    private static byte[] Shore()
    {
        var c = new byte[N * N];
        for (int k = 0; k < c.Length; k++) c[k] = (byte)(k % N < 20 ? CoverClass.Water : k % N < 50 ? CoverClass.Pool : CoverClass.Forest);
        return c;
    }

    [Fact]
    public void ALidoIsLawnWithGravelAtTheWater()
    {
        var cover = Shore();
        var d = BathingGround.Dress(cover, N, RulesProfileId.Switzerland)!;
        CoverClass At(int i) => (CoverClass)d[30 * N + i];
        Assert.Equal(CoverClass.Water, At(19));
        Assert.Equal(CoverClass.Gravel, At(20));
        Assert.Equal(CoverClass.Gravel, At(19 + BathingGround.Beach));
        Assert.Equal(CoverClass.Park, At(20 + BathingGround.Beach));
        Assert.Equal(CoverClass.Park, At(49));
        Assert.Equal(CoverClass.Forest, At(50));
        Assert.Equal((byte)CoverClass.Pool, cover[30 * N + 25]);   // the leaf's own cover is not touched
    }

    [Fact]
    public void ABasinFromOsmStaysAndOtherLeavesAreNotCopied()
    {
        var cover = Shore();
        Assert.Same(cover, BathingGround.Dress(cover, N, RulesProfileId.Ontario));
        var none = new byte[N * N];
        Assert.Same(none, BathingGround.Dress(none, N, RulesProfileId.Switzerland));
        Assert.Null(BathingGround.Dress(null, N, RulesProfileId.Switzerland));
    }
}
