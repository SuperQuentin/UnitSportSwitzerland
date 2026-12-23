using System;
using UnitSport.Adventure.Rewards;
using UnitSport.Cinema;
using UnitSport.Items;
using Key = UnitSport.Cinema.Key;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot: linked into the unit tests (docs/notes/adventure/story-runtime.md).

/// <summary>
/// The story chains that ship (#2445). The main story, "What the Ice Gives Back" (<c>docs/plans/main-story.md</c>): its
/// missions are written with the prologue's content (step 6 of #2393), P1-P3 first, then chapters A, B, C, Remo's three and
/// the finale, in the plan's order.
/// </summary>
public static class StoryCatalog
{
    public static readonly StoryChain Main = new(StoryChain.MainId, "What the Ice Gives Back");
}

/// <summary>
/// The checks' tiny chain (<c>--story-test</c>, <c>--storycheck</c>, <c>tools/storynetcheck.sh</c>, the unit tests): three
/// placeholder missions a few tens of metres round a point (the spawn), on the flat or fixture world, that use every part of
/// the runtime. Not the prologue: never offered to players (only a server or offline client started with the flag adds it).
/// <list type="number">
/// <item><b>Arrival</b> at T1: talk to Edith there (scene <c>hello</c>: a question with two branches that sets <c>test.greet</c>), reach B (a checkpoint, 90 s to get there), the cutscene <c>test-arrival</c> with her. Pays CHF 20 and a
/// title. Edith waits at the start; the RUPPEN helicopter circles B from the reach on (a phased prop).</item>
/// <item><b>Lost and found</b> at T2, in a 120 m area, canton VS: reach C (a checkpoint), decide <c>test.tin</c> (keep or
/// forget); keep: talk to Corinne; forget: the credits' cutscene. Pays CHF 40 and a notebook. Edith calls after Arrival.
/// Corinne stands at C for the whole mission, the tin lies there until the choice.</item>
/// <item><b>Night walk</b> at T3 from 21:00, only when the tin was kept: bring Sepp to D (a checkpoint; he waits at T3 and the
/// server walks him after the host), talk to him there, take the old photo <see cref="Photo"/> again (#2639), walk back to T3.
/// On the way he talks (#2662), the host carries his pack and is on his rope.
/// The ending "forgotten" holds when the tin was forgotten, and "Start the story anyway" sets it kept and opens Lost and found again. Sepp calls after
/// Lost and found.</item>
/// <item><b>Drive</b> at D, on the same branch as Night walk: take a car (the ride step; the quick check rides, the net check
/// stops before it).</item>
/// </list>
/// </summary>
public static class StoryTestChain
{
    public const string Id = "test";
    public const string Arrival = "story-test-1", Lost = "story-test-2", Night = "story-test-3", Drive = "story-test-4";
    public const string Flag = "test.tin";
    /// <summary>What the player answered Edith in the scene <c>hello</c>: <c>warm</c> or <c>short</c>; Corinne's <c>fundbuero</c> remembers it.</summary>
    public const string Greet = "test.greet";

    public static AreaTarget T1(double e, double n) => new("story start 1", e + 40, n, 6);
    public static AreaTarget B(double e, double n) => new("story B", e + 40, n + 25, 6);
    /// <summary>Where Edith stands for the cutscene at B.</summary>
    public static AreaTarget B2(double e, double n) => new("story B, Edith", e + 44, n + 31, 1);
    public static AreaTarget T2(double e, double n) => new("story start 2", e - 30, n + 30, 6);
    public static AreaTarget Area2(double e, double n) => new("story area 2", e - 30, n + 30, 120);
    public static AreaTarget C(double e, double n) => new("story C", e - 30, n + 70, 6);
    /// <summary>Where Corinne stands at C: a few metres east of its centre.</summary>
    public static AreaTarget C2(double e, double n) => new("story C, Corinne", e - 26, n + 70, 1);
    /// <summary>Where she stands for the credits, 40 m on: a place that comes with the cutscene's step.</summary>
    public static AreaTarget C3(double e, double n) => new("story C, the credits", e - 60, n + 95, 1);
    public static AreaTarget T3(double e, double n) => new("story start 3", e, n - 40, 6);
    /// <summary>On Sepp's way from T3 to D, where he has something to say.</summary>
    public static AreaTarget Halfway(double e, double n) => new("story halfway", e + 10, n - 50, 5);
    public static AreaTarget D(double e, double n) => new("story D", e + 20, n - 60, 8);

    /// <summary>
    /// The chain's old photo (#2639), 12 m past D looking south over the plain at a point 80 m up and 1.5 km off. It has no
    /// picture file: the phone draws a placeholder (<c>OldPhotoPictures</c>). Its search is marked 10 m off the stand.
    /// </summary>
    public static OldPhoto Photo(double e, double n) =>
        new("test-plain", "The plain", 1957, e + 20, n - 72, 180, 3, 2, e + 20, n - 1572, 580, "the far end")
        { Radius = 4, Hunt = (0, 10), Caption = "Summer 1957. Somebody wrote on the back: come back and look." };

