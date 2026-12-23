using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using UnitSport.Terrain.Vineyard;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// The village dressing, village ground and vineyards on an earth leaf's stand-in (#2676): nothing is laid past the leaf's own
/// ground, a leaf is asked for its canton where it lies, and its cover reaches the stand-in's grid the right way up.
/// </summary>
public class LeafDressingTests
{
    private const int S = ChunkFormat.GridSize;
    private static readonly CubeKey Epesses = LeafAt(2546992, 1149095);

    private static CubeKey LeafAt(double e, double n)
    {
        var (lat, lon) = SwissGeodesy.ToLatLon(e, n);
        return CubeKey.FromLatLon(lat, lon, LeafFrames.LeafLevel);
    }

    [Fact]
    public void A_leaf_owns_its_quad_and_a_tile_its_square()
    {
        var square = TileArea.Of(new TileId(2546, 1149));
        Assert.Same(TileArea.Square, square);
        Assert.True(square.Contains(new Vector2(0.4f, 999.6f), 0.3f));
        Assert.False(square.Contains(new Vector2(0.2f, 500f), 0.3f));

        var area = TileArea.Of(LeafStandIn.Id(Epesses));
        Assert.True(area.Contains(new Vector2(500, 500), 200f));
        Assert.False(area.Contains(new Vector2(50, 50)));
        // its edge is the lattice's: a vertex a few cells in is inside, one as far out is not
        var t = LeafFrames.Swiss.TransformOf(Epesses);
        foreach (var (i, j, di, dj) in new[] { (0, 256, 1, 0), (t.Cells, 256, -1, 0), (256, 0, 0, 1), (256, t.Cells, 0, -1) })
        {
            Vector2 At(double a, double b)
            {
                var (x, _, z) = t.LatticeToLocal(a, b, 500);
                return new Vector2((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));
            }
            var edge = At(i, j);
            var inward = (At(i + di * 4, j + dj * 4) - edge).Normalized();
            Assert.True(area.Contains(edge + inward * 1f, 0.5f), $"1 m inside edge ({i}, {j})");
            Assert.False(area.Contains(edge - inward * 1f), $"1 m outside edge ({i}, {j})");
        }
    }

    [Fact]
    public void Neighbouring_leaves_share_no_ground()
    {
        // a point just over the edge belongs to the neighbour alone, so nothing is laid twice along a seam
        var east = new CubeKey(Epesses.Face, Epesses.Level, Epesses.X + 1, Epesses.Y);
        var (ta, tb) = (LeafFrames.Swiss.TransformOf(Epesses), LeafFrames.Swiss.TransformOf(east));
        var (aa, ab) = (TileArea.Of(LeafStandIn.Id(Epesses)), TileArea.Of(LeafStandIn.Id(east)));
        for (int k = 0; k <= 20; k++)
        {
            var p = ta.LatticeToEcef(ta.Cells - 3, 20 + k * 23, 500);
            Vector2 In(LeafTransform t)
            {
                var (x, _, z) = t.Anchor.ToLocal(p);
                return new Vector2((float)(x + LeafStandIn.Offset), (float)(z + LeafStandIn.Offset));
            }
            Assert.True(aa.Contains(In(ta)));
            Assert.False(ab.Contains(In(tb)));
        }
    }

    [Fact]
    public void The_drawn_ground_is_read_on_its_own_triangles()
    {
        // rough ground on a leaf's lattice: a village path laid by this lies on the mesh, not through it
        var t = LeafFrames.Swiss.TransformOf(Epesses);
        int side = t.Cells + 1;
        var rng = new Random(5);
        var v = new float[side * side * 3];
        for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
            {
                var (x, y, z) = t.LatticeToLocal(i, j, 500 + rng.NextDouble() * 3);
                int k = (j * side + i) * 3;
                (v[k], v[k + 1], v[k + 2]) = ((float)x, (float)y, (float)z);
            }
        var surface = new LeafSurface(v, side);
        Vector3 V(int i, int j) { int k = (j * side + i) * 3; return new Vector3(v[k], v[k + 1], v[k + 2]); }
        float off = (float)LeafStandIn.Offset;
        for (int n = 0; n < 2000; n++)
        {
            int i = rng.Next(side - 1), j = rng.Next(side - 1);
            // the mesh's two triangles of the cell: (i, j) to (i+1, j+1) is the shared edge
            var third = n % 2 == 0 ? V(i + 1, j) : V(i, j + 1);
            float a = 0.05f + rng.NextSingle() * 0.4f, b = 0.05f + rng.NextSingle() * 0.4f;
            var on = V(i, j) * a + V(i + 1, j + 1) * b + third * (1 - a - b);
            Assert.InRange(surface.At(on.X + off, on.Z + off) - on.Y, -0.01f, 0.01f);
        }
        Assert.True(float.IsNaN(surface.At(20, 20)));   // off the leaf's quad
    }

    [Fact]
    public void A_leaf_has_the_canton_of_its_place()
    {
        Assert.Equal("VD", TileArea.CantonOf(LeafStandIn.Id(Epesses)));
        Assert.Equal("VS", TileArea.CantonOf(LeafStandIn.Id(LeafAt(2580811, 1114742))));   // above Saillon
        Assert.Null(TileArea.CantonOf(LeafStandIn.Id(CubeKey.FromLatLon(42.98, -81.25, LeafFrames.LeafLevel))));   // London, Ontario
        // its heights stand on the ellipsoid: about 50 m to take off for sea level
        var (tile, seaLevel) = TileArea.PlaceOf(LeafStandIn.Id(Epesses));
        Assert.InRange(tile.RingDistance(new TileId(2546, 1149)), 0, 1);
        Assert.InRange(seaLevel, 44f, 58f);
        Assert.Equal((new TileId(2546, 1149), 0f), TileArea.PlaceOf(new TileId(2546, 1149)));
    }

