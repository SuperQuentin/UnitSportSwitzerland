using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Meshing;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// Ontario's lane arrows (#2513): OTM Book 11 Fig. 53's three outlines, read off the figure's vector paths, drawn in place of
/// the SSV arrows on Ontario tiles. Swiss arrows are not touched.
/// </summary>
public class OtmArrowsTests
{
    /// <summary>The corners of the OTM outline drawn for these moves.</summary>
    public static int Corners(PaintArrow kind) => kind switch
    {
        PaintArrow.Straight => 7,
        PaintArrow.Left or PaintArrow.Right => 21,
        _ => 27,
    };

    /// <summary>An arrow of these moves, tail at the origin heading north (X east, Z south), redrawn: (forward, left) per corner.</summary>
    private static (List<(double F, double L)> Corners, RoadPaint Paint) Otm(PaintArrow kind)
    {
        var otm = PaintEmitter.OtmArrow(PaintEmitter.Arrow(0, 0, 0, 0, -1, kind, 0));
        Assert.NotNull(otm);
        var c = new List<(double, double)>();
        for (int i = 0; i + 2 < otm!.Vertices.Length; i += 3) c.Add((-otm.Vertices[i + 2], -otm.Vertices[i]));
        return (c, otm);
    }

    [Theory]
    // Fig. 53 measured on its 15 x 30 cm grid: length, width
    [InlineData(PaintArrow.Straight, 6.902, 0.737)]
    [InlineData(PaintArrow.Right, 5.983, 1.352)]
    [InlineData(PaintArrow.Left, 5.983, 1.352)]
    [InlineData(PaintArrow.Straight | PaintArrow.Right, 9.713, 1.597)]
    [InlineData(PaintArrow.Straight | PaintArrow.Left, 9.713, 1.597)]
    public void Each_arrow_has_fig_53s_size_its_front_where_the_ssv_arrows_was(PaintArrow kind, double length, double width)
    {
        var (c, paint) = Otm(kind);
        Assert.Equal(Corners(kind), c.Count);
        Assert.Equal((byte)kind, paint.Variant);
        Assert.Equal(PaintEmitter.ArrowLength, c.Max(p => p.F), 3);
        Assert.Equal(length, c.Max(p => p.F) - c.Min(p => p.F), 2);
        Assert.Equal(width, c.Max(p => p.L) - c.Min(p => p.L), 2);
        Assert.Equal(0, (c.Max(p => p.L) + c.Min(p => p.L)) * 0.5, 2);
        // the triangles tile the outline: n - 2 of them, their areas adding up to the outline's, every one turned as the SSV
        // arrow's (the ear clip faces them all one way, whichever way the outline runs)
        Assert.Equal((c.Count - 2) * 3, paint.Indices.Length);
        double outline = 0, sum = 0;
        for (int i = 0; i < c.Count; i++)
            outline += c[i].F * c[(i + 1) % c.Count].L - c[(i + 1) % c.Count].F * c[i].L;
        int face = Math.Sign(Turn(PaintEmitter.Arrow(0, 0, 0, 0, -1, kind, 0), 0));
        for (int t = 0; t < paint.Indices.Length; t += 3)
        {
            double area = Turn(paint, t);
            Assert.True(Math.Sign(area) == face || Math.Abs(area) < 1e-6);
            sum += area;
        }
        Assert.Equal(Math.Abs(outline), Math.Abs(sum), 3);
    }

    /// <summary>Twice the signed area of a paint's triangle in the tile's (x, z).</summary>
    private static double Turn(RoadPaint p, int t)
    {
        var v = p.Vertices;
        int a = p.Indices[t] * 3, b = p.Indices[t + 1] * 3, d = p.Indices[t + 2] * 3;
        return (v[b] - v[a]) * (v[d + 2] - v[a + 2]) - (v[d] - v[a]) * (v[b + 2] - v[a + 2]);
    }

