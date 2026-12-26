using System.Linq;
using Godot;
using UnitSport.Adventure;
using UnitSport.Adventure.Story;
using UnitSport.Cinema;
using Xunit;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Tests;

/// <summary>The story's cutscenes (#2622): the written ones are sound, their timing is a pure function of the data, the shared start holds nobody.</summary>
public class StoryCutsceneTests
{
    private static readonly Key[] Still = [new Key(0, Pt.Set(0, 2, 8), Pt.Set(0, 1, 0))];

    private static StoryCutscene S(CutShot[] shots, params CutMark[] marks) =>
        new("t", CutStage.Of("edith"), shots) { Marks = marks };

    [Fact]
    public void Something_in_the_air_comes_down_along_its_way()
    {
        var film = new StoryCutscene("x", CutStage.Place(new AreaTarget("x", 0, 0, 1)),
            [new CutShot { Seconds = 4, Keys = [new Key(0, Pt.Set(0, 0, 0), Pt.Set(0, 0, -1), 30)], Acts = [CutAct.Walk(0, "cabin", 0, 0, 10) with { Up = 5 }] }])
            { Marks = [new CutMark("cabin", 0, -20) { Up = 25 }, new CutMark("you", 1, 0)] };
        Assert.Equal(25, film.Timing.At("cabin", 0)!.Value.Up);
        Assert.Equal(15, film.Timing.At("cabin", 1)!.Value.Up!.Value, 3);
        Assert.Equal(5, film.Timing.At("cabin", 3)!.Value.Up);
        Assert.Null(film.Timing.At("you", 1)!.Value.Up);
    }

    [Fact]
    public void Every_written_cutscene_is_sound_and_every_step_has_one()
    {
        var problems = StoryCutscenes.Problems(StoryCatalog.Main, StoryTestChain.Make(2_600_000, 1_200_000));
        Assert.True(problems.Count == 0, string.Join("\n", problems));
        Assert.NotNull(StoryCutscenes.Get("test-arrival"));
        Assert.Null(StoryCutscenes.Get("nobody-wrote-this"));
    }

    [Fact]
    public void A_shot_lasts_as_long_as_its_lines_and_the_lines_follow_each_other()
    {
        var a = new CutLine("edith", "One moment, please.");
        var b = new CutLine("edith", "There it is, the whole valley.") { Wait = 0.5 };
        var t = S([new CutShot { Keys = Still, Lines = [a, b] }, new CutShot { Keys = Still, Seconds = 2 }]).Timing;
        double second = CutTiming.SecondsOf(a) + CutTiming.LineGap + 0.5;
        Assert.Equal(second, t.Lines[1].From, 6);
        Assert.Equal(second + CutTiming.SecondsOf(b) + CutTiming.TailSeconds, t.LengthOf(0), 6);
        Assert.Equal(t.LengthOf(0) + 2, t.Seconds, 6);
        Assert.Equal(0, t.ShotAt(t.LengthOf(0) - 0.01));
        Assert.Equal(1, t.ShotAt(t.LengthOf(0)));
        Assert.Equal(1, t.ShotAt(t.Seconds + 5));
        Assert.Equal(0, t.LineAt(0));
        Assert.Equal(-1, t.LineAt(CutTiming.SecondsOf(a) + 0.01));
        Assert.Equal(1, t.LineAt(second));
    }

    [Fact]
    public void The_players_name_does_not_change_the_time()
    {
        // the server has no name to put in: it counts the same length as every client
        double said = CutTiming.SecondsOf(new CutLine("edith", "Grüezi {player}."));
        Assert.Equal(CutTiming.SecondsOf(new CutLine("edith", "Grüezi Newcomer.")), said, 6);
    }

    [Fact]
    public void A_walk_ends_where_it_goes_and_can_be_entered_at_any_moment()
    {
        var t = S([new CutShot { Keys = Still, Seconds = 4, Acts = [CutAct.Walk(1, "you", 0, -4, 2)] },
            new CutShot { Keys = Still, Seconds = 4, Acts = [CutAct.Turn(0, "you", 90), CutAct.Put(2, "you", 5, 5, 10)] }],
            new CutMark("you", 0, 0, 180)).Timing;
        Assert.Equal(new CutState(0, 0, 180, 0, 0, CutPose.Stand, true), t.At("you", 0.5));
        var mid = t.At("you", 2)!.Value;
        Assert.Equal((0f, -2f, 0f, 2f), (mid.Right, mid.Back, mid.Heading, mid.Speed));
        Assert.Equal(2, mid.Walked, 4);
        var there = t.At("you", 3.5)!.Value;
        Assert.Equal((-4f, 0f, 4f), (there.Back, there.Speed, there.Walked));
        Assert.Equal(90, t.At("you", 5)!.Value.Heading);
        var put = t.At("you", 6.5)!.Value;
        Assert.Equal((5f, 5f, 10f), (put.Right, put.Back, put.Heading));
        Assert.Null(t.At("edith", 1));
        Assert.False(t.Directs("edith"));
    }

