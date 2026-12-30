using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3343: the wall and the railing along a road's edge over an underpass's trench, and the mouth's face under it.</summary>
public class MouthWorksTests
{
    private const float Floor = 397f, Street = 400f;

    /// <summary>A 6 m road runs east at 400 m (z 500). A path comes from the south at 397 m and goes under it by a bore from z 503.5 on.</summary>
    private static RoadTile Tile(params RoadSegment[] more) => new()
    {
        Id = new TileId(2500, 1118),
        Segments =
        [
            new RoadSegment { Class = RoadClass.Road, Width = 6f, Points = [460f, Street, 500f, 540f, Street, 500f] },
            new RoadSegment { Class = RoadClass.Path, Width = 2f, Points = [500f, Floor, 530f, 500f, Floor, 502.5f] },
            new RoadSegment { Class = RoadClass.Path, Width = 2f, Flags = RoadFlags.Tunnel, Points = [500f, Floor, 502.5f, 500f, Floor, 490f] },
            .. more,
        ],
    };

    private static readonly RoadMeshBuilder.TunnelPortal Portal = new(new(500, Floor, 503.5f), new(500, Floor, 502.5f), 1.5f, 2.5f);

    /// <summary>A trench 6 m wide south of the road, level ground at the street's height elsewhere.</summary>
    private static float Ground(float x, float z) => z > 503.2f && Math.Abs(x - 500) < 3 ? Floor : Street;

    private static MouthWorks Plan(RoadTile tile, Func<float, float, float>? ground = null, List<MouthWorks.Sample>? samples = null) =>
        MouthWorks.Plan(tile, [Portal], ground ?? Ground, (_, _) => Street, samples);

    [Fact]
    public void The_edge_over_the_trench_gets_a_railing_and_a_wall_and_the_rest_none()
    {
        var works = Plan(Tile());
        var rail = Assert.Single(works.Rails);
        Assert.Equal(LinearPropType.Fence, rail.Type);
        Assert.True((rail.Flags & PropFlags.Solid) != 0);
        for (int i = 0; i < rail.PointCount; i++)
        {
            Assert.InRange(rail.Points[i * 4 + 2], 503f, 503.3f);   // on the road's south edge
            Assert.InRange(rail.Points[i * 4], 495f, 505f);
        }
        float lo = Enumerable.Range(0, rail.PointCount).Min(i => rail.Points[i * 4]), hi = Enumerable.Range(0, rail.PointCount).Max(i => rail.Points[i * 4]);
        Assert.True(lo <= 497f && hi >= 503f, $"the railing runs {lo}..{hi}, the trench 497..503");
        Assert.Single(works.Walls);
    }

    [Fact]
    public void The_road_is_on_the_right_of_the_railing()
    {
        var p = Plan(Tile()).Rails[0].Points;
        Vector2 a = new(p[0], p[2]), b = new(p[4], p[6]), road = new(500, 500);
        Assert.True((b - a).Cross(road - a) > 0);   // X east, Z south: a positive turn is to the right
    }

    [Fact]
    public void The_wall_leaves_the_bore_open_and_reaches_the_ground_beside_it()
    {
        var wall = Plan(Tile()).Walls[0];
        foreach (var w in wall)
            if (Math.Abs(w.Outer.X - 500) <= 1.5f) Assert.True(w.Bottom >= Floor + 2.5f, $"the wall hangs to {w.Bottom} over the way through");
        Assert.Contains(wall, w => w.Bottom < Floor);
    }

    [Fact]
    public void The_face_ends_under_the_road()
    {
        var (_, top) = Assert.Single(Plan(Tile()).Faces);
        Assert.InRange(top, Floor + 2.5f, Street - 0.05f);
    }

    [Fact]
    public void Level_ground_and_a_gentle_bank_need_none()
    {
        Assert.Empty(Plan(Tile(), (_, _) => Street).Rails);
        Assert.Empty(Plan(Tile(), (_, z) => z > 503 ? Math.Max(Street - (z - 503) * 0.5f, Floor) : Street).Rails);
    }

    [Fact]
    public void A_footway_joining_the_road_over_the_trench_stays_open()
    {
        var works = Plan(Tile(new RoadSegment { Class = RoadClass.Path, Width = 2f, Points = [498f, Street, 503f, 498f, Street, 520f] }));
        Assert.DoesNotContain(works.Rails.SelectMany(r => Enumerable.Range(0, r.PointCount).Select(i => new Vector2(r.Points[i * 4], r.Points[i * 4 + 2]))),
            p => Math.Abs(p.X - 498) < 0.9f && p.Y < 503.5f);
    }

