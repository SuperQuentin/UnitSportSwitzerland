using UnitSport.Trailer;
using Xunit;

namespace UnitSport.Tests;

public class CaptionLayoutTests
{
    [Fact]
    public void Only_a_frame_taller_than_wide_is_tall()
    {
        Assert.True(CaptionLayout.Tall(1080, 1920));
        Assert.False(CaptionLayout.Tall(1920, 1080));
        Assert.False(CaptionLayout.Tall(1080, 1080));
    }

    [Fact]
    public void Sizes_come_from_the_width_and_margins_from_the_safe_areas()
    {
        var a = CaptionLayout.For(1080, 1920);
        Assert.Equal(new TallCaptions(78, 45, 108, 49, 1080 * 0.08f, 1920 * 0.12f, 1920 * 0.22f), a);
        var taller = CaptionLayout.For(1080, 2340);
        Assert.Equal(a.Text, taller.Text);
        Assert.Equal(2340 * CaptionLayout.BottomSafe, taller.Bottom);
    }
}
