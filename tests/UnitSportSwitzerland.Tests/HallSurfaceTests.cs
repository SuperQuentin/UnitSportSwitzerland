using Godot;
using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What a terminal's surfaces are made of (#3467), in the vertex colours' alpha. The meshes themselves are walked by <c>--terminalcheck</c>: their builders need the engine.</summary>
public class HallSurfaceTests
{
    [Fact]
    public void A_surface_reads_back_and_stays_in_a_shade_of_its_colour()
    {
        foreach (var s in Enum.GetValues<HallSurface>())
        {
            var c = new Color(0.5f, 0.6f, 0.7f).As(s);
            Assert.True(c.A >= 0.5f);
            Assert.Equal(s, HallSurfaces.Of(c.Dim(0.7f)));
            // as a mesh keeps it: a byte
            Assert.Equal(s, HallSurfaces.Of(c with { A = MathF.Round(c.A * 255) / 255 }));
            Assert.Equal(1, HallSurfaces.Bare(c).A);
        }
        Assert.Equal(0.35f, HallSurfaces.Bare(new Color(1, 1, 1, 0.35f)).A);
    }

    [Theory]
    [InlineData("LSGG", HallFloor.Terrazzo, HallFloor.FineTerrazzo)]
    [InlineData("LSZH", HallFloor.Granite, HallFloor.Granite)]
    [InlineData("CYXU", HallFloor.Granite, HallFloor.Pile)]
    [InlineData("LFSB", HallFloor.Granite, HallFloor.Granite)]
    public void An_airport_has_the_floor_of_its_photos(string icao, float land, float air)
    {
        var f = HallFloor.Of(icao);
        Assert.Equal((land, air), (f.Land.A, f.Air.A));
    }
}