    [Fact]
    public void A_railing_that_stands_already_is_not_doubled()
    {
        var tile = Tile();
        tile.LinearProps.Add(new RoadLinearProp
        {
            Type = LinearPropType.Fence, Flags = PropFlags.Solid, Points = [540f, Street, 503.1f, 1f, 460f, Street, 503.1f, 1f],
        });
        Assert.Empty(Plan(tile).Rails);
    }

    [Fact]
    public void A_junctions_outline_is_guarded_too()
    {
        var tile = Tile();
        tile.Segments.RemoveAt(0);
        tile.Junctions.Add(new RoadJunction
        {
            Class = RoadClass.Road, Vertices = [490f, Street, 495f, 510f, Street, 495f, 510f, Street, 503f, 490f, Street, 503f], Indices = [0, 1, 2, 0, 2, 3],
        });
        var rail = Assert.Single(Plan(tile).Rails);
        for (int i = 0; i < rail.PointCount; i++) Assert.InRange(rail.Points[i * 4 + 2], 503f, 503.3f);
    }

    [Fact]
    public void Runs_close_short_gaps_but_never_over_a_way_through()
    {
        bool[] need = [false, true, true, false, true, true, false, false, false, true, false];
        Assert.Equal([(0, 6)], MouthWorks.Runs(need, new bool[need.Length]).Take(1));
        var way = new bool[need.Length];
        way[3] = true;
        Assert.DoesNotContain(MouthWorks.Runs(need, way), r => r.From <= 3 && r.To >= 3);
    }

    /// <summary>A lattice of 1.2 m squares turned against the road, raised over the bore from the mouth's end on, its holes by the build's rule (#3515).</summary>
    private static (float[] V, int N, HashSet<int> Holes) Lattice(float turnDeg)
    {
        const int N = 33;
        const float S = 1.2f, Middle = 16.058f;   // at 45 degrees a square is centred 0.75 m before the mouth, its corner 0.1 m past it
        float c = MathF.Cos(turnDeg * MathF.PI / 180), s = MathF.Sin(turnDeg * MathF.PI / 180);
        (float X, float Z) At(float i, float j) => (500 + ((i - Middle) * c - (j - Middle) * s) * S, 502.5f + ((i - Middle) * s + (j - Middle) * c) * S);
        var v = new float[N * N * 3];
        var holes = new HashSet<int>();
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                var (x, z) = At(i, j);
                (v[(j * N + i) * 3], v[(j * N + i) * 3 + 2]) = (x, z);
                v[(j * N + i) * 3 + 1] = z <= 502.5f && Math.Abs(x - 500) <= 2.5f ? Floor + 2.8f : z > 502.5f && Math.Abs(x - 500) < 3 ? Floor : Street;
                if (i + 1 >= N || j + 1 >= N) continue;
                var (mx, mz) = At(i + 0.5f, j + 0.5f);
                if (RoadTunnels.InMouth(502.5 - mz, mx - 500, 1.5, S)) holes.Add(i + (j << 5));
            }
        return (v, N, holes);
    }

    [Theory]
    [InlineData(0f)]
    [InlineData(20f)]
    [InlineData(45f)]
    [InlineData(70f)]
    public void No_ground_stands_in_the_opening(float turn)
    {
        var tile = Tile();
        var (v, n, holes) = Lattice(turn);
        var works = Plan(tile);
        works.Open(tile, v, n, 0, holes);
        Assert.Empty(MouthWorks.InOpening(tile, Portal, v, n, 0, [.. holes, .. works.Opened], steps: 20));
        Assert.True(works.Opened.Count < 12, $"{works.Opened.Count} squares");
        Assert.DoesNotContain(works.Opened, holes.Contains);
        if (turn != 45f) return;
        Assert.NotEmpty(works.Opened);
        // a floor at the road's level before the mouth, as wide as the squares that went
        var floor = Assert.Single(works.Floors);
        Assert.True(floor[0].Left.Z > 502.6f);
        Assert.All(floor, f => Assert.InRange(f.Left.Y, Floor - 0.05f, Floor));
    }
}
