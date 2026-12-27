using System.Collections.Generic;
using Godot;
using UnitSport.Terrain;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>
/// The slot between two neighbours' party walls (#3052): found only between walls back to back a few centimetres
/// apart, side by side, and only on the stretch where they face each other.
/// </summary>
public class PartyWallSlotsTests
{
    /// <summary>A box solid: floor, flat roof and four walls (wound one way, or the other when flipped), from y0 to y1.</summary>
    private static Building Box(float x0, float z0, float x1, float z1, float y0 = 0f, float y1 = 10f, bool flip = false)
    {
        var t = new List<float>();
        void Tri(Vector3 a, Vector3 b, Vector3 c)
        {
            if (flip) (b, c) = (c, b);
            t.AddRange(new[] { a.X, a.Y, a.Z, b.X, b.Y, b.Z, c.X, c.Y, c.Z });
        }
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }
        Quad(new(x0, y1, z0), new(x1, y1, z0), new(x1, y1, z1), new(x0, y1, z1));
        Quad(new(x0, y0, z0), new(x0, y0, z1), new(x1, y0, z1), new(x1, y0, z0));
        Quad(new(x0, y0, z0), new(x1, y0, z0), new(x1, y1, z0), new(x0, y1, z0));
        Quad(new(x1, y0, z0), new(x1, y0, z1), new(x1, y1, z1), new(x1, y1, z0));
        Quad(new(x1, y0, z1), new(x0, y0, z1), new(x0, y1, z1), new(x1, y1, z1));
        Quad(new(x0, y0, z1), new(x0, y0, z0), new(x0, y1, z0), new(x0, y1, z1));
        return new Building { Triangles = t.ToArray(), MinY = y0, MaxY = y1 };
    }

    private static List<PartyWallSlots.Slot>?[] Of(params Building[] b) => PartyWallSlots.Of(new BuildingTile { Buildings = new List<Building>(b) });

    /// <summary>Its wall triangles that lie in a slot.</summary>
    private static int InSlot(Building b, List<PartyWallSlots.Slot>? slots)
    {
        int n = 0;
        for (int k = 0; k + 8 < b.Triangles.Length; k += 9)
        {
            var t = b.Triangles;
            if (PartyWallSlots.In(slots, new(t[k], t[k + 1], t[k + 2]), new(t[k + 3], t[k + 4], t[k + 5]), new(t[k + 6], t[k + 7], t[k + 8]))) n++;
        }
        return n;
    }

    [Fact]
    public void TwoHousesTenCentimetresApartHaveASlot()
    {
        var a = Box(0, 0, 10, 12);
        var b = Box(10.1f, 0, 20, 12);
        var s = Of(a, b);
        Assert.Equal(2, InSlot(a, s[0]));   // the party wall's two triangles, nothing else
        Assert.Equal(2, InSlot(b, s[1]));
    }

    [Fact]
    public void WindingDoesNotMatter()
    {
        var a = Box(0, 0, 10, 12);
        var b = Box(10.1f, 0, 20, 12, flip: true);
        var s = Of(a, b);
        Assert.Equal(2, InSlot(a, s[0]));
        Assert.Equal(2, InSlot(b, s[1]));
    }

    [Theory]
    [InlineData(10f)]      // touching: no slot to see
    [InlineData(10.5f)]    // half a metre: an alley, in the open
    public void TouchingOrFarApartIsNoSlot(float x)
    {
        var s = Of(Box(0, 0, 10, 12), Box(x, 0, x + 10, 12));
        Assert.Null(s[0]);
        Assert.Null(s[1]);
    }

    [Fact]
    public void AStoreySetBackOverItsBaseIsInTheOpen()
    {
        var s = Of(Box(0, 0, 10, 12, 0, 10), Box(0.1f, 0.1f, 9.9f, 11.9f, 10, 13));
        Assert.Null(s[0]);
        Assert.Null(s[1]);
    }

    [Fact]
    public void ADeeperHousesWallPastItsNeighbourStaysAFront()
    {
        // b is 6 m deep against a's 12: a's party wall faces it over 6 m, its other 6 m are in the open
        var a = Box(0, 0, 10, 12);
        var b = Box(10.1f, 0, 20, 6);
        var slot = Assert.Single(Of(a, b)[0]!);
        Assert.Equal(6f, slot.T1 - slot.T0, 2);
    }

    [Fact]
    public void OverTheLowerRoofTheTallerWallIsInTheOpen()
    {
        var a = Box(0, 0, 10, 12, 0, 16);
        var b = Box(10.1f, 0, 20, 12, 0, 8);
        var slot = Assert.Single(Of(a, b)[0]!);
        Assert.Equal(8f, slot.Top, 2);
    }
}
