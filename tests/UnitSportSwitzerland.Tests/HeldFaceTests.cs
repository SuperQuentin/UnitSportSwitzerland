using UnitSport.Avatar.Face;
using Xunit;

namespace UnitSportSwitzerland.Tests;

/// <summary>The held face (#2168, phase B, src/Avatar/Face/HeldFace.cs): the wheel's Faces pages, the replicated number, which face wins.</summary>
public class HeldFaceTests
{
    [Fact]
    public void Pages_hold_every_expression_exactly_once()
    {
        var all = HeldFaces.Pages.SelectMany(p => p).ToList();
        Assert.Equal(Enum.GetValues<FaceExpression>().Length, all.Count);
        Assert.Equal(Enum.GetValues<FaceExpression>().OrderBy(e => e), all.OrderBy(e => e));
        Assert.Equal(HeldFaces.PageNames.Length, HeldFaces.Pages.Length);
        Assert.All(HeldFaces.Pages, p => Assert.InRange(p.Length, 1, 10));
        // no face is easier to reach than the top slot of the first page
        Assert.Equal(FaceExpression.Neutral, HeldFaces.Pages[0][0]);
        foreach (var e in all) Assert.Equal(e, HeldFaces.Pages[HeldFaces.Where(e).Page][HeldFaces.Where(e).Slot]);
    }

    [Fact]
    public void Last_is_the_last_expression()
    {
        Assert.Equal(HeldFaces.Last, Enum.GetValues<FaceExpression>().Max());
        Assert.Equal(44, (int)HeldFaces.Last);
    }

    [Theory]
    [InlineData(0, FaceExpression.Neutral)]
    [InlineData(19, FaceExpression.Smug)]
    [InlineData(40, FaceExpression.Proud)]
    [InlineData(43, FaceExpression.Snarl)]
    [InlineData(44, FaceExpression.Calm)]
    [InlineData(45, FaceExpression.Neutral)]
    [InlineData(-3, FaceExpression.Neutral)]
    [InlineData(255, FaceExpression.Neutral)]
    public void A_replicated_number_out_of_range_draws_no_face(int sent, FaceExpression drawn) =>
        Assert.Equal(drawn, HeldFaces.Clamp(sent));

    [Fact]
    public void Knocked_out_and_down_beat_the_held_face_which_beats_an_emote()
    {
        Assert.Equal(FaceExpression.Out, HeldFaces.Mood(true, true, FaceExpression.Smug, FaceExpression.Happy));
        Assert.Equal(FaceExpression.Pain, HeldFaces.Mood(false, true, FaceExpression.Smug, FaceExpression.Happy));
        Assert.Equal(FaceExpression.Smug, HeldFaces.Mood(false, false, FaceExpression.Smug, FaceExpression.Rock));
        Assert.Equal(FaceExpression.Rock, HeldFaces.Mood(false, false, FaceExpression.Neutral, FaceExpression.Rock));
        Assert.Equal(FaceExpression.Neutral, HeldFaces.Mood(false, false, FaceExpression.Neutral, FaceExpression.Neutral));
        Assert.True(HeldFaces.HeldShows(false, false, FaceExpression.Smug));
        Assert.False(HeldFaces.HeldShows(false, false, FaceExpression.Neutral));
        Assert.False(HeldFaces.HeldShows(false, true, FaceExpression.Smug));
        Assert.False(HeldFaces.HeldShows(true, false, FaceExpression.Smug));
    }

    [Fact]
    public void Head_fx_follow_the_expressions_notes()
    {
        Assert.Equal(HeadFx.Steam, HeldFaces.HeadFxOf(FaceExpression.Angry));
        Assert.Equal(HeadFx.Hearts, HeldFaces.HeadFxOf(FaceExpression.InLove));
        Assert.Equal(HeadFx.ShockLines | HeadFx.Exclaim, HeldFaces.HeadFxOf(FaceExpression.Shocked));
        Assert.Equal(HeadFx.Zzz, HeldFaces.HeadFxOf(FaceExpression.Sleepy));
        Assert.Equal(HeadFx.Snow, HeldFaces.HeadFxOf(FaceExpression.Cold));
        Assert.Equal(HeadFx.None, HeldFaces.HeadFxOf(FaceExpression.Neutral));
        Assert.Equal(HeadFx.None, HeldFaces.HeadFxOf(FaceExpression.Laughing));
        // every kind is used by some face
        var used = Enum.GetValues<FaceExpression>().Aggregate(HeadFx.None, (a, e) => a | HeldFaces.HeadFxOf(e));
        foreach (var fx in Enum.GetValues<HeadFx>()) Assert.True(fx == HeadFx.None || used.HasFlag(fx), $"{fx} unused");
    }

    [Fact]
    public void A_picked_face_lasts_its_life_then_expires()
    {
        Assert.Equal(6.0, HeldFaces.LifeOf(FaceExpression.Proud));
        Assert.Equal(HeldFaces.LifeSeconds, HeldFaces.LifeOf(FaceExpression.Smug));
        Assert.True(HeldFaces.LifeOf(FaceExpression.Shocked) < HeldFaces.LifeSeconds);
        Assert.True(HeldFaces.LifeOf(FaceExpression.Sleepy) > HeldFaces.LifeSeconds);
        Assert.All(Enum.GetValues<FaceExpression>(), e => Assert.InRange(HeldFaces.LifeOf(e), 1.0, 30.0));
        Assert.False(HeldFaces.Expired(FaceExpression.Proud, 100.0, 105.9));
        Assert.True(HeldFaces.Expired(FaceExpression.Proud, 100.0, 106.0));
        Assert.True(HeldFaces.Expired(FaceExpression.Shocked, 100.0, 103.0));
        // no face never expires
        Assert.False(HeldFaces.Expired(FaceExpression.Neutral, 0.0, 1e6));
    }

    [Fact]
    public void A_new_pick_restarts_the_time()
    {
        // picked at 100, picked again (the same face) at 104: still on at 108, gone at 110
        double picked = 100.0;
        Assert.False(HeldFaces.Expired(FaceExpression.Happy, picked, 104.0));
        picked = 104.0;
        Assert.False(HeldFaces.Expired(FaceExpression.Happy, picked, 108.0));
        Assert.True(HeldFaces.Expired(FaceExpression.Happy, picked, 110.0));
    }

    [Fact]
    public void Every_face_has_a_name()
    {
        foreach (var e in Enum.GetValues<FaceExpression>()) Assert.False(string.IsNullOrWhiteSpace(HeldFaces.Name(e)));
        Assert.Equal("In love", HeldFaces.Name(FaceExpression.InLove));
    }
}