    [Fact]
    public void A_leafs_cover_lies_on_its_stand_in_the_right_way_up()
    {
        var t = LeafFrames.Swiss.TransformOf(Epesses);
        int side = t.Cells + 1;
        var leaf = new byte[side * side];
        // vineyard in the leaf's north-east quarter (rows run north, columns east)
        for (int j = side / 2; j < side; j++)
            for (int i = side / 2; i < side; i++) leaf[j * side + i] = (byte)CoverClass.Vineyard;
        var cover = LeafStandIn.Cover(leaf, t, side);
        int wrong = 0, vines = 0;
        for (int j = 5; j < side - 5; j += 3)
            for (int i = 5; i < side - 5; i += 3)
            {
                if (Math.Abs(i - side / 2) < 3 || Math.Abs(j - side / 2) < 3) continue;
                var (x, _, z) = t.LatticeToLocal(i, j, 450);
                byte got = cover[(int)Math.Round(z + LeafStandIn.Offset) * S + (int)Math.Round(x + LeafStandIn.Offset)];
                if (got != leaf[j * side + i]) wrong++;
                if (got == (byte)CoverClass.Vineyard) vines++;
            }
        Assert.Equal(0, wrong);
        Assert.True(vines > 5000);
        Assert.Equal((byte)CoverClass.Open, cover[0]);
    }

    [Fact]
    public void A_leafs_vineyard_stays_on_the_leaf_and_the_server_plans_the_same_walls()
    {
        // terraces falling south over the whole stand-in square, vineyard everywhere: only the leaf's own part is laid
        var id = LeafStandIn.Id(Epesses);
        var heights = new ushort[S * S];
        for (int r = 0; r < S; r++)
        {
            int k = r / 9;
            double u = r - k * 9, h = 900 - k * 3.2 - (u < 8 ? u * 0.15 : 1.2 + (u - 8) * 2);
            for (int c = 0; c < S; c++) heights[r * S + c] = ChunkFormat.Quantize(h);
        }
        var cover = new byte[S * S];
        Array.Fill(cover, (byte)CoverClass.Vineyard);
        var area = TileArea.Of(id);
        VineyardLayout Plan(bool wallsOnly) => VineyardPlan.Plan(new VineyardPlan.Input(id, new ChunkGrid(id, heights, 0, 2000), cover, null)
            { Area = area, WallsOnly = wallsOnly });
        var (client, server) = (Plan(false), Plan(true));
        Assert.NotEmpty(client.Walls);
        Assert.NotEmpty(client.Rows);
        Assert.All(client.Rows, r => Assert.True(area.Contains(new Vector2(r.A.X, r.A.Z), -1f) && area.Contains(new Vector2(r.B.X, r.B.Z), -1f)));
        Assert.All(client.Walls, w => Assert.All(w.Front, p => Assert.True(area.Contains(p, -3.5f), $"{p}")));
        Assert.Empty(server.Rows);
        Assert.Equal(client.Walls.Count, server.Walls.Count);
        for (int k = 0; k < client.Walls.Count; k++)
        {
            Assert.Equal(client.Walls[k].Front, server.Walls[k].Front);
            Assert.Equal(client.Walls[k].Top, server.Walls[k].Top);
        }
    }

    [Fact]
    public void A_leafs_village_paving_becomes_yards_and_verges()
    {
        var t = LeafFrames.Swiss.TransformOf(Epesses);
        int bits = CubeKey.LatticeBits(LeafFrames.LeafLevel), side = (1 << bits) + 1;
        var flat = new float[side * side];
        Array.Fill(flat, 500f);
        var vertices = CubeGeometry.Vertices(Epesses, bits, flat);
        float y = vertices[(side / 2 * side + side / 2) * 3 + 1];
        // twelve houses in a row across the leaf's middle: a village
        var houses = Enumerable.Range(0, 12).Select(i =>
        {
            float x = 300 + i * 36, x0 = x - 7, x1 = x + 7, z0 = 480, z1 = 492, h = y + 9;
            return new Building { Kind = BuildingKind.House, MinY = y, MaxY = h, Triangles = [x0, h, z0, x1, h, z0, x1, h, z1, x0, h, z0, x1, h, z1, x0, h, z1] };
        }).ToList();
        var id = LeafStandIn.Id(Epesses);
        var tile = new BuildingTile { Id = id, Buildings = houses };
        var cover = new byte[side * side];
        Array.Fill(cover, (byte)CoverClass.TownPaving);
        cover[0] = (byte)CoverClass.Forest;

        var after = VillageGround.OnLeaf(cover, tile, Epesses, id, vertices, side)!;
        Assert.NotSame(cover, after);
        Assert.DoesNotContain((byte)CoverClass.TownPaving, after);
        Assert.Contains((byte)CoverClass.Gravel, after);
        Assert.Contains((byte)CoverClass.PavedArea, after);
        Assert.Equal((byte)CoverClass.Forest, after[0]);
        Assert.Equal((byte)CoverClass.TownPaving, cover[1]);
        // hard ground only by the houses (the row at z 480-492), grass 60 m north of them
        for (int i = 100; i < side - 100; i += 7)
        {
            var (ci, cj, _) = t.LocalToLattice(vertices[(side / 2 * side + i) * 3], y, 420 - LeafStandIn.Offset);
            Assert.Equal((byte)CoverClass.Open, after[(int)Math.Round(cj) * side + (int)Math.Round(ci)]);
        }
        Assert.Equal(after, VillageGround.OnLeaf(cover, tile, Epesses, id, vertices, side));
    }
}
