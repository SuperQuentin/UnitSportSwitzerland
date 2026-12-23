using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;
using UnitSport.Player;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondashboard</c> (#2342, the events page): alone offline, the pause menu's Events entry opened with the keyboard, every event started and ended with its
/// own button (focus and Enter, never a call), the round, the music, skip and back to the programme, the occasions, the questions asked first, the way through the page
/// with the arrows, and the page gone with the right to it. The shared clock is held still and warped. <c>--dashshot name</c> takes <c>test_output/dashboard/name_*.png</c> along the way.
/// </summary>
public partial class FurconDashboardProbe : ChatProbe
{
    public static bool Requested => CmdArgs.Has("--furcondashboard");

    private readonly Func<FootPlayer?> _me;
    private double _fake = 5000;
    private readonly List<string> _told = [];

    public FurconDashboardProbe(ItemController items, Func<FootPlayer?> me) : base(items, "furcondashboard", "", "dashboard/" + (CmdArgs.Value("--dashshot") ?? "page") + "_") => _me = me;
    public FurconDashboardProbe() : this(null!, () => null) { }

    protected override FootPlayer? Me => _me();

    private static EventsScreen? Page => GameShell.Instance?.Top as EventsScreen;

    public override async void _Ready()
    {
        FurconBots.Cap = 0;
        await Until(() => GetViewport().GetCamera3D() != null, 60);
        if (Me == null) GetParent<ClientWorld>().ToggleMode();
        await Until(() => Me is { } me && me.IsOnFloor(), 120);
        try { await Check(); }
        catch (Exception e) { Fail($"threw: {e}"); }
        FurconService.SharedNow = () => ClockSync.ServerNow;
        FurconInteriors.Override = null;
        await Finish(0);
    }

    private static void Tap(Key key)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down });
    }

    private static void Pad(JoyButton button)
    {
        foreach (bool down in new[] { true, false })
            Input.ParseInputEvent(new InputEventJoypadButton { ButtonIndex = button, Pressed = down });
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    /// <summary>A button of the page the way a keyboard uses it: focused, then Enter.</summary>
    private async Task Use(string name)
    {
        if (Page?.Find(name) is not { } b) { Fail($"no button {name} on the page"); return; }
        if (!await Until(() => !b.Disabled, 3)) { Fail($"{name} is disabled"); return; }
        b.GrabFocus();
        await Frames(2);
        Tap(Key.Enter);
        await Frames(4);
    }

    /// <summary>The question on screen answered with a button's text.</summary>
    private async Task Answer(string text)
    {
        var b = Modal.Current?.FindChildren("*", "Button", true, false).OfType<Button>().FirstOrDefault(x => x.Text == text);
        if (b == null) { Fail($"no answer '{text}'"); return; }
        b.GrabFocus();
        await Frames(2);
        Tap(Key.Enter);
        await Frames(4);
    }

    private async Task Shoot(string name)
    {
        if (CmdArgs.Value("--dashshot") == null) return;
        await Seconds(0.4);
        Shot(name);
    }

    private static bool On(string activity) => FurconService.Instance!.State.Now.Any(i => i.Activity == activity);

    private void Run(FurconService svc, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            _fake += 1;
            svc.InsideStep(1);
        }
    }

    private async Task Check()
    {
        const long Peer = AdventureService.LocalPeer;
        if (!await Until(() => FurconService.Instance is { Running: not null }, 60)) { Fail("the convention is not running"); return; }
        var svc = FurconService.Instance!;
        var toast = svc.Toast;
        svc.Toast = t => { _told.Add(t); toast?.Invoke(t); };
        FurconService.SharedNow = () => _fake;
        Expect(await Until(() => svc.Running?.Day == 2, 15), "Thursday, day 2");
        svc.Hour = () => 12;
        svc.Tick();
        await Until(() => GameShell.Instance is { InWorld: true }, 60);   // the loading screen is gone: it takes the keys
        await Until(() => Audio.Cd.CdLibrary.Instance is { RatBeatId: >= 0 }, 90);
        // a test world burns the house beat only: two more discs in the list (no files: nothing is heard headless), one with a long title for the row
        var cds = (Dictionary<int, Audio.Cd.CdInfo>)Audio.Cd.CdLibrary.Instance!.All;
        var beat = cds[Audio.Cd.CdLibrary.Instance.RatBeatId];
        cds[901] = beat with { Id = 901, Title = "Alpenglow Parade", Duration = 180 };
        cds[902] = beat with { Id = 902, Title = "The Very Long Night of the Seven Dancing Marmots (Extended Ballroom Version)", Duration = 240 };
        // the ballroom of the synthetic hotel, wherever the player stands
        var hotel = FurconInsideProbe.Synthetic(Landmarks.Con[0], 50, 32, 21)!;
        var stage = ConPlaces.StageOf(hotel)!.Value;
        var (ax, az) = stage.Geo.ToPlan(0, stage.Geo.Depth / 2 + 1.5f);
        var at = new InsideAt(hotel, stage.Floor, hotel.Floors[stage.Floor].Rooms.IndexOf(stage.Room), new Vector3(ax, hotel.FloorY(stage.Floor) + 0.9f, az));
        FurconInteriors.Override = _ => at;
        int[] planned = svc.State.NowIndex;

        // ---- in through the pause menu, by keys ------------------------------------------------------------------
        Tap(Key.Escape);
        Expect(await Until(() => GameShell.Instance?.Top is PauseScreen, 5), "Esc opens the pause menu");
        bool found = false;
        for (int i = 0; i < 20 && !found; i++)
        {
            await Frames(3);
            found = GetViewport().GuiGetFocusOwner() is Button { Text: "Events" };
            if (!found) Tap(Key.Down);
        }
        Expect(found, "the arrows reach the Events entry");
        await Shoot("pause");
        Tap(Key.Enter);
        Expect(await Until(() => Page != null, 5), $"Enter opens the Events page (top {GameShell.Instance?.Top?.Name}, focus {GetViewport().GuiGetFocusOwner()?.Name})");
        if (Page is not { } page) return;
        await Seconds(0.3);
        Expect(page.Head.Contains("day 2") && page.Head.Contains("12:00") && page.Head.Contains("as planned"), $"it says when the convention is ({page.Head})");
        Expect(page.PhaseOf(StageEvent.Party) == "Upcoming" && page.LineOf(StageEvent.Party).Contains("1 visitor"), $"the party: {page.PhaseOf(StageEvent.Party)}, {page.LineOf(StageEvent.Party)}");
        await Shoot("open");
        await Walk(page);

        // ---- each event started and ended by its button ----------------------------------------------------------
        await Use("Start_party");
        Expect(On(FurconActivity.Party) && svc.SongId >= 0, $"Start: the party is on, a song plays (CD {svc.SongId})");
        Expect(await Until(() => page.PhaseOf(StageEvent.Party) == "On, by hand" && page.Head.Contains("by hand"), 3), $"the page says so ({page.PhaseOf(StageEvent.Party)}; {page.Head})");
        Expect(svc.Running?.Day == 2 && Math.Abs(svc.Hour!() - 12) < 0.01, "no clock moved");

        int first = svc.SongId;
        if (page.FindChild("SongPick", true, false) is OptionButton { ItemCount: > 1 } pick)
        {
            pick.Select(Enumerable.Range(0, pick.ItemCount).First(i => pick.GetItemText(i) != Audio.Cd.CdLibrary.Instance!.Find(first)!.Title));
            await Use("SongQueue");
            Expect(svc.QueuedSongs.Count == 1, $"a CD is queued ({svc.QueuedSongs.Count}; {page.Status})");
        }
        else Fail("no CDs to pick from");
        await Use("SongSkip");
        Expect(svc.SongId >= 0 && svc.SongId != first && svc.SongStart == _fake, $"skipped: the next song from its beginning (CD {first} -> {svc.SongId})");
        await Use("SongStop");
        Run(svc, 3);
        Expect(svc.SongId < 0, "Stop music: silent, and it stays silent");
        Expect(await Until(() => page.Find("SongStop")?.Text == "Play music", 3), "the button plays it again");
        await Use("SongStop");
        Expect(svc.SongId >= 0, "and it does");
        await Shoot("party");

        await Use("End_party");
        Expect(!On(FurconActivity.Party) && svc.SongId < 0 && svc.State.NowIndex.SequenceEqual(planned), "End: the party is over, the programme as before");

        await Use("Start_contest");
        Expect(On(FurconActivity.DanceContest) && svc.Contest.Phase == ContestPhase.Closed, "the contest is on, its sign-ups open at the stand");
        double batzen = FestivalService.Instance!.BatzenOf(Peer, FurconBrand.Id);
        Expect(svc.ServeContestSignUp(Peer) == null && svc.Contest.Phase == ContestPhase.SignUp, "the player signs up");
        await Use("End_contest");
        Expect(Modal.Current != null && svc.Contest.Phase == ContestPhase.SignUp, "ending it with an entrant asks first");
        await Shoot("question");
        await Answer("Keep it going");
        Expect(Modal.Current == null && svc.Contest.Phase == ContestPhase.SignUp && Page != null, "no: the round goes on");
        Expect(page.Find("ContestGo") is { Disabled: false }, "the sign-ups can be closed");
        await Use("ContestGo");
        Expect(svc.Contest.Phase == ContestPhase.Turn && svc.Contest.DancerPeer == Peer, "Close sign-ups: the dancer is up");
        await Shoot("contest");
        await Use("ContestTurn");
        Expect(svc.Contest.Phase == ContestPhase.Results, "Next dancer after the last: the results");
        Expect(FestivalService.Instance.BatzenOf(Peer, FurconBrand.Id) == batzen && svc.Rosettes == 0, "an extra round pays nothing, no rosette");
        Expect(svc.ServeContestSignUp(Peer) is not null, "no sign-up while the results are up");
        Run(svc, (int)ContestRules.ResultsSeconds + 2);
        Expect(svc.ServeContestSignUp(Peer) == null, "another extra round takes the same dancer");
        await Use("End_contest");
        await Answer("End it");
        Expect(svc.Contest.Phase == ContestPhase.Closed && !On(FurconActivity.DanceContest), "End it: the round is thrown away and the contest is over");

        await Use("Start_show");
        Expect(On(FurconActivity.PuppetShow) && svc.ShowStart > _fake, "the puppet show starts in a few seconds");
        Run(svc, 20);
        Expect(await Until(() => page.PhaseOf(StageEvent.Show) == "On, by hand", 3), "it is on");
        await Use("End_show");
        Expect(!On(FurconActivity.PuppetShow) && svc.ShowStart == 0, "End: no show on the books");
        await Use("Start_show");
        Run(svc, (int)(FurconService.ShowLead + PuppetTimeline.Duration) + 3);
        Expect(svc.ShowsFinished >= 1 && svc.ShowStamps == 0, $"watched to its end, an extra show gives no stamp ({svc.ShowsFinished} shows, {svc.ShowStamps} stamps)");
        await Use("End_show");

        await Use("Start_fireworks");
        Expect(svc.Running is { ShowStart: > 0 } && FestivalService.Instance.HandShow(FurconBrand.Id), $"the fireworks are on the books ({page.Status})");
        Expect(await Until(() => page.PhaseOf(StageEvent.Fireworks) == "On, by hand", 3), "the page says so");
        await Use("End_fireworks");
        Expect(svc.Running is { ShowStart: 0 }, "End: they are off again");

        // ---- the programme's own event ended, skip, back to the programme -----------------------------------------
        svc.Hour = () => 22;
        svc.Tick();
        Run(svc, 2);
        planned = svc.State.NowIndex;
        Expect(On(FurconActivity.Party), "22:00: the programme's party");
        await Use("End_party");
        Expect(!On(FurconActivity.Party) && svc.SongId < 0, "ended by hand within its hours");
        svc.Tick();
        Expect(!On(FurconActivity.Party), "and it stays ended");
        Expect(await Until(() => page.PhaseOf(StageEvent.Party) == "Ended by hand", 3), $"the page says so ({page.PhaseOf(StageEvent.Party)})");
        await Use("Normal");
        Expect(On(FurconActivity.Party) && svc.State.NowIndex.SequenceEqual(planned), "Back to the programme: the party is on again");
        await Use("Next");
        Expect(On(FurconActivity.PuppetShow) && !On(FurconActivity.Party), $"Skip: the next event of the programme, the puppet show ({page.Status})");
        await Use("Next");
        Expect(On(FurconActivity.DanceContest) && !On(FurconActivity.PuppetShow), "and the one after: the contest");
        await Use("Normal");
        Expect(svc.State.NowIndex.SequenceEqual(planned) && svc.ShowStart == 0 && svc.Contest.Phase == ContestPhase.Closed, "Back to the programme: as the clock has it");
        Expect(await Until(() => page.Find("Normal") is { Disabled: true }, 3), "nothing left to put back");

        // an event started by hand is forgotten after half an hour
        svc.Hour = () => 12;
        svc.Tick();
        await Use("Start_party");
        _fake += FurconOverrides.ForcedSeconds + 1;
        svc.Tick();
        Expect(!On(FurconActivity.Party), "one left on ends by itself after 30 minutes");

        // ---- /event, the same requests ------------------------------------------------------------------------------
        Expect(svc.EventCommand(Peer, ["start", "party"], admin: true)[0].Contains("Dance party", StringComparison.OrdinalIgnoreCase) && On(FurconActivity.Party), "/event start party");
        Expect(svc.EventCommand(Peer, ["end", "party"], admin: false)[0].Contains("admin") && On(FurconActivity.Party), "not for a player who is no admin");
        Expect(svc.EventCommand(Peer, ["start", "walk"], admin: true)[0].StartsWith("Usage"), "an unknown event: the usage");
        svc.EventCommand(Peer, ["normal"], admin: true);
        Expect(!On(FurconActivity.Party), "/event normal");

        // ---- the occasions -------------------------------------------------------------------------------------------
        var om = OccasionManager.Instance!;
        string other = om.Known.First(e => !om.IsActive(e.Id) && e.Id != FurconBrand.Id).Id;
        await Use("Occasion_" + other);
        Expect(om.IsActive(other), $"another occasion starts ({other})");
        Expect(await Until(() => page.Find("Occasion_" + other)?.Text == "Stop", 3), "its button stops it now");
        await Shoot("occasions");
        await Use("Occasion_" + other);
        await Answer("Stop it");
        Expect(!om.IsActive(other), "and it does, after a yes");
        await Use("Auto");
        await Answer("Follow it");
        Expect(om.Status().All(o => !o.Started && !o.Stopped), "Follow the calendar: nothing by hand any more");

        // ---- out: pad B, and the right to it gone -------------------------------------------------------------------
        await Frames(3);
        Pad(JoyButton.B);
        Expect(await Until(() => GameShell.Instance?.Top is PauseScreen, 5), "pad B goes back to the pause menu");
        Tap(Key.Escape);
        await Until(() => GameShell.Instance?.Top == null, 5);
        Chat!.Send("/event");
        Expect(await Until(() => Page != null, 5), "/event alone opens the page");
        // a teleport to the place, and the page closes for it
        var square = svc.PlaceOf(FurconPlace.StationSquare)!.Value.At;
        double Away() => Me!.Global.HorizontalDistanceTo(square);
        double before = Away();
        await Use("Go_party");
        Expect(Page == null, "Go there: the page closes");
        Expect(await Until(() => Away() is >= 0 and < 5, 20), FormattableString.Invariant($"and the player stands at the hotel's square ({before:F0} m away before, {Away():F0} m after)"));
        GD.Print($"{Log} told: {string.Join(" | ", _told)}");
    }

    /// <summary>Every button of the page that can be pressed is reached with the arrows alone, and the list shows the one focused.</summary>
    private async Task Walk(EventsScreen page)
    {
        page.Find("Next")!.GrabFocus();
        await Frames(2);
        var seen = new HashSet<Control>();
        var frontier = new Queue<Control>();
        frontier.Enqueue(page.Find("Next")!);
        while (frontier.Count > 0)
        {
            var c = frontier.Dequeue();
            if (!seen.Add(c)) continue;
            foreach (var side in new[] { Godot.Side.Top, Godot.Side.Bottom, Godot.Side.Left, Godot.Side.Right })
                if (c.FindValidFocusNeighbor(side) is { } n && page.IsAncestorOf(n)) frontier.Enqueue(n);
        }
        var all = page.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => b.IsVisibleInTree() && b.FocusMode == Control.FocusModeEnum.All).ToList();
        var missed = all.Where(b => !seen.Contains(b)).Select(b => $"{b.Name}").ToList();
        Expect(missed.Count == 0, $"the arrows reach all {all.Count} buttons ({string.Join(", ", missed)})");
        page.Find("SongQueue")!.GrabFocus();
        await Frames(4);
        var scroll = page.Find("SongQueue")!.GetParent();
        while (scroll is not null and not ScrollContainer) scroll = scroll.GetParent();
        Expect(scroll is ScrollContainer s && s.GetGlobalRect().Grow(2).Encloses(page.Find("SongQueue")!.GetGlobalRect()), "the list follows the focus to its last row");
        await Shoot("scrolled");
        page.Find("Next")!.GrabFocus();
        await Frames(4);
    }
}
