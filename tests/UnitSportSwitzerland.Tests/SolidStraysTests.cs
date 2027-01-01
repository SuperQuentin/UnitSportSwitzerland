using UnitSport.Tools.Preprocessor;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The far faces of a building solid (#2938): a long building keeps its roof, faces of another place go.</summary>
public class SolidStraysTests
{
    private static double[] Tri(params double[] p) => [.. p, p[0], p[1], p[2]];

    /// <summary>A box of triangles, the walls cut into <paramref name="parts"/> pieces a side along x.</summary>
    private static List<double[]> Box(double x0, double y0, double w, double d, double h, int parts = 1)
    {
        var l = new List<double[]>();
        void Quad(double[] a, double[] b, double[] c, double[] e) { l.Add(Tri([.. a, .. b, .. c])); l.Add(Tri([.. a, .. c, .. e])); }
        double x1 = x0 + w, y1 = y0 + d;
        foreach (double y in new[] { y0, y1 })
            for (int i = 0; i < parts; i++)
            {
                double a = x0 + w * i / parts, b = x0 + w * (i + 1) / parts;
                Quad([a, y, 0], [b, y, 0], [b, y, h], [a, y, h]);
            }
        foreach (double x in new[] { x0, x1 }) Quad([x, y0, 0], [x, y1, 0], [x, y1, h], [x, y0, h]);
        foreach (double z in new[] { 0, h }) Quad([x0, y0, z], [x1, y0, z], [x1, y1, z], [x0, y1, z]);
        return l;
    }

    /// <summary>A pier of 280 m whose small faces are all in the tower at one end, as Zurich's Dock A.</summary>
    private static List<double[]> PierWithTower()
    {
        var faces = Box(0, 0, 280, 25, 12);
        for (int i = 0; i < 20; i++) faces.AddRange(Box(5 + i * 0.5, 5, 0.5, 8, 40));
        return faces;
    }

    [Fact]
    public void A_long_building_keeps_its_roof_when_its_small_faces_are_at_one_end() =>
        Assert.Null(SolidStrays.Find(PierWithTower()));

    [Fact]
    public void Faces_of_another_place_go_and_only_they()
    {
        var house = Box(0, 0, 12, 10, 8);
        var faces = new List<double[]>(house);
        faces.AddRange(Box(470, 30, 6, 4, 3).Take(8));   // fewer than the house has, as in the source
        var stray = SolidStrays.Find(faces)!;
        Assert.All(Enumerable.Range(0, house.Count), i => Assert.False(stray[i]));
        Assert.All(Enumerable.Range(house.Count, faces.Count - house.Count), i => Assert.True(stray[i]));
    }

    [Fact]
    public void A_sliver_to_a_point_kilometres_away_goes_though_it_shares_a_corner()
    {
        var faces = Box(0, 0, 12, 10, 8);
        faces.Add(Tri(0, 0, 8, 12, 0, 8, 2300, 40, 8));
        var stray = SolidStrays.Find(faces)!;
        Assert.True(stray[^1]);
        Assert.Equal(1, stray.Count(s => s));
    }

    [Fact]
    public void A_face_far_under_the_house_goes_joined_or_not()
    {
        var faces = Box(0, 0, 12, 10, 8);
        faces.Add(Tri(0, 0, 0, 12, 0, 0, 6, 5, -320));
        Assert.Equal(1, SolidStrays.Find(faces)!.Count(s => s));
    }

    [Fact]
    public void An_ordinary_house_has_none() => Assert.Null(SolidStrays.Find(Box(0, 0, 12, 10, 8)));

    /// <summary>A Geneva tower's column (#3465): 254 vertices on one point from its floor down 320 m, joined to it.</summary>
    private static List<double[]> TowerWithNeedle(out int body)
    {
        var faces = Box(0, 0, 40, 30, 33, parts: 20);
        body = faces.Count;
        for (double z = 0; z > -320; z -= 53)
        {
            faces.Add(Tri(5, 5, z, 5, 5, z - 53, 5.02, 5, z - 53));
            faces.Add(Tri(5, 5, z, 5.02, 5, z - 53, 5.02, 5, z));
        }
        return faces;
    }

    [Fact]
    public void A_needle_under_a_tower_goes_whole_though_the_vertical_limit_would_keep_its_top()
    {
        var stray = SolidStrays.Find(TowerWithNeedle(out int body))!;
        Assert.All(Enumerable.Range(0, body), i => Assert.False(stray[i]));
        Assert.All(Enumerable.Range(body, stray.Length - body), i => Assert.True(stray[i]));
    }

    [Fact]
    public void Narrow_walls_standing_on_the_ground_stay() => Assert.Null(SolidStrays.Find(PierWithTower()));
}
