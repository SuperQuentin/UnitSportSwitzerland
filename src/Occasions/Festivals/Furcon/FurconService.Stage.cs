using Godot;
using UnitSport.Adventure;
using UnitSport.Core;
using UnitSport.Interiors;
using UnitSport.Items;
using UnitSport.Net;

namespace UnitSport.Occasions.Festivals.Furcon;

/// <summary>A dance contest as a peer shows it: the round's phase, who dances, the clocks (the shared time) and this peer's own flags.</summary>
public sealed record ContestView(ContestPhase Phase, int Turn, double TurnStart, double SignUpEnds, double ResultsEnd, bool Spooky,
    long[] Peers, string[] Names, float[] Cheers, int[] Places, int Spookiest, bool SignedUp, bool Cheered)
{
    public static readonly ContestView Closed = new(ContestPhase.Closed, -1, 0, 0, 0, false, [], [], [], [], -1, false, false);

    public bool Open => Phase != ContestPhase.Closed;

    /// <summary>The dancer on, or -1 (peer id).</summary>
    public long DancerPeer => Turn >= 0 && Turn < Peers.Length ? Peers[Turn] : 0;

    public string DancerName => Turn >= 0 && Turn < Names.Length ? Names[Turn] : "";

    public float DancerCheers => Turn >= 0 && Turn < Cheers.Length ? Cheers[Turn] : 0;

    /// <summary>Seconds left of the turn at a shared time (0 in the changeover).</summary>
    public double TurnLeft(double now) => Phase == ContestPhase.Turn ? Math.Max(0, TurnStart + ContestRules.TurnSeconds - now) : 0;

    /// <summary>Whether a cheer counts at a shared time (what the prompt offers).</summary>
    public bool Cheering(double now) => Phase == ContestPhase.Turn && now >= TurnStart && now < TurnStart + ContestRules.TurnSeconds;
}

/// <summary>
/// The main stage (#2342, phase 4, <c>docs/notes/occasions/festival-furcon.md</c> "Stage"): the dance contest, the puppet show and what the
/// show's end hands out. The authority (the dedicated server, offline the client) holds the round (<see cref="ContestRun"/>, pure, on the shared
/// clock <see cref="SharedNow"/>), judges once a second beside the insides (<see cref="StageStep"/>: the dancer's replicated dance state and place
/// against the stage, who watches the show) and tells peers on change only: <c>TellContest</c> (one message per peer, with its own two flags),
/// <c>TellShow</c> (the show's start on the shared clock, 0 for none: every peer then reads the puppets off its clock). Requests are one RPC each
/// (<c>AskSignUpRpc</c>, <c>AskCheerRpc</c>); bots call <see cref="ServeContestSignUp"/> and <see cref="ServeContestCheer"/> on the server. The
/// song on is the server's (<c>FurconService.Music.cs</c>); the party's lights are the client's (<see cref="FurconStage"/>), from the programme and the shared clock.
/// </summary>
public partial class FurconService
{
    /// <summary>The shared clock the stage's timelines run on (a check may warp it).</summary>
    public static Func<double> SharedNow { get; set; } = () => ClockSync.ServerNow;

    /// <summary>The first show of an item starts this long after it runs (the room fills), s; a repeat follows the last by <see cref="ShowBreak"/>.</summary>
    public const double ShowLead = 15, ShowBreak = 25;

    /// <summary>Batzen for watching the show to its end (once a day).</summary>
    public const int ShowBatzen = 10;

    private ContestRun? _contest;
    private bool _contestSpooky;
    private int _rounds;
    private double _showSeen;
    private bool _contestExtra, _showExtra;   // a round, a show an admin started out of its time: no prizes, no stamp (FurconService.Admin.cs)
    private readonly HashSet<string> _entered = new(StringComparer.Ordinal);
    private double _showStart;
    private bool _showWatching;
    private int _shows;
    private readonly Dictionary<long, double> _watched = [];

    /// <summary>Authority: the contest rounds finished (checks).</summary>
    public int RoundsFinished { get; private set; }

    /// <summary>Authority: puppet shows seen to their end (checks).</summary>
    public int ShowsFinished { get; private set; }

