using UnitSport.Terrain.Format.Airports;
using Xunit;

namespace UnitSport.Tests;

/// <summary>A street that crosses a lane laid lower is one deck over it (#3112).</summary>
public class LaneDecksTests
{
    // a kerb's lane from the south to the north through a junction at (0, 0), which came down from 5 m to 0
    private static readonly StreetGrades.Meeting Junction = new(new(0, 0), 6, 5);

    private static List<SiteLane> Lanes(double low = 0.1) =>
    [
        new() { Line = [new(0, -40), new(0, -4)], Up = [0, low], Was = [0, 5], Half = 1.5 },
        new() { Line = [new(0, 4), new(0, 30)], Up = [low, 1.4], Was = [5, 1.4], Half = 1.5 },
    ];

    private static StreetGrades.Street Flat(SitePoint a, SitePoint b, double half = 3, double up = 5, bool other = false) => new([a, b], [up, up], half, other);

    [Fact]
    public void What_is_cut_at_a_lowered_junction_is_joined_over_it()
    {
        var deck = Assert.Single(LaneDecks.Of([Flat(new(-20, 0), new(-4, 0)), Flat(new(4, 0), new(22, 1)), Flat(new(22, 1), new(60, 1))], [Junction], Lanes()));
        Assert.Equal(new SitePoint(-4, 0), deck.Line[0]);
        Assert.Equal(new SitePoint(4, 0), deck.Line[^1]);
        Assert.All(deck.Up, u => Assert.Equal(5, u, 3));
        Assert.Equal(3, deck.Half);
        // the two beside the lane alone: farther on the bank does not reach it
        Assert.Equal(2, deck.Pieces.Count);
        // over the lane, its slab and the free height fit under it
        Assert.InRange(5 + LaneDecks.Lift - deck.Slab - 0.1, LaneDecks.Clear, 6);
    }

    [Fact]
    public void A_short_piece_whose_bank_reaches_the_lane_takes_the_next_along_and_a_bridge_ends_it()
    {
        List<StreetGrades.Street> streets = [Flat(new(-7, 0), new(-4, 0)), Flat(new(-25, 2), new(-7, 0)), Flat(new(4, 0), new(8, 0)), Flat(new(8, 0), new(40, 0), other: true)];
        var deck = Assert.Single(LaneDecks.Of(streets, [Junction], Lanes()));
        Assert.Equal(3, deck.Pieces.Count);
        Assert.Contains(deck.Pieces, p => p.From == new SitePoint(-25, 2));
        Assert.DoesNotContain(deck.Pieces, p => p.To == new SitePoint(40, 0));
    }

    [Fact]
    public void Nothing_is_joined_where_the_lane_has_no_room_or_nothing_goes_on()
    {
        List<StreetGrades.Street> across = [Flat(new(-20, 0), new(-4, 0)), Flat(new(4, 0), new(22, 0))];
        // a lane 2 m under it
        Assert.Empty(LaneDecks.Of(across, [Junction], Lanes(3)));
        // one that ends there, and two that meet at a corner
        Assert.Empty(LaneDecks.Of([across[0]], [Junction], Lanes()));
        Assert.Empty(LaneDecks.Of([across[0], Flat(new(-3, 4), new(-3, 30))], [Junction], Lanes()));
        // a junction nothing was laid lower at
        Assert.Empty(LaneDecks.Of(across, [new(new(100, 0), 6, 5)], Lanes()));
        Assert.Empty(LaneDecks.Of(across, [Junction], []));
    }

    /// <summary>Lanes, decks and all are kept with the airport's file as one peer hands it to another.</summary>
    [Fact]
    public void An_airport_keeps_its_decks()
    {
        var site = new AirportSite { Code = "T" };
        site.Landside.Decks = LaneDecks.Of([Flat(new(-20, 0), new(-4, 0)), Flat(new(4, 0), new(22, 0))], [Junction], Lanes());
        var back = Assert.Single(AirportSite.FromJson(site.ToJson()).Landside.Decks);
        Assert.Equal(site.Landside.Decks[0].Line, back.Line);
        Assert.Equal(site.Landside.Decks[0].Slab, back.Slab);
        Assert.Equal(2, back.Pieces.Count);
    }
}
