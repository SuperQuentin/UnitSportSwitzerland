using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using UnitSport.PaintArena;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The paint arena's grid and layout (#2408, src/PaintArena, linked in): determinism, wrapping, walls, counts, symmetry, rays.</summary>
public class PaintArenaTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly ArenaLayout Dorf = ArenaLayout.Dorfplatz();

    /// <summary>A 20 x 20 floor with one thin wall across the middle (0.5 m thick, 4 m high) and a 4 x 4 x 2 block.</summary>
    private static ArenaLayout Yard() => new(
    [
        new ArenaBox(new Vector3(0, -0.5f, 0), new Vector3(20, 1, 20), Faces: ArenaFaces.PosY),
        new ArenaBox(new Vector3(0, 2, 0), new Vector3(10, 4, 0.5f)),
        new ArenaBox(new Vector3(6, 1, 6), new Vector3(4, 2, 4)),
    ], [], [], new Aabb());

    private static Splat Floor(float x, float z, float r, PaintTeam t, ushort seed = 1) => Splat.At(new Vector3(x, 0, z), r, t, seed);

    /// <summary>Splats from an integer hash, over the first arena's floor and walls: the same list on every machine.</summary>
    private static IEnumerable<Splat> Scatter(int n, int seed = 7)
    {
        uint x = (uint)seed;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < n; i++)
        {
            int px = (int)(Next() % 4600) - 2300, py = (int)(Next() % 300), pz = (int)(Next() % 3000) - 1500;
            yield return new Splat(px, py, pz, 40 + (int)(Next() % 220), (PaintTeam)(1 + Next() % 2), (ushort)Next());
        }
    }

    [Fact]
    public void Same_splats_in_the_same_order_give_the_same_bytes()
    {
        var a = new PaintGrid(Dorf.Panels);
        var b = new PaintGrid(Dorf.Panels);
        foreach (var s in Scatter(300)) { a.Apply(s); b.Apply(s); }
        Assert.Equal(a.Cells, b.Cells);
        Assert.Equal(a.Checksum(), b.Checksum());
        Assert.NotEqual(new PaintGrid(Dorf.Panels).Checksum(), a.Checksum());
    }

    [Fact]
    public void The_checksum_of_a_pinned_run_never_changes()
    {
        // the splat outline and the atlas packing are the wire format: change them and every peer must change together
        var g = new PaintGrid(Dorf.Panels);
        foreach (var s in Scatter(500, 12345)) g.Apply(s);
        Assert.Equal(PinnedChecksum, g.Checksum());
    }

    private const uint PinnedChecksum = 1289408360u;

    [Fact]
    public void Order_matters_where_teams_overlap()
    {
        var a = new PaintGrid(Dorf.Panels);
        var b = new PaintGrid(Dorf.Panels);
        var x = Floor(-10, 10, 1.5f, PaintTeam.A);
        var y = Floor(-10, 10, 1.5f, PaintTeam.B, 9);
        a.Apply(x); a.Apply(y);
        b.Apply(y); b.Apply(x);
        Assert.NotEqual(a.Checksum(), b.Checksum());
    }

    [Fact]
    public void The_core_disc_is_always_filled()
    {
        var g = new PaintGrid(Yard().Panels);
        foreach (ushort seed in new ushort[] { 0, 1, 77, 4242, 65535 })
        {
            g.Clear();
            g.Apply(Floor(-6.125f, -6.125f, 2f, PaintTeam.A, seed));   // a cell centre
            for (float dx = -1f; dx <= 1f; dx += 0.25f)
                for (float dz = -1f; dz <= 1f; dz += 0.25f)
                    if (dx * dx + dz * dz <= 1.19f * 1.19f) // 0.6 of the radius, with slack for the centre not being a cell centre
                        Assert.Equal(PaintTeam.A, g.Near(new Vector3(-6.125f + dx, 0, -6.125f + dz), Vector3.Up, 0.1f, out _));
        }
    }

    [Fact]
    public void Paint_wraps_round_a_corner()
    {
        var yard = Yard();
        var g = new PaintGrid(yard.Panels);
        // the block's corner at (4, 4): a splat just out from both its faces and above the floor
        g.Apply(Splat.At(new Vector3(3.8f, 1f, 3.8f), 2f, PaintTeam.A, 3));
        Assert.Equal(PaintTeam.A, g.Near(new Vector3(4, 1f, 4.5f), Vector3.Left, 0.1f, out int west));
        Assert.Equal(PaintTeam.A, g.Near(new Vector3(4.5f, 1f, 4), Vector3.Forward, 0.1f, out int north));
        Assert.Equal(PaintTeam.A, g.Near(new Vector3(3.2f, 0, 3.2f), Vector3.Up, 0.1f, out int floor));
        Assert.NotEqual(west, north);
        Assert.NotEqual(-1, floor);
        // the block's top is 1 m above the centre, inside the sphere but behind the centre's side of it: not painted
        Assert.Equal(PaintTeam.None, g.Near(new Vector3(5, 2, 5), Vector3.Up, 0.1f, out _));
    }

    [Fact]
    public void Nothing_is_painted_behind_a_thin_wall()
    {
        var yard = Yard();
        var g = new PaintGrid(yard.Panels);
        // right against the wall's -z face, a big splat: its +z face (0.5 m away) must stay clean
        g.Apply(Splat.At(new Vector3(0, 1.5f, -0.3f), 3f, PaintTeam.B, 5));
        Assert.Equal(PaintTeam.B, g.Near(new Vector3(0, 1.5f, -0.25f), Vector3.Forward, 0.1f, out int near));
        Assert.NotEqual(-1, near);
        for (int p = 0; p < g.Panels.Count; p++)
        {
            var panel = g.Panels[p];
            if (panel.Normal.Dot(Vector3.Back) < 0.9f || MathF.Abs(panel.Origin.Z - 0.25f) > 0.01f) continue;
            for (float u = 0; u < panel.SizeU; u += 0.25f)
                for (float v = 0; v < panel.SizeV; v += 0.25f)
                    Assert.Equal(PaintTeam.None, g.At(p, u + 0.1f, v + 0.1f));
        }
    }

    [Fact]
    public void Non_scoring_and_non_paintable_cells_do_not_count()
    {
        var g = new PaintGrid(Dorf.Panels);
        Assert.True(g.ScoringCells > 0);
        Assert.Equal(g.ScoringCells, g.Count(PaintTeam.None));
        // the west wall: painted, never scored
        int gained = g.Apply(Splat.At(new Vector3(-23.9f, 2f, 10f), 2f, PaintTeam.A, 1));
        Assert.True(gained > 20);
        Assert.Equal(0, g.Count(PaintTeam.A));
        Assert.Equal(g.ScoringCells, g.Count(PaintTeam.None));
        // team A's spawn platform cannot be painted
        long before = g.Cells.Sum(c => (long)c);
        int onSpawn = g.Apply(Splat.At(new Vector3(-21, 1.5f, 0), 3f, PaintTeam.B, 2));
        Assert.Equal(0, g.Count(PaintTeam.B));
        Assert.True(onSpawn >= 0);
        var spawn = Dorf.SpawnsA[0].Position;
        g.Near(spawn, Vector3.Up, 0.2f, out int panel);
        Assert.False(Dorf.Panels[panel].Paintable);
        // ...and the floor under it is covered by it
        Assert.Equal(PaintTeam.None, g.Near(new Vector3(-21, 0, 0), Vector3.Up, 0.05f, out _));
        _ = before;
    }

    [Fact]
    public void The_floor_under_a_box_is_not_a_cell_at_all()
    {
        var g = new PaintGrid(Yard().Panels);
        foreach (var p in g.Panels)
            if (p.Normal.Dot(Vector3.Up) > 0.9f && MathF.Abs(p.Origin.Y) < 0.01f)
                for (float u = 0; u < p.SizeU; u += 0.25f)
                    for (float v = 0; v < p.SizeV; v += 0.25f)
                    {
                        var at = p.Point(u + 0.125f, v + 0.125f);
                        Assert.False(at.X > 4 && at.X < 8 && at.Z > 4 && at.Z < 8, $"floor cell under the block at {at}");
                    }
    }

    [Fact]
    public void Incremental_counts_equal_a_full_recount()
    {
        var g = new PaintGrid(Dorf.Panels);
        var changed = new List<int>();
        int gained = 0;
        foreach (var s in Scatter(3000, 99)) gained += g.Apply(s, changed);
        Assert.Equal(g.Recount(PaintTeam.A), g.Count(PaintTeam.A));
        Assert.Equal(g.Recount(PaintTeam.B), g.Count(PaintTeam.B));
        Assert.Equal(g.Recount(PaintTeam.None), g.Count(PaintTeam.None));
        Assert.Equal(g.ScoringCells, g.Count(PaintTeam.A) + g.Count(PaintTeam.B) + g.Count(PaintTeam.None));
        Assert.True(g.Count(PaintTeam.A) > 1000 && g.Count(PaintTeam.B) > 1000);
        Assert.Equal(gained, changed.Count);
        g.Clear();
        Assert.Equal(0, g.Count(PaintTeam.A));
        Assert.Equal(g.ScoringCells, g.Count(PaintTeam.None));
    }

    [Fact]
    public void Apply_allocates_nothing()
    {
        var g = new PaintGrid(Dorf.Panels);
        var splats = Scatter(200).ToArray();
        foreach (var s in splats) g.Apply(s);          // warm up
        long before = GC.GetAllocatedBytesForCurrentThread();
        foreach (var s in splats) g.Apply(s);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Splat_is_quantised_to_centimetres()
    {
        var s = Splat.At(new Vector3(1.2349f, -0.004f, 3f), 0.5f, PaintTeam.A, 7);
        Assert.Equal(new Splat(123, 0, 300, 50, PaintTeam.A, 7), s);
    }

    [Fact]
    public void The_layout_is_the_same_turned_half_a_circle()
    {
        var boxes = Dorf.Boxes.ToList();
        foreach (var b in boxes)
        {
            var twin = b.Rotated();
            Assert.Contains(twin, boxes);
            Assert.Equal(b, twin.Rotated());
        }
        for (int i = 0; i < Dorf.SpawnsA.Count; i++)
        {
            var a = Dorf.SpawnsA[i]; var b = Dorf.SpawnsB[i];
            Assert.Equal(new Vector3(-a.Position.X, a.Position.Y, -a.Position.Z), b.Position);
            Assert.Equal(MathF.PI, MathF.Abs(a.Yaw - b.Yaw), 4);
        }
        // and so are the cells that exist: every cell centre has its twin, with the same flags
        var cells = Cells(Dorf);
        foreach (var (key, flags) in cells)
            Assert.Equal(flags, cells[(-key.X, key.Y, -key.Z, -key.Nx, key.Ny, -key.Nz)]);
    }

    private static Dictionary<(int X, int Y, int Z, int Nx, int Ny, int Nz), int> Cells(ArenaLayout layout)
    {
        var d = new Dictionary<(int, int, int, int, int, int), int>();
        foreach (var p in layout.Panels)
        {
            var n = p.Normal;
            int nx = (int)MathF.Round(n.X * 100), ny = (int)MathF.Round(n.Y * 100), nz = (int)MathF.Round(n.Z * 100);
            for (int j = 0; j < p.CellsV; j++)
                for (int i = 0; i < p.CellsU; i++)
                {
                    var c = p.Point((i + 0.5f) * PaintGrid.Cell, (j + 0.5f) * PaintGrid.Cell);
                    var key = ((int)MathF.Round(c.X * 1000), (int)MathF.Round(c.Y * 1000), (int)MathF.Round(c.Z * 1000), nx, ny, nz);
                    Assert.True(d.TryAdd(key, (p.Paintable ? 1 : 0) | (p.Scoring ? 2 : 0)), $"two panels cover the cell at {c}");
                }
        }
        return d;
    }

    [Fact]
    public void Panels_do_not_overlap_and_boxes_do_not_interpenetrate()
    {
        Assert.NotEmpty(Cells(Dorf));
        var boxes = Dorf.Boxes;
        for (int i = 0; i < boxes.Count; i++)
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var a = boxes[i]; var b = boxes[j];
                bool overlap = a.Min.X < b.Max.X - 1e-4f && b.Min.X < a.Max.X - 1e-4f
                    && a.Min.Y < b.Max.Y - 1e-4f && b.Min.Y < a.Max.Y - 1e-4f
                    && a.Min.Z < b.Max.Z - 1e-4f && b.Min.Z < a.Max.Z - 1e-4f;
                Assert.False(overlap, $"{a.Center} {a.Size} overlaps {b.Center} {b.Size}");
            }
        Assert.Equal(Dorf.Panels.Count, Dorf.PanelBox.Count);
        // a grid builds from them, every panel inside the atlas with its gutter
        var g = new PaintGrid(Dorf.Panels);
        foreach (var p in g.Panels)
        {
            Assert.True(p.CellX >= 1 && p.CellX + p.CellsU + 1 <= g.Width);
            Assert.True(p.CellY >= 1 && p.CellY + p.CellsV + 1 <= g.Height);
        }
        Assert.True(g.Cells.Length < 120_000);
    }

    [Fact]
    public void Raycast_agrees_with_the_boxes()
    {
        // down onto the floor, onto the middle's top, onto the fountain
        foreach (var (x, z, top) in new[] { (-17f, 3f, 0f), (3f, 5f, 1.25f), (0.5f, 0.5f, 2.5f), (-21f, 0f, 1.5f), (-10f, -14f, 3f) })
        {
            Assert.True(Dorf.Raycast(new Vector3(x, 8, z), new Vector3(x, -3, z), out var hit, out var n, out int panel));
            Assert.Equal(top, hit.Y, 3);
            Assert.Equal(Vector3.Up, n);
            Assert.NotEqual(-1, panel);
            Assert.True(Dorf.Panels[panel].Normal.Dot(Vector3.Up) > 0.99f);
        }
        // across the floor into the west wall's inner face
        Assert.True(Dorf.Raycast(new Vector3(-20, 3.5f, 10), new Vector3(-30, 3.5f, 10), out var w, out var wn, out int wp));
        Assert.Equal(-24f, w.X, 3);
        Assert.Equal(Vector3.Right, wn);
        Assert.True(wp >= 0 && Dorf.Panels[wp].Normal.Dot(Vector3.Right) > 0.99f);
        // a ramp's slope: halfway up the west ramp (5 m run, 1.25 m rise, high end at x = -7) the surface is 0.625 m up
        Assert.True(Dorf.Raycast(new Vector3(-9.5f, 5, 0), new Vector3(-9.5f, -1, 0), out var r, out var rn, out int rp));
        Assert.Equal(0.625f, r.Y, 3);
        Assert.True(rn.Y > 0.9f && rn.X < 0);
        Assert.True(rp >= 0 && Dorf.Panels[rp].IsRamp);
        // a segment that stops short, or goes through open air, hits nothing
        Assert.False(Dorf.Raycast(new Vector3(-15, 8, 3), new Vector3(-15, 4, 3), out _, out _, out _));
        Assert.False(Dorf.Raycast(new Vector3(-15, 2, 3), new Vector3(-12, 2, 3), out _, out _, out _));
        // the fountain blocks a ray across the middle at eye height, a ray round the north side does not
        Assert.True(Dorf.Raycast(new Vector3(-6, 2.4f, 0), new Vector3(6, 2.4f, 0), out var f, out var fn, out _));
        Assert.Equal(-1.5f, f.X, 3);
        Assert.Equal(Vector3.Left, fn);
    }

    [Fact]
    public void Spawns_stand_on_a_non_paintable_platform_above_the_floor()
    {
        var g = new PaintGrid(Dorf.Panels);
        foreach (var s in Dorf.SpawnsA.Concat(Dorf.SpawnsB))
        {
            Assert.True(Dorf.Raycast(s.Position + Vector3.Up * 2, s.Position + Vector3.Down, out var hit, out _, out int panel));
            Assert.Equal(1.5f, hit.Y, 3);
            Assert.False(Dorf.Panels[panel].Paintable);
            Assert.False(Dorf.Panels[panel].Scoring);
            Assert.Equal(PaintTeam.None, g.Near(s.Position, Vector3.Up, 0.1f, out _));
            Assert.True(Dorf.Bounds.HasPoint(s.Position));
        }
    }

    [Fact]
    public void Size_and_cost()
    {
        var g = new PaintGrid(Dorf.Panels);
        var splats = Scatter(2000, 5).ToArray();
        foreach (var s in splats.Take(200)) g.Apply(s);
        g.Clear();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        int cells = 0;
        foreach (var s in splats) cells += g.Apply(s);
        double us = clock.Elapsed.TotalMilliseconds * 1000 / splats.Length;
        output.WriteLine($"{Dorf.Boxes.Count} boxes, {Dorf.Panels.Count} panels, atlas {g.Width} x {g.Height} = {g.Cells.Length} bytes, {g.ScoringCells} scoring cells; "
            + $"Apply {us:F1} us a splat ({cells / (double)splats.Length:F0} cells a splat)");
        Assert.True(us < 2000);
    }

    /// <summary>
    /// Long clear shots at eye height (1.6 m) between spots a person can stand on at ground level, sampled every metre.
    /// A fully blocked field (none over 25 m) would take a wall every few metres on 48 x 32 m, a maze; the layout keeps cover
    /// across the middle and in the flanks instead, and this ratchet only lets the count shrink (open layout: 50 488 clear
    /// pairs, now about 2 700; the longest was 51.6 m). Lower the bound when cover is added (#2408).
    /// </summary>
    [Fact]
    public void Clear_eye_height_lines_over_25_metres_stay_few()
    {
        var spots = new List<Vector3>();
        for (float x = -23.5f; x <= 23.5f; x += 1f)
            for (float z = -15.5f; z <= 15.5f; z += 1f)
            {
                bool solid = Dorf.Boxes.Any(b => x > b.Min.X && x < b.Max.X && z > b.Min.Z && z < b.Max.Z && b.Max.Y > 0.05f);
                if (!solid) spots.Add(new Vector3(x, 1.6f, z));
            }
        Assert.True(spots.Count > 300, $"only {spots.Count} ground spots");
        int clear = 0;
        float worst = 0f;
        for (int i = 0; i < spots.Count; i++)
            for (int j = i + 1; j < spots.Count; j++)
            {
                float d = spots[i].DistanceTo(spots[j]);
                if (d <= 25f || Dorf.Raycast(spots[i], spots[j], out _, out _, out _)) continue;
                clear++;
                worst = MathF.Max(worst, d);
            }
        output.WriteLine($"clear eye-height lines over 25 m: {clear} of {spots.Count * (spots.Count - 1) / 2} pairs, longest {worst:0.#} m");
        Assert.True(clear <= 2800, $"{clear} clear eye-height lines over 25 m (bound 2800, longest {worst:0.#} m)");
        Assert.True(worst < 49f, $"a {worst:0.#} m clear line");
    }
}