    /// <summary>Authority: show stamps given (checks).</summary>
    public int ShowStamps { get; private set; }

    /// <summary>Authority: the rosettes handed out (checks).</summary>
    public int Rosettes { get; private set; }

    /// <summary>The contest as this peer has it.</summary>
    public ContestView Contest { get; private set; } = ContestView.Closed;

    /// <summary>The show's start on the shared clock (0: none running or announced); every peer's.</summary>
    public double ShowStart { get; private set; }

    /// <summary>Raised when <see cref="Contest"/> changes.</summary>
    public event Action? ContestChanged;

    /// <summary>Raised when <see cref="ShowStart"/> changes.</summary>
    public event Action? ShowChanged;

    /// <summary>Messages received about the stage (checks).</summary>
    public int StageMessages { get; private set; }

    /// <summary>The local player's peer id (offline: the adventure's local one).</summary>
    public long LocalPeerId => _networked ? Multiplayer.GetUniqueId() : AdventureService.LocalPeer;

    private bool IsBotPeer(long peer) => PlayerReplication.IsBotId(peer) || BodyOf?.Invoke(peer)?.Bot == true;

    /// <summary>
    /// Where a peer stands: a server-run bot's body (the adventure's <c>PositionOf</c> looks a body up by a player's node name, which a bot's is not), else the adventure's.
    /// </summary>
    private GlobalPos? PosOf(long peer) =>
        BodyOf?.Invoke(peer) is { Bot: true } b ? GodotObject.IsInstanceValid(b) ? b.Global : null : _adventure.PositionOf?.Invoke(peer);

    /// <summary>Authority: the round of the dance contest now, or null (the bots read who is dancing and whether they are listed).</summary>
    public ContestRun? ContestNow => Authority ? _contest : null;

    /// <summary>The ballroom a peer stands in with its stage, or null.</summary>
    private (InsideAt At, StageGeo Geo)? BallroomOf(long peer)
    {
        if (FurconInteriors.Where(peer) is not { } at || at.Room.Type != RoomType.Ballroom) return null;
        return ConPlaces.StageOf(at.Layout) is { } s ? (at, s.Geo) : null;
    }

    // ---- the contest (authority) -------------------------------------------------------------------

    private ProgrammeItem? ContestItem => State.Now.FirstOrDefault(i => i.Activity == FurconActivity.DanceContest);

    /// <summary>
    /// Authority: signs a peer (or a bot) up for the contest: the contest is on (or a round is already signing up), the peer stands in the ballroom,
    /// and has not entered this programme item yet. Null when entered, else why not (the words a player reads).
    /// </summary>
    public string? ServeContestSignUp(long peer)
    {
        if (!Authority) return "Not here.";
        var item = ContestItem;
        if (item == null && _contest is not { Phase: ContestPhase.SignUp }) return "The dance contest is not on now.";
        if (!IsBotPeer(peer) && !_adventure.Active(peer)) return "No adventuring now.";
        if (BodyOf?.Invoke(peer) is not { } body || !GodotObject.IsInstanceValid(body)) return "No one there.";
        if (BallroomOf(peer) == null) return "Come into the ballroom to sign up.";
        string key = $"{peer}|{item?.Key ?? "late"}";
        bool extra = _contest is { Phase: not ContestPhase.Closed } ? _contestExtra : _overrides.IsForced(StageEvent.Contest);
        if (!extra && _entered.Contains(key)) return "You have entered this contest.";
        if (_contest == null || _contest.Phase == ContestPhase.Closed)
        {
            _contest = new ContestRun(State.Day * 101 + ++_rounds);
            _contestSpooky = ContestRules.Spooky(State.Now);
            _contestExtra = extra;
        }
        string name = _adventure.NameOf?.Invoke(peer) is { Length: > 0 } n ? n : IsBotPeer(peer) ? "Guest" : $"Guest {peer}";
        string? why = _contest.SignUp(peer, name, IsBotPeer(peer), !string.IsNullOrEmpty(body.FursuitCode), SharedNow());
        if (why != null) return why;
        if (!extra) _entered.Add(key);
        else if (!IsBotPeer(peer)) Say(peer, "You are on the list. This is an extra round: places, but no prizes.");
        GD.Print($"[furcon] contest: {name} (peer {peer}) signs up ({_contest.Contestants.Count} on the list)");
        SendContest();
        return null;
    }

