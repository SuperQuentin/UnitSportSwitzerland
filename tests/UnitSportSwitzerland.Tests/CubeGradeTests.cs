using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitSport.Terrain.Format;
using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ground grading on cube leaves (#3565): pads under buildings and the town ground, over synthetic leaves.</summary>
public sealed class CubeGradeTests : IDisposable
{
    private const int Level = 14;
    private static readonly CubeKey West = CubeKey.FromLatLon(46.2331, 7.3606, Level);
    private static readonly CubeKey East = West.Neighbour(1, 0)!.Value;
    private static readonly WorkFrame Frame = new(West.AncestorAt(WorkFrame.Level), SwissSeaLevel.Instance);

    private readonly List<string> _dirs = new();

    public void Dispose()
    {
        foreach (var d in _dirs)
            if (Directory.Exists(d)) Directory.Delete(d, true);
    }

    /// <summary>The ground of the test: a plane through the frame, rising <paramref name="slope"/> per metre east of the west leaf's corner.</summary>
    private static CubeTile Flat(CubeKey key, double slope)
    {
        var t = new LeafTransform(Frame, key);
        int side = t.Cells + 1;
        var x0 = new LeafTransform(Frame, West).LatticeToPlane(0, 0).X;
        var h = new float[side * side];
        for (int j = 0; j < side; j++)
            for (int i = 0; i < side; i++)
                h[j * side + i] = (float)(560 + slope * (t.LatticeToPlane(i, j).X - x0));
        return new CubeTile { Key = key, Bits = t.Bits, Heights = h };
    }

    /// <summary>A box over the lattice rectangle of <paramref name="key"/>, its base at an ellipsoidal height, in the leaf's anchor frame.</summary>
    private static Building Box(CubeKey key, double i0, double j0, double i1, double j1, double baseH)
    {
        var t = new LeafTransform(Frame, key);
        var tris = new List<float>();
        (double I, double J)[] ring = [(i0, j0), (i1, j0), (i1, j1), (i0, j1)];
        void V(int k, double h)
        {
            var p = t.LatticeToLocal(ring[k % 4].I, ring[k % 4].J, h);
            tris.AddRange([(float)p.X, (float)p.Y, (float)p.Z]);
        }
        for (int k = 0; k < 4; k++)
        {
            V(k, baseH); V(k + 1, baseH); V(k + 1, baseH + 6);
            V(k, baseH); V(k + 1, baseH + 6); V(k, baseH + 6);
        }
        V(0, baseH + 6); V(1, baseH + 6); V(2, baseH + 6);
        V(0, baseH + 6); V(2, baseH + 6); V(3, baseH + 6);
        var ys = tris.Where((_, k) => k % 3 == 1).ToList();
        return new Building { Kind = BuildingKind.House, MinY = ys.Min(), MaxY = ys.Max(), Triangles = tris.ToArray() };
    }

    private string Region(Dictionary<CubeKey, List<LeafSection>> leaves)
    {
        string dir = Path.Combine(Path.GetTempPath(), "unitsport-grade-" + Guid.NewGuid().ToString("N"));
        _dirs.Add(dir);
        var kinds = leaves.Values.SelectMany(l => l).Select(s => s.Kind).Distinct().ToArray();
        var driver = new FrameDriver(leaves.Keys, 0, SwissSeaLevel.Instance);
        var writer = new LeafWriter(dir, WorkFrame.Level, kinds);
        foreach (var plan in driver.Frames)
            writer.WriteFrame(plan, plan.Core.ToDictionary(k => k, k => leaves[k]));
        LeafWriter.WriteManifest(dir, Level, WorkFrame.Level, ["test"]);
        return dir;
    }

    private static LeafSection Buildings(params Building[] b) => LeafBuildings.Encode(new BuildingTile { Buildings = b.ToList() });

    /// <summary>Two leaves on a slope, a house across their edge and one inside the west leaf.</summary>
    private string Slope(double slope)
    {
        var tile = Flat(West, slope);
        double At(int i, int j) => tile.HeightAt(i, j);
        return Region(new()
        {
            [West] = [LeafHeights.Encode(tile), Buildings(Box(West, 505, 200, 520, 212, At(512, 206) - 0.8), Box(West, 100, 100, 112, 110, At(106, 105) - 0.8))],
            [East] = [LeafHeights.Encode(Flat(East, slope))],
        });
    }

    private static int Run(string dir, params string[] more) =>
        CubeGradeStage.Run(new[] { "--cube-grade", "pads", "--cube-out", dir }.Concat(more).ToArray());

    private static CubeLeaf Read(string dir, CubeKey key) =>
        CubeBundle.ReadLeaf(Path.Combine(dir, CubeBundle.LeafFileName(key.AncestorAt(WorkFrame.Level))), key)!;

    private static CubeTile Heights(string dir, CubeKey key) => LeafHeights.Decode(Read(dir, key).Find(LeafKind.Heights)!);

    private static Dictionary<string, byte[]> Bytes(string dir) =>
        Directory.GetFiles(dir).ToDictionary(f => Path.GetFileName(f)!, File.ReadAllBytes);

    [Fact]
    public void A_pad_levels_the_ground_in_the_footprint_to_the_base_and_the_seam_stays_one()
    {
        string dir = Slope(0.05);
        var before = Heights(dir, West);
        Assert.Equal(0, Run(dir));
        var west = Heights(dir, West);
        var house = LeafBuildings.Decode(Read(dir, West).Find(LeafKind.Buildings)!).Buildings[1];
        var t = new LeafTransform(Frame, West);
        double level = t.LocalToLattice(house.Triangles[0], house.Triangles[1], house.Triangles[2]).HEll + CubeGrade.FoundationDepth;
        for (int j = 101; j <= 109; j++)
            for (int i = 101; i <= 111; i++)
                Assert.InRange(west.HeightAt(i, j), level - 0.02, level + 0.02);
        Assert.NotEqual(before.HeightAt(101, 105), west.HeightAt(101, 105));
        Assert.Equal(before.HeightAt(300, 300), west.HeightAt(300, 300));   // far from every house
        var east = Heights(dir, East);
        for (int j = 0; j < west.Side; j++) Assert.Equal(west.HeightAt(west.Side - 1, j), east.HeightAt(0, j));
        Assert.NotEqual(before.HeightAt(512, 201), west.HeightAt(512, 201));   // the house across the edge
    }

    [Fact]
    public void A_pad_moves_no_vertex_past_the_cap()
    {
        string dir = Slope(0.6);
        var before = Heights(dir, West);
        Assert.Equal(0, Run(dir, "--max-change", "0.5"));
        var after = Heights(dir, West);
        float max = before.Heights.Zip(after.Heights, (a, b) => Math.Abs(a - b)).Max();
        Assert.InRange(max, 0.4f, 0.5f + CubeTileCodec.Quantum);
    }

    [Fact]
    public void The_bytes_do_not_depend_on_the_jobs_and_a_second_run_is_refused()
    {
        string one = Slope(0.1), many = Slope(0.1);
        Assert.Equal(0, Run(one, "--jobs", "1"));
        Assert.Equal(0, Run(many, "--jobs", "8"));
        var a = Bytes(one);
        var b = Bytes(many);
        Assert.Equal(a.Keys.Order(), b.Keys.Order());
        foreach (var name in a.Keys) Assert.Equal(a[name], b[name]);
        Assert.Equal(3, Run(one));
        foreach (var (name, bytes) in Bytes(one)) Assert.Equal(a[name], bytes);
    }

    [Fact]
    public void Strength_zero_and_bad_arguments_change_nothing()
    {
        string dir = Slope(0.1);
        var before = Bytes(dir);
        Assert.Equal(0, Run(dir, "--strength", "0"));
        Assert.Equal(2, Run(dir, "--strength", "2"));
        Assert.Equal(2, Run(dir, "--max-change", "NaN"));
        Assert.Equal(2, Run(dir, "--cube-box", "--jobs"));
        Assert.Equal(2, Run(dir, "--nonsense", "1"));
        foreach (var (name, bytes) in Bytes(dir)) Assert.Equal(before[name], bytes);
    }

    [Fact]
    public void Missing_heights_stay_missing_and_a_leaf_with_nothing_keeps_its_bytes()
    {
        var holed = Flat(West, 0.05);
        double ground = holed.HeightAt(106, 105);
        for (int j = 100; j < 105; j++)
            for (int i = 100; i < 105; i++) holed.Heights[j * holed.Side + i] = float.NaN;
        var empty = LeafHeights.Encode(Flat(East, 0.05));
        string dir = Region(new()
        {
            [West] = [LeafHeights.Encode(holed), Buildings(Box(West, 100, 100, 112, 110, ground - 0.8))],
            [East] = [empty],
        });
        Assert.Equal(0, Run(dir));
        var after = Heights(dir, West);
        Assert.Equal(holed.Heights.Count(float.IsNaN), after.Heights.Count(float.IsNaN));
        Assert.Equal(empty.Payload, Read(dir, East).Find(LeafKind.Heights)!.Payload);
    }

    [Fact]
    public void Town_needs_roads_and_pads_refuses_a_region_that_has_them()
    {
        string bare = Slope(0.05);
        Assert.Equal(2, CubeGradeStage.Run(["--cube-grade", "town", "--cube-out", bare]));
        string roads = Region(new()
        {
            [West] = [LeafHeights.Encode(Flat(West, 0)), Buildings(Box(West, 100, 100, 112, 110, 559.2)), LeafRoads.Encode(CubeLeafSamples.Road())],
        });
        Assert.Equal(3, Run(roads));
        Assert.Equal(0, CubeGradeStage.Run(["--cube-grade", "town", "--cube-out", roads]));
        Assert.Equal(3, CubeGradeStage.Run(["--cube-grade", "town", "--cube-out", roads]));
    }

    [Fact]
    public void The_town_fill_joins_a_road_to_a_building_and_leaves_what_is_kept()
    {
        var w = new CubeGrade.Window { Cells = 40, Margin = 0, Ax = 1, Ay = 0, Bx = 0, By = 1, H = Enumerable.Repeat(100f, 41 * 41).ToArray() };
        var kinds = new CubeGrade.Kind[w.H.Length];
        var road = new float[w.H.Length];
        for (int j = 0; j <= 40; j++)
        {
            kinds[w.Index(10, j)] = CubeGrade.Kind.Road;
            road[w.Index(10, j)] = 101;
            kinds[w.Index(20, j)] = CubeGrade.Kind.Footprint;
        }
        kinds[w.Index(15, 20)] = CubeGrade.Kind.Keep;
        var d = CubeGrade.Town(w, kinds, road, _ => 1, cap: 2);
        Assert.InRange(d[w.Index(11, 10)], 0.7f, 1f);
        Assert.InRange(d[w.Index(19, 10)], 0.05f, 0.3f);
        Assert.Equal(0, d[w.Index(10, 10)]);   // the road's stored height
        Assert.Equal(0, d[w.Index(20, 10)]);
        Assert.Equal(0, d[w.Index(15, 20)]);
        Assert.All(CubeGrade.Town(w, kinds, road, _ => 0, cap: 2), v => Assert.Equal(0, v));   // open country
        Assert.All(CubeGrade.Town(w, kinds, road, _ => 1, cap: 0.25), v => Assert.InRange(v, -0.25f, 0.25f));
    }
}
