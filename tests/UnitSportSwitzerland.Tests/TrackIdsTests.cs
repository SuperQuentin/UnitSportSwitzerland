using UnitSport.World.Rail;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The track seam's ids (#71): a piece is named the same whichever way it was drawn, a passing loop's two tracks apart.</summary>
public class TrackIdsTests
{
    [Fact]
    public void A_piece_is_the_same_both_ways_and_a_loop_s_tracks_differ()
    {
        Assert.Equal(TrackIds.Piece(11, 22, 33), TrackIds.Piece(22, 11, 33));
        Assert.NotEqual(TrackIds.Piece(11, 22, 33), TrackIds.Piece(11, 22, 34));
        Assert.NotEqual(TrackIds.Piece(11, 22, 33), TrackIds.Piece(11, 23, 33));
        Assert.NotEqual(0L, TrackIds.Switch(0));
        Assert.Equal(TrackIds.Switch(5), TrackIds.Switch(5));
    }
}
