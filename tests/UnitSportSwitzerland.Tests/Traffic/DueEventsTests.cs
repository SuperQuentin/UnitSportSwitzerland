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

    /// <summary>It never came back: the game froze at the first event whenever nobody listened. On a thread of its own, so that it fails instead of
    /// hanging; not one of the pool's, which the tests beside it can keep busy for longer than the limit.</summary>
    [Fact]
    public void With_nobody_listening_what_is_due_leaves_the_queue()
    {
        var q = Three();
        void Tell(DateTime now)
        {
            var t = new Thread(() => q.Tell("LSXX", now, null)) { IsBackground = true };
            t.Start();
            Assert.True(t.Join(TimeSpan.FromSeconds(30)), "it never came back");
        }
        Tell(T.AddSeconds(1));
        Assert.Equal(1, q.Count);
        Tell(T.AddSeconds(2));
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