    [Fact]
    public void A_left_arrow_is_its_rights_mirror_and_its_head_points_square_to_the_side()
    {
        foreach (var (left, right) in new[] { (PaintArrow.Left, PaintArrow.Right),
                     (PaintArrow.Straight | PaintArrow.Left, PaintArrow.Straight | PaintArrow.Right) })
        {
            var l = Otm(left).Corners.Select(p => (Math.Round(p.F, 4), Math.Round(-p.L, 4))).OrderBy(p => p).ToList();
            var r = Otm(right).Corners.Select(p => (Math.Round(p.F, 4), Math.Round(p.L, 4))).OrderBy(p => p).ToList();
            Assert.Equal(r, l);
        }
        // a turn's tip, its rightmost point, lies 1.6 m behind its front: the head points to the side, not ahead
        var turn = Otm(PaintArrow.Right).Corners;
        var tip = turn.MinBy(p => p.L);
        Assert.Equal(PaintEmitter.ArrowLength - (5.983 - 3.885), tip.F, 2);
        // the through arrow's tip is its front, on the lane's middle
        var through = Otm(PaintArrow.Straight).Corners.MaxBy(p => p.F);
        Assert.Equal(0, through.L, 1);
    }

    [Fact]
    public void Only_ontarios_rules_redraw_and_a_swiss_arrow_stays_as_it_was()
    {
        foreach (var kind in new[] { PaintArrow.Straight, PaintArrow.Left, PaintArrow.Right,
                     PaintArrow.Straight | PaintArrow.Left, PaintArrow.Straight | PaintArrow.Right })
        {
            var ssv = PaintEmitter.Arrow(3, 1, 4, 1, 0, kind, 1.2);
            var swiss = new List<RoadPaint> { ssv };
            MarkingRules.Swiss.Finish(swiss);
            Assert.Same(ssv, swiss[0]);
            var ontario = new List<RoadPaint> { ssv };
            MarkingRules.Ontario.Finish(ontario);
            Assert.Equal(Corners(kind) * 3, ontario[0].Vertices.Length);
        }
    }

    /// <summary>
    /// Fig. 53's through+turn is 3.2 m longer than the SSV arrow and keeps its front, so it reaches further back: in the Ontario
    /// zone of the test region no arrow runs into another (a corner of one inside the other's triangles).
    /// </summary>
    [Fact]
    public void No_ontario_arrow_in_the_test_region_runs_into_another()
    {
        foreach (var tile in OntarioBikePaintTests.OntarioTiles())
        {
            var arrows = tile.Paint.Where(p => p.Type == PaintType.Arrow).ToList();
            for (int i = 0; i < arrows.Count; i++)
                for (int j = 0; j < arrows.Count; j++)
                    if (i != j)
                        for (int k = 0; k + 2 < arrows[i].Vertices.Length; k += 3)
                            Assert.False(Inside(arrows[j], arrows[i].Vertices[k], arrows[i].Vertices[k + 2]),
                                $"tile {tile.Id}: a {(PaintArrow)arrows[i].Variant} arrow's corner at ({arrows[i].Vertices[k]:0.0}, "
                                + $"{arrows[i].Vertices[k + 2]:0.0}) lies in a {(PaintArrow)arrows[j].Variant} arrow");
        }
    }

    private static bool Inside(RoadPaint p, double x, double z)
    {
        var v = p.Vertices;
        for (int t = 0; t < p.Indices.Length; t += 3)
        {
            int a = p.Indices[t] * 3, b = p.Indices[t + 1] * 3, d = p.Indices[t + 2] * 3;
            double s1 = (v[b] - v[a]) * (z - v[a + 2]) - (x - v[a]) * (v[b + 2] - v[a + 2]);
            double s2 = (v[d] - v[b]) * (z - v[b + 2]) - (x - v[b]) * (v[d + 2] - v[b + 2]);
            double s3 = (v[a] - v[d]) * (z - v[d + 2]) - (x - v[d]) * (v[a + 2] - v[d + 2]);
            // strictly inside, by a centimetre's margin
            if ((s1 > 1e-2 && s2 > 1e-2 && s3 > 1e-2) || (s1 < -1e-2 && s2 < -1e-2 && s3 < -1e-2)) return true;
        }
        return false;
    }
}
