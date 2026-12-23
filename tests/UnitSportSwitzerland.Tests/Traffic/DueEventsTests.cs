using UnitSport.Airports.Traffic;
using Xunit;

namespace UnitSportSwitzerland.Tests.Traffic;

public class DueEventsTests
{
    private static readonly DateTime T = new(2027, 7, 15, 12, 0, 0, DateTimeKind.Utc);

    private static DueEvents Three()
    {
        var q = new DueEvents();
        for (int i = 0; i < 3; i++) q.Add(new TrafficEvent(T.AddSeconds(i), TrafficEventKind.Touchdown, i + 1));
        return q;
    }

    /// <summary>It never came back: the game froze at the first event whenever nobody listened. On a worker, so that it fails instead of hanging.</summary>
    [Fact]
    public async Task With_nobody_listening_what_is_due_leaves_the_queue()
    {
        var q = Three();
        await Task.Run(() => q.Tell("LSXX", T.AddSeconds(1), null)).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, q.Count);
        await Task.Run(() => q.Tell("LSXX", T.AddSeconds(2), null)).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, q.Count);
    }

    [Fact]
    public void A_listener_hears_each_once_in_order_when_it_is_due()
    {
        var q = Three();
        var heard = new List<int>();
        q.Tell("LSXX", T.AddSeconds(-1), (_, e) => heard.Add(e.Aircraft));
        Assert.Empty(heard);
        q.Tell("LSXX", T.AddSeconds(1), (_, e) => heard.Add(e.Aircraft));
        q.Tell("LSXX", T.AddSeconds(9), (_, e) => heard.Add(e.Aircraft));
        Assert.Equal([1, 2, 3], heard);
    }
}
