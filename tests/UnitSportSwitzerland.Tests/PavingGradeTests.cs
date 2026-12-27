using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The town paving graded (#2673, S37): even between a street's edge and a facade, open paving smoothed, edges shared.</summary>
public class PavingGradeTests
{
    private const byte Paving = (byte)CoverClass.TownPaving;

    // a street along j = 20..26 at 10 m, paving from j = 27 to the facade's foot at j = 32 (a building from j = 33 on), a hump
    // in the paving, and the ground under the building at 11 m
    private static float Street(int i, int j) =>
        j <= 26 ? 10f : j >= 32 ? 11f : 10f + (j - 26) / 6f + (j == 29 && i >= 30 && i <= 130 ? 0.8f : 0f);

    // a lattice at 1 m, columns i0.. of width w, rows 0..h-1, from a height and a cover
    private static PavingGrade.Ground Lattice(int i0, int w, int h, Func<int, int, float> y, Func<int, int, bool> paved,
        Func<int, int, bool>? road = null, Func<int, int, bool>? building = null)
    {
        var xyz = new float[w * h * 3];
        var cover = new byte[w * h];
        var r = new bool[w * h];
        var b = new bool[w * h];
        for (int j = 0; j < h; j++)
            for (int i = 0; i < w; i++)
            {
                int k = j * w + i, gi = i0 + i;
                (xyz[k * 3], xyz[k * 3 + 1], xyz[k * 3 + 2]) = (gi, y(gi, j), j);
                if (paved(gi, j)) cover[k] = Paving;
                r[k] = road?.Invoke(gi, j) ?? false;
                b[k] = building?.Invoke(gi, j) ?? false;
            }
        return new PavingGrade.Ground(w, h, 1f, xyz, cover, r, b);
    }

    private static PavingGrade.Ground StreetLattice(int i0, int w) =>
        Lattice(i0, w, 60, Street, (_, j) => j is >= 27 and <= 31, (_, j) => j is >= 20 and <= 26, (_, j) => j >= 33);

    private static float At(in PavingGrade.Ground g, float[]? graded, int i, int j)
    {
        int k = j * g.W + i;
        return graded != null && !float.IsNaN(graded[k]) ? graded[k] : g.Xyz[k * 3 + 1];
    }

    [Fact]
    public void A_forecourt_grades_evenly_from_the_street_to_the_facade_foot()
    {
        var g = StreetLattice(0, 161);
        var graded = PavingGrade.Grade(g, 0, 0, g.W - 1, g.H - 1);
        Assert.NotNull(graded);
        // the hump is gone: the paving row reads within a few centimetres of the even grade
        float even = 10f + (29 - 26) / 6f;
        for (int i = 40; i <= 120; i++) Assert.InRange(At(g, graded, i, 29), even - 0.15f, even + 0.15f);
        // the street and the facade's foot keep their heights
        Assert.Equal(10f, At(g, graded, 80, 26));
        Assert.Equal(Street(80, 32), At(g, graded, 80, 32));
    }

    [Fact]
    public void Open_paving_is_smoothed_and_moves_no_more_than_the_limit()
    {
        // a square with no facade: a 2 m spike in the paving
        var g = Lattice(0, 81, 81, (i, j) => i == 40 && j == 45 ? 12f : 10f, (i, j) => i is >= 20 and <= 60 && j is >= 30 and <= 60);
        var graded = PavingGrade.Grade(g, 0, 0, 80, 80);
        Assert.InRange(At(g, graded, 40, 45), 12f - PavingGrade.OpenMoveM - 0.01f, 11.9f);
        Assert.InRange(At(g, graded, 30, 35), 9.99f, 10.2f);
    }

    [Fact]
    public void Two_lattices_sharing_an_edge_grade_it_alike_from_each_others_margin()
    {
        // the west lattice owns columns 0..80 and reads 20 m of the east one; the east owns 80..160 and reads 20 m of the west
        int m = (int)PavingGrade.MarginM;
        var west = StreetLattice(0, 81 + m);
        var east = StreetLattice(80 - m, 81 + m);
        var gw = PavingGrade.Grade(west, 0, 0, 80, west.H - 1);
        var ge = PavingGrade.Grade(east, m, 0, east.W - 1, east.H - 1);
        bool moved = false;
        for (int j = 0; j < west.H; j++)
        {
            float a = At(west, gw, 80, j), b = At(east, ge, m, j);
            Assert.True(MathF.Abs(a - b) < 0.001f, $"row {j}: {a} against {b}");
            moved |= MathF.Abs(a - Street(80, j)) > 0.1f;
        }
        Assert.True(moved, "the hump on the shared edge is graded, not held");
    }

    [Fact]
    public void Next_to_missing_ground_the_edge_holds_still()
    {
        // the east neighbour is not there: its margin is NaN, so the west lattice's last column does not move
        int m = (int)PavingGrade.MarginM;
        var west = Lattice(0, 81 + m, 60, (i, j) => i > 80 ? float.NaN : Street(i, j), (_, j) => j is >= 27 and <= 31,
            (_, j) => j is >= 20 and <= 26, (_, j) => j >= 33);
        var gw = PavingGrade.Grade(west, 0, 0, 80, west.H - 1);
        for (int j = 0; j < west.H; j++) Assert.Equal(Street(80, j), At(west, gw, 80, j));
        Assert.NotEqual(Street(40, 29), At(west, gw, 40, 29));
    }

    [Fact]
    public void Without_paving_nothing_moves()
    {
        var g = Lattice(0, 41, 41, Street, (_, _) => false);
        Assert.Null(PavingGrade.Grade(g, 0, 0, 40, 40));
    }

    [Fact]
    public void The_lift_between_lattice_points_is_bilinear()
    {
        var lift = new Dictionary<int, float> { [1 * 4 + 1] = 1f, [1 * 4 + 2] = 0.5f };
        Assert.Equal(1f, PavingGrade.LiftAt(lift, 4, 1, 1), 4);
        Assert.Equal(0.75f, PavingGrade.LiftAt(lift, 4, 1.5, 1), 4);
        Assert.Equal(0.5f, PavingGrade.LiftAt(lift, 4, 1, 1.5), 4);
        Assert.Equal(0f, PavingGrade.LiftAt(lift, 4, 3, 3), 4);
        Assert.Equal(0f, PavingGrade.LiftAt(null, 4, 1, 1));
    }

    [Fact]
    public void A_car_parked_on_graded_paving_rests_on_the_graded_ground()
    {
        // a square lattice at 1 m (i east, j north), the forecourt of the street lattice with its hump at j = 29
        const int n = 161;
        var g = Lattice(0, n, n, Street, (_, j) => j is >= 27 and <= 31, (_, j) => j is >= 20 and <= 26, (_, j) => j >= 33);
        var graded = PavingGrade.Grade(g, 0, 0, n - 1, n - 1);
        Assert.NotNull(graded);
        var lift = new Dictionary<int, float>();
        for (int k = 0; k < n * n; k++)
            if (!float.IsNaN(graded![k]) && graded[k] != g.Xyz[k * 3 + 1]) lift[k] = graded[k] - g.Xyz[k * 3 + 1];
        float Before(double e, double no) => Bilinear((i, j) => g.Xyz[(j * n + i) * 3 + 1], e, no);
        float After(double e, double no) => Bilinear((i, j) => At(g, graded, i, j), e, no);

        // a bay on the hump, across the forecourt (yaw 90 degrees: the car's length east-west): before, it rested on the
        // hump's top; with the lift it rests on the graded paving, not above it
        double be = 80, bn = 29, yaw = Math.PI / 2;
        float RestOn(Func<double, double, float> ground)
        {
            float top = ground(be, bn);
            foreach (var (a, b) in new[] { (-1, -1), (-1, 1), (1, -1), (1, 1) })
                top = Math.Max(top, ground(be - Math.Sin(yaw) * PavingGrade.CarHalfLength * a + Math.Cos(yaw) * PavingGrade.CarHalfWidth * b,
                    bn + Math.Cos(yaw) * PavingGrade.CarHalfLength * a + Math.Sin(yaw) * PavingGrade.CarHalfWidth * b));
            return top;
        }
        (float, float) Paving(double east, double north) => (After(be + east, bn + north), PavingGrade.LiftAt(lift, n, be + east, bn + north));
        float slot = RestOn(Before);
        float raised = slot + PavingGrade.SlotRise(Paving, yaw, heavy: false);
        Assert.True(slot - RestOn(After) > 0.5f, "the hump lifted the bay");
        Assert.InRange(raised - RestOn(After), -0.02f, 0.02f);
        // a goods vehicle by the lift at its origin
        Assert.Equal(After(be, bn) - Before(be, bn), PavingGrade.SlotRise(Paving, yaw, heavy: true), 3);
    }

    private static float Bilinear(Func<int, int, float> y, double i, double j)
    {
        int i0 = (int)Math.Floor(i), j0 = (int)Math.Floor(j);
        double fi = i - i0, fj = j - j0;
        return (float)((y(i0, j0) * (1 - fi) + y(i0 + 1, j0) * fi) * (1 - fj) + (y(i0, j0 + 1) * (1 - fi) + y(i0 + 1, j0 + 1) * fi) * fj);
    }
}
