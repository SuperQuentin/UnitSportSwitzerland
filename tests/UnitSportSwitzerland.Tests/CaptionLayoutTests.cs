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

    [Theory]
    [InlineData("The battery takes over: lamp, fridge, TV.", 2 + 1)]
    [InlineData("About half a day of use.", 2)]
    [InlineData("The battery keeps some.", 2)]
    [InlineData("Four parts.", 1)]
    public void A_wrapped_caption_has_no_lone_short_last_line(string text, int lines)
    {
        // a letter a unit, 20 to a line
        var set = CaptionLayout.Balance(text, 20, s => s.Length).Split('\n');
        Assert.Equal(lines, set.Length);
        Assert.Equal(text, string.Join(' ', set));
        Assert.All(set, l => Assert.True(l.Length <= 20));
        if (set.Length > 1) Assert.Contains(' ', set[^1]);
    }
}
