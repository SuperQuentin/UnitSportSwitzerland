using System;
using UnitSport.Adventure.Rewards;
using UnitSport.Items;

namespace UnitSport.Adventure.Story;

// Plain C#, no Godot nodes: linked into the unit tests. The approved script: docs/plans/main-story-prologue.md.

/// <summary>
/// The prologue (#2659, step 6 of #2393): P1 Ankunft, P2 First errand, P3 Fundbüro and the walk-away ending. Here the places and
/// the missions; the talks are in <c>StoryPrologue.Talks.cs</c>, the cutscenes in <c>StoryPrologue.Cutscenes.cs</c>.
/// Every place was picked on the region's ground, buildings and roads, then looked at in the game.
/// </summary>
public static partial class StoryPrologue
{
    // ---- flags ---------------------------------------------------------------------------------------------------------
    public const string Ate = "p1.ate", Bench = "p1.bench", Load = "p2.load", Tin = "p3.tin", Wait = "p3.wait";
    private const string Keep = "keep", Forget = "forget";

    // ---- places ----------------------------------------------------------------------------------------------------------
    /// <summary>The railway platform at Betten Talstation, beside the cable car.</summary>
    public static readonly AreaTarget Platform = new("Betten Talstation", 2649135, 1135753.5, 14);
    /// <summary>The foot of the way-up cable to Bettmeralp.</summary>
    private static readonly AreaTarget CableFoot = new("Betten Talstation, the cable car", 2649122.6, 1135761.7, 1);
    /// <summary>The cable car's top station; its radius takes in whoever walks, flies or jumps to the village's edge.</summary>
    public static readonly AreaTarget CableTop = new("Bettmeralp, by the cable car", 2647636, 1137408, 70);
    /// <summary>The paved ground in front of the Bettmergrat station, on the glacier's side.</summary>
    public static readonly AreaTarget Station = new("the Bettmergrat, by the gondola", 2649066, 1140106, 40);
    private static readonly AreaTarget StationSepp = new("the Bettmergrat, Sepp", 2649066, 1140112, 1);
    /// <summary>Where the ground falls away and the whole glacier lies there: from the station the ridge still hides it.</summary>
    public static readonly AreaTarget View = new("the edge above the glacier", 2649020, 1140258, 10);
    /// <summary>Where the cutscene <c>p2-down</c> leaves them: 1.2 km above the ice, about four minutes at a run.</summary>
    public static readonly AreaTarget WayDown = new("the way down", 2648880, 1140740, 4);
    public static readonly AreaTarget LastRock = new("the last rock before the ice", 2648540, 1141902, 8);
    private static readonly AreaTarget LastRockSepp = new("the last rock, Sepp", 2648537, 1141907, 1);
    /// <summary>The old measuring stake, 60 m out on the ice.</summary>
    public static readonly AreaTarget Stake = new("the old stake on the ice", 2648560, 1141952, 6);
    /// <summary>The meltwater channel with the tin.</summary>
    public static readonly AreaTarget Glint = new("what is shining in the channel", 2648518, 1141962, 5);
    /// <summary>Beside the stand of the 1957 photo, along the ridge path.</summary>
    private static readonly AreaTarget Summit = new("the Bettmerhorn, Sepp", 2649321, 1140557, 1);
    private static readonly AreaTarget BelowSummit = new("the glacier side of the Bettmerhorn", 2648980, 1140900, 1);
    /// <summary>P2 stays between the village and the ice, wide enough to leave only on purpose.</summary>
    private static readonly AreaTarget ErrandArea = new("Bettmeralp and the Aletsch", 2648600, 1139900, 4000);

    // ---- the missions -----------------------------------------------------------------------------------------------------

    private static readonly FlagCond Kept = new(Tin, Is: Keep), Left = new(Tin, Is: Forget),
        FirstTime = new(StoryEnding.AgainFlag(StoryCast.P3), Not: "1");

