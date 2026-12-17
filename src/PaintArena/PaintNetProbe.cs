using Godot;
using UnitSport.Core;
using UnitSport.Items;
using UnitSport.Net;

namespace UnitSport.PaintArena;

/// <summary>
/// <c>--paintnet a|b|c|o|s|t</c> with <c>--connect</c> (driven by <c>tools/paintcheck.sh</c>, #2408 phase 2 step 9): the paint arena's lobby on three
/// clients, every assertion about what reached the REMOTE peer. A opens a match and B accepts the invite; B changes team and A sees it; B's forged
/// start (it is not the opener) is refused; C opens a second match at the same time and floods requests, which the server drops; A starts, and A
/// and B are told every phase (checked against the stamps they carry); after the rematch A leaves and the opener role passes to B; C closes its own
/// match and joins B's; B's process is killed outright and the role passes to C. Role <c>o</c> is a server without <c>--paintmatch</c>: the
/// match is refused. Roles <c>s</c> (windowed) and <c>t</c> take the Activities tab's pictures in <c>test_output/paint_lobby/</c>.
/// </summary>
public partial class PaintNetProbe : ChatProbe
{
    public static string? Role => RoleArg("--paintnet");
    private const string Password = "ptpw";

    public PaintNetProbe(ItemController items) : base(items, "paintnet", "PN", "paintnet_") { }
    public PaintNetProbe() : this(null!) { }

    private static PaintManager Pm => PaintManager.Instance!;
    private PaintMatchState? S => Pm.Mine;
    /// <summary>Every phase this client was told of, per game, in order, with the simulated time it arrived.</summary>
    private readonly List<(int Id, PaintPhase Phase, double At)> _told = new();

    public override async void _Ready()
    {
        _role = Role ?? "A";
        if (!await Joined(150, () => PaintManager.Instance != null)) return;
        Pm.StateChanged += OnState;
        await Until(() => Me!.Down == 0 && !Me.KnockedOut, 30);
        if (_role == "O") await Off();
        else if (_role == "S") await Pictures();
        else if (_role == "T") await Partner();
        else if (IsArenaRole(_role)) await ArenaRole();
        else
        {
            Say("ready");
            if (_role == "A")
            {
                Expect(await Heard("B", "ready", 120) && await Heard("C", "ready", 120), "B and C are on");
                await A();
            }
            else if (_role == "B") await B();
            else await C();
        }
        await Finish(5.0);
    }

    private void OnState()
    {
        foreach (var g in Pm.Games)
        {
            var last = _told.LastOrDefault(t => t.Id == g.Id);
            if (last.Id != g.Id || last.Phase != g.Phase) _told.Add((g.Id, g.Phase, ClockSync.SimNow));
        }
    }

    private string Phases(int id) => string.Join(" ", _told.Where(t => t.Id == id).Select(t => t.Phase));
    private bool Told(int id, PaintPhase phase, int nth = 1) => _told.Count(t => t.Id == id && t.Phase == phase) >= nth;
    private bool Replied(string text) => _heard.Any(l => l.Contains(text));
    private int Replies(string text) => _heard.Count(l => l.Contains(text));

    private void Command(string line) => Chat!.Send(line);

    /// <summary>A server without --paintmatch: the command is refused and no game exists.</summary>
    private async Task Off()
    {
        Command("/paint open");
        Expect(await Until(() => Replied("off on this server"), 20), "a server without --paintmatch refuses /paint open");
        Command("/paint list");
        await Until(() => Replies("off on this server") >= 2, 10);
        Expect(!Pm.Enabled && Pm.Games.Count == 0 && S == null, "and it holds no game");
    }

