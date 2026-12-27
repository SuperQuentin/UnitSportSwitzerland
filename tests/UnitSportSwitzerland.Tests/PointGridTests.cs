using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The grid the stop lines find their edge through (#2844): never a point within reach missed, also ones added later and on a cell's border.</summary>
public class PointGridTests
{
    private const float Reach = 15f;

    [Fact]
    public void EveryPointWithinReachIsFound()
    {
        var rng = new Random(2844);
        var grid = new PointGrid(Reach + 1f);
        var points = new List<Vector3>();
        float At() => rng.Next(4) == 0 ? rng.Next(-12, 13) * 16f : (float)(rng.NextDouble() * 400 - 200);
        for (int round = 0; round < 40; round++)
        {
            for (int k = 0; k < 50; k++)
            {
                points.Add(new Vector3(At(), (float)rng.NextDouble() * 500f, At()));
                grid.Add(points[^1], points.Count - 1);
            }
            for (int k = 0; k < 20; k++)
            {
                var at = new Vector3(At(), 0f, At());
                var near = grid.Near(at);
                Assert.Equal(near.Count, near.Distinct().Count());
                for (int i = 0; i < points.Count; i++)
                    if (new Vector2(points[i].X - at.X, points[i].Z - at.Z).Length() <= Reach) Assert.Contains(i, near);
            }
        }
    }

    [Fact]
    public void FarPointsAreLeftOut()
    {
        var grid = new PointGrid(16f);
        for (int i = 0; i < 1000; i++) grid.Add(new Vector3(i * 10f, 0f, 0f), i);
        Assert.InRange(grid.Near(new Vector3(5000f, 0f, 0f)).Count, 3, 5);
        Assert.Empty(grid.Near(new Vector3(5000f, 0f, 100f)));
    }
}
