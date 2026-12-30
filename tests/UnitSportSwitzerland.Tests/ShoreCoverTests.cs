using System;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The Water cover standing dry above its still water takes its bank's class (#3551, tools/TerrainFormat/ShoreCover.cs):
/// what is under the water or within the tolerance stays water, a pool's is left, the class is the nearest dry one the
/// ground may take, a bank with none is gravel or rock by its slope, and two leaves agree on the vertices they share.
/// </summary>
public class ShoreCoverTests
{
    private const int Bits = 3;
    private static readonly int N = (1 << Bits) + 1, Ws = CubeWater.SideFor(Bits);
    private const float Cell = 1.2f, Lake = 372f;

    /// <summary>A leaf of water at <see cref="Lake"/> with its bed 2 m down, the given columns dry meadow at the lake's height + 1 m.</summary>
    private static (byte[] Cover, float[] Heights, CubeWater Water) Leaf(int dryFrom)
    {
        var cover = new byte[N * N];
        var heights = new float[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = j * N + i;
                bool dry = i >= dryFrom;
                cover[k] = (byte)(dry ? CoverClass.Open : CoverClass.Water);
                heights[k] = dry ? Lake + 1f : Lake - 2f;
            }
        var water = CubeWater.Dry(Bits);
        for (int r = 0; r < Ws; r++)
            for (int c = 0; c < Ws; c++)
                if (2 * c < dryFrom) water.Level[r * Ws + c] = Lake;
        return (cover, heights, water);
    }

    [Fact]
    public void Under_the_water_nothing_changes()
    {
        var (cover, heights, water) = Leaf(6);
        Assert.Null(ShoreCover.Dried(cover, heights, water, Bits, Cell));
    }

    [Fact]
    public void A_bank_vertex_above_its_water_takes_the_meadow_beside_it()
    {
        var (cover, heights, water) = Leaf(6);
        // the bank: column 5 is Water cover, 0.6 m over the lake beside it (RefineWet's dried bank)
        for (int j = 0; j < N; j++) heights[j * N + 5] = Lake + 0.6f;
        var count = new ShoreCount();
        var dried = ShoreCover.Dried(cover, heights, water, Bits, Cell, count);
        Assert.NotNull(dried);
        for (int j = 1; j < N - 1; j++) Assert.Equal((byte)CoverClass.Open, dried![j * N + 5]);
        // the water itself and the lake's bed stay water
        for (int j = 0; j < N; j++)
            for (int i = 0; i < 5; i++) Assert.Equal((byte)CoverClass.Water, dried![j * N + i]);
        Assert.True(count.Dried >= N - 2);
    }

    [Fact]
    public void Within_the_tolerance_it_stays_water()
    {
        var (cover, heights, water) = Leaf(6);
        for (int j = 0; j < N; j++) heights[j * N + 5] = Lake + ShoreCover.Tolerance - 0.01f;
        Assert.Null(ShoreCover.Dried(cover, heights, water, Bits, Cell));
    }

    [Fact]
    public void A_pool_is_left_as_it_is()
    {
        var (cover, heights, water) = Leaf(6);
        for (int j = 0; j < N; j++) { heights[j * N + 5] = Lake + 0.6f; cover[j * N + 6] = (byte)CoverClass.Pool; }
        Assert.Null(ShoreCover.Dried(cover, heights, water, Bits, Cell));
    }

    [Fact]
    public void Beside_a_road_it_is_gravel_on_a_gentle_bank_and_rock_on_a_steep_one()
    {
        var (cover, heights, water) = Leaf(6);
        for (int j = 0; j < N; j++)
            for (int i = 6; i < N; i++) cover[j * N + i] = (byte)CoverClass.PavedArea;
        // a beach: the water's edge at the lake's height, the bank 0.6 m up a cell further, the road 1.2 m (1:4)
        for (int j = 0; j < N; j++) (heights[j * N + 4], heights[j * N + 5], heights[j * N + 6]) = (Lake, Lake + 0.6f, Lake + 1.2f);
        var gentle = ShoreCover.Dried(cover, heights, water, Bits, Cell)!;
        Assert.Equal((byte)CoverClass.Gravel, gentle[4 * N + 5]);
        // a quay: the road 4 m up
        for (int j = 0; j < N; j++) heights[j * N + 6] = Lake + 4f;
        var steep = ShoreCover.Dried(cover, heights, water, Bits, Cell)!;
        Assert.Equal((byte)CoverClass.Rock, steep[4 * N + 5]);
    }

    [Fact]
    public void A_vertex_with_no_still_water_near_is_left()
    {
        var (cover, heights, water) = Leaf(6);
        Array.Fill(water.Level, float.NaN);
        for (int j = 0; j < N; j++) heights[j * N + 5] = Lake + 0.6f;
        var count = new ShoreCount();
        Assert.Null(ShoreCover.Dried(cover, heights, water, Bits, Cell, count));
        Assert.True(count.NoLevel > 0);
    }

    [Fact]
    public void Two_leaves_agree_on_their_shared_edge()
    {
        // a shore across two leaves side by side, A's last column B's first: random banks, levels and dry classes
        var rng = new Random(3551);
        int gw = 2 * N - 1, gws = 2 * Ws - 1;
        var gCover = new byte[gw * N];
        var gHeights = new float[gw * N];
        var gLevel = new float[gws * Ws];
        byte[] classes = [(byte)CoverClass.Water, (byte)CoverClass.Water, (byte)CoverClass.Open, (byte)CoverClass.Forest,
            (byte)CoverClass.PavedArea, (byte)CoverClass.Wetland];
        for (int k = 0; k < gCover.Length; k++)
        {
            gCover[k] = classes[rng.Next(classes.Length)];
            gHeights[k] = Lake + (float)(rng.NextDouble() * 1.2 - 0.6);
        }
        for (int k = 0; k < gLevel.Length; k++) gLevel[k] = rng.Next(4) == 0 ? float.NaN : Lake + (float)(rng.NextDouble() * 0.2 - 0.1);
        // the shared column a bank: Water cover every other vertex, half a metre over the lake
        for (int j = 0; j < N; j += 2) (gCover[j * gw + N - 1], gHeights[j * gw + N - 1]) = ((byte)CoverClass.Water, Lake + 0.5f);
        (byte[] C, float[] H, CubeWater W) Slice(int i0)
        {
            var c = new byte[N * N];
            var h = new float[N * N];
            var w = CubeWater.Dry(Bits);
            for (int j = 0; j < N; j++)
                for (int i = 0; i < N; i++) (c[j * N + i], h[j * N + i]) = (gCover[j * gw + i0 + i], gHeights[j * gw + i0 + i]);
            for (int r = 0; r < Ws; r++)
                for (int s = 0; s < Ws; s++) w.Level[r * Ws + s] = gLevel[r * gws + i0 / 2 + s];
            return (c, h, w);
        }
        var a = Slice(0);
        var b = Slice(N - 1);
        var da = ShoreCover.Dried(a.C, a.H, a.W, Bits, Cell) ?? a.C;
        var db = ShoreCover.Dried(b.C, b.H, b.W, Bits, Cell) ?? b.C;
        int changed = 0;
        for (int j = 0; j < N; j++)
        {
            Assert.Equal(da[j * N + N - 1], db[j * N]);
            if (da[j * N + N - 1] != a.C[j * N + N - 1]) changed++;
        }
        Assert.True(changed > 0, "the shared edge should have a dried vertex to compare");
    }
}
