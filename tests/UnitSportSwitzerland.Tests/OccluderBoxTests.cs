using Godot;
using UnitSport.Interiors;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// Which buildings hide what is behind them, and with what box (#553, #2342): only one that stands in all of its plan box. The convention's
/// hotel, of diagonal wings, hid its own front door and the letters of its sign, its box standing 2.7 m before that wall.
/// </summary>
public class OccluderBoxTests
{
    /// <summary>Blocks under one solid's triangles: walls, a roof and a floor each, as swissBUILDINGS3D closes its solids.</summary>
    private static Building Solid(params (Vector2 A, Vector2 B, Vector2 C, Vector2 D, float H)[] blocks)
    {
        var tris = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) => tris.AddRange(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z });
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
        float top = 0;
        foreach (var (a, b, c, d, h) in blocks)
        {
            Vector3 V(Vector2 p, float y) => new(p.X, y, p.Y);
            var ring = new[] { a, b, c, d };
            for (int i = 0; i < 4; i++) Quad(V(ring[i], 0), V(ring[(i + 1) % 4], 0), V(ring[(i + 1) % 4], h), V(ring[i], h));
            Quad(V(a, h), V(b, h), V(c, h), V(d, h));
            Quad(V(a, 0), V(d, 0), V(c, 0), V(b, 0));
            top = Math.Max(top, h);
        }
        return new Building { Kind = BuildingKind.Commercial, MinY = 0, MaxY = top, Triangles = tris.ToArray() };
    }

    private static (Vector2, Vector2, Vector2, Vector2, float) Block(float x0, float z0, float x1, float z1, float h = 12) =>
        (new(x0, z0), new(x1, z0), new(x1, z1), new(x0, z1), h);

    private static (Vector2 Center, float HalfW, float HalfD, float Bottom, float Top)? Of(Building b) => OccluderBox.Of(b, PlanBox.Of(b)!.Value);

    /// <summary>Every spot of the box is inside one of the blocks, <paramref name="clear"/> m or more from its walls or under the next block, and no higher than it.</summary>
    private static void Inside(Building b, (Vector2 A, Vector2 B, Vector2 C, Vector2 D, float H)[] blocks, float clear = 0.2f)
    {
        var plan = PlanBox.Of(b)!.Value;
        var (c, w, d, _, top) = Of(b)!.Value;
        for (float u = -w - clear; u <= w + clear; u += 0.2f)
            for (float v = -d - clear; v <= d + clear; v += 0.2f)
            {
                var p = c + plan.AxisU * u + plan.AxisV * v;
                Assert.True(blocks.Any(k => k.H >= top && Geometry2D(p, k)), $"({p.X:F1}, {p.Y:F1}) up to {top:F1} is in the open");
            }
    }

    private static bool Geometry2D(Vector2 p, (Vector2 A, Vector2 B, Vector2 C, Vector2 D, float H) k)
    {
        var ring = new[] { k.A, k.B, k.C, k.D };
        int sign = 0;
        for (int i = 0; i < 4; i++)
        {
            float s = (ring[(i + 1) % 4] - ring[i]).Cross(p - ring[i]);
            if (Math.Abs(s) < 1e-3f) continue;
            if (sign == 0) sign = Math.Sign(s);
            else if (sign != Math.Sign(s)) return false;
        }
        return true;
    }

    [Fact]
    public void A_plain_block_hides_with_its_box_half_a_metre_inside_its_walls()
    {
        var (c, w, d, bottom, top) = Of(Solid(Block(0, 0, 30, 14)))!.Value;
        Assert.Equal(14.5f, Math.Max(w, d), 2);
        Assert.Equal(6.5f, Math.Min(w, d), 2);
        Assert.Equal(0.5f, bottom, 2);
        Assert.Equal(11.5f, top, 2);
        Assert.Equal(0, c.DistanceTo(new Vector2(15, 7)), 2);
    }

    [Fact]
    public void A_gabled_house_turned_against_the_axes_hides_to_its_eave()
    {
        // two roof faces meeting in the ridge, over walls at 6 m
        var tris = new List<float>();
        Vector3 R(float x, float y, float z) => new Vector3(x, y, z).Rotated(Vector3.Up, 0.6f) + new Vector3(400, 0, 300);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            foreach (var p in new[] { a, b, c, a, c, d }) tris.AddRange(new[] { p.X, p.Y, p.Z });
        }
        foreach (var (x0, z0, x1, z1) in new[] { (-6f, -4f, 6f, -4f), (6f, -4f, 6f, 4f), (6f, 4f, -6f, 4f), (-6f, 4f, -6f, -4f) })
            Quad(R(x0, 0, z0), R(x1, 0, z1), R(x1, 6, z1), R(x0, 6, z0));
        Quad(R(-6, 6, -4), R(6, 6, -4), R(6, 9, 0), R(-6, 9, 0));
        Quad(R(-6, 9, 0), R(6, 9, 0), R(6, 6, 4), R(-6, 6, 4));
        var box = Of(new Building { Kind = BuildingKind.House, MinY = 0, MaxY = 9, Triangles = tris.ToArray() })!.Value;
        Assert.Equal(5.5f, box.Top, 2);
        Assert.Equal(9f, box.HalfW + box.HalfD, 1);
    }

    public static TheoryData<string> Shapes => new() { "L", "wings", "notch", "annex", "courtyard" };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_building_that_does_not_fill_its_box_hides_only_with_what_is_inside_it(string shape)
    {
        var blocks = shape switch
        {
            // floor and roof together are 128 % of its box: it passed for full
            "L" => new[] { Block(0, 0, 50, 20), Block(0, 20, 20, 50) },
            // a bar and a diagonal one across its end, as the hotel's
            "wings" => new[] { Block(0, 0, 40, 30), (new Vector2(40, 0), new Vector2(70, 25), new Vector2(60, 40), new Vector2(30, 20), 12f) },
            // 94 % full; the entrance stands back 4 m from the street over 6 m
            "notch" => new[] { Block(0, 4, 20, 20), Block(0, 0, 7, 4), Block(13, 0, 20, 4) },
            "annex" => new[] { Block(0, 0, 24, 12, 15), Block(24, 0, 28, 12, 3) },
            _ => new[] { Block(0, 0, 40, 10), Block(0, 30, 40, 40), Block(0, 10, 10, 30), Block(30, 10, 40, 30) },
        };
        var b = Solid(blocks);
        Assert.NotNull(Of(b));
        Inside(b, blocks);
    }

    [Fact]
    public void A_shed_hides_nothing() => Assert.Null(Of(Solid(Block(0, 0, 3, 3, 2.5f))));
}
