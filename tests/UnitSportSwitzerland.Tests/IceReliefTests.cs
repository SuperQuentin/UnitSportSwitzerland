using System;
using Godot;
using UnitSport.Terrain.Earth;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A glacier's moraines and crevasses told apart by its heights (#2732, <see cref="IceRelief"/>).</summary>
public class IceReliefTests
{
    private const int N = 257;

    // ice falling to the east by 6 %, on a lattice turned and leaning against the frame, as a leaf's is
    private static (Vector3[] Pos, byte[] Cover) Glacier(Func<double, double, double> relief)
    {
        var pos = new Vector3[N * N];
        var cover = new byte[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                double x = i * 1.2 + j * 0.25 - 180, z = j * 1.15 + i * 0.1 - 160;
                pos[j * N + i] = new Vector3((float)x, (float)(2000 - x * 0.06 + relief(x, z)), (float)z);
                cover[j * N + i] = (byte)CoverClass.Glacier;
            }
        return (pos, cover);
    }

    private static Vector2 At(Vector3[] pos, Vector2[] r, double x, double z)
    {
        int best = 0;
        double near = double.MaxValue;
        for (int k = 0; k < pos.Length; k++)
        {
            double d = (pos[k].X - x) * (pos[k].X - x) + (pos[k].Z - z) * (pos[k].Z - z);
            if (d < near) (near, best) = (d, k);
        }
        return r[best];
    }

    [Fact]
    public void ARidgeDownTheIceIsAMoraine()
    {
        var (pos, cover) = Glacier((x, z) => 4 * Math.Exp(-z * z / 200));
        var r = IceRelief.Of(pos, cover, N)!;
        var on = At(pos, r, 0, 0);
        Assert.InRange(on.X, 1.5f, 4f);
        Assert.InRange(on.Y, -0.5f, 0.5f);
        Assert.True(At(pos, r, 0, 30).X < 0.3f);
    }

    [Fact]
    public void WavesAcrossTheIceAreCrevasses()
    {
        var (pos, cover) = Glacier((x, z) => 2 * Math.Cos(x * 2 * Math.PI / 24));
        var r = IceRelief.Of(pos, cover, N)!;
        var on = At(pos, r, 0, 0);
        Assert.InRange(on.X, -0.6f, 0.6f);
        Assert.True(on.Y > 0.8f, $"{on}");
        Assert.True(At(pos, r, 12, 0).Y < -0.8f);
    }

    [Fact]
    public void PlainIceHasNoneAndHolesInTheDataDoNotSpread()
    {
        var (pos, cover) = Glacier((_, _) => 0);
        pos[100 * N + 100] = new Vector3(float.NaN, float.NaN, float.NaN);
        cover[5] = (byte)CoverClass.Rock;
        foreach (var v in IceRelief.Of(pos, cover, N)!) Assert.True(v.IsFinite() && v.Length() < 0.05f, $"{v}");
        Assert.Null(IceRelief.Of(pos, new byte[N * N], N));
        Assert.Null(IceRelief.Of(pos, null, N));
    }
}