    /// <summary>
    /// The chain's scenes (#2564), placeholders that use every part of the dialogue: a question with branches and a flag, a line
    /// that remembers a flag, a way back to a question, the player's own line, the player's name.
    /// </summary>
    public static readonly StoryScene[] Scenes =
    [
        StoryScene.S("hello",
            StoryScene.L("edith", "Grüezi! You must be the new one. I'm Edith."),
            StoryScene.Ask("edith", "Was the journey all right?",
                StoryScene.O("Wonderful. What a view!", Greet, "warm", to: "warm"),
                StoryScene.O("Long.", Greet, "short", to: "short")),
            StoryScene.L("edith", "Isn't it? Forty years, and I still look up every morning.") with { Id = "warm", Goto = "work" },
            StoryScene.L("edith", "Ha! Then sit down first. The soup is hot.") with { Id = "short" },
            StoryScene.L("edith", "Now, {player}: walk over to B for me, will you?") with { Id = "work" }),
        StoryScene.S("fundbuero",
            StoryScene.L("corinne", "Lost and found, Bregy. What have you got there?"),
            StoryScene.L(StoryScene.You, "A tin. It was lying in the meadow."),
            StoryScene.L("corinne", "Edith told me about you. The one who likes the view.") with { When = [new FlagCond(Greet, Is: "warm")] },
            StoryScene.Ask("corinne", "I'll write it down. Anything else?",
                StoryScene.O("Whose is it?", to: "whose"),
                StoryScene.O("No, that's all.", to: StoryScene.End)) with { Id = "ask" },
            StoryScene.L("corinne", "No name on it. Only two letters, and a year.") with { Id = "whose", Goto = "ask" }),
        StoryScene.S("night",
            StoryScene.L("sepp", "So. That's far enough for tonight."),
            StoryScene.L("sepp", "Listen... Do you hear it? The ice never sleeps.")),
    ];

    /// <summary>
    /// The chain's cutscenes (#2622), placeholders that use every part of the player: a place card, a wide view that looks at a
    /// prop, the players' figures, a walk, turns and poses, lines by a cast member and by the player, fades, a title.
    /// </summary>
    public static readonly StoryCutscene[] Cutscenes =
    [
        new("test-arrival", CutStage.Of("edith"),
        [
            new CutShot
            {
                Seconds = 3.5, FadeIn = 0.6, Card = "The meadow", CardSub = "A quarter to nine",
                Keys =
                [
                    new Key(0, Pt.Set(9, 5, 13), Pt.Set(0, 1.2f, -1), 28),
                    new Key(3.5, Pt.Set(5.5f, 2.6f, 8.5f), Pt.Set(0, 1.2f, -1), 32),
                ],
                Acts = [CutAct.Walk(0, StoryCutscene.You, 0, -1.6f, 1.3f), CutAct.Walk(0.4, "friend1", 1.1f, -1.9f, 1.3f)],
            },
            new CutShot
            {
                Keys = [new Key(0, Pt.On(StoryCutscene.You, 0.55f, 1.62f, 0.85f), Pt.On("edith", 0, 1.5f), 50)],
                Shake = 0.25f,
                Lines = [new CutLine("edith", "There. That's the whole valley, {player}.")],
                Acts = [CutAct.Face(0, StoryCutscene.You, "edith"), CutAct.Face(0, "friend1", "edith"), CutAct.Pose(0.6, "edith", CutPose.Show)],
            },
            new CutShot
            {
                FadeOut = 0.6,
                Keys =
                [
                    new Key(0, Pt.On("edith", -0.6f, 1.6f, 0.9f), Pt.On(StoryCutscene.You, 0, 1.5f), 45),
                    new Key(4, Pt.On("edith", -0.9f, 1.65f, 1.5f), Pt.On(StoryCutscene.You, 0, 1.5f), 45),
                ],
                Smooth = 0.2f,
                Lines = [new CutLine(StoryCutscene.You, "And that helicopter?")],
                Acts = [CutAct.Pose(0, "edith", CutPose.Stand), CutAct.Pose(0.4, StoryCutscene.You, CutPose.Look)],
            },
        ])
        {
            Marks = [new CutMark("edith", 0, 0), new CutMark(StoryCutscene.You, 1.2f, -6, 180), new CutMark("friend1", 2.4f, -6.4f, 180)],
        },
        new("test-credits", CutStage.Of("corinne"),   // right after a choice, her place for it new with the step
        [
            new CutShot
            {
                Seconds = 3, FadeIn = 0.6, FadeOut = 0.6, Card = "The end", CardSub = "of the test", CardTitle = true,
                Keys = [new Key(0, Pt.Set(12, 8, 16), Pt.Set(0, 2, 0), 28), new Key(3, Pt.Set(14, 11, 20), Pt.Set(0, 3, 0), 28)],
            },
            new CutShot { Seconds = 1.5, FadeIn = 0.2, FadeOut = 0.4, Picture = "bettmerhorn-1957", Keys = [new Key(0, Pt.Set(12, 8, 16), Pt.Set(0, 2, 0), 28)] },
        ]),
    ];

