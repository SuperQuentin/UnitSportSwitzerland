using UnitSport.Terrain.Format;
using UnitSport.World;
using Xunit;

namespace UnitSport.Tests;

/// <summary>
/// A car's lane carried back over a street's transition pieces before a junction's mouth (#3004): by where the lane is, not by its
/// id. The pieces are ON-J31's east arm in the Geneva signal test region (a 2+2 arterial with a 4 m island to the mouth, drawn
/// eastward): the junction planner's near piece numbers the west-bound lanes 6 and 5, the far piece the roads stage wrote numbers
/// its strips 1..7 along its drawing, so there the west-bound lanes are 2 and 3 and 6 is the east-bound outer lane.
/// </summary>
public sealed class TransitionLanesTests
{
    private static RoadTransitionStrip S(StripKind kind, int id, sbyte travel, float width) => new() { Kind = kind, Id = id, Travel = travel, Widths = [width, width] };

    private static RoadTransition Piece(float from, float to, int anchor, float centre, params RoadTransitionStrip[] strips) => new()
    {
        Segment = new RoadSegment { Points = [from, 0, 500, to, 0, 500] },
        Stations = [0, to - from], Centre = [centre, centre], Anchor = anchor, Strips = [.. strips],
    };

    /// <summary>The planner's near piece: anchor 3, the island from the centre line (at -2) to its right.</summary>
    private static RoadTransition Near() => Piece(520.6f, 556.5f, 3, -2f,
        S(StripKind.Sidewalk, 7, 0, 2), S(StripKind.CarLane, 6, -1, 3.5f), S(StripKind.CarLane, 5, -1, 3.5f), S(StripKind.Island, 4, 0, 4),
        S(StripKind.CarLane, 3, 1, 3.5f), S(StripKind.CarLane, 2, 1, 3.5f), S(StripKind.Sidewalk, 1, 0, 2));

    /// <summary>The roads stage's far piece: anchor 4, numbered along its drawing.</summary>
    private static RoadTransition Far() => Piece(556.5f, 900f, 4, 2f,
        S(StripKind.Sidewalk, 1, 0, 2), S(StripKind.CarLane, 2, -1, 3.5f), S(StripKind.CarLane, 3, -1, 3.5f), S(StripKind.Island, 4, 0, 4),
        S(StripKind.CarLane, 5, 1, 3.5f), S(StripKind.CarLane, 6, 1, 3.5f), S(StripKind.Sidewalk, 7, 0, 2));

    [Fact]
    public void The_two_pieces_meet_lane_on_lane()
    {
        // (a west-bound driver travels against both drawings: its outer lane 7.25 m right of it, its inner 3.75 m)
        Assert.Equal(7.25f, TransitionLanes.LaneAt(Near(), false, 0, 6)!.Value, 2);
        Assert.Equal(7.25f, TransitionLanes.LaneAt(Far(), false, Far().Stations[^1], 2)!.Value, 2);
        Assert.Equal(3.75f, TransitionLanes.LaneAt(Far(), false, Far().Stations[^1], 3)!.Value, 2);
        // the mouth's id on the far piece is the other direction's outer lane, across the island
        Assert.Equal(-7.25f, TransitionLanes.LaneAt(Far(), false, Far().Stations[^1], 6)!.Value, 2);
    }

    [Theory]
    [InlineData(6, 2)]
    [InlineData(5, 3)]
    public void A_lane_is_carried_back_by_its_place(int nearId, int farId)
    {
        // a west-bound car on the far piece, the near piece next: the far piece is the earlier one, both travelled against the drawing
        Assert.Equal(farId, TransitionLanes.CarryBack(Near(), false, Far(), false, nearId));
    }

    [Fact]
    public void An_east_bound_lane_is_carried_back_too()
    {
        // east-bound: the near piece first, then the far one; the far piece's 6 (outer, 7.25 m right) leads from the near piece's 2
        Assert.Equal(2, TransitionLanes.CarryBack(Far(), true, Near(), true, 6));
        Assert.Equal(3, TransitionLanes.CarryBack(Far(), true, Near(), true, 5));
    }

    [Fact]
    public void Pieces_numbered_alike_keep_the_id()
    {
        Assert.Equal(6, TransitionLanes.CarryBack(Near(), false, Near(), false, 6));
        Assert.Equal(5, TransitionLanes.CarryBack(Near(), false, Near(), false, 5));
    }

    [Fact]
    public void A_pocket_opening_on_the_later_piece_comes_from_the_lane_it_branches_from()
    {
        // a left pocket (id 120) opening beside the inner west-bound lane on the near piece: closed at its travel start (the far
        // end, station 35.9), open at the mouth. Carried back, it is the lane the car rides until the pocket opens: the far piece's 3
        var near = Near();
        var pocket = new RoadTransitionStrip { Kind = StripKind.CarLane, Id = 120, Travel = -1, Widths = [3.5f, 0f] };
        var island = new RoadTransitionStrip { Kind = StripKind.Island, Id = 4, Travel = 0, Widths = [0.5f, 4f] };
        var withPocket = new RoadTransition
        {
            Segment = near.Segment, Stations = near.Stations, Centre = [1.5f, -2f], Anchor = 4,
            Strips = [near.Strips[0], near.Strips[1], near.Strips[2], pocket, island, near.Strips[4], near.Strips[5], near.Strips[6]],
        };
        Assert.Equal(3, TransitionLanes.CarryBack(withPocket, false, Far(), false, 120));
        Assert.Equal(2, TransitionLanes.CarryBack(withPocket, false, Far(), false, 6));
    }

    [Fact]
    public void No_lane_no_strip()
    {
        Assert.Equal(-1, TransitionLanes.CarryBack(Near(), false, Far(), false, 99));
        // a lane of the car's own direction only, however near the other direction's is
        Assert.Equal(2, TransitionLanes.StripAt(Far(), false, Far().Stations[^1], 7.25f));
        Assert.Equal(3, TransitionLanes.StripAt(Far(), false, Far().Stations[^1], -7.25f));
    }

    private readonly struct Pieces((RoadTransition? Transition, bool Forward)[] all) : TransitionLanes.IPieces
    {
        public (RoadTransition? Transition, bool Forward) this[int k] => all[k];
    }

    [Fact]
    public void Carried_back_over_every_piece_to_the_cars_own()
    {
        // west-bound: the car on the far piece, the near piece's mouth lane 6 is the far piece's 2 (and back again onto a third
        // piece numbered as the near one); the mouth is the last piece counted, the car on the first
        var pieces = new Pieces([(Near(), false), (Far(), false), (Near(), false)]);
        Assert.Equal(6, TransitionLanes.CarryBackAll(pieces, 3, 6));
        Assert.Equal(6, TransitionLanes.CarryBackAll(pieces, 2, 2));
        Assert.Equal(5, TransitionLanes.CarryBackAll(pieces, 1, 5));
    }

    [Fact]
    public void No_strip_across_a_plain_piece()
    {
        // the coordinator's case: the car's own piece has a transition, a plain street lies between it and the mouth. The mouth's
        // id is the mouth piece's numbering: kept, it would name another lane (here 6, the east-bound outer lane of the far piece)
        var pieces = new Pieces([(Far(), false), (null, false), (Near(), false)]);
        Assert.Equal(-1, TransitionLanes.CarryBackAll(pieces, 3, 6));
        Assert.Equal(-1, TransitionLanes.CarryBackAll(new Pieces([(null, false), (Near(), false)]), 2, 6));
    }
}
