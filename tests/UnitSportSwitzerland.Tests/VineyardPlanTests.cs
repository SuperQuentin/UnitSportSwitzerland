using Godot;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Vineyard;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The vineyards' plan (#2530): terrace walls traced off a lattice's risers, vine rows along the contour, steps up steep paths.
/// Synthetic tiles: a slope falling to the south (+z) in terraces 8 m deep, each riser a metre wide and 2 m high.
/// </summary>
public class VineyardPlanTests
{
    private const int S = ChunkFormat.GridSize;
    private static readonly TileId Id = new(2546, 1149);
    private const float Tread = 8f, Riser = 1f, Drop = 2f, TreadFall = 0.15f;

    /// <summary>The terraced ground at z: each 9 m a tread falling gently and a riser dropping <see cref="Drop"/>.</summary>
    private static double Terraced(double z)
    {
        double period = Tread + Riser;
        int k = (int)Math.Floor(z / period);
        double u = z - k * period;
        double h = 800 - k * (Drop + Tread * TreadFall);
        return u < Tread ? h - u * TreadFall : h - Tread * TreadFall - (u - Tread) / Riser * Drop;
    }

    private static ChunkGrid Grid(Func<double, double, double> height)
    {
        var heights = new ushort[S * S];
        for (int r = 0; r < S; r++)
            for (int c = 0; c < S; c++) heights[r * S + c] = ChunkFormat.Quantize(height(c, r));
        return new ChunkGrid(Id, heights, 0, 2000);
    }

    private static byte[] Cover(byte cls = (byte)CoverClass.Vineyard)
    {
        var cover = new byte[S * S];
        Array.Fill(cover, cls);
        return cover;
    }

    /// <summary>A lane across the slope at z = 500, 4 m wide, and a footpath straight down it at x = 300.</summary>
    private static RoadTile Roads(Func<double, double, double> height)
    {
        float[] Line(params (float X, float Z)[] pts) => pts.SelectMany(p => new[] { p.X, (float)height(p.X, p.Z), p.Z }).ToArray();
        var path = new List<(float, float)>();
        for (float z = 200; z <= 300; z += 1) path.Add((300, z));
        return new RoadTile
        {
            Id = Id,
            Segments =
            [
                new RoadSegment { Class = RoadClass.Lane, Width = 4f, Points = Line((0, 500), (1000, 500)) },
                new RoadSegment { Class = RoadClass.Path, Width = 1.2f, Points = Line([.. path]) },
            ],
        };
    }

    private static VineyardLayout Plan(Func<double, double, double> height, byte[]? cover = null, bool roads = true) =>
        VineyardPlan.Plan(new VineyardPlan.Input(Id, Grid(height), cover ?? Cover(), roads ? Roads(height) : null));

    [Fact]
    public void Every_riser_gets_a_wall_from_the_lower_terrace_to_the_upper()
    {
        var plan = Plan((x, z) => Terraced(z), roads: false);
        // a riser every 9 m down the tile: walls along most of them, a kilometre each
        float total = plan.Walls.Sum(w => w.Length());
        Assert.InRange(total, 80 * 900f, 112 * 1000f);
        foreach (var w in plan.Walls)
            for (int i = 0; i < w.Count; i++)
            {
                // the face downhill (south, +z) of the top's back, about the riser's height
                Assert.True(w.Front[i].Y > w.Back[i].Y, $"front {w.Front[i]} not below back {w.Back[i]}");
                Assert.InRange(w.Top[i] - w.Foot[i], 1.6f, 3.2f);
                // and it follows the contour: the wall runs east-west
                if (i > 0) Assert.True(Math.Abs(w.Front[i].Y - w.Front[i - 1].Y) < 0.6f * w.Front[i].DistanceTo(w.Front[i - 1]) + 0.3f);
            }
    }

    [Fact]
    public void A_steep_slope_without_steps_has_no_walls()
    {
        var plan = Plan((x, z) => 900 - z * 0.7, roads: false);
        Assert.Empty(plan.Walls);
        Assert.NotEmpty(plan.Rows);
    }

