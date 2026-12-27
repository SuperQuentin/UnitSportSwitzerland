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
/// server's run, left when carried off and cued again, E and 1 pressed, the branch, the flag kept by the attempt); a failure back to the checkpoint; the cutscene (#2622: the view, the body, the HUD and the keys taken and given back after a failure, a match, a skip
/// and its own end; the pause menu over it); the rewards and the
/// phone's call. Lost and found: leaving its area ends the attempt (the warning, then the marker back); again, the choice
/// "forget" on the panel skips the talk for the credits; the chain at its ending, then "Start the story anyway". Night walk waits for
/// 21:00; the escort, the talk, the old photo taken again (#2639, StoryCheck.Photo.cs); Drive's ride. Phasing (#2483): the actors this player was sent and drawn on each step (Edith
/// waiting, the circling helicopter, Corinne and the tin at C, Sepp walked to D by the server), gone when their step range or
/// the attempt ends. The save file holds the flags. Progress in <c>test_output/storycheck</c>; windowed it saves
/// <c>test_output/story_*.png</c> (the tracker and compass at the next point, the map).
/// </summary>
public partial class StoryCheck : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--storycheck") || RealPhoto != null || Prologue;

    private readonly Func<FootPlayer?> _me;
    private readonly Func<bool> _loaded = () => true;
    private readonly Func<string> _status = () => "";

    public StoryCheck(ItemController items, Func<FootPlayer?> me, Func<bool> loaded, Func<string> status) : base(items, "storycheck", "", "story_") => (_me, _loaded, _status) = (me, loaded, status);
    public StoryCheck() : this(null!, () => null, () => true, () => "") { }

    protected override FootPlayer? Me => _me();

    /// <summary><c>--story-shots &lt;dir&gt;</c>: the pictures go there, so that two runs of one checkout never write the same file.</summary>
    protected override string Shot(string name)
    {
        if (CmdArgs.Value("--story-shots") is not { } dir) return base.Shot(name);
        System.IO.Directory.CreateDirectory(dir);
        string path = System.IO.Path.Combine(dir, $"story_{name}.png");
        GetViewport().GetTexture().GetImage().SavePng(path);
        return path;
    }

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
        if (!await Until(() => AdventureService.Instance != null && StoryService.Instance != null && Me is { } me && me.IsOnFloor(), CmdArgs.Has("--connect") ? 300 : 90))
        {
            Fail($"no story service ({StoryService.Instance != null}) or no player on the ground ({Me?.Global})");
            return;
        }
        if (RealPhoto is { } real)
        {
            await TakeRealPhoto(real);
            await Finish(0);
            return;
        }
        if (Prologue)
        {
            await PlayPrologue();
            await Finish(0);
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
        var said = new List<string>();   // on the way (#2662)
        Story.Overheard += l => said.Add(l.Text);
        var invites = Net.InviteService.Client;
        Expect(invites != null, "offline too, a call can ring");
        if (invites == null) { await Finish(0); return; }
        int cuts = 0;
        var film = StoryCutscenePlayer.Instance;
        var roll = StoryHooks.Cutscene;
        Expect(film != null && roll != null, "the cutscene player plays the story's cutscenes");
        if (film == null) { await Finish(0); return; }
        StoryHooks.Cutscene = cue =>
        {
            cuts++;
            GD.Print($"{Log} cutscene cue {((CutsceneStep)cue.Step).Cutscene} ({cuts})");
            roll?.Invoke(cue);
        };

        Expect(Story.On, "the story is on by default");
        Expect(Svc.Quests.Chains.All(c => c != Story.Main), "the main story stays out of the checks' own chain");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Arrival, 5), $"the next point is Arrival ({Story.Next?.Line})");
        Expect(Story.Next?.Line == "Next: Arrival · the spawn", $"its line ({Story.Next?.Line})");
        Expect(await Until(() => Svc.TrackedIsStory && Svc.TrackedTarget?.Label == Story.Next?.Line, 5), $"it is the tracked target, the story's ({Svc.TrackedTarget})");
        Expect(await Until(() => tracker?.Shown.Contains("Next: Arrival") == true, 5), $"the tracker shows it ({tracker?.Shown})");
        Expect(Story.ActorsFor(Local).Any(a => a.Cast == "edith"), "Edith waits at the start (phasing seam)");
        // phasing (#2483): the set this player was sent, its copy, the figure drawn
        Expect(await Until(() => Has("story-test-1/edith"), 5), $"Edith waits at the start for this player ({Keys})");
        Expect(await Until(() => StoryActors.Instance?.Drawn.Contains("story-test-1/edith") == true && StoryActors.Instance.FigureOf("edith") != null, 5),
            "her figure is drawn, a skinned figure the steps to come can reach");
        await Settles("edith");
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
        // on a ride: nothing starts, and the player is told why, once; out of it, it starts
        var rides = Story.RideOf;
        Story.RideOf = _ => "bike/Test";
        int hints = 0;
        void Count(string line) { if (line == StoryRules.GetOffLine(Svc.Quests.Resolve(StoryTestChain.Arrival)!.Title)) hints++; }
        Story.Toast += Count;
        await GoTo(t1);
        Expect(await Until(() => hints > 0, 5), $"riding onto the start: told to get off ({Story.LastTold})");
        await Seconds(1.5);
        Expect(hints == 1 && !Q.Active.ContainsKey(StoryTestChain.Arrival), $"once ({hints}), and nothing started");
        Story.Toast -= Count;
        Story.RideOf = rides;
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Arrival), 5), "on foot in the start starts Arrival");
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
        await Film(film, () => cuts);
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Arrival), 5), "the cutscene skipped, Arrival is complete");
        Expect(await Until(() => !Has("story-test-1/heli"), 5), "the mission over, its helicopter is gone");
        Expect(await Until(() => Bank.Instance?.Balance == balance + 20, 5), $"CHF 20 ({balance} -> {Bank.Instance?.Balance})");
        Expect(Q.Titles.Contains("Newcomer"), "the title");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Greet) == "warm", "the mission done, the answer to Edith is the player's flag");
        Expect(await Until(() => Story.LastCall?.Cast == "edith", 5), $"Edith calls once about the next point ({Story.LastCall})");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Lost, 5), "the next point is Lost and found");
        // the call (#2662): the invites' card and chime, answered, her line spoken and gone by itself
        Expect(await Until(() => invites.Newest?.Kind == StoryPhone.Kind, 5) && invites.Newest!.Title == "Edith is calling", $"it rings ({invites.Newest?.Title})");
        if (Windowed) GD.Print($"{Log} shot {Shot("call_rings")}");
        invites.Accept(invites.Newest!.Id);
        Expect(await Until(() => panel.Overhears && panel.Line.StartsWith("Somebody left a tin"), 3) && !panel.Speech.Placed && !UiFocus.TextEntryActive && invites.IncomingCount == 0,
            $"answered: her line, from nowhere near, the body free ({panel.Line})");
        if (Windowed) await Seconds(1.5);
        if (Windowed) GD.Print($"{Log} shot {Shot("call_line")}");
        Expect(await Until(() => !panel.IsOpen, 12), "and it closes by itself");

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
        Expect(await Until(() => film.Now == StoryCutscenePlayer.Phase.Playing && film.Screen.CardText == "The end", 15), $"the credits play, their title on the picture ({film.Scene}, {film.Screen.CardText})");
        Expect(film.Screen.CardPlace is var (middle, whole) && whole && middle.DistanceTo(new Vector2(0.5f, 0.5f)) < 0.02f, $"in the middle of it ({film.Screen.CardPlace})");
        var (_, e3, n3, _) = StoryTestChain.C3(e0, n0);
        Expect(film.Stage.HorizontalDistanceTo(GlobalPos.FromLv95(e3, n3, film.Stage.Alt)) < 1,
            "at Corinne's place on this step, which came after the choice: not where she stood, nor at the player");
        Expect(film.On("corinne") == null, "Corinne, whom the credits do not move, is left to the story");
        if (Windowed && await Until(() => film.At > 1.4, 5)) GD.Print($"{Log} shot {Shot("cut_title")}");
        Expect(await Until(() => film.Shot == 1 && film.Screen.PrintShown == "bettmerhorn-1957", 5), $"then a print fills the picture ({film.Screen.PrintShown})");
        await Seconds(0.5);
        if (Windowed) GD.Print($"{Log} shot {Shot("cut_print")}");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Lost), 10), "C, the choice and the credits, seen to their end, complete it");
        ExpectBack(film, "seen to its end");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Flag) == "forget", "the choice is the player's flag");
        Expect(talks == talksBefore, "Corinne's talk was skipped (its condition failed)");
        Expect(CountOf(ItemId.Chocolate) >= 1, "the notebook stand-in (a chocolate) is in the pack");
        var chain = Svc.Quests.Chains.First(ch => ch.Id == StoryTestChain.Id);
        Expect(await Until(() => Story.Next == null && Story.EndedIn(chain)?.Id == "forgotten", 5), "the story ended: the walk-away");
        // the Journal says so, with the way on; it opens Lost and found again, which pays nothing twice (#2662)
        await JournalPage("The test is over. You handed it in.", "journal_ended", press: true);
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Lost && !Q.Done.ContainsKey(StoryTestChain.Lost), 5), $"Start the story anyway: Lost and found is open again ({Story.Next?.Line})");
        balance = Bank.Instance?.Balance ?? -1;
        int chocolates = CountOf(ItemId.Chocolate);
        await GoTo(t2);
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Lost), 5), "it starts");
        await GoTo(c);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Lost, out var s) && s.Step == 2, 5), "the choice is not asked again");
        Expect(await StoryTalkDriver.Play(this, 1), "Corinne's talk, the one it was forgotten for");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Lost), 5) && Q.Flags.GetValueOrDefault(StoryTestChain.Flag) == "keep", "done, the tin kept");
        await Seconds(0.5);
        Expect(Bank.Instance?.Balance == balance && CountOf(ItemId.Chocolate) == chocolates, $"and not paid a second time ({balance} -> {Bank.Instance?.Balance})");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Night, 5), "Night walk is next");
        Expect(await Until(() => invites.Newest?.Title == "Sepp is calling", 5), $"Sepp rings ({invites.Newest?.Title})");
        invites.Decline(invites.Newest!.Id);
        Expect(!panel.IsOpen && invites.IncomingCount == 0, "declined, he says nothing");
        await JournalPage("Next: Night walk", "journal_call", press: false, call: "Sepp called: \"Come by tonight, after nine.\"");
        Expect(Story.Next?.Line.Contains("from 21:00") == true, $"its window is on the marker ({Story.Next?.Line})");

        // 3. Night walk waits for its hour; the escort and the ride
        Story.HourAt = _ => 12;
        var t3 = StoryTestChain.T3(e0, n0);
        await GoTo(t3, 3);   // beside Sepp, not on his spot: a rope needs its two ends apart
        Expect(await Until(() => Story.LastTold.Contains("from 21:00"), 5), $"at noon the start waits ({Story.LastTold})");
        Expect(!Q.Active.ContainsKey(StoryTestChain.Night), "and nothing starts");
        // the call still ringing when its mission starts is taken back: Sepp stands there, and nothing is said of it
        var phone = GetParent().GetNodeOrNull<StoryPhone>("StoryPhone");
        var (heard, tellCall) = (new List<string>(), phone?.Toast);
        string spoken = phone?.Answered ?? "";
        if (phone != null) phone.Toast = heard.Add;
        StoryHooks.Call?.Invoke(Svc.Quests.Resolve(StoryTestChain.Night)!.Story!.Call!);
        Expect(await Until(() => invites.Newest?.Title == "Sepp is calling", 10), $"Sepp rings while the player waits beside him ({invites.Newest?.Title})");
        Story.HourAt = _ => 21.5;
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Night), 5), "at 21:30 it starts");
        Expect(await Until(() => invites.IncomingCount == 0, 3) && phone!.Answered == spoken && heard.Count == 0,
            $"and his call is taken back, neither answered nor missed ({invites.IncomingCount}, {phone?.Answered}, {string.Join(" | ", heard)})");
        if (phone != null) phone.Toast = tellCall;
        // on the way (#2662): his pack, his rope, and what he says, which stops nobody
        Expect(await Until(() => CountOf(ItemId.StakeBundle) == 1, 3), "the pack is lent for the way");
        Expect(Story.Guided && await Until(() => GetParent().GetNodeOrNull<StoryRopeLine>("StoryRope") is { Drawn: true }, 5), "on his rope, and it is drawn");
        Expect(await Until(() => said.Contains("Take the pack. And the rope.") && panel.Overhears, 10), $"he says the first line ({string.Join(" | ", said)})");
        Expect(panel.Speech.Placed && !UiFocus.TextEntryActive && !panel.Leads, "from his place, the body free");
        await Seconds(1);
        if (Windowed) GD.Print($"{Log} shot {Shot("banter")}");
        await GoTo(StoryTestChain.Halfway(e0, n0));
        Expect(await Until(() => said.Contains("That was the halfway stone."), 20), $"the next one is said at its place ({string.Join(" | ", said)})");
        Expect(said.Count == 2, "and what is meant for a cable car's passengers is not said to a walker");
        var d = StoryTestChain.D(e0, n0);
        await GoTo(d);
        Expect(await Until(() => Has("story-test-3/sepp") && Story.PhasedFor(Local).Any(a => a.Cast == "sepp" && a.Follows), 5), "Sepp follows the host");
        GlobalPos? sepp = null;   // his place while the talk is on (the attempt over, there is no walker to ask)
        Expect(await Until(() => { if (Story.CastAt(Local, "sepp", missionOnly: true) is { } s) sepp = s; return panel.Leads; }, 15), "Sepp talks at D");
        await Settles("sepp");
        await StopsAtTheEnd("sepp");
        panel.Skip();
        Expect(panel.Leads, "one press on Skip skips nothing");
        Input.ActionPress(PlayerInput.Jump);
        panel.Skip();
        Expect(!panel.IsOpen, "a second one passes over the talk");
        Expect(Input.IsActionPressed(PlayerInput.Jump) && !PlayerInput.Held(PlayerInput.Jump), "a key still down at its end does not make the body jump");
        Input.ActionRelease(PlayerInput.Jump);
        Expect(await Until(() => CountOf(ItemId.StakeBundle) == 0 && !Story.Guided, 5), "arrived: the pack goes back and the rope comes off");
        await TakeOldPhoto(e0, n0);
        Expect(sepp is { } at && Svc.Quests.Locate(d) is (var de, var dn, var dr)
            && at.HorizontalDistanceTo(GlobalPos.FromLv95(de, dn, 0)) < dr + StoryRules.SlackM,
            $"his server place was at D ({sepp?.Lv95})");
        await GoTo(d);
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Drive), 5), "standing at D, Drive starts");
        Story.RideOf = _ => "car/Test";
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Drive), 5), "in a car: the ride, and the chain is done");
        Expect(Story.Next == null && chain.Finished(Q), "nothing more to mark");
        await JournalPage("The test continues in a later version.", "journal_done", press: false);
        Expect(invites.IncomingCount == 0, "and nobody calls");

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

    /// <summary>The Journal's story line (#2662), and its button when there is one.</summary>
    private async Task JournalPage(string line, string shot, bool press, string? call = null)
    {
        Ui.AdventureLog.Open(Ui.AdventureLog.QuestsTab);
        List<string> texts = [];
        Button? on = null;
        Expect(await Until(() =>
        {
            if (GameShell.Instance?.Top is not Ui.AdventureLog log) return false;
            texts = log.FindChildren("*", nameof(Label), true, false).OfType<Label>().Where(l => l.IsVisibleInTree()).Select(l => l.Text).ToList();
            on = log.FindChildren("*", nameof(Button), true, false).OfType<Button>().FirstOrDefault(b => b.Text == "Start the story anyway" && b.IsVisibleInTree());
            return texts.Any(t => t.StartsWith(line)) && (call == null || texts.Contains(call));
        }, 5), $"the Journal says \"{line}\" {call}");
        await Seconds(0.4);
        if (Windowed) GD.Print($"{Log} shot {Shot(shot)}");
        Expect(on != null == press, press ? "with its button" : "and offers nothing else");
        if (press) on?.EmitSignal(BaseButton.SignalName.Pressed);
        GameShell.Instance?.Back();
        Expect(await Until(() => GameShell.Instance?.Top == null, 3), "the Journal closed");
        await Seconds(0.3);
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

        // back in the game beside her: the talk opens before the server's watch has the attempt again, and is heard all the same
        int before = talks();
        Story.ComeBack(Local);
        Expect(Story.PhaseOf(Local) == null && Story.SceneTo(Local, mission, 0, StoryService.SceneOpen) == null, "after a quit, the talk opened at once is heard");
        Expect(await Until(() => talks() > before && panel.Leads, 8), "and it is on again");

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

    /// <summary>The body, the view, the controls and the HUD are the player's again.</summary>
    private void ExpectBack(StoryCutscenePlayer film, string after)
    {
        var me = Me!;
        Expect(film.Now == StoryCutscenePlayer.Phase.Idle, $"{after}: the cutscene is over ({film.Now})");
        Expect(me.Visible && !me.Spared && me.ProcessMode != ProcessModeEnum.Disabled, $"{after}: the body stands there again ({me.Visible}, {me.Spared}, {me.ProcessMode})");
        Expect(GetViewport().GetCamera3D() == me.Camera, $"{after}: the view is the player's ({GetViewport().GetCamera3D()?.Name})");
        Expect(film.Screen.HudAway == 0 && !UiFocus.TextEntryActive, $"{after}: so are the HUD and the controls ({film.Screen.HudAway} layers away)");
        Expect(MouseCapture.Mode == Input.MouseModeEnum.Captured, $"{after}: and the mouse ({MouseCapture.Mode})");
        Expect(!StoryDialogue.Instance!.IsOpen, $"{after}: no subtitle is left");
    }

    /// <summary>
    /// The cutscene at B, offline: what it takes, the keys and the damage it keeps out, a menu and the chat over it, a failure in
    /// the middle, a match, then again and skipped by a hold.
    /// </summary>
    private async Task Film(StoryCutscenePlayer film, Func<int> cuts)
    {
        var me = Me!;
        var where = me.GlobalPosition;
        Expect(await Until(() => film.Now == StoryCutscenePlayer.Phase.Playing && film.At > 0, 15), $"its place loaded, it plays ({film.Scene}, {film.Now})");
        Expect(GetViewport().GetCamera3D() == film.Camera && film.Screen.HudAway > 0, $"from its own camera, the HUD off the screen ({film.Screen.HudAway} layers)");
        Expect(!me.Visible && me.ProcessMode == ProcessModeEnum.Disabled && UiFocus.TextEntryActive, "the body is held and hidden");
        float health = me.Health;
        me.TakeDamage(60);
        Expect(me.Health == health, $"and unhurt meanwhile ({me.Health})");
        Expect(film.Screen.CardText == "The meadow" && film.Screen.CardPlace is { Whole: true, Middle: { X: < 0.3f, Y: < 0.3f } }, $"the place card, top left ({film.Screen.CardText}, {film.Screen.CardPlace})");
        var you = film.On(StoryCutscene.You);
        Expect(you?.GetNodeOrNull<Avatar.SkinnedFigure>("Figure") != null && film.On("edith") != null && film.On("friend1") == null, "a figure of the player and Edith on the stage, no friend when alone");
        var from = you?.GlobalPosition ?? default;
        if (Windowed && await Until(() => film.At > 2, 5)) GD.Print($"{Log} shot {Shot("cut_wide")}");
        Expect(await Until(() => film.At > 2 && you!.GlobalPosition.DistanceTo(from) > 1, 5), $"the player's figure walks ({you?.GlobalPosition.DistanceTo(from):F1} m)");
        Expect(me.GlobalPosition.DistanceTo(where) < 0.5f, "the body has not moved");

        // the keys stay out of the world; the pause menu and the chat open over it, the film plays on
        bool kept = Press(Key.T) & Press(Key.F) & Press(Key.Space) & Press(Key.M) & Press(JoyButton.DpadDown);
        Expect(kept && GameShell.Instance?.Top == null, $"the mode, light, jump and map keys do nothing ({GameShell.Instance?.Top})");
        Press(JoyButton.Start);
        Expect(await Until(() => GameShell.Instance?.Top != null, 3), "the pad's Start opens the pause menu over it");
        double at = film.At;
        Input.ActionPress(PlayerInput.InteractMount);
        await Seconds(1.2);
        Expect(film.Now == StoryCutscenePlayer.Phase.Playing && film.At > at, "under the menu it plays on, and a hold there skips nothing");
        GameShell.Instance?.Back();
        Expect(await Until(() => GameShell.Instance?.Top == null, 3), "the menu closed");
        await Seconds(1);
        Expect(film.Now == StoryCutscenePlayer.Phase.Playing && UiFocus.TextEntryActive, "the press from before still down skips nothing either");
        Input.ActionRelease(PlayerInput.InteractMount);
        Expect(await Until(() => film.Shot == 1 && StoryDialogue.Instance!.SpeakerName == "Edith Zumthurm" && StoryDialogue.Instance.Speech.Placed, 8),
            $"Edith's line, from her place ({StoryDialogue.Instance!.SpeakerName}: {StoryDialogue.Instance.Line})");
        if (Windowed && await Until(() => film.At > film.StartShot + 1.5, 5)) GD.Print($"{Log} shot {Shot("cut_line")}");

        // a failure in the middle: everything back at once, then the checkpoint's cutscene again
        Expect(Story.Fail(Local, "a cutscene interrupted"), "a failure during the cutscene");
        Expect(await Until(() => !film.Active, 3), "stops it");
        Expect(me.Visible && !me.Spared && film.Screen.HudAway == 0, "and gives the body and the HUD back");
        me.Visible = false;   // as in a closed cabin
        Expect(await Until(() => cuts() == 2 && film.Now == StoryCutscenePlayer.Phase.Playing, 20), $"back at the checkpoint (B, where the player stands) it plays again ({cuts()})");

        me.Visible = true;    // the cabin arrives in the middle of it
        Expect(await Until(() => !me.Visible, 2), "a body shown meanwhile is hidden again, and on show afterwards");

        var speed = me.Velocity;
        Vehicles.Explosion.Spawn(me.GetParent(), where + new Vector3(2, 0, 0));
        Expect(me.Health == health && me.Velocity == speed && !me.Stunned, $"an explosion beside it neither hurts nor throws it ({me.Health}, {me.Velocity})");

        // a match begins
        Svc.InMatch = _ => true;
        Permissions.SetInMatch(true);
        Expect(await Until(() => film.Now == StoryCutscenePlayer.Phase.Idle, 5), "a match begins: it closes");
        ExpectBack(film, "in the match");
        Expect(await Until(() => Story.PhaseOf(Local) == null, 5), "and the mission waits at the server");
        Svc.InMatch = null;
        Permissions.SetInMatch(false);
        Expect(await Until(() => cuts() >= 3 && film.Now == StoryCutscenePlayer.Phase.Playing, 20), $"after the match it plays from its start ({cuts()}, {film.At:F1} s)");

        // skipping: Esc once asks, a hold does it, and the hold's key does nothing in the world after it
        Expect(await Until(() => film.At > 0.3, 5), "running");
        string hint = film.Screen.HintText;
        Expect(hint.Contains("skip"), $"how to skip is on the screen ({hint})");
        Press(Key.Escape);
        Expect(await Until(() => film.Screen.HintText.Contains("again"), 2) && film.Now == StoryCutscenePlayer.Phase.Playing && GameShell.Instance?.Top == null,
            $"Esc once asks for a second one ({film.Screen.HintText})");
        Input.ActionPress(PlayerInput.InteractMount);
        await Seconds(0.3);
        Expect(film.Now == StoryCutscenePlayer.Phase.Playing, "a short press is no skip");
        Expect(await Until(() => film.Now == StoryCutscenePlayer.Phase.Idle, 3), "held, it is skipped");
        Expect(Input.IsActionPressed(PlayerInput.InteractMount) && !PlayerInput.Held(PlayerInput.InteractMount), "the key still down does not act on the world");
        ExpectBack(film, "skipped");
        Input.ActionRelease(PlayerInput.InteractMount);
        Expect(me.GlobalPosition.DistanceTo(where) < 1f, "the body is where it was");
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

    /// <summary>
    /// Somebody at rest stands on the ground of the moment (#2659): placed before its tile is there, then on a coarse one three
    /// metres too high, then on the real one. On a steep slope they used to stay in the air.
    /// </summary>
    private async Task Settles(string cast)
    {
        var actors = StoryActors.Instance!;
        var real = actors.Ground;
        float Over() => actors.Undirected(cast) is { } n && real(n.GlobalPosition) is { } y ? n.GlobalPosition.Y - y : float.NaN;
        actors.Ground = _ => null;
        actors.Again();
        Expect(await Until(() => actors.Drawn.Any(k => k.EndsWith("/" + cast, StringComparison.Ordinal)), 5) && actors.Undirected(cast) == null, $"{cast} without ground is not shown");
        actors.Ground = p => real(p) + 3;
        Expect(await Until(() => Mathf.Abs(Over() - 3) < 0.1f, 5), $"{cast} stands on the coarse ground ({Over():F2} m)");
        actors.Ground = real;
        Expect(await Until(() => Mathf.Abs(Over()) < 0.1f, 5), $"{cast} comes down to the real ground ({Over():F2} m)");
        // as after an origin shift: their parent far away and turned by a hundredth of a degree
        var was = actors.GlobalTransform;
        actors.GlobalTransform = new Transform3D(new Basis(Vector3.Forward, 0.0004f), was.Origin + new Vector3(2400, 0, 0));
        actors.Again();
        Expect(await Until(() => Mathf.Abs(Over()) < 0.1f, 5), $"{cast} stands on the ground after an origin shift ({Over():F2} m)");
        actors.GlobalTransform = was;
        actors.Again();
        Expect(await Until(() => Mathf.Abs(Over()) < 0.1f, 5), $"{cast} is back as before ({Over():F2} m)");
    }

    /// <summary>
    /// A follower whose last step and stop come as the escort ends still walks that step to its end (#2659): it stayed part way,
    /// 27 cm in the rock on the slope above the ice.
    /// </summary>
    private async Task StopsAtTheEnd(string cast)
    {
        var a = Story.ShownMissionCast(cast)!;
        // the server may still walk him up to the player, half a second a step: at rest first
        double still = GameClock.Now;
        int moves = a.Moves;
        Expect(await Until(() => { if (a.Moves != moves) (moves, still) = (a.Moves, GameClock.Now); return GameClock.Now - still > 1.5; }, 15), $"{cast} stands still");
        var node = StoryActors.Instance!.Undirected(cast)!;
        var (at, follows, speed) = (a.At, a.Follows, a.Speed);
        var from = node.GlobalPosition;
        float Gone() { var d = node.GlobalPosition - from; return new Vector2(d.X, d.Z).Length(); }
        a.At = at.Moved(1.5, 0);
        (a.Speed, a.Follows) = (0, false);
        a.Moves++;
        // one that walked until now: the ease is on, and nothing says "follower" any more
        StoryActors.Instance.Walking(cast);
        Expect(await Until(() => Mathf.Abs(Gone() - 1.5f) < 0.05f, 5), $"{cast} walks the last step to its end ({Gone():F2} of 1.50 m)");
        (a.At, a.Speed, a.Follows) = (at, speed, follows);
        a.Moves++;
        Expect(await Until(() => Gone() < 0.05f, 5), $"{cast} is back at his place ({Gone():F2} m off)");
    }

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
