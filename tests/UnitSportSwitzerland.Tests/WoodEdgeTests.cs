using System;
using UnitSport.Terrain;
using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The wood's edge of the realistic styles (#2732, <see cref="WoodEdge"/>).</summary>
public class WoodEdgeTests
{
    private const int N = 65;

    private static byte[] Cover(Func<int, int, CoverClass> at)
    {
        var cover = new byte[N * N];
        for (int k = 0; k < cover.Length; k++) cover[k] = (byte)at(k % N, k / N);
        return cover;
    }

    [Fact]
    public void TheShareRunsEvenlyFromWoodToMeadow()
    {
        var s = WoodEdge.Shares(Cover((i, _) => i < 32 ? CoverClass.Forest : CoverClass.Open), N)!;
        float At(int i) => s[32 * N + i];
        Assert.Equal(1f, At(31 - WoodEdge.Reach), 4);
        Assert.Equal(0f, At(32 + WoodEdge.Reach), 4);
        for (int i = 31 - WoodEdge.Reach; i < 32 + WoodEdge.Reach; i++) Assert.Equal(1f / (2 * WoodEdge.Reach + 1), At(i) - At(i + 1), 4);
    }

    [Fact]
    public void ALeafsBorderIsTheSameFromBothSides()
    {
        // two neighbours have the border column in common and know nothing of each other's other cells
        CoverClass Edge(int j) => j % 23 < 11 ? CoverClass.Forest : CoverClass.Open;
        var a = WoodEdge.Shares(Cover((i, j) => i == N - 1 ? Edge(j) : CoverClass.Forest), N)!;
        var b = WoodEdge.Shares(Cover((i, j) => i == 0 ? Edge(j) : CoverClass.Open), N)!;
        for (int j = 0; j < N; j++) Assert.Equal(a[j * N + N - 1], b[j * N], 5);
    }

    [Fact]
    public void ARoadKeepsItsColourAndIsNotCounted()
    {
        var s = WoodEdge.Shares(Cover((i, _) => i < 30 ? CoverClass.Forest : i < 34 ? CoverClass.TownPaving : CoverClass.Open), N)!;
        var road = CoverPalette.ColorFor(CoverClass.TownPaving, 500, 0.5f);
        Assert.Equal(road, WoodEdge.Blend(road, CoverClass.TownPaving, s[32 * N + 31], 500));
        Assert.Equal(1f, s[32 * N + 27], 4);
        Assert.Null(WoodEdge.Shares(Cover((_, _) => CoverClass.Forest), N));
        Assert.Null(WoodEdge.Shares(null, N));
    }

    [Fact]
    public void BothSidesMeetInOneColourAndKeepTheirPattern()
    {
        var wood = CoverPalette.ColorFor(CoverClass.Forest, 700, 0.5f) with { A = 0.25f };
        var open = CoverPalette.ColorFor(CoverClass.Open, 700, 0.5f);
        var a = WoodEdge.Blend(wood, CoverClass.Forest, 0.5f, 700);
        var b = WoodEdge.Blend(open, CoverClass.Open, 0.5f, 700);
        Assert.Equal(a.G, b.G, 5);
        Assert.Equal(a.R, b.R, 5);
        Assert.Equal(0.25f, a.A);
        Assert.Equal(wood, WoodEdge.Blend(wood, CoverClass.Forest, 1f, 700));
        Assert.Equal(open, WoodEdge.Blend(open, CoverClass.Open, 0f, 700));
    }
}