    [Fact]
    public void A_new_order_takes_over_a_walk_where_it_is()
    {
        var t = S([new CutShot { Keys = Still, Seconds = 6, Acts = [CutAct.Walk(0, "you", 0, -10, 1), CutAct.Walk(2, "you", 3, -2, 1)] }],
            new CutMark("you", 0, 0)).Timing;
        var s = t.At("you", 3)!.Value;
        Assert.Equal((1f, -2f, 90f), (s.Right, s.Back, s.Heading));
        Assert.Equal(3, s.Walked, 4);
    }

    [Fact]
    public void Two_who_face_each_other_do_and_a_pose_holds_across_the_cut()
    {
        var t = S([new CutShot { Keys = Still, Seconds = 2, Acts = [CutAct.Face(0, "you", "edith"), CutAct.Face(0, "edith", "you"), CutAct.Pose(1, "edith", CutPose.Show)] },
            new CutShot { Keys = Still, Seconds = 2, Acts = [CutAct.Hide(1, "edith")] }],
            new CutMark("you", 0, 0), new CutMark("edith", 3, 0)).Timing;
        Assert.Equal(90, t.At("you", 1)!.Value.Heading, 3);
        Assert.Equal(-90, t.At("edith", 1)!.Value.Heading, 3);
        Assert.Equal(CutPose.Show, t.At("edith", 2.5)!.Value.Pose);
        Assert.True(t.At("edith", 2.5)!.Value.Seen);
        Assert.False(t.At("edith", 3.5)!.Value.Seen);
    }

    [Fact]
    public void The_fades_are_black_at_the_ends()
    {
        var t = S([new CutShot { Keys = Still, Seconds = 4, FadeIn = 1, FadeOut = 1 }]).Timing;
        Assert.Equal([1f, 0.5f, 0f, 0.5f, 1f], new[] { 0, 0.5, 2, 3.5, 4 }.Select(t.BlackAt));
    }

    [Fact]
    public void Problems_finds_the_mistakes_a_writer_makes()
    {
        var bad = new StoryCutscene("bad", CutStage.Of("nobody"),
        [
            new CutShot { Keys = [] },
            new CutShot
            {
                Seconds = 1, FadeIn = 0.8, FadeOut = 0.8,
                Keys = [new Key(1, Pt.On("friend1"), Pt.Set(0, 0, 0)), new Key(1, Pt.On(2), Pt.On("corinne"))],
                Lines = [new CutLine("edith", "Far too many words for a shot that lasts a single second."), new CutLine("ruppen-heli", "Hello")],
                Acts = [CutAct.Walk(5, "edith", 0, 0), CutAct.Face(0, "you", "edith")],
            },
        ]) { Marks = [new CutMark("friend1", 0, 0), new CutMark("friend1", 1, 0)] };
        string all = string.Join("\n", bad.Problems(["edith"]));
        foreach (string what in new[]
                 {
                     "nobody is called 'nobody'", "two marks", "shot 1 has no length", "shot 1 has no camera key", "is not after key", "follows friend1",
                     "a trailer's point", "corinne is not an actor", "ends before its line is read", "cannot speak", "outside it", "walks without a mark",
                     "you has no mark", "both need a mark", "all fade",
                 })
            Assert.Contains(what, all);
    }

    [Fact]
    public void It_starts_when_all_are_ready_or_the_first_has_waited_and_ends_at_the_latest_after_a_grace()
    {
        Assert.False(CutStart.Goes(0, 2, double.NaN, 1000));   // nobody ready: a lone player in a menu is waited for
        Assert.False(CutStart.Goes(1, 2, 100, 101));
        Assert.True(CutStart.Goes(2, 2, 100, 101));
        Assert.True(CutStart.Goes(1, 2, 100, 100 + CutStart.LoadSeconds));
        Assert.True(CutStart.Goes(1, 0, 100, 100));   // the others left
        Assert.False(CutStart.Over(100, 10, 111));
        Assert.True(CutStart.Over(100, 10, 111 + CutStart.GraceSeconds));
        Assert.True(CutStart.Over(100, 0, 100 + CutStart.LeadSeconds + CutStart.GraceSeconds + 0.1));   // one this build does not know
    }

    [Fact]
    public void Only_the_host_waits_long_for_the_ground_close_by_and_nobody_with_a_helper_comes_far_too_late()
    {
        Assert.Equal(CutStart.HereSeconds, CutStart.LoadMost(host: true, here: false));
        Assert.Equal(CutStart.HorizonSeconds, CutStart.LoadMost(host: true, here: true));   // only the horizon is missing
        double helper = CutStart.LoadMost(host: false, here: false);
        Assert.Equal(CutStart.HorizonSeconds, helper);
        // the helper ready at its latest, the server starts it without the host, who loads as long as it may; and the other way round
        Assert.True(CutStart.HereSeconds - (helper + CutStart.LoadSeconds) <= 3);
        Assert.True(helper - CutStart.LoadSeconds <= 3);
    }

    [Fact]
    public void The_camera_looks_at_someone_by_name_and_a_stage_point()
    {
        // (the camera itself is a node: only its keys here)
        var on = Pt.On("edith", 1, 2, 3);
        Assert.Equal("edith", on.Who);
        Assert.Equal(new Vector3(1, 2, 3), on.Offset);
        Assert.Null(Pt.Set(1, 2, 3).Who);
    }
}
