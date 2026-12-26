using UnitSport.Adventure;
using UnitSport.Adventure.Story;
using UnitSport.Core;
using UnitSport.Items;

namespace UnitSport.Playtest.Scenarios;

/// <summary>
/// The main story's prologue (#2659), for a person to judge: one scenario a mission, one for the other ending, one line for each
/// thing to judge. On a map with Betten, Bettmeralp, the glacier's edge and Brig built (<see cref="Chunks"/>: the story's own
/// region on this PC; any full map works). Progress goes to <c>test_output/playtest/story</c>, never the player's save.
/// Run: <c>tools/playtest.sh story</c>.
/// </summary>
public static class StoryScenarios
{
    private const string Category = "Main story: the prologue (#2659)";
    public const string Prefix = "story-";
    public const string Chunks = "E:/UnitSportSwitzerland/data/aletsch/terrain_chunks";
    /// <summary>Where the batch starts: the platform at Betten Talstation.</summary>
    public const string Betten = "2649140,1135753";

    private const string Bettmeralp = "2648125,1138050", Brig = "2642388,1129885";

    private static readonly string[] Covers = ["src/Adventure/Story/StoryPrologue*.cs", "src/Adventure/Story/StoryCast.cs", "src/Adventure/Story/StoryCastLooks.cs"];

    private static string[] At(string lv95, string time) =>
        ["--chunks", Chunks, "--at", lv95, "--date", "2027-07-15", "--time", time, "--occasion", "none", "--story", "on", "--adventure-dir", "res://test_output/playtest/story"];

