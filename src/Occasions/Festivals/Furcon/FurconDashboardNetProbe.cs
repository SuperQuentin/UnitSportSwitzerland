using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Ui;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>
/// <c>--furcondashboardnet A|B</c> with <c>--connect</c> (driven by <c>tools/furcondashboardnetcheck.sh</c>, #2342): the events page over loopback, both clients in the
/// server's synthetic ballroom (<c>--furconstageroom</c>), Thursday noon. <b>B</b>, a plain player, sends the requests by hand: refused, nothing changes. <b>A</b> logs in as
/// admin, opens the page and starts the party, which B sees, hears and is told of; B's forged end is refused; A starts the contest over it, B signs up, A's end asks first and then throws
/// the round away, B is told; back to the programme; A's rights are taken and the page closes.
/// </summary>
public partial class FurconDashboardNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--furcondashboardnet");

    private readonly List<string> _told = [];
    private EventReply? _reply;

    public FurconDashboardNetProbe(ItemController items) : base(items, "furcondashboardnet", "FD") { }
    public FurconDashboardNetProbe() : this(null!) { }

    private static bool On(string activity) => FurconService.Instance!.State.Now.Any(i => i.Activity == activity);
    private bool Told(string part) => _told.Exists(t => t.Contains(part, StringComparison.OrdinalIgnoreCase));

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => FurconService.Instance != null)) return;
        try
        {
            var svc = FurconService.Instance!;
            var toast = svc.Toast;
            svc.Toast = t => { _told.Add(t); toast?.Invoke(t); };
            svc.EventAnswered += (r, _, _, _) => _reply = r;
            Me!.GlobalPosition = new Vector3(_role == "A" ? -1.2f : 1.2f, Me.GlobalPosition.Y + 0.3f, 0);
            Me.Velocity = Vector3.Zero;
            Expect(await Until(() => svc.State.On, 60), "the convention is on");
            Say("here");
            Expect(await Heard(_role == "A" ? "B" : "A", "here", 200), "both are in");
            if (_role == "A") await Admin(svc);
            else await Plain(svc);
        }
        catch (Exception e) { Expect(false, $"threw: {e.Message}"); }
        await Finish(3);
    }

    /// <summary>A request as a changed client would send it, and the server's answer.</summary>
    private async Task<EventReply?> Forge(FurconService svc, int act, int arg, string id = "", bool confirmed = true)
    {
        _reply = null;
        svc.RpcId(1, "AskEventRpc", act, arg, id, confirmed);
        await Until(() => _reply != null, 10);
        await Seconds(0.3);   // the server takes ten requests a second
        return _reply;
    }

    private async Task Plain(FurconService svc)
    {
        Expect(!EventsScreen.Allowed, "a plain player's pause menu has no Events entry");
        int[] before = svc.State.NowIndex;
        foreach (var (act, arg, id) in new[] { (EventAct.Start, (int)StageEvent.Party, ""), (EventAct.Next, 0, ""), (EventAct.Start, (int)StageEvent.Fireworks, ""), (EventAct.SongQueue, 0, ""), (EventAct.OccasionStart, 0, OccasionIds.Halloween), (EventAct.OccasionStop, 0, FurconBrand.Id) })
            Expect(await Forge(svc, (int)act, arg, id) is { Status: EventStatus.Refused } r && r.Text.Contains("admin"), $"a forged {act} is refused");
        svc.RpcId(1, "AskBoardRpc");
        Chat!.Send("/event start party");
        await Seconds(2.5);
        Expect(svc.Events == null, "no board for a player who is no admin");
        Expect(svc.State.On && svc.State.NowIndex.SequenceEqual(before) && svc.Running is { ShowStart: 0 }, "and nothing changed");
        Say("refused");

        Expect(await Until(() => On(FurconActivity.Party), 120), "the admin's party reaches this client");
        Expect(await Until(() => svc.SongId >= 0, 10), $"with its song (CD {svc.SongId})");
        Expect(await Until(() => Told("starting now"), 5), $"and a line about it ({string.Join(" | ", _told)})");
        Expect(await Forge(svc, (int)EventAct.End, (int)StageEvent.Party) is { Status: EventStatus.Refused }, "a forged End is refused");
        Expect(On(FurconActivity.Party), "the party goes on");
        Say("partying");

        Expect(await Until(() => On(FurconActivity.DanceContest) && !On(FurconActivity.Party), 60), "the contest in place of the party");
        svc.AskSignUp();
        Expect(await Until(() => svc.Contest.SignedUp, 15), "signed up");
        Expect(await Until(() => Told("extra round"), 5), "told that it is an extra round");
        Say("entered");
        Expect(await Until(() => svc.Contest.Phase == ContestPhase.Closed && !On(FurconActivity.DanceContest), 60), "the round is gone");
        Expect(await Until(() => Told("does not count"), 5), $"and the entrant is told ({string.Join(" | ", _told)})");
        Expect(await Heard("A", "normal", 60) && await Until(() => svc.State.NowIndex.SequenceEqual(before), 10), "the programme as before");
        Say("seen");
    }

    private void Press(string name)
    {
        if ((GameShell.Instance?.Top as EventsScreen)?.Find(name) is { Disabled: false } b) b.EmitSignal(BaseButton.SignalName.Pressed);
        else Fail($"{name} cannot be pressed");
    }

    private async Task Admin(FurconService svc)
    {
        Expect(await Heard("B", "refused", 120), "B's forged requests are through");
        Expect(!EventsScreen.Allowed, "no page before the login");
        if (!await LogIn("events")) return;
        int[] before = svc.State.NowIndex;
        Expect(await Forge(svc, 99, 0) is { Status: EventStatus.Refused } && await Forge(svc, (int)EventAct.Start, -7) is { Status: EventStatus.Refused }
            && await Forge(svc, (int)EventAct.Start, 77) is { Status: EventStatus.Refused } && await Forge(svc, (int)EventAct.OccasionStart, 0, new string('x', 5000)) is { Status: EventStatus.Refused }, "nonsense from an admin is refused too");
        Expect(EventsScreen.Open() && await Until(() => GameShell.Instance?.Top is EventsScreen, 5), "the page opens for the admin");
        var page = (EventsScreen)GameShell.Instance!.Top!;
        Expect(await Until(() => svc.Events is { Day: 2 }, 10), "the server's board arrives");
        Expect(page.LineOf(StageEvent.Party).Contains("2 visitors"), $"both are counted in the ballroom ({page.LineOf(StageEvent.Party)})");
        Press("Start_party");
        Expect(await Until(() => On(FurconActivity.Party) && page.PhaseOf(StageEvent.Party) == "On, by hand", 10), "the party is on");
        Expect(await Heard("B", "partying", 60), "B sees it, and could not end it");
        Press("Start_contest");
        Expect(await Until(() => On(FurconActivity.DanceContest), 10), "the contest takes the ballroom over");
        Expect(await Heard("B", "entered", 60) && await Until(() => svc.Contest.Peers.Length == 1, 5), "B is on the list");
        Press("End_contest");
        Expect(await Until(() => Modal.Current != null, 10), "ending it asks first");
        Expect(On(FurconActivity.DanceContest), "and does nothing before the yes");
        Modal.Current?.FindChildren("*", "Button", true, false).OfType<Button>().First(b => b.Text == "End it").EmitSignal(BaseButton.SignalName.Pressed);
        Expect(await Until(() => !On(FurconActivity.DanceContest), 10), "the contest is over");
        Press("Start_party");
        await Until(() => On(FurconActivity.Party), 10);
        Expect(await Until(() => page.Find("Normal") is { Disabled: false }, 5), "changed by hand");
        Press("Normal");
        Expect(await Until(() => svc.State.NowIndex.SequenceEqual(before), 10), "back to the programme");
        Say("normal");
        Expect(await Heard("B", "seen", 60), "B sees it too");
        Chat!.Send("/admin remove Organiser");
        Expect(await Until(() => !Permissions.IsAdmin, 10) && await Until(() => GameShell.Instance?.Top is not EventsScreen, 5), "the rights gone, the page closes");
        Expect(await Forge(svc, (int)EventAct.Start, (int)StageEvent.Party) is { Status: EventStatus.Refused }, "and the old admin is refused");
    }
}
