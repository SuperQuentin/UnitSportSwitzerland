using UnitSport.Terrain.Format;
using Xunit;

namespace UnitSport.Tests;

/// <summary>#3309: a raised island on a road bridge's deck stands on the deck's drawn surface, BridgeLift above its line.</summary>
public class DeckIslandsTests
{
    // a straight 60 m piece along x at 10 m (ground) or 20 m (deck), 20 m wide
    private static RoadSegment Piece(RoadFlags flags, float y, RoadClass cls = RoadClass.Road) => new()
    {
        Class = cls, Flags = flags, Width = 20f,
        Points = [0f, y, 0f, 30f, y + 0.3f, 0f, 60f, y + 0.6f, 0f],
    };

    // a median 3 m wide down the middle of the piece, at its line height (as ExplicitIslands writes it)
    private static RoadAreaProp Median(float y, float zOffset = 0f) => new()
    {
        Type = AreaPropType.Island, Variant = 0, Flags = PropFlags.Solid, Height = 0.15f,
        Vertices = [10f, y + 0.1f, zOffset - 1.5f, 10f, y + 0.1f, zOffset + 1.5f, 40f, y + 0.4f, zOffset - 1.5f, 40f, y + 0.4f, zOffset + 1.5f],
        Indices = [0, 1, 3, 0, 3, 2],
    };

    private static RoadTile Tile(List<RoadSegment> segs, List<RoadAreaProp> props) => new() { Segments = segs, AreaProps = props };

    [Fact]
    public void An_island_on_a_deck_takes_the_decks_lift()
    {
        var tile = Tile([Piece(RoadFlags.Bridge, 20f)], [Median(20f)]);
        var lifts = DeckIslands.Lifts(tile);
        Assert.NotNull(lifts);
        Assert.Equal(RoadPaintGeometry.BridgeLift, DeckIslands.At(lifts, 0));
    }

    [Fact]
    public void An_island_on_the_ground_stays_where_it_is()
    {
        Assert.Null(DeckIslands.Lifts(Tile([Piece(RoadFlags.None, 10f)], [Median(10f)])));
        // a deck in the same tile changes nothing for an island on the road beside or under it
        var tile = Tile([Piece(RoadFlags.Bridge, 20f), Piece(RoadFlags.None, 10f)], [Median(10f)]);
        Assert.Equal(0f, DeckIslands.At(DeckIslands.Lifts(tile), 0));
    }

    [Fact]
    public void An_island_reaching_off_the_deck_is_not_lifted()
    {
        // half of it past the deck's edge (the deck is 20 m wide: 10 m + 0.5 m reach either side of its line)
        var tile = Tile([Piece(RoadFlags.Bridge, 20f)], [Median(20f, zOffset: 10.5f)]);
        Assert.Equal(0f, DeckIslands.At(DeckIslands.Lifts(tile), 0));
    }

    [Fact]
    public void A_rail_deck_lifts_nothing()
    {
        var tile = Tile([Piece(RoadFlags.Bridge, 20f, RoadClass.Railway)], [Median(20f)]);
        Assert.Null(DeckIslands.Lifts(tile));
    }

    [Fact]
    public void Other_area_props_on_a_deck_are_left_alone()
    {
        var pad = Median(20f);
        var tile = Tile([Piece(RoadFlags.Bridge, 20f)], [new RoadAreaProp { Type = AreaPropType.Pavement, Height = 0f, Vertices = pad.Vertices, Indices = pad.Indices }]);
        Assert.Equal(0f, DeckIslands.At(DeckIslands.Lifts(tile), 0));
    }
    [Fact]
    public void A_sign_on_a_deck_island_goes_up_with_it_and_one_beside_it_does_not()
    {
        var tile = Tile([Piece(RoadFlags.Bridge, 20f)], [Median(20f)]);
        // on the median at x 25 (island stored at 20.25 there), foot at the kerb's top; and one on the carriageway
        tile.PointProps.Add(new RoadPointProp(PointPropType.YieldSign, 0, PropFlags.Solid, 25f, 20.40f, 0f, 0f, 2.2f));
        tile.PointProps.Add(new RoadPointProp(PointPropType.YieldSign, 0, PropFlags.Solid, 25f, 20.25f, 6f, 0f, 2.2f));
        var props = DeckIslands.Props(tile);
        Assert.Equal(20.40f + RoadPaintGeometry.BridgeLift, props[0].Y, 4);
        Assert.Equal(20.25f, props[1].Y, 4);
        // nothing lifted: the tile's own list, not a copy
        var ground = Tile([Piece(RoadFlags.None, 10f)], [Median(10f)]);
        ground.PointProps.Add(new RoadPointProp(PointPropType.YieldSign, 0, PropFlags.Solid, 25f, 10.40f, 0f, 0f, 2.2f));
        Assert.Same(ground.PointProps, DeckIslands.Props(ground));
    }
}