    /// <summary>One mission round one of the game's own old photos, for <c>--rephotocheck</c> (#2639): it starts near the stand, takes it, ends there.</summary>
    public static StoryChain Real(OldPhoto photo)
    {
        var near = new AreaTarget("the stand", photo.StandE, photo.StandN, 60);
        return new StoryChain(Id, "Old photo test", StoryChain.M(Arrival, photo.Title, "Take the old photo again.", Id, "the stand", near,
            [new RephotoStep(photo), new ReachStep(near)], []));
    }

    public static StoryChain Make(double e, double n) => new(Id, "Story test",
        StoryChain.M(Arrival, "Arrival", "Edith waits at the first marker. Then walk to B.", Id, "the spawn", T1(e, n),
            [
                new TalkStep("edith", "hello") { At = T1(e, n) },
                new ReachStep(B(e, n)) { Checkpoint = true, LimitSeconds = 90 },
                new CutsceneStep("test-arrival"),
            ],
            [new Cash(20), new Title("Newcomer")],
            s => s with
            {
                Actors =
                [
                    new StoryActor("edith", "edith", T1(e, n), StoryActor.WaitingAtStart, 0) { Heading = 180 },
                    new StoryActor("heli", "ruppen-heli", B(e, n), 1, 2),
                    // she has walked over for the cutscene: a cutscene's people are actors on its step
                    new StoryActor("edith-b", "edith", B2(e, n), 2, 2) { Heading = 200 },
                ],
            }),
        StoryChain.M(Lost, "Lost and found", "A tin at C. Keep it, or forget it.", Id, "the meadow", T2(e, n),
            [
                new ReachStep(C(e, n)) { Checkpoint = true },
                new ChoiceStep(Flag, ["keep", "forget"])
                {
                    Prompt = "Keep the tin?", Labels = ["Keep it", "Hand it in and forget it"],
                    When = new FlagCond(StoryEnding.AgainFlag(Lost), Not: "1"),   // opened again, it is kept already
                },
                new TalkStep("corinne", "fundbuero") { When = new FlagCond(Flag, Is: "keep") },
                new CutsceneStep("test-credits") { When = new FlagCond(Flag, Is: "forget") },
            ],
            [new Cash(40), new Item(ItemId.Chocolate)],
            s => s with
            {
                Area = Area2(e, n), Call = new StoryCall("edith", "Somebody left a tin in the meadow. Have a look when you can."),
                Actors = [new StoryActor("corinne", "corinne", C2(e, n), 0, 2) { Heading = 270 }, new StoryActor("corinne-b", "corinne", C3(e, n), 3, 3), new StoryActor("tin", "tin", C(e, n), 0, 1)],
            }) with { Canton = "VS" },
        StoryChain.M(Night, "Night walk", "Bring Sepp to D.", Id, "the south", T3(e, n),
            [
                new EscortNpcStep("sepp", D(e, n)) { Checkpoint = true },
                new TalkStep("sepp", "night"),
                new RephotoStep(Photo(e, n)),
                new ReachStep(T3(e, n)),
            ],
            [new Cash(30)],
            s => s with
            {
                Window = new HourWindow(21), When = [new FlagCond(Flag, Not: "forget")],
                Call = new StoryCall("sepp", "Come by tonight, after nine."),
                Actors = [new StoryActor("sepp", "sepp", T3(e, n), StoryActor.WaitingAtStart, 1)],
                Loads = [new StoryLoad(ItemId.StakeBundle, 0, 1)],
                Ropes = [new StoryRope("sepp", 0, 1)],
                Banter =
                [
                    new BanterLine("sepp", "Take the pack. And the rope.") { ToStep = 0, After = 0 },
                    new BanterLine("", "This is said to passengers only.") { ToStep = 0, Ride = "cablecar" },
                    new BanterLine("sepp", "That was the halfway stone.") { ToStep = 0, After = 0, At = Halfway(e, n) },
                    new BanterLine("sepp", "Never said: the talk at D comes first.") { FromStep = 1, ToStep = 1, After = 600 },
                ],
            }),
        StoryChain.M(Drive, "Drive", "Take a car from D.", Id, "D", D(e, n),
            [new RideStep("car")],
            [new Cash(10)],
            s => s with { When = [new FlagCond(Flag, Not: "forget")] }))
    {
        Endings = [new StoryEnding("forgotten", "Forgotten", new FlagCond(Flag, Is: "forget"), (Flag, "keep"))
            { Line = "The test is over. You handed it in.", Reopens = Lost }],
        DoneLine = "The test continues in a later version.",
    };
}
