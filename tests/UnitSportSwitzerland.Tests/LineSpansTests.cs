using UnitSport.Tools.RoadGen.Rewrite;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// #2725: a source line shared out among the links cut from it, so that an arm reads OSM's crossings along its own link's stretch.
/// A junction's gap between two links is shared; a hole where the line has no link is nobody's.
/// </summary>
public sealed class LineSpansTests
{
    private static Dictionary<int, (double Lo, double Hi, bool Forward)> Spans(double lineEnd, params (int, double, double)[] links) =>
        LineSpans.Of(lineEnd, links).ToDictionary(x => x.Id, x => x.Span);

    [Fact]
    public void A_line_under_one_link_is_its_whole_however_far_its_ends_lie()
    {
        // Geneva: a link ending 4 m short of its TLM line at a junction's clustered node still reads from the line's ends, as before
        var s = Spans(84, (7, 4, 80));
        Assert.Equal((0.0, 84.0, true), s[7]);
    }

    [Fact]
    public void Two_links_share_the_gap_a_junction_leaves_between_them()
    {
        var s = Spans(200, (1, 0, 58), (2, 64, 200));
        Assert.Equal(61, s[1].Hi, 6);
        Assert.Equal(61, s[2].Lo, 6);
        Assert.Equal(0, s[1].Lo, 6);
        Assert.Equal(200, s[2].Hi, 6);
    }

    [Fact]
    public void A_hole_where_the_line_has_no_link_is_nobodys()
    {
        // 60 m of the line under no link (merged into a dual carriageway): a crossing in it is no junction's
        var s = Spans(300, (1, 0, 100), (2, 160, 300));
        Assert.Equal(100, s[1].Hi, 6);
        Assert.Equal(160, s[2].Lo, 6);
    }

    [Fact]
    public void The_first_and_last_links_reach_the_line_ends_only_when_close()
    {
        var s = Spans(300, (1, 10, 100), (2, 104, 250));
        Assert.Equal(0, s[1].Lo, 6);      // 10 m short of the start: a junction's
        Assert.Equal(250, s[2].Hi, 6);    // 50 m short of the end: the line goes on with no link
    }

    [Fact]
    public void A_link_drawn_against_its_line_keeps_its_stretch_and_says_so()
    {
        var s = Spans(120, (1, 60, 0), (2, 62, 120));
        Assert.Equal((0.0, 61.0, false), (s[1].Lo, Math.Round(s[1].Hi, 6), s[1].Forward));
        Assert.True(s[2].Forward);
    }
}
