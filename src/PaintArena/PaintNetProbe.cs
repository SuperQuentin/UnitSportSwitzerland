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
    /// <summary>Every phase this client was told of, per game, in order, with the simulated time it arrived and the stamps the state carried then.</summary>
    private readonly List<(int Id, PaintPhase Phase, double At, double PlayingAt, double EndsAt, double RevealEnds)> _told = new();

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
        else if (IsBotRole(_role)) await BotRole();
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
            if (last.Id != g.Id || last.Phase != g.Phase) _told.Add((g.Id, g.Phase, ClockSync.SimNow, g.PlayingAt, g.EndsAt, g.RevealEnds));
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

    /// <summary>
    /// Each phase arrives when ITS stamp says (simulated seconds): the countdown at <c>PlayingAt</c> minus its length, play at <c>PlayingAt</c>, the reveal at <c>EndsAt</c>, the
    /// results at <c>RevealEnds</c>, never before it and not later than a frame hitch explains. Every arrival is compared with its own stamp, not with the arrival before it: a
    /// difference of two arrival times carries the lateness of both, so one frozen frame at the countdown failed the countdown and the play, in opposite directions, and said
    /// nothing about which clock was wrong (#2408). The stamps themselves must also be the game's lengths apart.
    /// </summary>
    private void CheckStamps(int id)
    {
        var told = _told.Where(t => t.Id == id).ToList();
        var count = told.First(t => t.Phase == PaintPhase.Countdown);
        var play = told.First(t => t.Phase == PaintPhase.Playing);
        var reveal = told.First(t => t.Phase == PaintPhase.Reveal);
        var results = told.First(t => t.Phase == PaintPhase.Results);
        // --stampslack <s> widens the lateness on a machine so busy that a frame stands seconds (simulated seconds: 3 by default)
        double slack = CmdArgs.Double("--stampslack") ?? 3;
        double c = count.At - (count.PlayingAt - PaintMatchState.CountdownSeconds), p = play.At - play.PlayingAt, r = reveal.At - reveal.EndsAt, e = results.At - results.RevealEnds;
        // a frame this client stood still for (the machine ran other jobs: the engine's own [stall] line says "the machine 100 % busy") delays every arrival after it by that much game time,
        // which is the stall's to explain, not the clock's: the lateness may be that long on top of the slack. The stalls themselves are counted and told in the log ([paint] long frame)
        double stall = Pm.WorstFrameMs / 1000.0 * Math.Max(1.0, CmdArgs.Double("--checkspeed") ?? 1.0);
        bool Fine(double late) => late > -0.5 && late < slack + stall;
        Expect(Math.Abs(play.EndsAt - play.PlayingAt - PaintMatchState.PlaySeconds) < 1e-6, $"the stamps are the game's lengths apart (play {play.EndsAt - play.PlayingAt:F1} s)");
        Expect(Fine(c) && Fine(p) && Fine(r) && Fine(e),
            $"the phases arrived on the stamps' clock (late by {c:F1} s at the countdown, {p:F1} s at play, {r:F1} s at the reveal, {e:F1} s at the results, of simulated time, the longest frame stood {Pm.WorstFrameMs:F0} ms; the lengths between arrivals: "
            + $"{play.At - count.At:F1}, {reveal.At - play.At:F1}, {results.At - reveal.At:F1} s)");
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
