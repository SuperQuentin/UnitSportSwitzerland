using UnitSport.Avatar;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>user://looks.json (#2550, src/Avatar/SavedLooks.cs, linked in): parse, clamp, replace, never throw.</summary>
public class SavedLooksTests
{
    private static readonly SavedLooks.Limits Limits = new(6, 22, 8, 12, 13, 12);

    private const string Quentin =
        "{\"looks\":[{\"name\":\"Quentin\",\"appearance\":{\"build\":2,\"face\":5,\"eyes\":1,\"skin\":3,\"hair\":6,\"hairColour\":4}}]}";

    [Fact]
    public void Parses_the_tools_format()
    {
        var looks = SavedLooks.Parse(Quentin, Limits);
        var l = Assert.Single(looks.Items);
        Assert.Equal("Quentin", l.Name);
        Assert.Equal(new AppearanceCode(2, 5, 1, 3, 6, 4), l.Look);
        Assert.Null(looks.Warning);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Missing_or_empty_is_an_empty_list(string? text) => Assert.Empty(SavedLooks.Parse(text, Limits).Items);

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"looks\":42}")]
    [InlineData("{\"looks\":[1,null,{\"name\":5},{\"name\":\"x\"}]}")]
    public void Corrupt_is_an_empty_list_not_a_crash(string text) => Assert.Empty(SavedLooks.Parse(text, Limits).Items);

    [Fact]
    public void Corrupt_file_leaves_a_warning() => Assert.NotNull(SavedLooks.Parse("{not json", Limits).Warning);

    [Fact]
    public void Indices_are_clamped_and_missing_fields_are_zero()
    {
        var l = SavedLooks.Parse(
            "{\"looks\":[{\"name\":\"a\",\"appearance\":{\"build\":99,\"face\":-4,\"eyes\":7.9,\"skin\":\"x\",\"hair\":13}}]}", Limits).Items[0].Look;
        Assert.Equal(new AppearanceCode(5, 0, 7, 0, 12, 0), l);
    }

    [Fact]
    public void Set_replaces_by_name_in_place_ignoring_case()
    {
        var looks = SavedLooks.Parse(Quentin, Limits);
        looks.Set("Anna", new AppearanceCode(1, 1, 1, 1, 1, 1));
        looks.Set("  quentin ", new AppearanceCode(0, 0, 0, 0, 0, 0));
        Assert.Equal(2, looks.Items.Count);
        Assert.Equal("quentin", looks.Items[0].Name);
        Assert.Equal(new AppearanceCode(0, 0, 0, 0, 0, 0), looks.Items[0].Look);
    }

    [Fact]
    public void Remove_and_names()
    {
        var looks = SavedLooks.Parse(Quentin, Limits);
        Assert.True(looks.Has("QUENTIN"));
        Assert.False(looks.Remove("nobody"));
        Assert.True(looks.Remove("quentin"));
        Assert.Empty(looks.Items);
        looks.Set("   ", default);
        Assert.Empty(looks.Items);
        Assert.Equal("a b", SavedLooks.Clean("  a \n b "));
        Assert.Equal(SavedLooks.MaxNameLength, SavedLooks.Clean(new string('x', 99)).Length);
    }

    [Fact]
    public void Round_trips()
    {
        var looks = SavedLooks.Parse(Quentin, Limits);
        looks.Set("Ünï \"quoted\"", new AppearanceCode(3, 4, 5, 6, 7, 8));
        var back = SavedLooks.Parse(looks.ToJson(), Limits);
        Assert.Equal(looks.Items, back.Items);
    }
}
