using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>A lawn meets paving in a line, other edges fade as before, and two leaves agree on their shared edge (#3454).</summary>
public class CoverEdgesTests
{
    private static byte B(CoverClass c) => (byte)c;

    [Theory]
    // paving against a lawn: a line
    [InlineData(CoverClass.TownPaving, CoverClass.Open, true)]
    [InlineData(CoverClass.PavedArea, CoverClass.Park, true)]
    [InlineData(CoverClass.ParkingPublic, CoverClass.Allotment, true)]
    [InlineData(CoverClass.ParkingPrivate, CoverClass.Cemetery, true)]
    [InlineData(CoverClass.RestArea, CoverClass.Open, true)]
    [InlineData(CoverClass.ParkingPaved, CoverClass.Open, true)]
    [InlineData(CoverClass.Open, CoverClass.TownPaving, true)]
    // paving against gravel, a field, forest floor, rock or water: the fade
    [InlineData(CoverClass.TownPaving, CoverClass.Gravel, false)]
    [InlineData(CoverClass.TownPaving, CoverClass.Orchard, false)]
    [InlineData(CoverClass.TownPaving, CoverClass.Vineyard, false)]
    [InlineData(CoverClass.TownPaving, CoverClass.Forest, false)]
    [InlineData(CoverClass.PavedArea, CoverClass.Rock, false)]
    [InlineData(CoverClass.PavedArea, CoverClass.Scree, false)]
    [InlineData(CoverClass.TownPaving, CoverClass.Water, false)]
    // neither paving: the fade
    [InlineData(CoverClass.Open, CoverClass.Forest, false)]
    [InlineData(CoverClass.Park, CoverClass.Open, false)]
    [InlineData(CoverClass.TownPaving, CoverClass.PavedArea, false)]
    public void TheTableDecidesWhichEdgesAreLines(CoverClass a, CoverClass b, bool hard) =>
        Assert.Equal(hard, CoverEdges.Hard(B(a), B(b)));

    [Fact]
    public void ALawnAndItsPavingKeepTheirOwnColours()
    {
        // left half paving, right half grass: no vertex on either side is mixed, so the edge is one cell wide
        const int n = 6;
        var cover = new byte[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
                cover[j * n + i] = i < 3 ? B(CoverClass.TownPaving) : B(CoverClass.Open);
        var paving = CoverPalette.ColorFor(CoverClass.TownPaving, 500f, 0.5f);
        var grass = CoverPalette.ColorFor(CoverClass.Open, 500f, 0.5f);
        for (int j = 0; j < n; j++)
        {
            Assert.Equal(paving, CoverEdges.ColourAt(cover, n, 2, j, 500f, even: true));
            Assert.Equal(grass, CoverEdges.ColourAt(cover, n, 3, j, 500f, even: true));
        }
    }

    [Fact]
    public void PavingBesideGravelStillFades()
    {
        const int n = 5;
        var cover = new byte[n * n];
        for (int k = 0; k < cover.Length; k++) cover[k] = k % n < 2 ? B(CoverClass.TownPaving) : B(CoverClass.Gravel);
        var paving = CoverPalette.ColorFor(CoverClass.TownPaving, 500f, 0.5f);
        Assert.NotEqual(paving, CoverEdges.ColourAt(cover, n, 1, 2, 500f, even: true));
    }

    [Fact]
    public void TwoLeavesAgreeOnTheirSharedEdge()
    {
        // one raster cut into two leaves that share column 8: each leaf colours the shared column itself
        const int n = 9, w = 2 * n - 1;
        var all = new byte[w * n];
        var rng = new System.Random(3454);
        byte[] classes = [B(CoverClass.TownPaving), B(CoverClass.Open), B(CoverClass.Park), B(CoverClass.Gravel), B(CoverClass.Forest)];
        for (int k = 0; k < all.Length; k++) all[k] = classes[rng.Next(classes.Length)];
        byte[] Leaf(int c0)
        {
            var leaf = new byte[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) leaf[j * n + i] = all[j * w + c0 + i];
            return leaf;
        }
        var west = Leaf(0);
        var east = Leaf(n - 1);
        for (int j = 0; j < n; j++)
            Assert.Equal(CoverEdges.ColourAt(west, n, n - 1, j, 500f, even: true), CoverEdges.ColourAt(east, n, 0, j, 500f, even: true));
    }
}