    /// <summary>
    /// Authority: a cheer from a peer standing in the ballroom for the dancer on (one per voter per turn; a bot's counts half). Null when counted,
    /// else why not.
    /// </summary>
    public string? ServeContestCheer(long peer)
    {
        if (!Authority) return "Not here.";
        if (_contest is not { Phase: ContestPhase.Turn }) return "No one is dancing for a vote.";
        if (!IsBotPeer(peer) && !_adventure.Active(peer)) return "No adventuring now.";
        if (BallroomOf(peer) == null) return "Come into the ballroom to cheer.";
        string? why = _contest.Cheer(peer, IsBotPeer(peer), SharedNow());
        if (why != null) return why;
        GD.Print($"[furcon] contest: peer {peer} cheers for {_contest.Current!.Name} ({ContestRules.Cheers(_contest.Current.Cheers)})");
        SendContest();
        return null;
    }

    private void StageStep(double dt)
    {
        double now = SharedNow();
        ContestStep(now);
        ShowStep(now);
        MusicStep(now);
        SongStep();
    }

    private void ContestStep(double now)
    {
        if (_contest == null) return;
        foreach (var c in _contest.Contestants)
            if (!c.Gone && (BodyOf?.Invoke(c.Peer) is not { } b || !GodotObject.IsInstanceValid(b))) _contest.Drop(c.Peer);
        // the dancer's one look a second: dancing on the stage, and which dance
        if (_contest.Phase == ContestPhase.Turn && _contest.Current is { Gone: false } dancer && BodyOf?.Invoke(dancer.Peer) is { } body)
        {
            bool onStage = BallroomOf(dancer.Peer) is { } r && r.Geo.OnStage(r.At.Local.X, r.At.Local.Z);
            _contest.Sample(onStage && body.DanceId != 0, body.DanceId, now);
        }
        Contested(_contest.Update(now));
    }

    /// <summary>Authority: what a step of the round (the clock's or an admin's) changed, told to everyone.</summary>
    private void Contested(ContestEvent e)
    {
        if (_contest == null) return;
        switch (e)
        {
            case ContestEvent.TurnStarted:
                GD.Print($"[furcon] contest: {_contest.Current!.Name} dances ({_contest.Turn + 1}/{_contest.Contestants.Count})");
                if (!_contest.Current.Bot) Say(_contest.Current.Peer, "Your turn: dance on the stage or the floor before it! The room cheers for you.");
                SendContest();
                break;
            case ContestEvent.Finished:
                Pay(_contest);
                SendContest();
                break;
            case ContestEvent.Closed:
                SendContest();
                break;
        }
    }

    private void Pay(ContestRun run)
    {
        RoundsFinished++;
        if (_contestExtra) { GD.Print($"[furcon] contest: an extra round is over ({run.Contestants.Count} on the list), no prizes"); return; }
        foreach (var c in run.Ranking())
        {
            int prize = ContestRun.Prize(c, _contestSpooky);
            GD.Print($"[furcon] contest result: {c.Name}{(c.Bot ? " (bot)" : "")} score {c.Score:0.0} cheers {ContestRules.Cheers(c.Cheers)} place {c.Place}{(c.Spookiest ? " spookiest" : "")} prize {prize}");
            if (c.Bot || c.Gone) continue;
            int got = prize > 0 ? _festivals.Award(c.Peer, FurconBrand.Id, prize, "contest", FestivalCatalog.FurconContestGame) : 0;
            var rosette = c.Place switch { 1 => ItemId.RosetteGold, 2 => ItemId.RosetteSilver, 3 => ItemId.RosetteBronze, _ => ItemId.None };
            if (rosette != ItemId.None) { _adventure.Grant(c.Peer, new UnitSport.Adventure.Item(rosette, 1), "contest"); Rosettes++; }
            if (_contestSpooky && c.Spookiest) { _adventure.Grant(c.Peer, new UnitSport.Adventure.Item(ItemId.RosettePumpkin, 1), "contest"); Rosettes++; }
            string line = c.Place > 0 ? $"You came {c.Place}{Ordinal(c.Place)} in the dance contest" : "Thank you for dancing";
            if (c.Spookiest && _contestSpooky) line += ", and the spookiest suit";
            Say(c.Peer, got > 0 ? $"{line}: +{got} Batzen." : $"{line}.");
        }
    }