    /// <summary>The story as it stands before <paramref name="mission"/>, the player at <paramref name="at"/>, whatever was played before.</summary>
    private static async Task Before(PlaytestContext c, string at, string mission, params (string Flag, string Value)[] flags)
    {
        Bank.Scratch = true;
        for (int i = 0; i < 100 && AdventureService.Instance?.Progress(AdventureService.LocalPeer) == null; i++) await c.Wait(0.1);
        if (AdventureService.Instance is not { } adventure || adventure.Progress(AdventureService.LocalPeer) is not { } p) throw new InvalidOperationException("no adventure service: launch with tools/playtest.sh story");
        var q = p.Get(QuestsProgress.Section);
        foreach (var m in StoryCatalog.Main.Missions)
        {
            q.Active.Remove(m.Id);
            q.Done.Remove(m.Id);
            q.Flags.Remove(StoryEnding.AgainFlag(m.Id));
        }
        foreach (string key in q.Flags.Keys.Where(k => k.StartsWith("story-p") || k.StartsWith("p1.") || k.StartsWith("p2.") || k.StartsWith("p3.")).ToList()) q.Flags.Remove(key);
        foreach (var m in StoryCatalog.Main.Missions.TakeWhile(m => m.Id != mission)) q.Done[m.Id] = 1;
        foreach (var (flag, value) in flags) q.Flags[flag] = value;
        p.Touch(QuestsProgress.Section);
        // last: a cutscene still playing holds the player off their feet until the story under it is gone
        await c.OnFoot();
        // 4 has the flags of 3, so the game does not relaunch: it would begin where 3 ended, on the mountain
        double[] place = [.. at.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture))];
        await c.GoTo(place[0], place[1]);
        // the phone rings when the mission before is done: here nothing was played, so it is rung for them
        if (StoryCatalog.Main.Missions.First(m => m.Id == mission).Story?.Call is { } call) StoryHooks.Call?.Invoke(call);
    }

    [PlaytestScenario("story-1-ankunft", "Ankunft: the arrival (about 12 minutes)", Category)]
    private static PlaytestScenario Ankunft() => new()
    {
        Instructions = "You have just got off the train. Play as someone who knows nothing. Take the cable car up, find who is waiting, and let nobody hurry you.",
        Checklist =
        [
            "The train leaves and you look up: you want to go there",
            "You knew where to go next at every moment, without anything shouting at you",
            "The ride up is worth its four and a half minutes; the loudspeaker is funny, not annoying",
            "Edith talks like a real person; you like her",
            "The old woman on the bench: you want to know more about her",
            "The birds go up, the title comes: a good moment",
            "Everyone stands on open ground, faces you, and no camera is inside a wall",
        ],
        Covers = Covers, Flags = At(Betten, "10"), Setup = c => Before(c, Betten, StoryCast.P1),
    };

    [PlaytestScenario("story-2-errand", "First errand: down to the ice (about 15 minutes)", Category)]
    private static PlaytestScenario Errand() => new()
    {
        Instructions = "Sepp calls. He waits on the bench by the gondola at Bettmeralp.",
        Checklist =
        [
            "Sepp says little and you trust him",
            "The first sight of the glacier from the ridge is big",
            "The way down is long enough to feel far, and never dull or awkward to walk",
            "What he says on the way is heard and never in the way",
            "The rope looks like a rope between two people",
            "The tin: you see the lid, you can read it, and it is quiet",
            "His \"We're going up\" tells you something is wrong",
        ],
        Covers = Covers, Flags = At(Bettmeralp, "13"), Setup = c => Before(c, Bettmeralp, StoryCast.P2, (StoryPrologue.Ate, "no")),
    };

    [PlaytestScenario("story-3-fundbuero", "Fundbüro: whose is it? (about 15 minutes)", Category)]
    private static PlaytestScenario Fundbuero() => new()
    {
        Instructions = "Bring the tin to the police in Brig, by whatever way you like. Say that you want to know whose it is.",
        Checklist =
        [
            "Corinne is fair and exact; the choice is a real one, not a trick",
            "The film lab: you believe this man loves his work",
            "The old print on the screen, then the same place today: it hits you",
            "Finding the photo's place on the ridge is fun",
            "Sepp on the summit, the helicopter, \"Nobody here talks about the Imboden plane\": you want the next chapter",
            "The last shot on the terrace makes you guess something",
            "It ends honestly: it says that the story goes on in a later version, and nothing points at nowhere",
        ],
        Covers = Covers, Flags = At(Brig, "15"), Setup = c => Before(c, Brig, StoryCast.P3, (StoryPrologue.Ate, "no")),
    };

    [PlaytestScenario("story-4-forget", "The other ending, then the story anyway (about 8 minutes)", Category)]
    private static PlaytestScenario Forget() => new()
    {
        Instructions = "The same start in Brig, but hand the tin in and forget it. Watch the credits to their end. Then open the Journal, Quests, and start the story anyway.",
        Checklist =
        [
            "It is a real ending: sad, not a punishment, and no \"wrong answer\"",
            "The empty bench says enough",
            "The credits over the ice can be read, and are not too long",
            "The Journal says that the story is over, and why",
            "\"Start the story anyway\" puts you back at Corinne's, who remembers",
        ],
        Covers = Covers, Flags = At(Brig, "15"), Setup = c => Before(c, Brig, StoryCast.P3, (StoryPrologue.Ate, "yes")),
    };

    [PlaytestScenario("story-5-winter-night", "The arrival on a December night (about 5 minutes)", Category)]
    private static PlaytestScenario WinterNight() => new()
    {
        Instructions = "The arrival again, on a December evening, in the dark and the snow. Go up and as far as the terrace.",
        Checklist =
        [
            "The arrival can be seen: the train, the mountain, the cabin",
            "Edith and the old woman can be found and read in the dark",
            "The title over the roofs works at night",
        ],
        Covers = Covers,
        Flags = ["--chunks", Chunks, "--at", Betten, "--date", "2027-12-12", "--time", "19", "--occasion", "none", "--story", "on", "--adventure-dir", "res://test_output/playtest/story"],
        Setup = c => Before(c, Betten, StoryCast.P1),
    };
}
