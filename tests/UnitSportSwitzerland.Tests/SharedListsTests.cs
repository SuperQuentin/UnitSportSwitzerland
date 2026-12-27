using UnitSport.Core;
using Xunit;

namespace UnitSportSwitzerland.Tests;

public class SharedListsTests
{
    [Fact]
    public void Nothing_gone_is_the_same_list()
    {
        List<int> list = [1, 2, 3];
        Assert.Same(list, SharedLists.Without(list, x => x > 3));
        List<int> none = [];
        Assert.Same(none, SharedLists.Without(none, _ => true));
    }

    [Theory]
    [InlineData(new[] { 1, 2, 3 }, new[] { 2, 3 }, new[] { 1 })]
    [InlineData(new[] { 1, 2, 3 }, new[] { 1 }, new[] { 2, 3 })]
    [InlineData(new[] { 1, 2, 3 }, new[] { 3 }, new[] { 1, 2 })]
    [InlineData(new[] { 1, 2 }, new[] { 1, 2 }, new int[0])]
    public void Who_is_gone_is_left_out_and_the_order_stays(int[] all, int[] gone, int[] kept) =>
        Assert.Equal(kept, SharedLists.Without([.. all], gone.Contains));

    [Fact]
    public void Whoever_walks_the_list_is_not_disturbed_as_one_goes()
    {
        List<int> list = [1, 2, 3];
        var seen = new List<int>();
        var now = list;
        foreach (int x in list)
        {
            seen.Add(x);
            now = SharedLists.Without(now, y => y == 2);
        }
        Assert.Equal([1, 2, 3], seen);
        Assert.Equal([1, 3], now);
    }
}