    private static string Ordinal(int n) => n switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };

    private void ResetStage()
    {
        bool had = _contest != null || _showStart != 0;
        _contest = null;
        _entered.Clear();
        _watched.Clear();
        _showWatching = false;
        _showStart = 0;
        if (had) { SendContest(); SendShow(); }
        bool played = _music.Song >= 0;
        _music.Clear();
        if (played) SendSong();
    }

    // ---- the puppet show (authority) ----------------------------------------------------------------

    private void ShowStep(double now)
    {
        bool item = State.Now.Any(i => i.Activity == FurconActivity.PuppetShow);
        double end = _showStart + PuppetTimeline.Duration;
        // the show's own seconds, not the steps: an overloaded server steps less than once a second of the shared clock, and nobody had watched enough (#2342)
        double since = Math.Clamp(now - _showSeen, 0, 5);
        _showSeen = now;
        if (_showStart != 0 && now >= end)
        {
            if (_showWatching) FinishShow();
            _showWatching = false;
        }
        // a show starts for an audience: when a human stands in the ballroom while the item runs (a sky hour is a minute of real time, so the window is short)
        bool audience = item && _adventure.Peers.ToArray().Any(p => p > 0 && _adventure.Active(p) && BallroomOf(p) != null);
        if (audience && (_showStart == 0 || now >= end + ShowBreak))
        {
            BeginShow(now);
        }
        else if (_showStart != 0 && !item && now >= end + ShowBreak)
        {
            _showStart = 0;
            SendShow();
        }
        if (_showWatching && now >= _showStart && now < end)
            foreach (long peer in _adventure.Peers.ToArray())
                if (peer > 0 && _adventure.Active(peer) && BallroomOf(peer) != null) _watched[peer] = _watched.GetValueOrDefault(peer) + since;
    }

    private void BeginShow(double now)
    {
        _showStart = now + (_shows == 0 ? ShowLead : ShowLead / 3);
        _shows++;
        _watched.Clear();
        _showWatching = true;
        _showExtra = _overrides.IsForced(StageEvent.Show);
        GD.Print($"[furcon] puppet show #{_shows} starts in {_showStart - now:0} s");
        SendShow();
    }

    private void FinishShow()
    {
        ShowsFinished++;
        if (_showExtra) { _watched.Clear(); return; }
        int need = (int)(PuppetTimeline.Duration * PuppetTimeline.WatchedShare);
        foreach (var (peer, seconds) in _watched)
        {
            if (seconds < need) { GD.Print(FormattableString.Invariant($"[furcon] peer {peer} watched {seconds:F0} s of the show, {need} for the stamp")); continue; }
            if (!_stamped.Add($"{peer}|show|{State.Day}")) continue;
            int got = _festivals.Award(peer, FurconBrand.Id, ShowBatzen, "show", FestivalCatalog.FurconShowGame);
            ShowStamps++;
            GD.Print($"[furcon] show stamp for peer {peer}: +{got}");
            Say(peer, got > 0 ? "You watched the marmot's puppet show to the end: Batzen for the stamp." : "You watched the marmot's puppet show to the end.");
        }
        _watched.Clear();
    }

    /// <summary>Authority: seconds a peer has watched the running show from the ballroom (checks).</summary>
    public int WatchedOf(long peer) => (int)_watched.GetValueOrDefault(peer);

    // ---- wire (protocol 118) -------------------------------------------------------------------------

    private void SendContest()
    {
        if (!_networked)
        {
            Apply(ViewFor(AdventureService.LocalPeer));
            return;
        }
        if (Multiplayer.MultiplayerPeer == null) return;
        foreach (long peer in _adventure.Peers)
            SendContestTo(peer);
    }

    private void SendContestTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        var v = ViewFor(peer);
        RpcId(peer, MethodName.TellContest, (int)v.Phase, v.Turn, v.TurnStart, v.SignUpEnds, v.ResultsEnd, v.Spooky, v.Peers, v.Names, v.Cheers, v.Places, v.Spookiest,
            (v.SignedUp ? 1 : 0) | (v.Cheered ? 2 : 0));
        Sent++;
    }

    private ContestView ViewFor(long peer)
    {
        if (_contest is not { Phase: not ContestPhase.Closed } run) return ContestView.Closed;
        var list = run.Contestants;
        var cur = run.Current;
        return new ContestView(run.Phase, run.Turn, run.TurnStart, run.SignUpEnds, run.ResultsEnd, _contestSpooky,
            list.Select(c => c.Peer).ToArray(), list.Select(c => c.Name).ToArray(), list.Select(c => (float)c.Cheers).ToArray(),
            list.Select(c => c.Place).ToArray(), list.FindIndex(c => c.Spookiest),
            list.Exists(c => c.Peer == peer), cur != null && cur.Voters.Contains(peer));
    }

    private void Apply(ContestView v)
    {
        Contest = v;
        StageMessages++;
        ContestChanged?.Invoke();
    }

    /// <summary>Server → client: the contest moved (a sign-up, a turn, a cheer, the results, closed). One message a change, with this peer's flags.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellContest(int phase, int turn, double turnStart, double signUpEnds, double resultsEnd, bool spooky, long[] peers, string[] names, float[] cheers,
        int[] places, int spookiest, int flags)
    {
        int n = peers.Length;
        if (n > ContestRules.MaxContestants || names.Length != n || cheers.Length != n || places.Length != n || phase is < 0 or > 3) return;
        if (names.Any(s => s.Length > 40)) return;
        Apply(new ContestView((ContestPhase)phase, turn, turnStart, signUpEnds, resultsEnd, spooky, peers, names, cheers, places, spookiest, (flags & 1) != 0, (flags & 2) != 0));
    }

    private void SendShow()
    {
        if (!_networked) { ApplyShow(_showStart); return; }
        if (Multiplayer.MultiplayerPeer == null) return;
        foreach (long peer in _adventure.Peers)
            SendShowTo(peer);
    }

    private void SendShowTo(long peer)
    {
        if (!_networked || peer <= 0 || Multiplayer.MultiplayerPeer == null || !Multiplayer.GetPeers().Contains((int)peer)) return;
        RpcId(peer, MethodName.TellShow, _showStart);
        Sent++;
    }

    private void ApplyShow(double start)
    {
        ShowStart = start;
        StageMessages++;
        ShowChanged?.Invoke();
    }

    /// <summary>Server → client: the show's start on the shared clock (0: none). Every peer reads the puppets off its clock from it.</summary>
    [Rpc(MultiplayerApi.RpcMode.Authority, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void TellShow(double start)
    {
        if (start != 0 && (start < 0 || double.IsNaN(start))) return;
        ApplyShow(start);
    }

    /// <summary>Client: asks to sign up for the contest (the answer is a toast, or the next <c>TellContest</c>).</summary>
    public void AskSignUp()
    {
        if (Authority) { if (ServeContestSignUp(AdventureService.LocalPeer) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskSignUpRpc);
    }

    /// <summary>Client: cheers for the dancer on.</summary>
    public void AskCheer()
    {
        if (Authority) { if (ServeContestCheer(AdventureService.LocalPeer) is { } why) Toast?.Invoke(why); return; }
        RpcId(1, MethodName.AskCheerRpc);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskSignUpRpc()
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeContestSignUp(peer) is { } why) Say(peer, why);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, CallLocal = false, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void AskCheerRpc()
    {
        if (!Authority) return;
        long peer = Multiplayer.GetRemoteSenderId();
        if (ServeContestCheer(peer) is { } why) Say(peer, why);
    }
}
