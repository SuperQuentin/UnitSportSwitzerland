using Xunit;

namespace UnitSport.Tests;

public class LazyAssertTests
{
    private int _built;
    private string Built() { _built++; return "costly"; }

    [Fact]
    public void AMessageIsBuiltOnlyWhenTheCheckFails()
    {
        bool yes = _built == 0;
        Assert.True(yes, $"{Built()}");
        Assert.False(!yes, $"{Built()}");
        Assert.Equal(0, _built);
        var t = Assert.ThrowsAny<Exception>(() => Assert.True(!yes, $"{Built()} {1.5f,6:F2}|{"a",-3}|{null as string}"));
        Assert.Equal($"costly {1.5f,6:F2}|a  |", t.Message);
        var f = Assert.ThrowsAny<Exception>(() => Assert.False(yes, $"{Built()}"));
        Assert.Equal("costly", f.Message);
        Assert.Equal(2, _built);
    }

    [Fact]
    public void APlainMessageAndNoneStillWork()
    {
        bool no = _built > 0;
        Assert.Equal("plain", Assert.ThrowsAny<Exception>(() => Assert.True(no, "plain")).Message);
        Assert.ThrowsAny<Exception>(() => Assert.True(no));
        bool? unknown = null;
        Assert.ThrowsAny<Exception>(() => Assert.True(unknown, $"{Built()}"));
    }
}
