using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What is drawn of a building with room doors (#2342): 0 corridor, 1 lobby (an arch), 2 ballroom (door 0), 3 its store (door 1), 4 bar (door 2); street door 3 into the lobby.</summary>
public class RoomGraphTests
{
    private static readonly RoomGraph Graph = new(5, [new(0, 1), new(0, 2, 0), new(2, 3, 1), new(0, 4, 2), new(1, 5, 3)]);

    private static string Shown(string open, params int[] eyes)
    {
        var seeds = new bool[6];
        foreach (int e in eyes) seeds[e] = true;
        var shown = new bool[6];
        Array.Fill(shown, true);   // whatever was there before
        Graph.Flood(seeds, open.Select(c => c == '1').ToArray(), shown);
        return string.Concat(shown.Select(s => s ? '1' : '0'));
    }

    [Theory]
    [InlineData("0000", 0, "110000")]   // from the corridor, everything shut: the lobby through its arch, no more
    [InlineData("1000", 0, "111000")]   // the ballroom's door open
    [InlineData("0100", 0, "110000")]   // the store's open behind the ballroom's shut one
    [InlineData("1100", 0, "111100")]   // through one room into the next
    [InlineData("0000", 2, "001000")]   // inside the ballroom
    [InlineData("1010", 4, "111010")]   // from the bar across the corridor into the ballroom
    [InlineData("0000", 5, "000001")]   // on the street, the door shut
    [InlineData("1001", 5, "111001")]   // on the street, looking in by the open door
    public void A_room_is_drawn_when_an_open_way_leads_to_it(string open, int eye, string expected) => Assert.Equal(expected, Shown(open, eye));

    [Fact]
    public void Two_eyes_draw_what_either_sees() => Assert.Equal("110110", Shown("0000", 1, 3, 4));

    [Fact]
    public void No_eye_draws_nothing() => Assert.Equal("000000", Shown("1111"));
}
