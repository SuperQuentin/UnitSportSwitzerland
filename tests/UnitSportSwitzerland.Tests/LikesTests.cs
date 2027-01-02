using System.Text.Json;
using UnitSport.Adventure;
using UnitSport.Items;
using Xunit;

namespace UnitSport.Tests;

public class LikesTests
{
    private const string Owner = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", User = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public void Only_another_proven_person_likes()
    {
        Assert.True(LikeRules.CanLike(Owner, User));
        Assert.True(LikeRules.CanLike("acct:1111", "acct:2222"));
        Assert.False(LikeRules.CanLike(Owner, Owner));
        Assert.False(LikeRules.CanLike(Owner, Owner + ":2"));   // the same install's second window
        Assert.False(LikeRules.CanLike("acct:1111", "acct:1111:3"));
        Assert.False(LikeRules.CanLike("Lea", User));            // an old name-keyed owner
        Assert.False(LikeRules.CanLike(Owner, "bot:Bot 1"));
        Assert.False(LikeRules.CanLike("bot:Bot 1", User));
        Assert.False(LikeRules.CanLike("(match)", User));
        Assert.False(LikeRules.CanLike("local", "local"));
    }

    [Fact]
    public void One_use_and_five_thumbs_a_day_each()
    {
        var l = new LikeLedger();
        Assert.True(l.TryLike(User, 20261228, thumb: false));
        Assert.False(l.TryLike(User, 20261228, thumb: false));
        for (int i = 0; i < 5; i++) Assert.True(l.TryLike(User, 20261228, thumb: true));
        Assert.False(l.TryLike(User, 20261228, thumb: true));
        Assert.True(l.TryLike(Owner, 20261228, thumb: false));   // another person has their own
        Assert.Equal(7, l.Total);
        // the next day starts again
        Assert.True(l.TryLike(User, 20261229, thumb: false));
        Assert.True(l.TryLike(User, 20261229, thumb: true));
        Assert.Equal(9, l.Total);
    }

    [Fact]
    public void Toasts_group()
    {
        var b = new LikeBatch();
        b.Add("Lea", "zipline", false);
        Assert.Equal("Lea used your zipline: +1", b.Text());
        b.Add("Lea", "zipline", true);
        Assert.Equal("Lea liked your zipline: +2", b.Text());
        b.Add("Tom", "trampoline", false);
        Assert.Equal("Lea and 1 other liked your gadgets: +3", b.Text());
        var t = new LikeBatch();
        t.Add("Lea", "campfire", true);
        Assert.Equal("Lea gave your campfire a thumbs-up: +1", t.Text());
    }

    [Fact]
    public void Away_summary_names_the_most_liked_and_survives_a_save()
    {
        var a = new AwayLikes();
        a.Add(3, "trampoline", "", 1);
        Assert.Equal("While you were away: 1 like, for your trampoline", a.Text());
        for (int i = 0; i < 3; i++) a.Add(7, "zipline", "Zermatt", 9);
        var back = JsonSerializer.Deserialize<AwayLikes>(JsonSerializer.Serialize(a))!;
        Assert.Equal("While you were away: 4 likes, most for your zipline at Zermatt", back.Text());
    }

    [Fact]
    public void Ledger_round_trips_with_the_object_and_keeps_todays_limits()
    {
        var saved = new SavedLikes();
        var l = new LikeLedger();
        l.TryLike(User, 20261228, thumb: false);
        saved.Keep(l);
        var back = JsonSerializer.Deserialize<SavedLikes>(JsonSerializer.Serialize(saved))!.Ledger()!;
        Assert.Equal(1, back.Total);
        Assert.False(back.TryLike(User, 20261228, thumb: false));
    }

    [Fact]
    public void A_save_from_before_likes_reads_as_none()
    {
        var old = JsonSerializer.Deserialize<SavedLikes>("{\"Id\":1,\"Kind\":\"Zipline\"}")!;
        Assert.Equal(0, old.Likes);
        Assert.Null(old.Ledger());
    }

    [Fact]
    public void Progress_keeps_the_best_gadget()
    {
        var p = new StrandProgress();
        p.Receive(1, "zipline", "Zermatt", 9);
        p.Receive(2, "trampoline", "", 2);
        Assert.Equal(3, p.Received);
        Assert.Equal("zipline", p.BestGadget);
        Assert.Equal(9, p.BestLikes);
    }
}
