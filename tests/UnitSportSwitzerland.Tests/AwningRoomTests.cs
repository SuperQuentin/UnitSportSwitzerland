using Godot;
using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3372: an awning gives way to the posts before its front.</summary>
public class AwningRoomTests
{
    // a front looking along +Z: along the wall is +X
    private static List<AwningRoom.Piece> Around(float span, float reach, params (float Along, float Out)[] posts) =>
        AwningRoom.Around(Vector3.Zero, Vector3.Back, span, reach, posts.Select(p => new StreetPost(PostKind.Lamp, p.Along, p.Out, 0.12f)).ToList());

    [Fact]
    public void Nothing_in_the_way_leaves_it_as_planned()
    {
        var planned = new AwningRoom.Piece(0, 6, 2.2f);
        Assert.Equal([planned], Around(6, 2.2f));
        Assert.Equal([planned], AwningRoom.Around(Vector3.Zero, Vector3.Back, 6, 2.2f, null));
        Assert.Equal([planned], Around(6, 2.2f, (0, 2.6f), (3.5f, 1f), (0, -0.5f)));   // past its edge, beside it, behind the wall
    }

    [Fact]
    public void A_post_at_its_edge_shortens_it_whole()
    {
        var one = Assert.Single(Around(6, 2.2f, (1, 2.2f)));
        Assert.Equal(6, one.Span);
        Assert.Equal(2.2f - 0.12f - AwningRoom.Gap, one.Out, 3);
    }

    [Fact]
    public void A_post_near_the_wall_parts_it_in_two()
    {
        var two = Around(6, 2.2f, (0.5f, 1.2f));
        Assert.Equal(2, two.Count);
        Assert.All(two, p => Assert.Equal(2.2f, p.Out));
    }

    [Fact]
    public void A_post_near_its_end_leaves_one_narrower()
    {
        var one = Assert.Single(Around(4, 1.3f, (1.5f, 0.7f)));
        Assert.True(one.Along < 0 && one.Span > 2.5f);
    }

    [Fact]
    public void A_narrow_one_with_a_post_by_the_wall_is_left_out() => Assert.Empty(Around(2, 1.3f, (0, 0.6f)));

    [Fact]
    public void None_is_ever_drawn_through_a_post()
    {
        var dice = new Random(3372);
        for (int i = 0; i < 5000; i++)
        {
            float span = 1.5f + dice.NextSingle() * 9, reach = i % 2 == 0 ? 1.3f : 2.2f;
            var posts = Enumerable.Range(0, dice.Next(1, 5)).Select(_ => ((dice.NextSingle() - 0.5f) * 11, dice.NextSingle() * 3)).ToArray();
            foreach (var p in Around(span, reach, posts))
            {
                Assert.True(p.Out >= AwningRoom.MinOut && p.Out <= reach && Math.Abs(p.Along) + p.Span / 2 <= span / 2 + 1e-3f);
                foreach (var (along, o) in posts)
                    Assert.False(o > 0 && o - 0.12f < p.Out && Math.Abs(along - p.Along) - 0.12f < p.Span / 2, $"post {along},{o} in {p}");
            }
        }
    }

    [Fact]
    public void It_looks_along_the_wall_as_the_front_does()
    {
        // a front facing east: along its wall is north to south, (z, -x) of its outward
        var pieces = AwningRoom.Around(new Vector3(10, 0, 20), Vector3.Right, 6, 1.3f, [new StreetPost(PostKind.Sign, 10.7f, 18, 0.12f)]);
        Assert.All(pieces, p => Assert.True(Math.Abs(p.Along - 2) > p.Span / 2));
    }
}
