using UnitSport.Terrain.Format;
using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A street piece and the junction cap it ends on meet with no step (#3244).</summary>
public class CapSeamsTests
{
    // a cap 10 m square from x 0 to 10, z 0 to 10; its east edge (x 10) is the mouth of a street running east from (10, 5)
    // at 1.00 m, 10 m wide (z 0..10). The cap's mouth corners (10, 0) and (10, 10) took the other arms' 0.80 m, its middle
    // vertex (10, 5) 0.96 m, as RoadGen's blend left Servette's.
    private static RoadJunction Cap() => new()
    {
        Class = RoadClass.Major,
        Vertices = [0, 0.80f, 0, 10, 0.80f, 0, 10, 0.96f, 5, 10, 0.80f, 10, 0, 0.80f, 10, 5, 0.85f, 5],
        Indices = [0, 1, 5, 1, 2, 5, 2, 3, 5, 3, 4, 5, 4, 0, 5],
    };

    private static RoadSegment Street(float y = 1.00f, RoadFlags flags = RoadFlags.None) => new()
    {
        Class = RoadClass.Major, Width = 10, Flags = flags, Surface = RoadSurface.Paved,
        Points = [10, y, 5, 40, y + 0.6f, 5],
    };

    [Fact]
    public void The_cap_edge_on_a_piece_end_takes_its_height_and_the_cap_behind_it_follows_and_fades()
    {
        var cap = Cap();
        var stats = new CapSeams.Stats();
        CapSeams.Close([Street()], [cap], [], [], null, stats);
        // the three vertices on the end line: on the piece
        Assert.Equal(1.00f, cap.Vertices[1 * 3 + 1], 4);
        Assert.Equal(1.00f, cap.Vertices[2 * 3 + 1], 4);
        Assert.Equal(1.00f, cap.Vertices[3 * 3 + 1], 4);
        // the middle, 5 m in: the mouth's corrections by inverse square distance (0.12), faded by 5 of 6 m (0.02);
        // the far side, 10 m in, past the fade: unchanged; no vertex added
        Assert.Equal(0.87f, cap.Vertices[5 * 3 + 1], 4);
        Assert.Equal(0.80f, cap.Vertices[0 * 3 + 1], 4);
        Assert.Equal(0.80f, cap.Vertices[4 * 3 + 1], 4);
        Assert.Equal(6, cap.VertexCount);
        Assert.Equal(4, stats.Vertices);
        Assert.Equal(1, stats.Ends);
        Assert.Equal(0.20f, stats.Worst, 3);
    }

    [Fact]
    public void Paint_and_a_refuge_on_the_cap_move_with_it()
    {
        var cap = Cap();
        // a line across the cap near its mouth, 2 mm over it: at (9, 5) the surface was 0.85 + (0.96 - 0.85) * 0.8 = 0.938
        float before = 0.85f + (0.96f - 0.85f) * 0.8f + 0.002f;
        var line = new RoadPaint { Vertices = [9, before, 5, 1, 0.80f + 0.002f + 0.05f * 0.01f, 5] };
        var refuge = new RoadAreaProp { Vertices = [9, before, 5], Indices = [] };
        var pole = new RoadAreaProp { Vertices = [9, before + 3, 5], Indices = [] };
        CapSeams.Close([Street()], [cap], [line], [refuge, pole], null);
        // at (9, 5) the change is 0.8 of the mouth's middle vertex's 0.04 m and 0.2 of the cap's middle's 0.02 m
        Assert.Equal(before + 0.036f, line.Vertices[1], 3);
        Assert.Equal(before + 0.036f, refuge.Vertices[1], 3);
        // the far end of the line, 4 m short of the far side, takes only 0.2 of the cap's middle's 0.02 m; a thing 3 m over the cap is not on it
        Assert.Equal(0.80f + 0.002f + 0.0005f + 0.004f, line.Vertices[4], 4);
        Assert.Equal(before + 3, pole.Vertices[1], 4);
    }

    [Fact]
    public void A_bridge_a_rail_or_a_step_too_large_to_be_one_surface_is_left_alone()
    {
        var cap = Cap();
        CapSeams.Close([Street(flags: RoadFlags.Bridge)], [cap], [], [], null);
        Assert.Equal(0.96f, cap.Vertices[2 * 3 + 1], 4);
        var rail = new RoadSegment { Class = RoadClass.Railway, Width = 10, Surface = RoadSurface.Paved, Points = [10, 1, 5, 40, 1.6f, 5] };
        CapSeams.Close([rail], [cap], [], [], null);
        Assert.Equal(0.96f, cap.Vertices[2 * 3 + 1], 4);
        CapSeams.Close([Street(y: 2.0f)], [cap], [], [], null);
        Assert.Equal(0.96f, cap.Vertices[2 * 3 + 1], 4);
    }

    [Fact]
    public void A_vertex_past_the_piece_edge_or_off_its_end_line_is_not_put_on_the_piece()
    {
        // a 6 m piece: the cap's corners at z 0 and 10 lie 5 m off its axis, past its 3 m half width
        var cap = Cap();
        var narrow = new RoadSegment { Class = RoadClass.Minor, Width = 6, Surface = RoadSurface.Paved, Points = [10, 1, 5, 40, 1.6f, 5] };
        CapSeams.Close([narrow], [cap], [], [], null);
        Assert.Equal(1.00f, cap.Vertices[2 * 3 + 1], 4);
        // the corners only follow the middle's 0.04 m, faded over the 5 m between: 0.04 / 6
        Assert.Equal(0.80f + 0.04f / 6, cap.Vertices[1 * 3 + 1], 4);
        Assert.Equal(0.80f + 0.04f / 6, cap.Vertices[3 * 3 + 1], 4);
        // a piece ending 1 m short of the cap: no vertex on its end line
        cap = Cap();
        CapSeams.Close([new RoadSegment { Class = RoadClass.Major, Width = 10, Surface = RoadSurface.Paved, Points = [11, 1, 5, 40, 1.6f, 5] }], [cap], [], [], null);
        Assert.Equal(0.96f, cap.Vertices[2 * 3 + 1], 4);
    }

    [Fact]
    public void A_transition_piece_is_as_wide_as_its_strips_not_its_nominal_width()
    {
        // drawn west from x 40 to the cap's mouth at x 10 (so the mouth is its last point), 10 m nominal; its two car lanes are
        // 3 m each at the mouth and 3.5 m at its far end: the ribbon reaches 3 m either side at the cap, short of its corners
        var seg = new RoadSegment
        {
            Class = RoadClass.Major, Width = 10, Surface = RoadSurface.Paved, Points = [40, 1.6f, 5, 10, 1, 5],
            Attributes = new RoadAttributes(Flags: RoadAttrFlags.InTransition),
        };
        var t = new RoadTransition
        {
            Segment = seg, Stations = [0, 30], Centre = [0, 0], Anchor = 1,
            Strips = [new RoadTransitionStrip { Kind = StripKind.CarLane, Travel = -1, Widths = [3.5f, 3] },
                new RoadTransitionStrip { Kind = StripKind.CarLane, Travel = 1, Widths = [3.5f, 3] }],
        };
        var cap = Cap();
        CapSeams.Close([seg], [cap], [], [], [t], null);
        Assert.Equal(1.00f, cap.Vertices[2 * 3 + 1], 4);
        Assert.Equal(0.80f + 0.04f / 6, cap.Vertices[1 * 3 + 1], 4);
        Assert.Equal(0.80f + 0.04f / 6, cap.Vertices[3 * 3 + 1], 4);
        // without its transition the same piece reads 10 m wide and takes the corners too
        cap = Cap();
        CapSeams.Close([seg], [cap], [], [], null, null);
        Assert.Equal(1.00f, cap.Vertices[1 * 3 + 1], 4);
    }

    [Fact]
    public void Two_pieces_side_by_side_at_different_heights_do_not_stand_a_wall_in_the_cap()
    {
        // two 5 m pieces end side by side on the cap's east mouth, 11 cm apart in height; the vertices where they meet, 10 cm apart
        var cap = new RoadJunction
        {
            Class = RoadClass.Major,
            Vertices = [0, 0.80f, 0, 10, 0.80f, 0, 10, 0.80f, 4.95f, 10, 0.80f, 5.05f, 10, 0.80f, 10, 0, 0.80f, 10, 5, 0.80f, 5],
            Indices = [0, 1, 6, 1, 2, 6, 2, 3, 6, 3, 4, 6, 4, 5, 6, 5, 0, 6],
        };
        var low = new RoadSegment { Class = RoadClass.Road, Width = 5, Surface = RoadSurface.Paved, Points = [10, 0.80f, 2.5f, 40, 0.80f, 2.5f] };
        var high = new RoadSegment { Class = RoadClass.Road, Width = 5, Surface = RoadSurface.Paved, Points = [10, 0.91f, 7.5f, 40, 0.91f, 7.5f] };
        CapSeams.Close([low, high], [cap], [], [], null);
        float a = cap.Vertices[2 * 3 + 1], b = cap.Vertices[3 * 3 + 1];
        // the 10 cm edge between them rises no more than 8 %
        Assert.True(MathF.Abs(b - a) <= CapSeams.MaxEdgeSlope * 0.1f + 1e-4f, $"{a} {b}");
        // the far corners of each mouth still meet their pieces
        Assert.Equal(0.80f, cap.Vertices[1 * 3 + 1], 3);
        Assert.Equal(0.91f, cap.Vertices[4 * 3 + 1], 3);
    }
    // #3408: a big cap (0..10 m square, flat at 0.90 m) and a smaller one of another junction over its east side (x 8..14, z 2..8,
    // at 0.80 m, a centre vertex at (11, 5)), no piece ending on either
    private static RoadJunction Big(sbyte layer = 0) => new()
    {
        Class = RoadClass.Major, Layer = layer,
        Vertices = [0, 0.90f, 0, 10, 0.90f, 0, 10, 0.90f, 10, 0, 0.90f, 10, 5, 0.90f, 5],
        Indices = [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4],
    };

    private static RoadJunction Small(float y = 0.80f) => new()
    {
        Class = RoadClass.Road,
        Vertices = [8, y, 2, 14, y, 2, 14, y, 8, 8, y, 8, 11, y, 5],
        Indices = [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4],
    };

    // a cap's surface at (x, z), or null outside it
    private static float? SurfaceOf(RoadJunction c, float x, float z)
    {
        var v = c.Vertices; var ix = c.Indices;
        for (int t = 0; t + 2 < ix.Length; t += 3)
        {
            int a = ix[t] * 3, b = ix[t + 1] * 3, k = ix[t + 2] * 3;
            float den = (v[b + 2] - v[k + 2]) * (v[a] - v[k]) + (v[k] - v[b]) * (v[a + 2] - v[k + 2]);
            if (MathF.Abs(den) < 1e-9f) continue;
            float wa = ((v[b + 2] - v[k + 2]) * (x - v[k]) + (v[k] - v[b]) * (z - v[k + 2])) / den;
            float wb = ((v[k + 2] - v[a + 2]) * (x - v[k]) + (v[a] - v[k]) * (z - v[k + 2])) / den;
            float wc = 1 - wa - wb;
            if (wa >= -1e-4f && wb >= -1e-4f && wc >= -1e-4f) return wa * v[a + 1] + wb * v[b + 1] + wc * v[k + 1];
        }
        return null;
    }

    // the largest gap between the two caps at each one's vertices inside the other
    private static float VertexGap(RoadJunction p, RoadJunction q)
    {
        float worst = 0;
        foreach (var (a, b) in new[] { (p, q), (q, p) })
            for (int i = 0; i < a.VertexCount; i++)
                if (SurfaceOf(b, a.Vertices[i * 3], a.Vertices[i * 3 + 2]) is { } h) worst = MathF.Max(worst, MathF.Abs(h - a.Vertices[i * 3 + 1]));
        return worst;
    }

    // the largest gap between the two caps over their overlap, sampled every 10 cm
    private static float Gap(RoadJunction p, RoadJunction q)
    {
        float worst = 0;
        for (float x = 0; x <= 14.001f; x += 0.1f)
            for (float z = 0; z <= 10.001f; z += 0.1f)
                if (SurfaceOf(p, x, z) is { } a && SurfaceOf(q, x, z) is { } b) worst = MathF.Max(worst, MathF.Abs(a - b));
        return worst;
    }

    [Fact]
    public void Two_overlapping_caps_meet_on_one_surface_between_them_and_the_far_sides_stay()
    {
        var big = Big(); var small = Small();
        Assert.Equal(0.10f, Gap(big, small), 3);
        var stats = new CapSeams.Stats();
        CapSeams.Close([], [small, big], [], [], null, stats);
        // they agree at every vertex of one inside the other and, within their triangles, nearly everywhere (no vertex is
        // added): from 10 cm to under 1
        Assert.True(VertexGap(big, small) < 0.003f, $"vertex gap {VertexGap(big, small)}");
        Assert.True(Gap(big, small) < 0.01f, $"gap {Gap(big, small)}");
        // they meet between the two, not on either: the small one's west edge rose, the big one's east side came down
        Assert.InRange(small.Vertices[0 * 3 + 1], 0.82f, 0.88f);
        Assert.InRange(big.Vertices[1 * 3 + 1], 0.82f, 0.89f);
        // the far sides, 4 m and more from the overlap, nearly as they were (the triangles reaching into it tilt a little); no
        // vertex added
        Assert.InRange(small.Vertices[1 * 3 + 1], 0.80f, 0.82f);
        Assert.InRange(small.Vertices[2 * 3 + 1], 0.80f, 0.82f);
        Assert.InRange(big.Vertices[0 * 3 + 1], 0.88f, 0.90f);
        Assert.InRange(big.Vertices[3 * 3 + 1], 0.88f, 0.90f);
        Assert.Equal(5, small.VertexCount);
        Assert.Equal(2, stats.OverCaps);
        // the caps' order does not matter
        var big2 = Big(); var small2 = Small();
        CapSeams.Close([], [big2, small2], [], [], null);
        Assert.Equal(small.Vertices, small2.Vertices);
        Assert.Equal(big.Vertices, big2.Vertices);
    }

    [Fact]
    public void Paint_on_each_of_two_overlapping_caps_stays_on_its_own()
    {
        var big = Big(); var small = Small();
        var own = new RoadPaint { Vertices = [9, 0.802f, 5] };
        var others = new RoadPaint { Vertices = [9, 0.902f, 5] };
        CapSeams.Close([], [small, big], [own, others], [], null);
        Assert.Equal(SurfaceOf(small, 9, 5)!.Value + 0.002f, own.Vertices[1], 3);
        Assert.Equal(SurfaceOf(big, 9, 5)!.Value + 0.002f, others.Vertices[1], 3);
    }

    [Fact]
    public void A_piece_ending_over_two_caps_holds_both_at_its_height_and_a_bridge_or_a_pair_over_0_6_m_apart_is_left_alone()
    {
        // a piece ending on the small cap's west edge (x 8, z 2..8), running west at 0.80 m, inside the big cap: the small one's
        // two vertices stay on it, and the big one comes down to it there
        var street = new RoadSegment { Class = RoadClass.Road, Width = 6, Surface = RoadSurface.Paved, Points = [8, 0.80f, 5, -20, 0.80f, 5] };
        var big = Big(); var small = Small();
        CapSeams.Close([street], [small, big], [], [], null);
        Assert.Equal(0.80f, small.Vertices[0 * 3 + 1], 4);
        Assert.Equal(0.80f, small.Vertices[3 * 3 + 1], 4);
        Assert.Equal(0.80f, SurfaceOf(big, 8, 2)!.Value, 2);
        Assert.Equal(0.80f, SurfaceOf(big, 8, 8)!.Value, 2);
        Assert.True(VertexGap(big, small) < 0.003f, $"vertex gap {VertexGap(big, small)}");
        Assert.True(Gap(big, small) < 0.02f, $"gap {Gap(big, small)}");
        // a deck over it, and a cap 1 m below: neither moves
        small = Small();
        CapSeams.Close([], [small, Big(layer: 1)], [], [], null);
        Assert.Equal(0.80f, small.Vertices[0 * 3 + 1], 4);
        small = Small(y: -0.10f);
        var stats = new CapSeams.Stats();
        CapSeams.Close([], [small, Big()], [], [], null, stats);
        Assert.Equal(-0.10f, small.Vertices[0 * 3 + 1], 4);
        Assert.Equal(1, stats.OverLeft);
        // two caps 0.5 m apart on one side and 0.7 m on the other are not one surface either: neither moves
        var tilted = new RoadJunction
        {
            Class = RoadClass.Road,
            Vertices = [8, 0.40f, 2, 14, 0.40f, 2, 14, 0.40f, 8, 8, 0.20f, 8, 11, 0.35f, 5],
            Indices = [0, 1, 4, 1, 2, 4, 2, 3, 4, 3, 0, 4],
        };
        var big3 = Big();
        CapSeams.Close([], [tilted, big3], [], [], null);
        Assert.Equal(0.40f, tilted.Vertices[0 * 3 + 1], 4);
        Assert.All(Enumerable.Range(0, big3.VertexCount), i => Assert.Equal(0.90f, big3.Vertices[i * 3 + 1], 4));
    }
}
