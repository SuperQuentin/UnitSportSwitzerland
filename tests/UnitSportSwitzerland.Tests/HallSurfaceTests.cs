using Godot;
using UnitSport.Airports.Terminal;
using UnitSport.Interiors;
using Xunit;

namespace UnitSport.Tests;

/// <summary>What a terminal's surfaces are made of (#3467), in the vertex colours' alpha: a stray one is a handrail of concrete, or a finish of the figures' material on the building's outside.</summary>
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

    [Fact]
    public void Every_face_of_a_terminal_says_a_surface_or_none_and_its_outside_none()
    {
        var shape = new TerminalShape(PlannedTerminals.Sample("yxu"));
        var seen = new HashSet<HallSurface>();
        void Inside(IEnumerable<Color> colours, string what)
        {
            foreach (var c in colours)
            {
                // a lamp, a screen, glass
                if (c.A < 0.5f) continue;
                var s = HallSurfaces.Of(c);
                Assert.True(s != HallSurface.None || c.A == 1, $"{what}: alpha {c.A} says nothing");
                seen.Add(s);
            }
        }
        foreach (var tile in shape.Tiles)
        {
            var mesh = InteriorMeshBuilder.TerminalSection(shape, tile);
            Inside(mesh.Inside.Colors, $"{tile}");
            foreach (var s in mesh.Steps) Inside(s.Mesh.Colors, $"{tile} steps");
        }
        foreach (var s in new[] { HallSurface.FloorLand, HallSurface.FloorAir, HallSurface.JointAir, HallSurface.Vinyl, HallSurface.Wall, HallSurface.Ceiling, HallSurface.Metal, HallSurface.Frame, HallSurface.Rubber, HallSurface.Fabric, HallSurface.Concrete })
            Assert.Contains(s, seen);
        var (cabin, _, leaf) = InteriorMeshBuilder.TerminalLift(2.4f, 2.4f);
        Inside(cabin.Colors.Concat(leaf.Colors), "lift");

        Assert.All(InteriorMeshBuilder.TerminalShell(shape).Outside.Colors, c => Assert.Equal(1, c.A));
        foreach (var part in new[] { InteriorMeshBuilder.BridgeTunnel(0, 2, 12), InteriorMeshBuilder.BridgeRoom(), InteriorMeshBuilder.BridgeCab(), InteriorMeshBuilder.BridgeShutter(), InteriorMeshBuilder.BridgeFlap() })
        {
            Assert.All(part.Outside.Colors, c => Assert.Equal(1, c.A));
            Inside(part.Inside.Colors, "bridge");
        }
    }

    [Theory]
    [InlineData("LSGG", HallFloor.Terrazzo, HallFloor.Terrazzo)]
    [InlineData("LSZH", HallFloor.Granite, HallFloor.Granite)]
    [InlineData("CYXU", HallFloor.Granite, HallFloor.Pile)]
    [InlineData("LFSB", HallFloor.Granite, HallFloor.Granite)]
    public void An_airport_has_the_floor_of_its_photos(string icao, float land, float air)
    {
        var f = HallFloor.Of(icao);
        Assert.Equal((land, air), (f.Land.A, f.Air.A));
    }
}
