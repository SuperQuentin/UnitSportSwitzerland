using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Construction;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3515: the ground before a wall taken down to the road at its foot.</summary>
public class GroundDropTests
{
    private const int N = 30;
    private const float S = 1.2f;

    /// <summary>Ground at any angle to the wall: 4 m up behind z 18, falling in bumps to 0 at z 24, a road's level.</summary>
    private static (Vector3[] V, int[] Ix) Ground(float turn = 0.4f)
    {
        var v = new Vector3[N * N];
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                var p = new Vector2((i - N / 2f) * S, (j - N / 2f) * S).Rotated(turn) + new Vector2(18, 18);
                v[j * N + i] = new Vector3(p.X, Math.Clamp((24 - p.Y) * 0.7f + ((i * 7 + j * 3) % 5) * 0.25f, 0, 4), p.Y);
            }
        var ix = new List<int>();
        for (int j = 0; j + 1 < N; j++)
            for (int i = 0; i + 1 < N; i++)
            {
                int a = j * N + i, b = a + 1, c = a + N, d = c + 1;
                ix.AddRange([a, b, d, a, d, c]);
            }
        return (v, [.. ix]);
    }

    /// <summary>A bent wall round z 19, the road's edge 3.5 m before it.</summary>
    private static GroundDrop Wall()
    {
        Vector2[] line = [new(10, 19), new(13, 19), new(16, 19.4f), new(19, 20.2f), new(22, 20.2f), new(25, 19.5f)];
        return new GroundDrop(line, [.. line.Select((_, k) => new Vector2(-0.05f * k + 0.1f, 1).Normalized())], [.. line.Select(_ => 0.2f)], [.. line.Select(_ => 3.5f)]);
    }

    private static List<Vector3> Soup(Vector3[] v, int[] ix) => [.. ix.Select(k => v[k])];

    [Theory]
    [InlineData(0f)]
    [InlineData(0.4f)]
    [InlineData(0.785f)]
    public void Nothing_stands_before_the_wall_and_no_hole_opens(float turn)
    {
        var (v, ix) = Ground(turn);
        var d = Wall();
        PitTerrain.MeshProfile before = new(Soup(v, ix)), after = new(PitTerrain.DropFaces(Soup(v, ix), [d]));
        int stood = 0;
        for (int k = 0; k + 1 < d.Line.Length; k++)
            for (float s = 0.02f; s < 0.999f; s += 0.0699f)
                for (float o = 0.02f; o < 5.4f; o += 0.13f)
                {
                    var p = d.Line[k].Lerp(d.Line[k + 1], s) + d.Out[k].Lerp(d.Out[k + 1], s) * o;
                    float bound = 0.2f + Math.Max(0, o - 3.5f) * GroundDrop.Rise, was = before.At(p), now = after.At(p);
                    if (was > bound + 0.3f) stood++;
                    Assert.False(float.IsNaN(now), $"a hole at {p}");
                    Assert.True(now <= bound + 0.12f, $"{now} over {bound} at {p}");
                    Assert.True(now <= was + 0.05f, $"raised from {was} to {now} at {p}");
                }
        Assert.True(stood > 100);
        // and where two stretches meet
        for (int k = 1; k + 1 < d.Line.Length; k++)
            for (float o = 0.02f; o < 5.4f; o += 0.05f)
                Assert.InRange(after.At(d.Line[k] + d.Out[k] * o), -0.1f, 0.32f + Math.Max(0, o - 3.5f) * GroundDrop.Rise);
    }

    [Fact]
    public void The_ground_behind_the_wall_and_beside_it_stays()
    {
        var (v, ix) = Ground();
        PitTerrain.MeshProfile before = new(Soup(v, ix)), after = new(PitTerrain.DropFaces(Soup(v, ix), [Wall()]));
        for (float x = 5; x < 30; x += 0.37f)
            foreach (float z in new[] { 10f, 14f, 17f, 18.8f, 27f })
                Assert.Equal(before.At(new(x, z)), after.At(new(x, z)), 0.03f);
        foreach (float x in new[] { 6f, 9.5f, 25.8f, 29f }) Assert.Equal(before.At(new(x, 21)), after.At(new(x, 21)), 0.03f);
    }

    [Fact]
    public void The_same_area_lies_after_the_cut_and_the_old_vertices_stay_first()
    {
        var (v, ix) = Ground();
        var up = new Vector3[v.Length];
        Array.Fill(up, Vector3.Up);
        var (nv, nc, nn, ni) = PitTerrain.DropMesh(v, new Color[v.Length], up, ix, [Wall()]);
        Assert.Equal(v, nv[..v.Length]);
        Assert.Equal((nv.Length, nv.Length), (nc.Length, nn.Length));
        Assert.Equal(Plan(v, ix), Plan(nv, ni), 0.02);
        static double Plan(Vector3[] p, int[] i)
        {
            double sum = 0;
            for (int t = 0; t < i.Length; t += 3)
            {
                Vector3 a = p[i[t]], b = p[i[t + 1]], c = p[i[t + 2]];
                double turn = ((double)b.X - a.X) * ((double)c.Z - a.Z) - ((double)b.Z - a.Z) * ((double)c.X - a.X);
                Assert.True(turn > -1e-3, "a triangle was turned over");
                sum += turn / 2;
            }
            return sum;
        }
    }

    [Fact]
    public void Ground_already_low_is_left_as_it_was()
    {
        var (v, ix) = Ground();
        var d = Wall() with { Level = [.. Enumerable.Repeat(9f, 6)] };
        var (nv, _, _, ni) = PitTerrain.DropMesh(v, new Color[v.Length], new Vector3[v.Length], ix, [d]);
        Assert.Same(v, nv);
        Assert.Same(ix, ni);
    }

    /// <summary>A trench road runs north (z falling) at 397 m, a street 4.5 m east of it 3 m higher, both to the mouth at z 502.5.</summary>
    private static (MouthWorks Works, RoadTile Tile) Trench()
    {
        var tile = new RoadTile
        {
            Id = new TileId(2500, 1118),
            Segments =
            [
                new RoadSegment { Class = RoadClass.Minor, Width = 4f, Points = [500f, 397f, 530f, 500f, 397f, 502.5f] },
                new RoadSegment { Class = RoadClass.Minor, Width = 4f, Flags = RoadFlags.Tunnel, Points = [500f, 397f, 502.5f, 500f, 397f, 480f] },
                new RoadSegment { Class = RoadClass.Minor, Width = 4f, Points = [506.5f, 400f, 530f, 506.5f, 400f, 480f] },
            ],
        };
        var portal = new RoadMeshBuilder.TunnelPortal(new(500, 397, 503.5f), new(500, 397, 502.5f), 2.5f, 3f);
        return (MouthWorks.Plan(tile, [portal], (x, z) => z > 503 && x < 504.4f ? 397.3f : 400f, (_, _) => 400f), tile);
    }

    [Fact]
    public void A_mouths_wall_has_the_ground_taken_down_to_the_road_before_it()
    {
        var (works, tile) = Trench();
        works.PlanDrops(tile, null);
        var d = Assert.Single(works.Drops);
        Assert.All(d.Level, y => Assert.Equal(397f, y, 0.01f));
        Assert.All(d.Out, o => Assert.True(o.X < -0.9f));
        Assert.All(d.Flat, f => Assert.InRange(f, 1.5f, 2.6f));   // from the wall at about x 504.3 to the road's edge at 502
        Assert.All(works.Walls.SelectMany(w => w).Where(p => p.Outer.Y > 504), p => Assert.True(p.Bottom < 397f));
    }

    [Fact]
    public void Nothing_is_taken_down_at_a_leafs_edge()
    {
        var (works, tile) = Trench();
        works.PlanDrops(tile, [new(0, 0), new(505, 0), new(505, 1000), new(0, 1000)]);
        Assert.Empty(works.Drops);
    }
}
