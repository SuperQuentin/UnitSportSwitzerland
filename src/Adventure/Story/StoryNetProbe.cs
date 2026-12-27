using System.Threading.Tasks;
using Godot;
using UnitSport.Adventure.Rewards;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Player;

namespace UnitSport.Adventure.Story;

/// <summary>
/// <c>--storynet lead|follow</c> with <c>--connect</c> (driven by <c>tools/storynetcheck.sh</c>, #2445): a server on the flat
/// fixture with the story's test chain (<c>--story-test</c>) keeps both players' stories. Lea (lead) and Tom (follow, its own
/// <c>user://</c>) form a party, then each case of the co-op table is played, every one checked on the peer it reaches:
/// <list type="number">
/// <item>Lea plays Arrival with Tom a stranger standing at its B: phasing (#2483) sends her helicopter to her only, Tom never
/// gets it (nor joins); its next point is Lost and found, Tom's is still Arrival. Then they form a party.</item>
/// <item>Lea hosts Lost and found, Tom beside her joins it: Tom's tracker mirror shows Lea's mission and step (remote). Lea's
/// choice ("keep", on her dialogue panel) is hers; Tom watches it and Corinne's talk line by line (#2564), and cannot answer. Tom is not there yet: CHF 60 and the question "Count ... for you too?", which he
/// accepts: Lost and found is done for him, with Lea's "keep" as his flag; his next point stays Arrival. Joined, he sees Lea's
/// phase: Corinne and the tin at C.</item>
/// <item>Tom hosts Arrival, Lea joins: she is past it, so "helped" (CHF 60), her story unchanged; the cutscene (#2622) starts at the same moment for both,
/// Lea skips it, and the mission waits for Tom to see it.</item>
/// <item>Both stand on Night walk's start at noon; Lea sets the clock to 21:30 (admin) and it opens for the two in one pass of the server:
/// one hosts, the other joins (#2659). Out of the party each runs one, and in it again Tom, who is no further, is asked to go on together (#2949):
/// no changes nothing, yes puts him on Lea's. Then Tom hosts and Lea joins, both on the same mission:
/// the old photo (#2639) refused to Tom from the wrong place, framing and lens, taken from Lea, the helper, who leaves the party at once: it counts; back in it, full credit for
/// Lea (done, CHF 30); her next is Drive.</item>
/// </list>
/// </summary>
public partial class StoryNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--storynet");
    private const string Password = "storypw";

    public StoryNetProbe(ItemController items) : base(items, "storynet", "SN", "storynet_") { }
    public StoryNetProbe() : this(null!) { }

    private static AdventureService Svc => AdventureService.Instance!;
    private static StoryService Story => StoryService.Instance!;
    private static QuestsProgress Q => Svc.Mine.Get(QuestsProgress.Section);
    private double _e0, _n0;
    /// <summary>The scene messages this player was sent (#2564): a stranger none.</summary>
    private int _scenes;
    /// <summary>What was said on the way (#2662).</summary>
    private readonly List<string> _said = new();
    private static StoryDialogue Panel => StoryDialogue.Instance!;

    public override async void _Ready()
    {
        _role = Role ?? "LEAD";
        if (!await Joined(150, () => AdventureService.Instance != null && StoryService.Instance != null)) return;
        _e0 = SpawnPoint.DefaultLv95E;
        _n0 = SpawnPoint.DefaultLv95N;
        Expect(await Until(() => Svc.Mine.Ids.Contains(QuestsProgress.Section.Id), 30), "this player's progress reached it");
        Expect(!Svc.Authority && !Story.Authority, "the server keeps the story");
        Expect(await Until(() => Story.On, 10), "the server says the story is on (its default)");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Arrival, 10), $"the next point is Arrival ({Story.Next?.Line})");
        Story.SceneMoved += (_, _, _, _) => _scenes++;
        Story.SceneAnswered += (_, _, _, _) => _scenes++;
        Story.Overheard += l => _said.Add(l.Text);
        if (_role == "LEAD") await Lead();
        else await Follow();
        await Finish(5);
    }

    private async Task Lead()
    {
        Expect(await Heard("FOLLOW", "stranger-at-b", 60), "Tom, a stranger, stands at B");

        // 1. Arrival alone, Tom a stranger beside its B: phasing (#2483) shows its actors to Lea only
        long balance = Bank.Instance?.Balance ?? 0;
        Expect(await Until(() => Has("story-test-1/edith"), 10), $"Edith waits at Lea's next point, for her ({Keys})");
        await GoTo(StoryTestChain.T1(_e0, _n0));
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Arrival), 10), "walking into the start: the server started Arrival");
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Arrival, out var s) && s.Step == 0, 5) && await StoryTalkDriver.Play(this, 1), "Lea talks to Edith: \"Long.\"");
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Arrival, out var s) && s.Step == 1, 10), "the talk reached the server and counted");
        Expect(await Until(() => Q.Active[StoryTestChain.Arrival].Set?.GetValueOrDefault(StoryTestChain.Greet) == "short", 5), "with her answer, kept by the server");
        Expect(await Until(() => Has("story-test-1/heli") && !Has("story-test-1/edith"), 10), $"step 2: the server sent Lea her RUPPEN helicopter over B ({Keys})");
        Say("heli");
        Expect(await Heard("FOLLOW", "no-heli", 30), "Tom, standing at B, never got it");
        await GoTo(StoryTestChain.B(_e0, _n0));
        Expect(await Until(() => Film.Now == StoryCutscenePlayer.Phase.Playing, 20) && Film.Players.Count == 1, $"at B the cutscene plays for her alone ({Film.Players.Count})");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Arrival), 30), "B and the cutscene, seen to its end: Arrival done");
        ExpectBack();
        Expect(await Until(() => Bank.Instance?.Balance >= balance + 20, 10), "CHF 20 credited");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Lost, 10), "the next point is Lost and found");
        Expect(await Until(() => Story.LastCall?.Cast == "edith", 10), $"Edith's call arrived ({Story.LastCall})");
        Expect(await Until(() => !Has("story-test-1/heli"), 10), "Arrival over: its helicopter is gone");
        Say("arrival");
        Chat!.Send("/party invite Tom");
        Expect(await Heard("FOLLOW", "inparty", 30), "Tom joined the party");

        // 2. Lost and found with Tom: he is not there yet
        Expect(await Heard("FOLLOW", "at-t2", 30), "Tom waits by the meadow");
        await GoTo(StoryTestChain.T2(_e0, _n0));
        Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Lost), 10), "Lost and found starts");
        Expect(await Heard("FOLLOW", "joined", 20), "Tom joined the attempt");
        Expect(await Until(() => Has("story-test-2/corinne") && Has("story-test-2/tin"), 10), $"Corinne and the tin at C for Lea ({Keys})");
        await GoTo(StoryTestChain.C(_e0, _n0));
        Expect(await StoryTalkDriver.ToQuestion(this), $"the choice is on Lea's panel ({Panel.Line})");
        Expect(await Heard("FOLLOW", "sees-choice", 20), "Tom sees the question and tried to answer it");
        Expect(Panel.Leads && Q.Active[StoryTestChain.Lost].Step == 1, "it is still hers to answer");
        Expect(Panel.PickRow(0), "keep it");
        Expect(await Until(() => Panel.Leads && Panel.SpeakerName == "Corinne Bregy", 10), $"Corinne talks ({Panel.SpeakerName})");
        Expect(await Heard("FOLLOW", "sees-corinne", 20), "Tom sees her line");
        Expect(await StoryTalkDriver.ToQuestion(this), "her question");
        Story.AskStepDone(StoryTestChain.Lost, 2);   // an end with the question open: the server refuses it
        Expect(await Until(() => !Panel.IsOpen, 10), "refused, Lea's panel closes");
        Expect(await Heard("FOLLOW", "refused-too", 10), "and Tom's");
        Expect(await Until(() => Panel.Leads, 15), "the talk starts again");
        Expect(await StoryTalkDriver.ToQuestion(this) && Panel.PickRow(0) && Panel.Line.StartsWith("No name on it"), $"whose is it? ({Panel.Line})");
        Expect(await Heard("FOLLOW", "sees-answer", 20), "Tom sees what she asked");
        Expect(await StoryTalkDriver.Play(this, 1), "the question came back; that's all");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Lost), 15), "C, the choice, Corinne: done");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Flag) == "keep", "the host's choice is her flag");
        Expect(await Heard("FOLLOW", "counted", 30), "Tom counted it");

        // 3. Tom's Arrival: Lea is past it, so she helps
        await GoTo(StoryTestChain.T1(_e0, _n0), 0, -15);
        Say("near-t1");
        balance = Bank.Instance?.Balance ?? 0;
        Expect(await Until(() => Q.Joined?.Mission == StoryTestChain.Arrival, 20), $"Lea helps on Tom's Arrival (her mirror: {Q.Joined?.Mission})");
        Expect(Q.Joined?.HostName == "Tom", $"the host's name ({Q.Joined?.HostName})");
        _watchedTom = await Until(() => Panel.Watches && Panel.SpeakerName == "Edith Zumthurm" && Panel.Line.Length > 0, 10);
        string hint = Panel.Hint;
        Say("watches-tom");
        Expect(await Until(() => Has("story-test-1/heli"), 15), $"joined, Lea sees Tom's phase: his helicopter ({Keys})");
        Expect(_watchedTom, "she watched his talk with Edith, though she joined after it began");
        Expect(hint.StartsWith("Tom ") && Story.SceneHost.Name == "Tom", $"named as his from the first line ({hint})");
        Expect(await Heard("FOLLOW", "at-b", 20), "Tom walks to B");
        await GoTo(StoryTestChain.B(_e0, _n0), 0, -10);
        // the cutscene (#2622), both in it: the same start on the shared clock, each a figure on the other's stage; she skips
        Expect(await Until(() => Film.Now == StoryCutscenePlayer.Phase.Playing, 20), $"Tom's cutscene plays for Lea too ({Film.Now})");
        Expect(Film.Players.Count == 2 && Film.On(StoryCutscene.You) != null && Film.On("friend1") != null, $"both on the stage, Tom as the host ({Film.Players.Count})");
        Expect(await Until(() => Other() is { Visible: false }, 2), "Tom's own body is off her stage");
        string start = Start(Film.StartedAt);
        Say("cut " + start);
        Expect(await HeardStarting("FOLLOW", "cut", 20) is { } his && his.EndsWith(start), $"both started it at the same moment ({start})");
        if (DisplayServer.GetName() != "headless" && await Until(() => Film.At > 2.2, 5)) GD.Print($"{Log} shot {Shot("cut_both")}");
        Input.ActionPress(PlayerInput.InteractMount);
        Expect(await Until(() => !Film.Active, 5), "Lea holds to skip: hers is over");
        Input.ActionRelease(PlayerInput.InteractMount);
        ExpectBack();
        Expect(await Until(() => Other() is { Visible: true }, 3), "she sees Tom's body again");
        // his body is held in the middle of a run: others see it stand, still sending (so still solid)
        Expect(await Until(() => Other() is { } held && held.Anim.X == 0 && held.NetVel == Vector3.Zero && RealClock.Now - held.LastNetState < 0.7, 5) && Film.Now == StoryCutscenePlayer.Phase.Idle && Q.Joined != null,
            $"he stands still there, and is heard ({Other()?.Anim.X:F1} m/s, {RealClock.Now - Other()?.LastNetState:F2} s ago)");
        Expect(Q.Joined?.Mission == StoryTestChain.Arrival, "the mission waits for Tom, who watches on");
        Say("skipped");
        Expect(await Until(() => Q.Joined == null, 30), "Tom's Arrival is over");
        Expect(await Until(() => Bank.Instance?.Balance >= balance + StoryRules.HelpedChf, 10), $"helped: CHF {StoryRules.HelpedChf} ({balance} -> {Bank.Instance?.Balance})");
        Expect(Q.Done.ContainsKey(StoryTestChain.Arrival) && !Q.Active.ContainsKey(StoryTestChain.Arrival), "her own story unchanged");

        // 4. Night walk together: full credit for both
        if (!await LogIn(Password)) return;
        // both on its start before its hour: the clock opens it for the two in one and the same pass of the server (#2659)
        Chat.Send("/time set 12:00");
        await Until(() => false, 1);
        await GoTo(StoryTestChain.T3(_e0, _n0), -2);
        Say("noon");
        Expect(await Heard("FOLLOW", "waits-t3", 30), "Tom waits on Night walk's start too");
        Expect(!Q.Active.ContainsKey(StoryTestChain.Night), "at noon it does not start");
        Chat.Send("/time set 21:30");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Night || Plays(), 10), "Night walk is next");
        await OneNight("FOLLOW");
        await LeadsTogether();
        await GoTo(StoryTestChain.T3(_e0, _n0), 0, 15);
        // from here on it is Tom's
        Svc.AskAbandon(StoryTestChain.Night);
        Expect(await Until(() => !Q.Active.ContainsKey(StoryTestChain.Night), 10), "she gives hers up");
        _said.Clear();
        Say("near-t3");
        Expect(await Until(() => Q.Joined?.Mission == StoryTestChain.Night, 20), "Lea joins Tom's Night walk");
        Expect(await Until(() => Has("story-test-3/sepp"), 10), $"Tom's Sepp, in his phase, for Lea too ({Keys})");
        // what is said on the way reaches both (#2662); the pack and the rope are his alone
        Expect(await Until(() => _said.Contains("Take the pack. And the rope."), 15), $"she hears Sepp too ({string.Join(" | ", _said)})");
        Expect(Story.Rope is { Host: not 0, Cast: "sepp" } && !Story.Guided && await Until(() => GetParent().GetNodeOrNull<StoryRopeLine>("StoryRope") is { Drawn: true }, 5),
            $"she sees Tom on Sepp's rope, not herself ({Story.Rope})");
        Expect(Svc.Pack?.CountPlain(Items.ItemId.StakeBundle) == 0, "she carries nothing");
        Say("heard");
        int seppMoves = Story.Shown.TryGetValue("story-test-3/sepp", out var sp) ? sp.Moves : 0;
        balance = Bank.Instance?.Balance ?? 0;
        Expect(await Heard("FOLLOW", "at-d", 20), "Tom brings Sepp to D");
        Expect(await Until(() => Story.Shown.TryGetValue("story-test-3/sepp", out var s) && s.Moves > seppMoves + 2, 15),
            "the server walks Sepp after Tom: his moves reach Lea");
        await GoTo(StoryTestChain.D(_e0, _n0), 0, 5);
        // the old photo: Tom's wrong shots are refused, hers, the helper's, is the one that counts
        var old = StoryTestChain.Photo(_e0, _n0);
        Expect(await Until(() => Story.WantedPhoto?.Id == old.Id, 25), "helping, the old photo is asked of her too");
        Expect(await Heard("FOLLOW", "photo-refused", 40), "Tom's shots were refused");
        await GoTo(new AreaTarget("the stand", old.StandE, old.StandN, 1), 1, 1);
        var said = await Judged(old, old.Heading + 2, old.Fov);
        Expect(said == PhotoVerdict.Taken, $"on the stand, lined up: the server takes it ({said})");
        // gone during her then and now: the accepted photo is the attempt's, not hers
        Chat.Send("/party leave");
        Expect(await Until(() => Q.Joined == null, 6), "out of the party, she is off the mission before its step is done");
        Say("photo-left");
        Expect(await Heard("FOLLOW", "photo-counts", 30), "her photo counts for Tom all the same");
        Chat.Send("/party invite Tom");
        Expect(await Until(() => Q.Joined?.Mission == StoryTestChain.Night && Q.Joined.Step == 3, 30), "in a party again she helps on the last step");
        Say("photo-back");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Night), 30), "full credit: Night walk done for Lea too");
        Expect(await Until(() => Bank.Instance?.Balance >= balance + 30, 10), "with its CHF 30");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Drive || Q.Active.ContainsKey(StoryTestChain.Drive), 10),
            "her next is Drive (standing at its start, it may have started)");
    }

    /// <summary>
    /// Go on together (#2949): out of the party each runs Night walk alone, Lea a step further; in it again Tom, who is no further, is
    /// asked. His no changes nothing; on Lea's next attempt he says yes, and is on hers.
    /// </summary>
    private async Task LeadsTogether()
    {
        foreach (string answer in new[] { "no", "yes" })
        {
            Chat!.Send("/party leave");
            Expect(await Heard("FOLLOW", "alone-" + answer, 30), "Tom runs one of his own");
            if (answer == "yes")
            {
                Svc.AskAbandon(StoryTestChain.Night);
                Expect(await Until(() => !Q.Active.ContainsKey(StoryTestChain.Night), 10), "Lea begins again");
            }
            await GoTo(StoryTestChain.T3(_e0, _n0), -2);
            Expect(await Until(() => Q.Active.ContainsKey(StoryTestChain.Night), 15), "Lea runs one of her own");
            await GoTo(StoryTestChain.D(_e0, _n0), 0, 5);
            Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Step >= 1, 40), "she brings Sepp to D: a step further than Tom");
            Chat.Send("/party invite Tom");
            Expect(await Heard("FOLLOW", "together-" + answer, 40), $"Tom says {answer}");
            Expect(Q.Active.ContainsKey(StoryTestChain.Night) && Q.Joined == null, "hers is hers either way");
            Expect(Net.InviteService.Client?.Incoming.Any(v => v.Kind == StoryService.TogetherKind) != true, "she, the further one, is not asked");
        }
    }

    private async Task IsAskedTogether()
    {
        foreach (string answer in new[] { "no", "yes" })
        {
            var invites = Net.InviteService.Client!;
            Expect(await Until(() => Q.Joined == null && Q.Active.ContainsKey(StoryTestChain.Night), 20), "out of the party, Tom runs Night walk himself");
            Say("alone-" + answer);
            Expect(await Until(() => invites.Incoming.Any(v => v.Kind == "party"), 90), "Lea asks him into a party again");
            invites.Accept(invites.Incoming.First(v => v.Kind == "party").Id);
            Expect(await Until(() => invites.Incoming.Any(v => v.Kind == StoryService.TogetherKind), 20), "no further than Lea, he is asked to go on together");
            if (invites.Incoming.FirstOrDefault(v => v.Kind == StoryService.TogetherKind) is not { } ask) return;
            Expect(ask.Title.Contains("Lea") && ask.Title.Contains("Night walk"), $"with whom, on what ({ask.Title})");
            await Until(() => false, 1.5);
            Expect(Q.Active.ContainsKey(StoryTestChain.Night) && Q.Joined == null, "nothing changes before his answer");
            if (answer == "no")
            {
                invites.Decline(ask.Id);
                await Until(() => false, 3);
                Expect(Q.Active.ContainsKey(StoryTestChain.Night) && Q.Joined == null, "no: he plays his own on");
                Expect(!invites.Incoming.Any(v => v.Kind == StoryService.TogetherKind), "and is not asked again");
            }
            else
            {
                Expect(ask.Detail.Contains("with their choices"), $"and that Lea's choices become his ({ask.Detail})");
                _aside = Q.Active[StoryTestChain.Night].Started;
                invites.Accept(ask.Id);
                Expect(await Until(() => Q.Joined is { Mission: StoryTestChain.Night, Step: >= 1 } && !Q.Active.ContainsKey(StoryTestChain.Night), 10),
                    $"yes: his own is put aside, he is on Lea's step ({Q.Joined?.Step})");
                _said.Clear();
            }
            Say("together-" + answer);
        }
    }

    /// <summary>When Tom began the attempt he put aside.</summary>
    private long _aside;

    private static bool Plays() => Q.Active.ContainsKey(StoryTestChain.Night) || Q.Joined?.Mission == StoryTestChain.Night;

    /// <summary>Two of a party on a start as it opens: one hosts, the other is in it, never one each. True when this one hosts.</summary>
    private async Task<bool> OneNight(string other)
    {
        Expect(await Until(Plays, 15), "Night walk starts for the two of them");
        await Until(() => false, 1.5);   // a few of the server's passes
        bool hosts = Q.Active.ContainsKey(StoryTestChain.Night);
        Say(hosts ? "night hosts" : "night helps");
        string wanted = hosts ? "night helps" : "night hosts";
        string? theirs = await HeardStarting(other, "night", 20);
        Expect(theirs?.EndsWith(wanted) == true, $"one mission for both, not one each (this one {(hosts ? "hosts" : "helps")}, the other: {theirs})");
        return hosts;
    }

    /// <summary>Asks the server about a shot of the old photo and waits for its word.</summary>
    private async Task<PhotoVerdict?> Judged(OldPhoto photo, float yaw, float fov)
    {
        PhotoVerdict? said = null;
        void Hear(OldPhoto p, PhotoVerdict v) => said = v;
        Story.RephotoJudged += Hear;
        Story.AskRephoto(photo.Id, yaw, photo.Pitch, fov);
        await Until(() => said != null, 15);
        Story.RephotoJudged -= Hear;
        return said;
    }

    private bool _watchedTom;

    private static StoryCutscenePlayer Film => StoryCutscenePlayer.Instance!;
    private static string Start(double at) => at.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
    private FootPlayer? Other() => Me?.GetParent().GetChildren().OfType<FootPlayer>().FirstOrDefault(p => p != Me);

    /// <summary>After a cutscene: the body, the view, the controls and the HUD are this player's again.</summary>
    private void ExpectBack() => Expect(!Film.Active && Me is { Visible: true, Spared: false } me && me.ProcessMode != ProcessModeEnum.Disabled
        && GetViewport().GetCamera3D() == me.Camera && Film.Screen.HudAway == 0 && !UiFocus.TextEntryActive,
        $"the view, the body and the HUD are back ({Film.Now}, {GetViewport().GetCamera3D()?.Name}, {Film.Screen.HudAway} layers away)");

    private async Task Follow()
    {
        // 1. a stranger beside Lea's Arrival: standing at its B, he never gets her actors (#2483)
        await GoTo(StoryTestChain.B(_e0, _n0), 4, 0);
        Expect(await Until(() => Has("story-test-1/edith"), 10), $"his own next point's Edith waits for him ({Keys})");
        // said once: not before Lea is there to hear it (a slow PC had him speak before she had connected)
        Expect(await Until(() => Other() != null, 120), "Lea is on the server");
        Say("stranger-at-b");
        Expect(await Heard("LEAD", "heli", 60), "Lea's helicopter is up over B");
        await Until(() => false, 2);   // a few of the server's passes
        Expect(!Has("story-test-1/heli") && !Story.Shown.Keys.Any(k => k.StartsWith("story-test-1/heli")), $"Tom, a stranger at B, has no helicopter ({Keys})");
        Expect(StoryActors.Instance?.NodeOf("ruppen-heli") == null, "and draws none");
        Expect(_scenes == 0 && !Panel.IsOpen, $"nor a word of her talk with Edith ({_scenes} scene messages)");
        Say("no-heli");
        Expect(await Heard("LEAD", "arrival", 60), "Lea finished Arrival");
        Expect(Q.Joined == null && !Q.Done.ContainsKey(StoryTestChain.Arrival), "Tom never joined her Arrival (a stranger)");
        await GoTo(StoryTestChain.T1(_e0, _n0), 150, -150);
        Expect(await Until(() => Net.InviteService.Client?.Incoming.Any(v => v.Kind == "party") == true, 30), "Lea's party invite");
        Net.InviteService.Client!.Accept(Net.InviteService.Client.Incoming.First(v => v.Kind == "party").Id);
        Expect(await Until(() => Net.Parties.Client?.InParty == true, 10), "in Lea's party");
        Say("inparty");

        // 2. Lea's Lost and found: Tom is not there yet
        await GoTo(StoryTestChain.T2(_e0, _n0), 20, 0);
        Expect(!Q.Active.ContainsKey(StoryTestChain.Lost), "standing at Lea's next start starts nothing for Tom");
        Say("at-t2");
        Expect(await Until(() => Q.Joined?.Mission == StoryTestChain.Lost, 20), "Tom's mirror: helping on Lost and found");
        Expect(Q.Joined?.HostName == "Lea", $"the host's name ({Q.Joined?.HostName})");
        Expect(await Until(() => Has("story-test-2/corinne") && Has("story-test-2/tin"), 10), $"joined, Tom sees Lea's phase: Corinne and the tin ({Keys})");
        Say("joined");
        Expect(await Until(() => Svc.TrackedIsStory && Svc.TrackedTarget != null, 10), $"his tracked target is the host's step ({Svc.TrackedTarget})");
        long balance = Bank.Instance?.Balance ?? 0;
        // Lea's choice and Corinne's talk, watched (#2564): the same lines, her answers, nothing to press
        Expect(await Until(() => Panel.Watches && Panel.Line == "Keep the tin?" && Panel.Answers.Count() == 2, 30), $"Tom sees Lea's question ({Panel.Line})");
        Expect(!UiFocus.TextEntryActive && !Panel.PickRow(0) && !Panel.Advance(), "he stays free to move and has nothing to press");
        Story.AskStepDone(StoryTestChain.Lost, 1, "forget");
        await Until(() => false, 1);   // a few of the server's passes: it must refuse him
        if (DisplayServer.GetName() != "headless") GD.Print($"{Log} shot {Shot("watching")}");
        Say("sees-choice");
        Expect(await Until(() => Panel.Watches && Panel.SpeakerName == "Corinne Bregy", 20), $"Corinne's line, for Tom too ({Panel.SpeakerName})");
        Say("sees-corinne");
        Expect(await Until(() => !Panel.IsOpen, 20), "Lea's ending refused, his panel closes with hers");
        Say("refused-too");
        Expect(await Until(() => Panel.Watches && Panel.SpeakerName == "Corinne Bregy", 20), "and opens again with hers");
        Expect(await Until(() => Panel.Echo == "Lea: Whose is it?" && Panel.Line.StartsWith("No name on it"), 20), $"what Lea asked and the answer ({Panel.Echo} / {Panel.Line})");
        Say("sees-answer");
        bool last = false, back = false;   // the last answer, given while his line still types: its answers must not come back
        Expect(await Until(() =>
        {
            last |= Panel.Echo == "Lea: No, that's all.";
            back |= Panel.Echo == "Lea: No, that's all." && Panel.Answers.Any();
            return !Panel.IsOpen;
        }, 20), "the talk over, his panel closes");
        Expect(last && !back, $"her last answer stood there, the greyed ones gone for good (seen {last}, back {back})");
        Expect(await Until(() => Net.InviteService.Client?.Incoming.Any(v => v.Kind == StoryService.InviteKind) == true, 20), "the question: count it for you too?");
        var ask = Net.InviteService.Client!.Incoming.First(v => v.Kind == StoryService.InviteKind);
        Expect(ask.Title.Contains("Lost and found"), $"names the mission ({ask.Title})");
        Expect(await Until(() => Bank.Instance?.Balance >= balance + StoryRules.HelpedChf, 10), $"not there yet: CHF {StoryRules.HelpedChf} anyway");
        Expect(!Q.Done.ContainsKey(StoryTestChain.Lost), "nothing counted before the answer (default no)");
        Net.InviteService.Client.Accept(ask.Id);
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Lost), 10), "yes: Lost and found counts for Tom");
        Expect(Q.Flags.GetValueOrDefault(StoryTestChain.Flag) == "keep", "with the host's choice as his flag");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Arrival, 10), "his next point is still Arrival");
        Say("counted");

        // 3. Tom hosts Arrival; Lea helps
        Expect(await Heard("LEAD", "near-t1", 30), "Lea waits by the first start");
        await GoTo(StoryTestChain.T1(_e0, _n0));
        Expect(await StoryTalkDriver.ToQuestion(this), "Edith asks Tom");
        Expect(await Heard("LEAD", "watches-tom", 30), "Lea joined and watches");
        Expect(await StoryTalkDriver.Play(this, 0), "Tom's own answer");
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Arrival, out var s) && s.Step == 1, 15), "Tom's Arrival runs, past the talk");
        // he runs through B from the north, so the cutscene catches him running
        await GoTo(StoryTestChain.B(_e0, _n0), 0, 10);
        Say("at-b");
        var runner = Me!;
        var south = runner.Origin!.Frame.WorldOfEnu(runner.Global, Vector3.Back);
        runner.LookYaw = Mathf.Atan2(-south.X, -south.Z);
        Input.ActionPress(PlayerInput.MoveForward);
        Expect(await Until(() => Film.Active, 15), "at B his cutscene comes");
        Expect(runner.Velocity.Length() > 1, $"in the middle of a run ({runner.Velocity.Length():F1} m/s)");
        Input.ActionRelease(PlayerInput.MoveForward);
        Expect(await Until(() => Film.Now == StoryCutscenePlayer.Phase.Playing, 20), $"the cutscene plays for Tom ({Film.Now})");
        Expect(Film.On(StoryCutscene.You) != null && Film.On("friend1") != null, "with Lea's figure beside his");
        Say("cut " + Start(Film.StartedAt));
        Expect(await Heard("LEAD", "skipped", 20), "Lea skipped hers");
        await Until(() => false, 1);   // a few of the server's passes
        Expect(Film.Now == StoryCutscenePlayer.Phase.Playing && Q.Active.TryGetValue(StoryTestChain.Arrival, out var cut) && cut.Step == 2, "his plays on, the mission waits for him");
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Arrival), 30), "seen to its end: Arrival done");
        ExpectBack();

        // 4. Night walk: both on its start as it opens, one of them hosts; then Tom does, Lea on the same mission
        Expect(await Heard("LEAD", "noon", 40), "Lea waits on Night walk's start at noon");
        await GoTo(StoryTestChain.T3(_e0, _n0), 3);
        Say("waits-t3");
        await OneNight("LEAD");
        await IsAskedTogether();
        Expect(await Heard("LEAD", "near-t3", 40), "Lea set the clock and waits by the third start");
        Expect(await Until(() => Story.Next?.Mission.Id == StoryTestChain.Night || Plays(), 10), "Night walk is Tom's next too");
        await GoTo(StoryTestChain.T3(_e0, _n0), 3);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Started == _aside && s.Tries > 0 && Q.Aside == null, 15),
            "Lea gave hers up: his own, put aside, goes on from its checkpoint (#2949)");
        Expect(await Until(() => Story.Shown.TryGetValue("story-test-3/sepp", out var s) && s.Follows, 10), "Sepp follows Tom");
        Expect(await Until(() => Svc.Pack?.CountPlain(Items.ItemId.StakeBundle) == 1, 10) && Story.Guided, "Tom has Sepp's pack and is on his rope (#2662)");
        Expect(await Until(() => _said.Contains("Take the pack. And the rope."), 15), "and hears what he says on the way");
        Expect(await Heard("LEAD", "heard", 20), "as Lea does");
        await GoTo(StoryTestChain.D(_e0, _n0));
        Say("at-d");
        Expect(await StoryTalkDriver.Play(this), "Sepp's talk at D");
        Expect(await Until(() => Svc.Pack?.CountPlain(Items.ItemId.StakeBundle) == 0 && !Story.Guided, 10), "the pack goes back, the rope comes off");
        // the old photo (#2639): the server judges from where it has him, whatever his client says
        var old = StoryTestChain.Photo(_e0, _n0);
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Step == 2 && Story.WantedPhoto?.Id == old.Id, 20), "Sepp walked to D by the server, the talk: the old photo is asked for");
        await GoTo(new AreaTarget("off the stand", old.StandE + 40, old.StandN, 1));
        var said = await Judged(old, old.Heading, old.Fov);
        Expect(said == PhotoVerdict.NotThere, $"the right framing 40 m off the stand: the server refuses it ({said})");
        await GoTo(new AreaTarget("the stand", old.StandE, old.StandN, 1));
        said = await Judged(old, old.Heading + 30, old.Fov);
        Expect(said == PhotoVerdict.OffTarget, $"on the stand, looking beside it: refused ({said})");
        said = await Judged(old, old.Heading, OldPhoto.FovOf(1));
        Expect(said == PhotoVerdict.OffZoom, $"with another lens: refused ({said})");
        await Until(() => false, 1);
        Expect(Q.Active[StoryTestChain.Night].Step == 2, "the step waits");
        Say("photo-refused");
        Expect(await Heard("LEAD", "photo-left", 40), "Lea took it and left the party at once");
        Expect(await Until(() => Q.Active.TryGetValue(StoryTestChain.Night, out var s) && s.Step == 3, 20), "her shot still counts for him: the step is done");
        Say("photo-counts");
        Expect(await Until(() => Net.InviteService.Client?.Incoming.Any(v => v.Kind == "party") == true, 30), "Lea asks him into a party again");
        Net.InviteService.Client!.Accept(Net.InviteService.Client.Incoming.First(v => v.Kind == "party").Id);
        Expect(await Heard("LEAD", "photo-back", 30), "she is back on the mission");
        await GoTo(StoryTestChain.T3(_e0, _n0));
        Expect(await Until(() => Q.Done.ContainsKey(StoryTestChain.Night), 20), "back at the start: Night walk done");
    }

    private static bool Has(string key) => Story.Shown.ContainsKey(key);
    private static string Keys => string.Join(", ", Story.Shown.Keys);

    /// <summary>Puts the body at an area's centre plus an offset (metres east and north) and waits for it to stand there.</summary>
    private async Task GoTo(AreaTarget at, double east = 0, double north = 0)
    {
        var (_, e, n, _) = at;
        var me = Me!;
        var g = me.Global;
        var (toE, toN, _) = g.OffsetTo(GlobalPos.FromLv95(e + east, n + north, g.Alt));
        me.GlobalPosition += me.Origin!.Frame.WorldOfEnu(g, new Vector3((float)toE, 0.3f, -(float)toN));
        me.Velocity = Vector3.Zero;
        await Until(() => me.IsOnFloor(), 5);
        await Until(() => false, 0.6);   // the published position reaches the server
    }
}
