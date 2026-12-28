using UnitSport.Terrain.Format;
using UnitSport.Terrain.Leaves;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #3169: the plan's grid under the town paving's grade is the walked grid's raster with only the triangles touching a moved
/// lattice point rastered again (<see cref="LeafStandIn.Patched"/>). It has to be the very grid a full build of those vertices gives.
/// </summary>
public class PlanGridPatchTests
{
    /// <summary>A leaf-like lattice: turned and a little uneven in plan, rolling heights, a hole of a few points.</summary>
    private static float[] Lattice(int side, float step, Random rng)
    {
        var v = new float[side * side * 3];
        float turn = 0.12f, half = (side - 1) * step / 2;
        for (int r = 0; r < side; r++)
            for (int c = 0; c < side; c++)
            {
                float x = c * step - half + (float)(rng.NextDouble() - 0.5) * 0.2f, z = r * step - half + (float)(rng.NextDouble() - 0.5) * 0.2f;
                int k = (r * side + c) * 3;
                v[k] = x * MathF.Cos(turn) - z * MathF.Sin(turn);
                v[k + 2] = x * MathF.Sin(turn) + z * MathF.Cos(turn);
                v[k + 1] = 430 + 6 * MathF.Sin(x / 37f) + 4 * MathF.Cos(z / 23f) + (float)rng.NextDouble() * 0.3f;
            }
        for (int r = 40; r < 44; r++)
            for (int c = 60; c < 63; c++) v[(r * side + c) * 3 + 1] = float.NaN;
        return v;
    }

    [Fact]
    public void PatchedGridIsTheFullyBuiltOneValueForValue()
    {
        var rng = new Random(2673);
        const int side = 257;
        var id = new TileId(2535, 1154);
        var walked = Lattice(side, 2.38f, rng);
        // the grade's moves: paving patches and single points, at the leaf's edges and beside the hole too, up and down to 50 cm
        var plan = (float[])walked.Clone();
        var moved = new bool[side * side];
        void Move(int c, int r)
        {
            int k = r * side + c;
            if (float.IsNaN(walked[k * 3 + 1])) return;
            plan[k * 3 + 1] += (float)(rng.NextDouble() - 0.5);
            moved[k] = true;
        }
        for (int r = 100; r < 130; r++) for (int c = 30; c < 75; c++) Move(c, r);
        for (int r = 0; r < side; r += 3) Move(0, r);
        for (int c = 0; c < side; c += 2) Move(c, side - 1);
        for (int r = 38; r < 46; r++) Move(59, r);
        for (int n = 0; n < 400; n++) Move(rng.Next(side), rng.Next(side));

        var grid = LeafStandIn.Grid(id, walked, side, null, out var rastered, keep: true);
        var full = LeafStandIn.Grid(id, plan, side);
        var patched = LeafStandIn.Patched(id, rastered!, plan, side, moved);

        Assert.NotEqual(grid.Heights, full.Heights);
        Assert.Equal(full.Heights.Length, patched.Heights.Length);
        int differ = 0;
        for (int k = 0; k < full.Heights.Length; k++) if (full.Heights[k] != patched.Heights[k]) differ++;
        Assert.Equal(0, differ);
        Assert.Equal(full.MinHeight, patched.MinHeight);
        Assert.Equal(full.MaxHeight, patched.MaxHeight);
    }

    [Fact]
    public void NothingMovedIsTheSameGrid()
    {
        var rng = new Random(3169);
        const int side = 129;
        var id = new TileId(2499, 1118);
        var walked = Lattice(side, 4.7f, rng);
        var grid = LeafStandIn.Grid(id, walked, side, null, out var rastered, keep: true);
        var patched = LeafStandIn.Patched(id, rastered!, walked, side, new bool[side * side]);
        Assert.Equal(grid.Heights, patched.Heights);
    }
}
