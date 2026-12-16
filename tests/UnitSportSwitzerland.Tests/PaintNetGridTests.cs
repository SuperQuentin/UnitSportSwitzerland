using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The grid's phase 2 additions (#2408): Cover, Load, and paint that stops at a wall (src/PaintArena/PaintGrid.cs, linked in).</summary>
public class PaintNetGridTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    /// <summary>A 20 x 20 floor, a 0.5 m thick wall across it (z -0.25 to 0.25, 4 m high) and a 4 x 4 x 2 block at (6, 6).</summary>
    private static ArenaLayout Yard() => new(
    [
        new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(20, 1, 20), Faces: ArenaFaces.PosY),
        new ArenaBox(new Vector3(0, 2, 0), new Vector3(10, 4, 0.5f)),
        new ArenaBox(new Vector3(6, 1, 6), new Vector3(4, 2, 4)),
        new ArenaBox(new Vector3(-6, 0.5f, 6), new Vector3(4, 1, 4), ArenaRamp.PosX),
    ], [], [], new Aabb());

    /// <summary>Splats like the shots make them: a drip (0.35 m) or an impact (0.8 m) 2 cm off a surface the arena's rays find.</summary>
    public static List<Splat> Realistic(ArenaLayout layout, int n, int seed = 11)
    {
        uint x = (uint)seed;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        var list = new List<Splat>(n);
        while (list.Count < n)
        {
            var from = new Vector3((Next() % 4600) / 100f - 23f, 4.5f, (Next() % 3000) / 100f - 15f);
            var dir = new Vector3(((Next() % 200) - 100) / 100f, -1f, ((Next() % 200) - 100) / 100f).Normalized();
            if (!layout.Raycast(from, from + dir * 12f, out var hit, out var normal, out _)) continue;
            list.Add(Splat.At(hit + normal * 0.02f, Next() % 5 == 0 ? 0.8f : 0.35f, (PaintTeam)(1 + Next() % 2), (ushort)Next()));
        }
        return list;
    }

    [Fact]
    public void Cover_lists_exactly_the_cells_apply_changes_and_paints_nothing()
    {
        foreach (var grid in new[] { new PaintGrid(Dorf), new PaintGrid(Dorf.Panels) })
        {
            var covered = new List<int>();
            foreach (var s in Realistic(Dorf, 300))
            {
                covered.Clear();
                var changed = new List<int>();
                uint before = grid.Checksum();
                int version = grid.Version;
                int n = grid.Cover(s, covered);
                Assert.Equal(before, grid.Checksum());
                Assert.Equal(version, grid.Version);
                Assert.Equal(n, covered.Count);
                Assert.Equal(n, grid.Apply(s, changed));
                Assert.Equal(changed, covered);
            }
        }
    }

    [Fact]
    public void Load_gives_the_same_cells_checksum_and_counts()
    {
        var a = new PaintGrid(Dorf);
        foreach (var s in Realistic(Dorf, 400)) a.Apply(s);
        var b = new PaintGrid(Dorf);
        Assert.True(b.Load(a.Cells));
        Assert.Equal(a.Checksum(), b.Checksum());
        foreach (var t in new[] { PaintTeam.None, PaintTeam.A, PaintTeam.B })
        {
            Assert.Equal(a.Count(t), b.Count(t));
            Assert.Equal(b.Recount(t), b.Count(t));
        }
        Assert.True(b.Version > 0);
    }

    [Fact]
    public void Load_refuses_a_wrong_length_or_a_byte_that_is_not_a_team_and_changes_nothing()
    {
        var g = new PaintGrid(Dorf);
        g.Apply(Splat.At(new Vector3(0, 1.3f, 0), 1f, PaintTeam.A, 1));
        uint sum = g.Checksum();
        int a = g.Count(PaintTeam.A);
        Assert.False(g.Load(new byte[g.Cells.Length - 1]));
        Assert.False(g.Load(new byte[g.Cells.Length + 1]));
        var bad = new byte[g.Cells.Length];
        bad[100] = 3;
        Assert.False(g.Load(bad));
        Assert.Equal(sum, g.Checksum());
        Assert.Equal(a, g.Count(PaintTeam.A));
    }

    [Fact]
    public void A_splat_does_not_paint_the_floor_behind_a_thin_wall_but_still_wraps_round_corners()
    {
        var yard = Yard();
        var open = new PaintGrid(yard.Panels);
        var shut = new PaintGrid(yard);
        // on the floor 0.4 m in front of the wall, radius 2: its sphere reaches the floor behind
        var s = Splat.At(new Vector3(0, 0.02f, -0.65f), 2.0f, PaintTeam.A, 5);
        open.Apply(s);
        shut.Apply(s);
        PaintTeam Floor(PaintGrid g, float x, float z) => g.Near(new Vector3(x, 0f, z), Vector3.Up, 0.3f, out _);
        int far = 0, near = 0, farOpen = 0;
        for (float z = 0.375f; z < 1.2f; z += 0.25f)
        {
            if (shut.Count(PaintTeam.A) > 0 && Floor(shut, 0.125f, z) == PaintTeam.A) far++;
            if (Floor(open, 0.125f, z) == PaintTeam.A) farOpen++;
        }
        for (float z = -1.5f; z < -0.4f; z += 0.25f) if (Floor(shut, 0.125f, z) == PaintTeam.A) near++;
        Assert.Equal(0, far);
        Assert.True(farOpen > 0);
        Assert.True(near > 0);
        Assert.True(open.Count(PaintTeam.A) > shut.Count(PaintTeam.A));

        // a splat on the top of the block near its edge: its side face and its top both take paint, as before (nothing is in the way)
        var edge = Splat.At(new Vector3(4.1f + 0.1f, 2.02f, 6f), 0.9f, PaintTeam.B, 9);
        var o2 = new PaintGrid(yard.Panels);
        var s2 = new PaintGrid(yard);
        o2.Apply(edge);
        s2.Apply(edge);
        Assert.Equal(o2.Checksum(), s2.Checksum());
        Assert.True(s2.Count(PaintTeam.B) > 0);
        // a splat on the floor at the block's foot paints the block's wall too
        var foot = Splat.At(new Vector3(3.9f, 0.02f, 6f), 0.9f, PaintTeam.B, 9);
        var o3 = new PaintGrid(yard.Panels);
        var s3 = new PaintGrid(yard);
        o3.Apply(foot); s3.Apply(foot);
        Assert.Equal(o3.Checksum(), s3.Checksum());
    }

    [Fact]
    public void A_ramp_stops_paint_like_a_box_does()
    {
        // the wedge at (-6, 6) rises toward +x to 1 m at x = -4: floor on its far side is behind it for a splat at its low end
        var yard = Yard();
        var open = new PaintGrid(yard.Panels);
        var shut = new PaintGrid(yard);
        var s = Splat.At(new Vector3(-8.3f, 0.02f, 6f), 8f, PaintTeam.A, 3);
        open.Apply(s); shut.Apply(s);
        var behind = new Vector3(-3.625f, 0f, 6.125f);
        Assert.Equal(PaintTeam.A, open.Near(behind, Vector3.Up, 0.3f, out _));
        Assert.Equal(PaintTeam.None, shut.Near(behind, Vector3.Up, 0.3f, out _));
        // the slope itself is lit (it faces the splat's side of the line)
        Assert.Equal(PaintTeam.A, shut.Near(new Vector3(-7.4f, 0.17f, 6.125f), new Vector3(-0.24f, 0.97f, 0f).Normalized(), 0.3f, out _));
    }

    [Fact]
    public void The_same_splats_in_the_same_order_give_the_same_bytes_with_walls()
    {
        var a = new PaintGrid(Dorf);
        var b = new PaintGrid(Dorf);
        foreach (var s in Realistic(Dorf, 500)) { a.Apply(s); b.Apply(s); }
        Assert.Equal(a.Checksum(), b.Checksum());
        for (var t = PaintTeam.A; t <= PaintTeam.B; t++) Assert.Equal(a.Recount(t), a.Count(t));
    }

    [Fact]
    public void Apply_cost_with_and_without_walls_is_measured()
    {
        var small = Realistic(Dorf, 6000);
        var big = new List<Splat>();
        foreach (var s in Realistic(Dorf, 1500, 5)) big.Add(Splat.At(s.Centre, 2.5f, s.Team, s.Seed));
        foreach (var (name, splats) in new[] { ("drips and impacts (0.35 and 0.8 m)", small), ("bursts (2.5 m)", big) })
        {
            double Run(Func<PaintGrid> make, out int painted)
            {
                var warm = make();
                foreach (var s in splats) warm.Apply(s);
                var best = double.MaxValue;
                painted = 0;
                for (int rep = 0; rep < 5; rep++)
                {
                    var g = make();
                    var sw = Stopwatch.StartNew();
                    foreach (var s in splats) g.Apply(s);
                    best = Math.Min(best, sw.Elapsed.TotalMilliseconds * 1000.0 / splats.Count);
                    painted = g.Count(PaintTeam.A) + g.Count(PaintTeam.B);
                }
                return best;
            }
            double before = Run(() => new PaintGrid(Dorf.Panels), out int p0);
            double after = Run(() => new PaintGrid(Dorf), out int p1);
            output.WriteLine($"Apply {name}, {splats.Count} splats: {before:F1} us before (through walls), {after:F1} us after (walls stop paint); scoring cells owned {p0} -> {p1}");
            Assert.True(p1 <= p0 + 200);
        }
    }
}
