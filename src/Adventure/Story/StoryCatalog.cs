using System;
using UnitSport.Items;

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
/// <item><b>Arrival</b> at T1: talk to Edith there, reach B (a checkpoint, 90 s to get there), a cutscene. Pays CHF 20 and a
/// title. Edith waits at the start; the RUPPEN helicopter circles B from the reach on (a phased prop).</item>
/// <item><b>Lost and found</b> at T2, in a 120 m area, canton VS: reach C (a checkpoint), decide <c>test.tin</c> (keep or
/// forget); keep: talk to Corinne; forget: the credits' cutscene. Pays CHF 40 and a notebook. Edith calls after Arrival.
/// Corinne stands at C for the whole mission, the tin lies there until the choice.</item>
/// <item><b>Night walk</b> at T3 from 21:00, only when the tin was kept: bring Sepp to D (a checkpoint; he waits at T3 and the
/// server walks him after the host), talk to him there.
/// The ending "forgotten" holds when the tin was forgotten, and "Start the story anyway" sets it kept. Sepp calls after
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

    public static AreaTarget T1(double e, double n) => new("story start 1", e + 40, n, 6);
    public static AreaTarget B(double e, double n) => new("story B", e + 40, n + 25, 6);
    public static AreaTarget T2(double e, double n) => new("story start 2", e - 30, n + 30, 6);
    public static AreaTarget Area2(double e, double n) => new("story area 2", e - 30, n + 30, 120);
    public static AreaTarget C(double e, double n) => new("story C", e - 30, n + 70, 6);
    /// <summary>Where Corinne stands at C: a few metres east of its centre.</summary>
    public static AreaTarget C2(double e, double n) => new("story C, Corinne", e - 26, n + 70, 1);
    public static AreaTarget T3(double e, double n) => new("story start 3", e, n - 40, 6);
    public static AreaTarget D(double e, double n) => new("story D", e + 20, n - 60, 8);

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
                ],
            }),
        StoryChain.M(Lost, "Lost and found", "A tin at C. Keep it, or forget it.", Id, "the meadow", T2(e, n),
            [
                new ReachStep(C(e, n)) { Checkpoint = true },
                new ChoiceStep(Flag, ["keep", "forget"]) { Prompt = "Keep the tin?" },
                new TalkStep("corinne", "fundbuero") { When = new FlagCond(Flag, Is: "keep") },
                new CutsceneStep("test-credits") { When = new FlagCond(Flag, Is: "forget") },
            ],
            [new Cash(40), new Item(ItemId.Chocolate)],
            s => s with
            {
                Area = Area2(e, n), Call = new StoryCall("edith", "Somebody left a tin in the meadow. Have a look when you can."),
                Actors = [new StoryActor("corinne", "corinne", C2(e, n), 0, 3) { Heading = 270 }, new StoryActor("tin", "tin", C(e, n), 0, 1)],
            }) with { Canton = "VS" },
        StoryChain.M(Night, "Night walk", "Bring Sepp to D.", Id, "the south", T3(e, n),
            [
                new EscortNpcStep("sepp", D(e, n)) { Checkpoint = true },
                new TalkStep("sepp", "night"),
            ],
            [new Cash(30)],
            s => s with
            {
                Window = new HourWindow(21), When = [new FlagCond(Flag, Not: "forget")],
                Call = new StoryCall("sepp", "Come by tonight, after nine."),
                Actors = [new StoryActor("sepp", "sepp", T3(e, n), StoryActor.WaitingAtStart, 1)],
            }),
        StoryChain.M(Drive, "Drive", "Take a car from D.", Id, "D", D(e, n),
            [new RideStep("car")],
            [new Cash(10)],
            s => s with { When = [new FlagCond(Flag, Not: "forget")] }))
    {
        Endings = [new StoryEnding("forgotten", "Forgotten", new FlagCond(Flag, Is: "forget"), (Flag, "keep"))],
    };
}
