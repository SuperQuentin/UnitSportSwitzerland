using System.Threading.Tasks;
using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// <c>--storycheck --systems ui,physics,adventure</c> (quick tier, #2445): offline, this client plays the server's part, on the
/// test chain round the spawn (<see cref="StoryTestChain"/>). The next point marked (tracked target, tracker line); walking
/// into it starts Arrival; the talk
/// on the dialogue panel (#2564: typed and voiced from Edith's place, a wrong answer and an unanswered end refused by the
/// server's run, left when carried off and cued again, E and 1 pressed, the branch, the flag kept by the attempt); a failure back to the checkpoint; the cutscene stub; the rewards and the
/// phone's call. Lost and found: leaving its area ends the attempt (the warning, then the marker back); again, the choice
/// "forget" on the panel skips the talk for the credits; the chain at its ending, then "Start the story anyway". Night walk waits for
/// 21:00; the escort, the talk; Drive's ride. Phasing (#2483): the actors this player was sent and drawn on each step (Edith
/// waiting, the circling helicopter, Corinne and the tin at C, Sepp walked to D by the server), gone when their step range or
/// the attempt ends. The save file holds the flags. Progress in <c>test_output/storycheck</c>; windowed it saves
/// <c>test_output/story_*.png</c> (the tracker and compass at the next point, the map).
/// </summary>
public partial class StoryCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--storycheck");

    private readonly Func<FootPlayer?> _me;

    public StoryCheck(ItemController items, Func<FootPlayer?> me) : base(items, "storycheck", "", "story_") => _me = me;
    public StoryCheck() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    private static AdventureService Svc => AdventureService.Instance!;
    private static StoryService Story => StoryService.Instance!;
    private static QuestsProgress Q => Svc.Mine.Get(QuestsProgress.Section);
    private const long Local = AdventureService.LocalPeer;
    private static bool Windowed => DisplayServer.GetName() != "headless";

    /// <summary>Clears the check's progress folder; the client calls it before the adventure service loads it.</summary>
    public static void Wipe()
    {
        if (AdventureService.ScratchDir is { } dir && System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, recursive: true);
    }

    public override async void _Ready()
    {
        Bank.Scratch = true;
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        if (!await Until(() => AdventureService.Instance != null && StoryService.Instance != null && Me is { } me && me.IsOnFloor(), 90))
        {
            Fail($"no story service ({StoryService.Instance != null}) or no player on the ground ({Me?.Global})");
            return;
        }
        double e0 = SpawnPoint.DefaultLv95E, n0 = SpawnPoint.DefaultLv95N;
        var tracker = GetParent().GetNodeOrNull<Ui.QuestTracker>("QuestTracker");
        var toasts = GetParent().GetNodeOrNull<Ui.QuestToasts>("QuestToasts");
        int talks = 0;
        StoryCue? held = null;   // the first talk waits until the start's toast is checked
        var panel = StoryDialogue.Instance;
        Expect(panel != null && StoryHooks.Talk != null, "the dialogue plays the story's talks");
        if (panel == null) { await Finish(0); return; }
        var play = StoryHooks.Talk;
        StoryHooks.Talk = cue =>
        {
            talks++;
            GD.Print($"{Log} talk cue {((TalkStep)cue.Step).Cast}");
            if (talks == 1) held = cue;
            else play?.Invoke(cue);
        };
        int cuts = 0;   // the first cutscene is left playing, then the attempt fails: back at the checkpoint it plays again
        StoryHooks.Cutscene = cue =>
        {
            cuts++;
            GD.Print($"{Log} cutscene cue {((CutsceneStep)cue.Step).Cutscene} ({cuts})");
            if (cuts > 1) cue.Done();
        };

        Expect(Story.On, "the story is on by default");
        Expect(Story.Main.Missions.Count == 0, "the main story has no missions yet (step 6)");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Arrival, 5), $"the next point is Arrival ({Story.Next?.Line})");
        Expect(Story.Next?.Line == "Next: Arrival · the spawn", $"its line ({Story.Next?.Line})");
        Expect(await Until(() => Svc.TrackedIsStory && Svc.TrackedTarget?.Label == Story.Next?.Line, 5), $"it is the tracked target, the story's ({Svc.TrackedTarget})");
        Expect(await Until(() => tracker?.Shown.Contains("Next: Arrival") == true, 5), $"the tracker shows it ({tracker?.Shown})");
        Expect(Story.ActorsFor(Local).Any(a => a.Cast == "edith"), "Edith waits at the start (phasing seam)");
        // phasing (#2483): the set this player was sent, its copy, the figure drawn
        Expect(await Until(() => Has("story-test-1/edith"), 5), $"Edith waits at the start for this player ({Keys})");
        Expect(await Until(() => StoryActors.Instance?.Drawn.Contains("story-test-1/edith") == true && StoryActors.Instance.FigureOf("edith") != null, 5),
            "her figure is drawn, a skinned figure the steps to come can reach");
        Expect(!Has("story-test-1/heli"), "the helicopter of Arrival's later steps is not there yet");
        if (Windowed)
        {
            // 30 m south of the start, the camera north: the marker ahead, the compass, the tracker's line
            await GoTo(new AreaTarget("view", e0 + 40, n0 - 30, 1));
            await Seconds(1.5);
            GD.Print($"{Log} shot {Shot("next_point")}");
            Places.AdventureMap.OpenAt(e0 + 40, n0);
            if (await Until(() => GameShell.Instance?.Top is Places.AdventureMap, 2) && GameShell.Instance?.Top is Places.AdventureMap map)
            {
                map.View.FocusOn(e0 + 20, n0, 4096);
                map.Redraw();
            }
            await Seconds(1.0);
            GD.Print($"{Log} shot {Shot("map")}");
            GameShell.Instance?.Back();
            await Seconds(0.3);
        }

        // 1. Arrival: walk in, the talk, a failure, the checkpoint, the cutscene
        long balance = Bank.Instance?.Balance ?? -1;
        var t1 = StoryTestChain.T1(e0, n0);
        await GoTo(t1);
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Arrival), 5), "walking into the start starts Arrival");
        Expect(await Until(() => toasts?.Last.StartsWith("Mission started") == true, 5), $"a toast says so ({toasts?.Last})");
        Expect(await Until(() => held != null, 5), "the talk hook gets its cue");
        if (held != null) await TalkToEdith(panel, held, play!, () => talks);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Arrival, out var s) && s.Step == 1, 5), "the talk ended and counted");
        Expect(Q.Active[StoryTestChain.Arrival].Set?.GetValueOrDefault(StoryTestChain.Greet) == "warm" && !Q.Flags.ContainsKey(StoryTestChain.Greet),
            "the answer is the attempt's, not yet the player's");
        Expect(Story.Next == null, "no next point during a mission");
        Expect(Story.PhaseOf(Local) is { Mission: StoryTestChain.Arrival, Step: 1 }, "the phase is Arrival, step 2");
        Expect(await Until(() => Has("story-test-1/heli") && !Has("story-test-1/edith"), 5), $"step 2: the RUPPEN helicopter circles B, Edith's part is over ({Keys})");
        Expect(await Until(() => StoryActors.Instance?.NodeOf("ruppen-heli") is { } heli && heli.Position.Y > 100, 5),
            $"it flies its circle up high ({StoryActors.Instance?.NodeOf("ruppen-heli")?.Position})");
        Expect(Svc.Quests.Start(Q, StoryTestChain.Lost, 0, given: true) != null, "a second story mission does not start alongside");
        Expect(Story.Fail(Local, "a test"), "a failure");
        Expect(Q.Active[StoryTestChain.Arrival].Step == 1, "restarts at the checkpoint (the reach of B)");
        var b = StoryTestChain.B(e0, n0);
        await GoTo(b);
        Expect(await Until(() => cuts == 1 && Q.Active.TryGetValue(StoryTestChain.Arrival, out var s) && s.Step == 2, 5), "at B the cutscene plays");
        Expect(Story.Fail(Local, "a cutscene interrupted"), "a failure during the cutscene");
        Expect(await Until(() => cuts == 2, 5), $"back at the checkpoint (B, where the player stands) the cutscene plays again ({cuts})");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Arrival), 5), "the cutscene's end completes Arrival");
        Expect(await Until(() => !Has("story-test-1/heli"), 5), "the mission over, its helicopter is gone");
        Expect(await Until(() => Bank.Instance?.Balance == balance + 20, 5), $"CHF 20 ({balance} -> {Bank.Instance?.Balance})");
        Expect(Q.Titles.Contains("Newcomer"), "the title");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Greet) == "warm", "the mission done, the answer to Edith is the player's flag");
        Expect(await Until(() => Story.LastCall?.Cast == "edith", 5), $"Edith calls once about the next point ({Story.LastCall})");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Lost, 5), "the next point is Lost and found");

        // 2. Lost and found: leaving the area ends the attempt
        var t2 = StoryTestChain.T2(e0, n0);
        await GoTo(t2);
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Lost), 5), "Lost and found starts");
        Expect(await Until(() => Has("story-test-2/corinne") && Has("story-test-2/tin"), 5), $"Corinne and the tin at C ({Keys})");
        await GoTo(t2, 200);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Lost, out var s) && s.Outside, 5), "outside its area: warned");
        Expect(await Until(() => tracker?.Shown.Contains("Back to the mission area") == true, 5), $"the tracker warns ({tracker?.Shown})");
        if (Windowed) GD.Print($"{Log} shot {Shot("area_warning")}");
        Expect(await Until(() => !Q.Active.ContainsKey(StoryTestChain.Lost), StoryRules.AreaGraceSeconds + 5), "after the grace the attempt ends");
        Expect(await Until(() => !Q.Done.ContainsKey(StoryTestChain.Lost) && Story.Next?.Mission.Id == StoryTestChain.Lost, 5),
            $"and its start is marked again ({Story.Next?.Line})");
        Expect(Story.LastTold.Contains("left its area"), $"the player is told ({Story.LastTold})");
        Expect(await Until(() => !Has("story-test-2/corinne"), 5), "the attempt over, Corinne is gone from C");

        // again: the choice "forget" takes the credits' branch
        int talksBefore = talks;
        await GoTo(t2);
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Lost), 5), "Lost and found starts again");
        var c = StoryTestChain.C(e0, n0);
        await GoTo(c);
        Expect(await StoryTalkDriver.ToQuestion(this) && panel.Line == "Keep the tin?", $"at C the choice is on the panel ({panel.Line})");
        Expect(panel.Answers.SequenceEqual(["1  Keep it", "2  Hand it in and forget it"]), $"with its labels ({string.Join(" | ", panel.Answers)})");
        if (Windowed) GD.Print($"{Log} shot {Shot("choice")}");
        // a match (#2564): the attempt closes at the server and the step starts again; no panel until the match is over
        Svc.InMatch = _ => true;
        Permissions.SetInMatch(true);
        Expect(await Until(() => !panel.IsOpen && Story.PhaseOf(Local) == null, 5), "a match begins: the panel closes, the mission waits");
        Expect(!await Until(() => panel.IsOpen, 2), "and the choice does not open during the match");
        Svc.InMatch = null;
        Permissions.SetInMatch(false);
        Expect(await StoryTalkDriver.ToQuestion(this) && panel.Line == "Keep the tin?", $"after the match it is asked again ({panel.Line})");
        Expect(panel.PickRow(1), "forget it");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Lost), 5), "C, the choice and the credits complete it");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Flag) == "forget", "the choice is the player's flag");
        Expect(talks == talksBefore, "Corinne's talk was skipped (its condition failed)");
        Expect(CountOf(ItemId.Chocolate) >= 1, "the notebook stand-in (a chocolate) is in the pack");
        var chain = Svc.Quests.Chains.First(ch => ch.Id == StoryTestChain.Id);
        Expect(await Until(() => Story.Next == null && Story.EndedIn(chain)?.Id == "forgotten", 5), "the story ended: the walk-away");
        Story.AskResume(StoryTestChain.Id);
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Night, 5), "Start the story anyway: Night walk is next");
        Expect(Story.Next?.Line.Contains("from 21:00") == true, $"its window is on the marker ({Story.Next?.Line})");

        // 3. Night walk waits for its hour; the escort and the ride
        Story.HourAt = _ => 12;
        var t3 = StoryTestChain.T3(e0, n0);
        await GoTo(t3);
        Expect(await Until(() => Story.LastTold.Contains("from 21:00"), 5), $"at noon the start waits ({Story.LastTold})");
        Expect(!Q.Active.ContainsKey(StoryTestChain.Night), "and nothing starts");
        Story.HourAt = _ => 21.5;
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Night), 5), "at 21:30 it starts");
        var d = StoryTestChain.D(e0, n0);
        await GoTo(d);
        Expect(await Until(() => Has("story-test-3/sepp") && Story.PhasedFor(Local).Any(a => a.Cast == "sepp" && a.Follows), 5), "Sepp follows the host");
        GlobalPos? sepp = null;   // his place while the talk is on (the attempt over, there is no walker to ask)
        Expect(await Until(() => { if (Story.CastAt(Local, "sepp", missionOnly: true) is { } s) sepp = s; return panel.Leads; }, 15), "Sepp talks at D");
        panel.Skip();
        Expect(panel.Leads, "one press on Skip skips nothing");
        Input.ActionPress(PlayerInput.Jump);
        panel.Skip();
        Expect(!panel.IsOpen, "a second one passes over the talk");
        Expect(Input.IsActionPressed(PlayerInput.Jump) && !PlayerInput.Held(PlayerInput.Jump), "a key still down at its end does not make the body jump");
        Input.ActionRelease(PlayerInput.Jump);
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Night), 15),
            "Sepp walked to D by the server, the talk there");
        Expect(sepp is { } at && Svc.Quests.Locate(d) is (var de, var dn, var dr)
            && at.HorizontalDistanceTo(GlobalPos.FromLv95(de, dn, 0)) < dr + StoryRules.SlackM,
            $"his server place was at D ({sepp?.Lv95})");
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Drive), 5), "standing at D, Drive starts");
        Story.RideOf = _ => "car/Test";
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Drive), 5), "in a car: the ride, and the chain is done");
        Expect(Story.Next == null && chain.Finished(Q), "nothing more to mark");

        Svc.SaveAll();
        SaveQueue.Flush();
        string file = Svc.FileOf(AdventureService.LocalKey);
        try
        {
            var back = AdventureBook.FromJson(System.IO.File.ReadAllText(file)).Get(QuestsProgress.Section);
            Expect(back.Done.ContainsKey(StoryTestChain.Night) && back.Flags.GetValueOrDefault(StoryTestChain.Flag) == "keep",
                $"the save file holds the missions and the flag ({file})");
        }
        catch (Exception ex) { Expect(false, $"the save file reads back ({file}: {ex.Message})"); }
        StoryHooks.Reset();
        await Finish(0);
    }

    /// <summary>Edith's talk on the panel: what a player sees and presses, and what the server's run refuses.</summary>
    private async Task TalkToEdith(StoryDialogue panel, StoryCue first, Action<StoryCue> play, Func<int> talks)
    {
        const string mission = StoryTestChain.Arrival;
        // an end with the question open and an answer never offered: refused, the panel closes and the talk is cued again
        play(first);
        Expect(await Until(() => panel.Leads, 5) && panel.SpeakerName == "Edith Zumthurm", $"Edith's talk opens ({panel.SpeakerName})");
        Expect(UiFocus.TextEntryActive, "the body holds still meanwhile");
        Expect(await Until(() => panel.Speech.Shown is > 3 and < 20, 5), $"her line types itself ({panel.Speech.Shown} letters)");
        if (Windowed) GD.Print($"{Log} shot {Shot("dialogue_typing")}");
        Expect(await Until(() => panel.Speech.Finished, 10) && panel.Speech.Syllables > 5 && panel.Speech.Placed,
            $"with her voice, from her place ({panel.Speech.Syllables} syllables)");
        Expect(Story.ScenePick(Local, mission, 0, 1, 5) != null, "an answer the scene does not offer is refused");
        Expect(await Until(() => !panel.IsOpen && !first.Live, 5), "and the panel closes");
        Expect(await Until(() => talks() == 2 && panel.Leads, 8), "the talk starts again by itself");
        Expect(Story.StepDone(Local, mission, 0) != null && Q.Active[mission].Step == 0, "its end with the question open is refused too");
        Expect(await Until(() => talks() == 3 && panel.Leads, 8), "and it starts again");

        // carried off: left, and cued again once back beside her
        await GoTo(StoryTestChain.T1(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N), 30);
        Expect(await Until(() => !panel.IsOpen, 5) && !UiFocus.TextEntryActive, "carried off, the talk is left");
        await GoTo(StoryTestChain.T1(SpawnPoint.DefaultLv95E, SpawnPoint.DefaultLv95N));
        Expect(await Until(() => panel.Leads, 8), "back beside her, it starts again");

        // the keys: E shows the rest, E goes on, 1 answers
        await Until(() => panel.Speech.Shown > 0, 5);
        Press(Key.E);
        Expect(panel.Speech.Finished && panel.Line.StartsWith("Grüezi"), "E shows the rest of the line");
        await Until(() => false, 0.05);
        Press(Key.E);
        Expect(panel.Line == "Was the journey all right?", $"E goes on ({panel.Line})");
        Expect(await Until(() => panel.AnswersOpen, 10) && panel.Answers.Count() == 2, $"the answers stand after the line ({string.Join(" | ", panel.Answers)})");
        if (Windowed) GD.Print($"{Log} shot {Shot("dialogue_answers")}");
        bool kept = Press(Key.E) & Press(Key.R) & Press(Key.T) & Press(Key.T, shift: true);
        Expect(panel.Line == "Was the journey all right?" && kept, "E, R, T and Shift+T answer nothing, and do not reach the world behind");
        Button? Focused() => GetViewport().GuiGetFocusOwner() as Button;
        kept = Press(JoyButton.DpadDown);
        Expect(kept && Focused()?.Text == "2  Long.", $"D-pad down goes to the second answer ({Focused()?.Text})");
        Expect(Press(JoyButton.DpadDown) && panel.Leads, "at the last answer it is not creative mode either");
        // Esc at a question is the pause menu; after it the mouse and the focus are the answers' again
        Press(Key.Escape);
        Expect(await Until(() => GameShell.Instance?.Top != null, 3), "Esc at the question opens the pause menu");
        GameShell.Instance?.Back();
        Expect(await Until(() => GameShell.Instance?.Top == null && MouseCapture.Mode == Input.MouseModeEnum.Visible
            && Focused()?.Text.StartsWith("1  ") == true, 3) && panel.AnswersOpen, $"closed, the question stands and a pad or the laser can answer it ({MouseCapture.Mode}, {Focused()?.Text})");
        Press(Key.Key1);
        Expect(panel.Line.StartsWith("Isn't it?") && panel.Echo.Contains("What a view"), $"1 answers: her branch, the answer over it ({panel.Echo})");
        Expect(await Until(() => panel.Speech.Finished, 10), "she says it");
        if (Windowed) GD.Print($"{Log} shot {Shot("dialogue_branch")}");
        Expect(panel.Advance() && panel.Line.StartsWith("Now, ") && !panel.Line.Contains('{'), $"the other branch passed over, the player's name said ({panel.Line})");
        Expect(await StoryTalkDriver.Play(this), "on to the end");
        Expect(!panel.IsOpen && !UiFocus.TextEntryActive, "the panel is gone, the body free");
    }

    /// <summary>Presses and lets go of a key; true when something took the press.</summary>
    private bool Press(Key key, bool shift = false) => Press(
        new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = true },
        new InputEventKey { Keycode = key, PhysicalKeycode = key, ShiftPressed = shift, Pressed = false });

    private bool Press(JoyButton button) => Press(
        new InputEventJoypadButton { ButtonIndex = button, Pressed = true }, new InputEventJoypadButton { ButtonIndex = button, Pressed = false });

    private bool Press(InputEvent down, InputEvent up)
    {
        GetViewport().PushInput(down);
        bool taken = GetViewport().IsInputHandled();
        GetViewport().PushInput(up);
        return taken;
    }

    private static bool Has(string key) => Story.PhasedFor(Local).Any(a => a.Key == key) && Story.Shown.ContainsKey(key);
    private static string Keys => string.Join(", ", Story.Shown.Keys);

    /// <summary>Puts the body at an area's centre (and <paramref name="east"/> metres east), on the flat ground, and lets the physics settle.</summary>
    private async Task GoTo(AreaTarget at, double east = 0)
    {
        var (_, e, n, _) = at;
        e += east;
        var me = Me!;
        var g = me.Global;
        var (toE, toN, _) = g.OffsetTo(GlobalPos.FromLv95(e, n, g.Alt));
        me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(g, new Vector3((float)toE, 0.3f, -(float)toN));
        me.Velocity = Vector3.Zero;
        await Until(() => false, 0.6);
    }
}
