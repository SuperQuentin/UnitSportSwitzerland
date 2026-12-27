using UnitSport.Tools.RoadGen.Rewrite;
using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// (#2944) The street look's clear-ground test knows a transition's carriageway: a kerb-side pocket wider than the street's half
/// width is no place for a bin, a sign or a bus-stop pole (London: 29 of them stood in a pocket on the branch, 13 on main).
/// </summary>
public sealed class CarriagewayIndexTests
{
    private static RoadTransitionStrip S(StripKind kind, int id, float a, float b) => new() { Kind = kind, Id = id, Widths = [a, b, b] };

    // a 100 m street drawn east along z 0, 14 m wide; its piece's right (south, +z) gets a 3.5 m pocket from 40 m on
    private static (RoadSegment Segment, RoadTransition Transition) Street()
    {
        var segment = new RoadSegment { Class = RoadClass.Major, Width = 14f, Points = [0, 0, 0, 100, 0, 0] };
        var transition = new RoadTransition
        {
            Segment = segment, Stations = [0, 40, 100], Centre = [0, 0, 0], Anchor = 2,
            Strips = [S(StripKind.CarLane, 2, 3.5f, 3.5f), S(StripKind.CarLane, 1, 3.5f, 3.5f), S(StripKind.CarLane, 3, 3.5f, 3.5f),
                S(StripKind.CarLane, 4, 3.5f, 3.5f), S(StripKind.CarLane, 120, 0f, 3.5f)],
        };
        return (segment, transition);
    }

    [Fact]
    public void A_pocket_is_no_clear_ground()
    {
        var (segment, transition) = Street();
        var plain = new TileRewriter.CarriagewayIndex([segment]);
        var held = new TileRewriter.CarriagewayIndex([segment], transitions: [transition]);
        // 9 m right of the drawing, beside the pocket (its edge at 10.5 m): clear by the street's half width, not by the piece
        Assert.True(plain.IsClear(80, 9, 0.3));
        Assert.False(held.IsClear(80, 9, 0.3));
        // before the pocket opens, and on the side without one: as before
        Assert.True(held.IsClear(5, 9, 0.3));
        Assert.True(held.IsClear(80, -9, 0.3));
        // past the pocket's kerb
        Assert.True(held.IsClear(80, 12, 0.3));
    }
}