    [Fact]
    public void Ground_that_is_not_vineyard_gets_nothing()
    {
        var plan = Plan((x, z) => Terraced(z), Cover((byte)CoverClass.Open));
        Assert.Same(VineyardLayout.Empty, plan);
    }

    [Fact]
    public void Rows_run_along_the_contour_clear_of_the_risers_and_the_lane()
    {
        var plan = Plan((x, z) => Terraced(z));
        Assert.True(plan.Rows.Count > 1000, $"{plan.Rows.Count} modules");
        foreach (var r in plan.Rows)
        {
            var d = new Vector2(r.B.X - r.A.X, r.B.Z - r.A.Z);
            Assert.InRange(d.Length(), VineyardPlan.MinRun * 0.99f, VineyardPlan.ModuleM * 1.5f);
            // along the contour: east-west on a slope falling south
            Assert.True(Math.Abs(d.Normalized().Y) < 0.05f, $"row {r.A} -> {r.B} not along the contour");
            foreach (var p in new[] { r.A, r.B })
            {
                // on a tread, a metre or more off its riser (z mod 9 in [8, 9) is the riser)
                double u = p.Z - Math.Floor(p.Z / (Tread + Riser)) * (Tread + Riser);
                // (the first terrace, at the tile's top edge, has no riser above it inside the tile, and a riser in the last metres of
                // the tile has no tread below it to be told from a steep slope by)
                if (p.Z > S - 6) continue;
                Assert.True((u >= 1.2 || p.Z < Tread) && u <= 6.8, $"vine end {p} at {u:F2} m into its terrace");
                Assert.True(Math.Abs(p.Z - 500) > 2f + VineyardPlan.VineWayClear - 0.6f, $"vine end {p} on the lane");
                Assert.InRange(p.Y, Terraced(p.Z) - 0.3, Terraced(p.Z) + 0.3);
            }
        }
    }

    [Fact]
    public void Walls_keep_off_the_lane_and_leave_its_banks_to_the_road()
    {
        var plan = Plan((x, z) => Terraced(z));
        foreach (var w in plan.Walls)
            foreach (var p in w.Front.Concat(w.Back))
                Assert.True(Math.Abs(p.Y - 500) > 2f + VineyardPlan.WallWayClear - 1.5f, $"wall point {p} beside the lane");
    }

    [Fact]
    public void A_steep_footpath_through_the_vines_has_steps_up_it()
    {
        var plan = Plan((x, z) => Terraced(z));
        Assert.NotEmpty(plan.Steps);
        foreach (var s in plan.Steps)
        {
            Assert.Equal(300f, s.At.X, 0.5f);
            // uphill is north (-z)
            Assert.True(s.Up.Y < -0.9f);
            Assert.True(s.Rise >= VineyardPlan.StepsGrade * s.Length - 0.01f);
        }
    }

    [Fact]
    public void Every_peer_plans_the_same_vineyard()
    {
        var a = Plan((x, z) => Terraced(z + 0.13 * x));
        var b = Plan((x, z) => Terraced(z + 0.13 * x));
        Assert.Equal(a.Rows, b.Rows);
        Assert.Equal(a.Walls.Count, b.Walls.Count);
        for (int i = 0; i < a.Walls.Count; i++)
        {
            Assert.Equal(a.Walls[i].Front, b.Walls[i].Front);
            Assert.Equal(a.Walls[i].Top, b.Walls[i].Top);
        }
        // the server plans the walls alone: the same walls
        var walls = VineyardPlan.Plan(new VineyardPlan.Input(Id, Grid((x, z) => Terraced(z + 0.13 * x)), Cover(), Roads((x, z) => Terraced(z + 0.13 * x))) { WallsOnly = true });
        Assert.Empty(walls.Rows);
        Assert.Equal(a.Walls.Count, walls.Walls.Count);
        for (int i = 0; i < a.Walls.Count; i++) Assert.Equal(a.Walls[i].Front, walls.Walls[i].Front);
    }
}
