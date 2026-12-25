using Godot;
using UnitSport.Terrain.Earth;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The realistic styles' coarser ground (#2732, <see cref="LeafSimplify"/>): no crack, no hole lost, no vertex left further off than allowed.</summary>
public class LeafSimplifyTests
{
    private const int N = 65;

    private static Vector3[] Hills() => Lattice((i, j) => 6f * MathF.Sin(i * 0.11f) * MathF.Cos(j * 0.07f) + (i > 40 && j > 30 ? 0.9f * ((i * 7 + j * 3) % 5) : 0));

    private static Vector3[] Lattice(Func<int, int, float> height)
    {
        var pos = new Vector3[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++) pos[j * N + i] = new Vector3(i * 1.2f, height(i, j), -j * 1.2f);
        return pos;
    }

    private static bool[] Open(params int[] holes)
    {
        var open = new bool[N * N];
        for (int j = 0; j + 1 < N; j++)
            for (int i = 0; i + 1 < N; i++) open[j * N + i] = !holes.Contains(j * N + i);
        return open;
    }

    private static Dictionary<(int, int), int> Sides(int[] index)
    {
        var sides = new Dictionary<(int, int), int>();
        for (int t = 0; t < index.Length; t += 3)
            for (int k = 0; k < 3; k++)
            {
                var side = (index[t + k], index[t + (k + 1) % 3]);
                sides[side] = sides.GetValueOrDefault(side) + 1;
            }
        return sides;
    }

    private static double Area(int[] index)
    {
        double sum = 0;
        for (int t = 0; t < index.Length; t += 3)
        {
            var (ax, ay) = (index[t] % N, index[t] / N);
            var (bx, by) = (index[t + 1] % N, index[t + 1] / N);
            var (cx, cy) = (index[t + 2] % N, index[t + 2] / N);
            double own = ((bx - ax) * (cy - ay) - (by - ay) * (cx - ax)) / 2.0;
            Assert.True(own < 0, "every triangle faces up, as the leaf's own");
            sum -= own;
        }
        return sum;
    }

    [Theory]
    [InlineData(2, 0.1f)]
    [InlineData(4, 0.2f)]
    [InlineData(8, 0.4f)]
    public void Every_side_is_shared_but_the_outer_edge_and_the_holes(int cell, float tolerance)
    {
        int hole = 20 * N + 21;
        var index = LeafSimplify.Index(Hills(), Open(hole), N, cell, tolerance, null);
        Assert.Equal((N - 1) * (N - 1) - 1, Area(index), 6);
        int alone = 0;
        foreach (var ((a, b), count) in Sides(index))
        {
            Assert.Equal(1, count);
            if (Sides1(index).Contains((b, a))) continue;
            alone++;
            Assert.Equal(1, Math.Abs(a % N - b % N) + Math.Abs(a / N - b / N));   // one lattice step: the finest, whatever stands beside it
        }
        Assert.Equal(4 * (N - 1) + 4, alone);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<int[], HashSet<(int, int)>> Cache = new();
    private static HashSet<(int, int)> Sides1(int[] index) => Cache.GetValue(index, k => Sides(k).Keys.ToHashSet());

    [Fact]
    public void Flat_ground_takes_few_triangles_and_rough_ground_all()
    {
        var flat = LeafSimplify.Index(Lattice((_, _) => 3f), Open(), N, 8, 0.4f, null);
        Assert.True(flat.Length / 3 < (N - 1) * (N - 1) * 2 / 8, $"{flat.Length / 3} triangles");
        var rough = LeafSimplify.Index(Lattice((i, j) => (i * 7 + j * 5) % 3 * 4f), Open(), N, 8, 0.4f, null);
        Assert.Equal((N - 1) * (N - 1) * 2, rough.Length / 3);
    }

    [Fact]
    public void A_vertex_is_within_the_tolerance_of_what_is_drawn()
    {
        var pos = Hills();
        const float tolerance = 0.2f;
        var index = LeafSimplify.Index(pos, Open(), N, 4, tolerance, null);
        float worst = 0;
        for (int t = 0; t < index.Length; t += 3)
        {
            var a = pos[index[t]]; var b = pos[index[t + 1]]; var c = pos[index[t + 2]];
            float det = (b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z);
            foreach (var p in pos)
            {
                float v = ((p.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (p.Z - a.Z)) / det, w = ((b.X - a.X) * (p.Z - a.Z) - (p.X - a.X) * (b.Z - a.Z)) / det;
                if (v < -1e-4f || w < -1e-4f || v + w > 1.0001f) continue;
                worst = Math.Max(worst, Math.Abs(a.Y + (b.Y - a.Y) * v + (c.Y - a.Y) * w - p.Y));
            }
        }
        // a fan's middle is the ground's own point, up to the tolerance from its cell: at most twice
        Assert.InRange(worst, 0, tolerance * 2);
    }

    [Fact]
    public void The_edge_between_two_grounds_stays_where_it_is()
    {
        var pos = Lattice((_, _) => 0f);
        var normals = Enumerable.Repeat(Vector3.Up, N * N).ToArray();
        var colours = new Color[N * N];
        var cover = new byte[N * N];
        for (int k = 0; k < cover.Length; k++) cover[k] = (byte)(k % N > 21 ? 2 : 1);
        var index = LeafSimplify.Index(pos, Open(), N, 8, 0.4f, new(normals, colours, cover));
        for (int t = 0; t < index.Length; t += 3)
        {
            var of = new[] { index[t], index[t + 1], index[t + 2] };
            if (of.Select(k => cover[k]).Distinct().Count() > 1) Assert.All(of, k => Assert.InRange(k % N, 21, 22));
        }
    }
}
