using UnitSport.Avatar;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The saved suit designs (src/Avatar/FursuitDesigns.cs, linked in): parsing never throws, bad rows are dropped (#2178).</summary>
public class FursuitDesignsTests
{
    private static string Code(byte ears = 1) => new Fursuit { Ears = (FursuitEars)ears, Main = new(1, 2, 3) }.Encode();

    [Fact]
    public void Round_trips_a_list()
    {
        var list = new List<FursuitDesign>();
        Assert.True(FursuitDesigns.Upsert(list, "Fox", Code(1)));
        Assert.True(FursuitDesigns.Upsert(list, "Cat", Code(5)));
        var back = FursuitDesigns.Parse(FursuitDesigns.ToJson(list), out bool ok);
        Assert.True(ok);
        Assert.Equal(list, back);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Empty_is_an_empty_list_not_an_error(string? json)
    {
        Assert.Empty(FursuitDesigns.Parse(json, out bool ok));
        Assert.True(ok);
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"designs\": 5}")]
    [InlineData("\"hello\"")]
    public void A_bad_file_is_reported_and_gives_nothing(string json)
    {
        Assert.Empty(FursuitDesigns.Parse(json, out bool ok));
        Assert.False(ok);
    }

    [Fact]
    public void Bad_rows_are_dropped_and_good_ones_kept()
    {
        string json = $$"""
            {"version":1,"designs":[
              {"name":"Good","code":"{{Code()}}"},
              {"name":"","code":"{{Code()}}"},
              {"name":"NoCode"},
              {"name":"BadCode","code":"!!!"},
              {"name":5,"code":"{{Code()}}"},
              7,
              {"name":"good","code":"{{Code(3)}}"}
            ]}
            """;
        var list = FursuitDesigns.Parse(json, out bool ok);
        Assert.True(ok);
        var one = Assert.Single(list);   // the second "good" replaces the first (names are case-insensitive)
        Assert.Equal("Good", one.Name);
        Assert.Equal(Code(3), one.Code);
    }

    [Fact]
    public void Names_are_cleaned_and_codes_checked()
    {
        var list = new List<FursuitDesign>();
        Assert.False(FursuitDesigns.Upsert(list, "  ", Code()));
        Assert.False(FursuitDesigns.Upsert(list, "x", "nonsense"));
        Assert.False(FursuitDesigns.Upsert(list, "x", new string('A', Fursuit.MaxCodeLength + 1)));
        Assert.True(FursuitDesigns.Upsert(list, "  a\tb" + new string('z', 100), Code()));
        Assert.True(list[0].Name.Length <= FursuitDesigns.MaxNameLength);
        Assert.DoesNotContain('\t', list[0].Name);
    }

    [Fact]
    public void The_list_is_capped_and_entries_can_be_removed()
    {
        var list = new List<FursuitDesign>();
        for (int i = 0; i < FursuitDesigns.MaxDesigns; i++) Assert.True(FursuitDesigns.Upsert(list, "d" + i, Code()));
        Assert.False(FursuitDesigns.Upsert(list, "one more", Code()));
        Assert.True(FursuitDesigns.Upsert(list, "D3", Code(2)));   // replacing is still fine when full
        Assert.True(FursuitDesigns.Remove(list, "d0"));
        Assert.False(FursuitDesigns.Remove(list, "d0"));
        Assert.Equal(FursuitDesigns.MaxDesigns - 1, list.Count);
    }

    [Fact]
    public void Codes_longer_than_the_cap_are_no_suit()
    {
        Assert.Null(Fursuit.Decode(new string('A', Fursuit.MaxCodeLength + 1)));
        var full = new Fursuit().WithLayers(Enumerable.Repeat(new PaintLayer(FursuitRegion.Head, FursuitPattern.Stripes, new(1, 2, 3), 4, 2, true), 8));
        Assert.True(full.Encode().Length <= Fursuit.MaxCodeLength);
        Assert.NotNull(Fursuit.Decode(full.Encode()));
    }
}