    public static StoryChain Make() => new(StoryChain.MainId, "What the Ice Gives Back",
        StoryChain.M(StoryCast.P1, "Ankunft", "Take the cable car up to Bettmeralp. Somebody there has work, and a room.", StoryChain.MainId, Platform.Name, Platform,
            [
                new CutsceneStep("p1-arrival"),
                new ReachStep(CableTop) { Checkpoint = true },
                new TalkStep("edith", "p1.edith") { Checkpoint = true },
                new TalkStep("anna", "p1.birds") { Checkpoint = true },
                new CutsceneStep("p1-terrace"),
            ],
            [new Cash(40), new Title("Newcomer")],
            s => s with
            {
                Around = "Bettmeralp",
                Actors =
                [
                    new StoryActor("train", "train", Platform, StoryActor.WaitingAtStart, 0),
                    new StoryActor("cabin", "cabin", CableFoot, 0, 0),
                    new StoryActor("edith", "edith", StoryCast.BeizDoor, 1, 4) { Heading = 160 },
                    new StoryActor("anna", "anna", StoryCast.BeizTerrace, 1, 4) { Heading = 150 },
                    new StoryActor("board", "board", StoryCast.BeizBoard, 1, 4) { Heading = 175 },
                ],
                Banter =
                [
                    new BanterLine("", "Grüezi mitenand. Bettmeralp has no cars. Please do not ask the driver where to park.") { FromStep = 1, ToStep = 1, After = 8, Ride = "cablecar" },
                    new BanterLine("", "Below you, the Rhone. It starts at a glacier. Most things here do.") { FromStep = 1, ToStep = 1, After = 60, Ride = "cablecar" },
                    new BanterLine("", "Bettmeralp.") { FromStep = 1, ToStep = 1, At = CableTop with { RadiusM = 300 }, Ride = "cablecar" },
                ],
            }) with { Canton = "VS" },

        StoryChain.M(StoryCast.P2, "First errand", "Carry the stakes for the glacier people down to the ice, with Sepp.", StoryChain.MainId, "Bettmeralp, the guides' bench",
            StoryCast.BettmeralpGuides with { RadiusM = 8 },
            [
                new TalkStep("sepp", "p2.bench"),
                new ReachStep(Station) { Checkpoint = true },
                new EscortNpcStep("sepp", View) { Text = "Walk to the edge with Sepp" },
                new CutsceneStep("p2-down") { Checkpoint = true },
                new EscortNpcStep("sepp", LastRock) { Checkpoint = true },
                new TalkStep("sepp", "p2.rope") { Checkpoint = true },
                new ReachStep(Stake),
                new TalkStep("sepp", "p2.stakes"),
                // first the player sees it shine, or not; then it is marked
                new ReachStep(Glint) { Text = "Something is shining in the channel", UnmarkedSeconds = 10 },
                new CutsceneStep("p2-tin") { Checkpoint = true },
                new TalkStep("sepp", "p2.after"),
            ],
            [new Cash(60), new Unlock("travel", QuestCatalog.Places.BettmerhornTop)],
            s => s with
            {
                Around = "Bettmeralp",
                Area = ErrandArea,
                Call = new StoryCall("sepp", "Kalbermatten. The guide. Edith says you can carry. Guides' bench, by the lift. Bring gloves."),
                Actors =
                [
                    new StoryActor("sepp", "sepp", StoryCast.BettmeralpGuides, StoryActor.WaitingAtStart, 0) { Heading = 300 },
                    new StoryActor("sepp-station", "sepp", StationSepp, 1, 3) { Heading = 160 },
                    // the escort walks him after the player, and he stays with them on the ice
                    new StoryActor("sepp-way", "sepp", WayDown, 4, 9) { Heading = 340 },
                    new StoryActor("sepp-rock", "sepp", LastRockSepp, 10, 10) { Heading = 20 },
                    new StoryActor("stake", "stake", Stake, 4, 10),
                    new StoryActor("tin", "tin", Glint, 6, 9),
                ],
                Presents = [new StoryPresent(ItemId.MountainBoots, 1) { Says = "Sepp gave you mountain boots, from Edith. They are in your pack." }],
                Loads = [new StoryLoad(ItemId.StakeBundle, 1, 7)],
                Ropes = [new StoryRope("sepp", 6, 9)],
                Banter =
                [
                    new BanterLine("sepp", "You saw a roof with one window open, from the gondola. That's Edith's. The window is yours.") { FromStep = 2, ToStep = 2, After = 0 },
                    new BanterLine("sepp", "Sixty-four, and I still hold on to the bar.") { FromStep = 2, ToStep = 2, After = 5, Follows = true },
                    new BanterLine("sepp", "There's no path here. My father came down this way. If you go wrong, I'll say so.") { FromStep = 4, ToStep = 4, After = 5 },
                    new BanterLine("sepp", "See the pale rock above the ice? No moss on it. In my great-great-grandfather's time the ice was up there. The sheep walked off the grass straight onto it.") { FromStep = 4, ToStep = 4, After = 25 },
                    new BanterLine("sepp", "Slowly here. The mountain has time. We've got soup waiting.") { FromStep = 4, ToStep = 4, After = 25 },
                    new BanterLine("sepp", "In 2022 the ice at Konkordia lost six metres. In one year.") { FromStep = 4, ToStep = 4, After = 30 },
                    new BanterLine("sepp", "What are you looking at?") { FromStep = 8, ToStep = 8 },
                ],
            }) with { Canton = "VS" },

        StoryChain.M(StoryCast.P3, "Fundbüro", "Bring the tin to Corinne Bregy, at the police in Brig.", StoryChain.MainId, "Kantonspolizei Wallis, Brig",
            StoryCast.BrigPolice with { RadiusM = 10 },
            [
                new TalkStep("corinne", "p3.corinne") { When = FirstTime },
                new ChoiceStep(Tin, [Keep, Forget])
                {
                    When = FirstTime, Cast = "corinne",
                    Prompt = "You can sign here, and it is finished for you. Or you can help me find out whose it is.",
                    Labels = ["I want to know whose it is.", "I'll hand it in and forget it. (Ends the story)"],
                },
                // the walk-away ending
                new CutsceneStep("p3-forgotten") { When = Left, Checkpoint = true },
                new CutsceneStep("p3-paper") { When = Left },
                new CutsceneStep("p3-empty") { When = Left },
                new CutsceneStep("p3-credits") { When = Left },
                // or the way on
                new TalkStep("corinne", "p3.copy") { When = Kept, Checkpoint = true },
                new TalkStep("filmlab", "p3.lab") { When = Kept, Checkpoint = true },
                new CutsceneStep("p3-print") { When = Kept },
                new RephotoStep(OldPhotos.Resolve("bettmerhorn-1957")!) { When = Kept, Checkpoint = true },
                new TalkStep("sepp", "p3.sepp") { When = Kept, Checkpoint = true },
                new CutsceneStep("p3-heli") { When = Kept },
                new CutsceneStep("p3-bench") { When = Kept },
            ],
            [new Cash(80)],
            s => s with
            {
                Around = "Brig and Bettmeralp",
                Call = new StoryCall("edith", "It's Edith. Sepp came in, sat down, looked at his soup and went home, and he has never left soup, not once. What did you two find up there? No. Don't tell me on the telephone."),
                Actors =
                [
                    new StoryActor("corinne", "corinne", StoryCast.BrigPolice, StoryActor.WaitingAtStart, 7) { Heading = 0 },
                    new StoryActor("bruno", "filmlab", StoryCast.BrigFilmLab, 6, 8) { Heading = 90 },
                    new StoryActor("bench", "bench", StoryCast.BeizTerrace, 4, 4) { Heading = 150 },
                    new StoryActor("pigeon", "pigeon", StoryCast.BrigFilmLab, 8, 8),
                    // there once the photo is taken, not before: the player is alone for it
                    new StoryActor("sepp", "sepp", Summit, 10, 11) { Heading = 335 },
                    new StoryActor("heli", "ruppen-heli", BelowSummit, 10, 11),
                    new StoryActor("anna", "anna", StoryCast.BeizTerrace, 12, 12) { Heading = 150 },
                ],
            }) with { Canton = "VS" })
    {
        Endings =
        [
            new StoryEnding("forgotten", "The tin was handed in", Left, (Tin, Keep)) { Line = "The story is over. You handed it in.", Reopens = StoryCast.P3 },
        ],
        DoneLine = "The story continues in a later version.",
    };
}
