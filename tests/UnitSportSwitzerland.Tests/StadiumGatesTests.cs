using Godot;
using UnitSport.Terrain.Stadiums;
using Xunit;

namespace UnitSport.Tests;

/// <summary>The ways into a stadium made to be seen (#3144): colours, letters, names, portals and a way in for every hall.</summary>
public class StadiumGatesTests
{
    [Fact]
    public void Portals_and_their_lettering_stand_out_at_every_venue()
    {
        foreach (var s in StadiumCatalog.Real.Where(s => s.Kind != VenueKind.OpenAir))
        {
            var portal = StadiumGates.PortalColour(s.Seat, s.Facade);
            Assert.True(StadiumGates.Contrasts(portal, s.Facade), s.Name);
            Assert.True(StadiumGates.Ratio(portal, StadiumGates.Ink(portal)) >= 3f, s.Name);
            Assert.True(StadiumGates.Ratio(StadiumGates.Masonry(s.Facade), s.Facade) >= 1.3f, s.Name);
        }
    }

    [Fact]
    public void A_seat_colour_too_close_to_the_facade_or_too_dark_gives_way()
    {
        var grey = new Color(0.7f, 0.72f, 0.74f);
        var green = new Color(0.1f, 0.55f, 0.25f);
        Assert.Equal(green, StadiumGates.PortalColour(green, grey));
        Assert.NotEqual(grey, StadiumGates.PortalColour(grey, grey));
        Assert.True(StadiumGates.PortalColour(new Color(0.15f, 0.15f, 0.2f), grey).R > 0.5f);
    }

    [Fact]
    public void Gates_are_lettered_clockwise_from_north_whatever_the_rows_order()
    {
        var s = StadiumCatalog.Geneva with { Gates = [StadiumSide.West, StadiumSide.East] };
        Assert.Equal("A", StadiumGates.Letter(s, StadiumSide.East));
        Assert.Equal("B", StadiumGates.Letter(s, StadiumSide.West));
    }

    [Theory]
    [InlineData("THE HALL (ex Samsung Hall)", "THE HALL")]
    [InlineData("Stade de Genève", "STADE DE GENÈVE")]
    [InlineData("Zondacrypto Arena (Vaillant Arena)", "ZONDACRYPTO ARENA")]
    public void A_gate_shows_the_name_without_what_is_in_parentheses(string name, string shown) =>
        Assert.Equal(shown, StadiumGates.Name(name));

    [Fact]
    public void Every_roofed_venue_has_a_way_in()
    {
        // a gate on a side long enough to hold it, or the side doors at the stairs of a second tier
        foreach (var s in StadiumCatalog.Real.Where(s => s.Kind != VenueKind.OpenAir))
            Assert.True(s.Gates.Any(g => StadiumGates.HasGate(s, g)) || s.Tiers.Length > 1, s.Name);
    }

    [Theory]
    [InlineData(7f, true)]
    [InlineData(3.5f, true)]
    [InlineData(1.5f, false)]
    public void No_part_of_a_portal_is_in_its_opening(float width, bool gate)
    {
        const float sill = 0.5f, clear = 4.1f;
        var parts = StadiumGates.Parts(width, sill, clear, 30f, gate);
        Assert.NotEmpty(parts);
        foreach (var p in parts)
        {
            Assert.False(p.X0 < width && p.X1 > 0 && p.Y0 < clear && p.Y1 > sill, $"{p.Kind} in the opening");
            // near enough the wall to be drawn only
            Assert.InRange(p.Out, 0f, 0.3f);
        }
    }
}
