using UnitSport.Concert;
using Xunit;

namespace UnitSport.Tests;

/// <summary>"Play next" on the setlist the server holds (#3126): where the song goes, and that the one playing does not jump.</summary>
public class HeldSetTests
{
    private const double Now = 5000;

    /// <summary>Songs 1..4 of 100 s, the one at <paramref name="playing"/> 40 s in.</summary>
    private static HeldSet Set(int playing) => new([1, 2, 3, 4], [100f, 100f, 100f, 100f], new SongCue(playing, Now - 40, false));

    private static void PlaysOn(HeldSet before, HeldSet after)
    {
        var (i, into, _) = before.Now(Now);
        var (j, then, _) = after.Now(Now);
        Assert.Equal(before.Ids[i], after.Ids[j]);
        Assert.Equal(into, then, 6);
    }

    [Theory]
    [InlineData(1, 4, new[] { 1, 2, 4, 3 })]   // moved earlier
    [InlineData(2, 1, new[] { 2, 3, 1, 4 })]   // moved later, past the one playing
    [InlineData(3, 1, new[] { 2, 3, 4, 1 })]   // from the last song: the end
    [InlineData(0, 2, new[] { 1, 2, 3, 4 })]   // next already
    [InlineData(1, 9, new[] { 1, 2, 9, 3, 4 })]   // added
    [InlineData(1, 2, new[] { 1, 2, 3, 4 })]   // the one playing: nothing moves
    public void The_song_goes_after_the_one_playing(int playing, int id, int[] order)
    {
        var set = Set(playing);
        var next = set.PlayNext(id, 100f, Now);
        Assert.Equal(order, next.Ids);
        Assert.Equal(next.Ids.Length, next.Lengths.Length);
        PlaysOn(set, next);
    }

    [Fact]
    public void A_moved_song_keeps_its_length_and_a_stopped_PA_stays_stopped()
    {
        var set = new HeldSet([1, 2, 3], [50f, 60f, 70f], new SongCue(0, Now - 10, true), 0.5f);
        var next = set.PlayNext(3, 999f, Now);
        Assert.Equal([50f, 70f, 60f], next.Lengths);
        Assert.True(next.Cue.Off);
        Assert.Equal(0.5f, next.Pa);
        PlaysOn(set, next);
    }

    [Fact]
    public void An_empty_set_takes_it_as_its_first() => Assert.Equal([7], new HeldSet([], [], default).PlayNext(7, 100f, Now).Ids);
}