    private async Task A()
    {
        Command("/paint open");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me && s.PresentCount == 1, 30), "A opened a match and is its opener");
        int id = S!.Id;
        Say("open");
        Expect(await Until(() => S is { PresentCount: 2 }, 60), "B joined from the invite");
        var bPeer = S!.Present.First(m => m.Peer != Pm.Me).Peer;
        // B says the team it is in after its change (it checked itself that it moved); A's own read of B's team before that is a race on a busy machine, B may have moved already
        var said = await HeardStarting("B", "teamed ", 60);
        Expect(said != null && await Until(() => $"teamed {S!.Find(bPeer)?.Team}" == said, 20), $"B changed team and A sees it ({said} -> {S!.Find(bPeer)?.Team})");
        Expect(await Heard("B", "forged", 60) && S.Phase == PaintPhase.Lobby && !Told(id, PaintPhase.Countdown), "B's start, forged as a non-opener, changed nothing");
        Expect(await Heard("C", "flooded", 90), "C's flood is over");
        Expect(await Until(() => Pm.Games.Count == 2, 30) && Pm.Games.All(g => g.PresentCount >= 1), "two matches run at once");
        Expect(Pm.Games.First(g => g.Id != id).Find(Pm.Me) == null && S.Find(bPeer) != null, "each with its own players");

        if (!await SpeedUp(Password)) return;
        Command("/paint start");
        Expect(await Until(() => Told(id, PaintPhase.Countdown), 20), "the countdown");
        Expect(await Until(() => Told(id, PaintPhase.Playing), 60), "playing");
        Expect(await Until(() => Told(id, PaintPhase.Reveal), 180), "the reveal");
        Expect(await Until(() => Told(id, PaintPhase.Results), 60), "the results");
        Expect(await Until(() => Told(id, PaintPhase.Lobby, 2), 60), "and the lobby again for a rematch");
        await SpeedBack();
        Expect(Phases(id) == "Lobby Countdown Playing Reveal Results Lobby", $"the phases in order ({Phases(id)})");
        CheckStamps(id);
        Expect(S is { Phase: PaintPhase.Lobby, PresentCount: 2 } && S.Winner == PaintTeam.None, "the same two stay for the rematch");

        Command("/paint leave");
        Expect(await Until(() => S == null, 20), "A left the rematch lobby");
        Say("left");
    }

    /// <summary>The times the phases arrived match the stamps the state carries, in simulated seconds.</summary>
    private void CheckStamps(int id)
    {
        double At(PaintPhase p) => _told.First(t => t.Id == id && t.Phase == p).At;
        // --stampslack <s> widens it on a machine so busy that a frame stands seconds (the tolerance is simulated seconds: 3, and 6 for the long play)
        double slack = CmdArgs.Double("--stampslack") ?? 3;
        bool ok = Math.Abs(At(PaintPhase.Playing) - At(PaintPhase.Countdown) - PaintMatchState.CountdownSeconds) < slack
            && Math.Abs(At(PaintPhase.Reveal) - At(PaintPhase.Playing) - PaintMatchState.PlaySeconds) < slack * 2
            && Math.Abs(At(PaintPhase.Results) - At(PaintPhase.Reveal) - PaintMatchState.RevealSeconds) < slack;
        Expect(ok, $"the phases arrived on the stamps' clock (countdown {At(PaintPhase.Playing) - At(PaintPhase.Countdown):F1} s, play {At(PaintPhase.Reveal) - At(PaintPhase.Playing):F1} s, "
            + $"reveal {At(PaintPhase.Results) - At(PaintPhase.Reveal):F1} s of simulated time)");
    }

    private async Task B()
    {
        Expect(await Heard("A", "open", 120), "A opened");
        var invites = InviteService.Client;
        Expect(await Until(() => invites?.Incoming.Any(v => v.Kind == PaintManager.InviteId) == true, 30), "B is invited");
        invites!.Accept(invites.Incoming.Where(v => v.Kind == PaintManager.InviteId).OrderBy(v => v.Id).First().Id);   // the oldest: A opened first, C's invite is the newest
        Expect(await Until(() => S is { PresentCount: 2 } && S.Find(Pm.Me) != null, 30), "B accepted and is in A's match");
        int id = S!.Id;
        var was = Pm.MyEntry!.Team;
        Command("/paint team " + (was == PaintTeam.A ? "b" : "a"));
        Expect(await Until(() => Pm.MyEntry is { } e && e.Team != was, 20), "B changed team");
        Say($"teamed {Pm.MyEntry!.Team}");
        Command("/paint start");
        Expect(await Until(() => Replied("The opener starts the match."), 20) && S.Phase == PaintPhase.Lobby, "B's own start is refused: only the opener starts");
        Say("forged");

        Expect(await Until(() => Told(id, PaintPhase.Lobby, 2), 300), "B was told the whole match through to the rematch");
        Expect(Phases(id) == "Lobby Countdown Playing Reveal Results Lobby", $"the same phases in order ({Phases(id)})");
        CheckStamps(id);
        Expect(await Heard("A", "left", 60) && await Until(() => S is { PresentCount: 1 } s && s.Opener == Pm.Me, 20), "A left and the opener role passed to B");
        Say("opener");
        Expect(await Heard("C", "joined", 90) && await Until(() => S is { PresentCount: 2 }, 20), "C joined B's lobby");
        // the process dies with no goodbye: no leave, no quit, the socket just stops
        GD.Print($"{Log} RESULT: {(_failures == 0 ? "ok" : $"FAILED ({_failures})")}");
        Say("dying");
        await Until(() => false, 0.3);
        OS.Kill(OS.GetProcessId());
        await Until(() => false, 30);
    }

    private async Task C()
    {
        Expect(await Heard("A", "open", 120), "A opened");
        Command("/paint open");
        Expect(await Until(() => S is { Phase: PaintPhase.Lobby } s && s.Opener == Pm.Me && s.PresentCount == 1, 30), "C opened a match of its own");
        int mine = S!.Id;
        Expect(await Until(() => Pm.Games.Count == 2 && Pm.Games.Any(g => g.Id != mine && g.PresentCount >= 1), 30), "C sees both matches");

        // a flood: far more requests than the server answers
        const int flood = 60;
        for (int i = 0; i < flood; i++) Command("/paint list");
        int seen = -1;
        Expect(await UntilHeld(() => { int n = Replies("Paint arena:"); bool same = n == seen; seen = n; return same && n > 0; }, 1.5, 30), "the flood's replies stop");
        Expect(seen is >= 1 and <= (int)PaintLobbies.BurstCommands + 3, $"{seen} of {flood} requests were answered");
        int before = Replies("Paint arena:");
        Command("/paint list");
        Expect(await Until(() => Replies("Paint arena:") > before, 20), "later requests are answered again once its rate refilled");
        Say("flooded");

        Expect(await Heard("B", "opener", 400), "B is the opener now");
        Command("/paint leave");
        Expect(await Until(() => S == null && Pm.Games.Count == 1 && Pm.Games[0].Id != mine, 20), "C left its own match, which closed");
        Command($"/paint join {Pm.Games[0].Id}");
        Expect(await Until(() => S is { PresentCount: 2 } s && s.Id != mine, 20), "C joined B's match");
        Say("joined");
        Expect(await Heard("B", "dying", 60), "B's process was killed");
        Expect(await Until(() => S is { PresentCount: 1 } s && s.Opener == Pm.Me, 90), "the server dropped B and the opener role passed to C");
        Command("/paint leave");
        Expect(await Until(() => S == null && Pm.Games.Count == 0, 20), "C left and the empty lobby closed");
    }

    // ---- the Activities tab's pictures (SHOTS=1 tools/paintcheck.sh) ----------------------------------------------------

    private bool HasText(string part) => Texts(GetTree().Root).Any(t => t.Contains(part));

    private static IEnumerable<string> Texts(Node n)
    {
        if (n is Label l) yield return l.Text;
        else if (n is Button b) yield return b.Text;
        foreach (var c in n.GetChildren())
            foreach (var t in Texts(c)) yield return t;
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task Picture(string name, string waitFor)
    {
        Expect(await Until(() => HasText(waitFor), 30), $"the tab shows '{waitFor}'");
        await Frames(8);
        string dir = ProjectSettings.GlobalizePath("res://test_output/paint_lobby");
        System.IO.Directory.CreateDirectory(dir);
        var err = GetViewport().GetTexture().GetImage().SavePng($"{dir}/{name}.png");
        Expect(err == Error.Ok, $"picture {dir}/{name}.png ({err})");
    }

    /// <summary>The windowed client: the tab empty, in a lobby of two and while a match runs.</summary>
    private async Task Pictures()
    {
        Expect(await Heard("T", "ready", 120), "T is on");
        Ui.ActivitiesScreen.Open(Ui.ActivitiesScreen.Tab.Paint);
        await Picture("1_empty", "Open a match");
        Command("/paint open");
        Expect(await Until(() => S is { PresentCount: 1 }, 30), "the match is open");
        Say("open");
        Expect(await Until(() => S is { PresentCount: 2 }, 60), "T joined");
        Command("/paint team b");
        Expect(await Until(() => Pm.MyEntry?.Team == PaintTeam.B, 20), "S plays blue");
        await Picture("2_lobby", "Lobby · match");
        Command("/paint start");
        Expect(await Until(() => S is { Phase: PaintPhase.Playing }, 60), "playing");
        await Picture("3_running", "Playing · match");
        Command("/paint leave");
        Expect(await Until(() => S == null, 20), "S left");
        await Picture("4_after", "Open a match");
        Say("done");
    }

    private async Task Partner()
    {
        Say("ready");
        Expect(await Heard("S", "open", 120), "S opened");
        var invites = InviteService.Client;
        Expect(await Until(() => invites?.Incoming.Any(v => v.Kind == PaintManager.InviteId) == true, 30), "T is invited");
        invites!.Accept(invites.Incoming.Where(v => v.Kind == PaintManager.InviteId).OrderBy(v => v.Id).First().Id);   // the oldest: A opened first, C's invite is the newest
        Expect(await Until(() => S is { PresentCount: 2 }, 30), "T is in");
        Expect(await Heard("S", "done", 200), "S has its pictures");
    }
}
