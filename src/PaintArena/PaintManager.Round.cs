using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>The server's answers to the registry's questions, who may enter, and the clock of every game.</summary>
public partial class PaintManager
{
    private PaintLobbies _lobbies = new();
    private ChatManager? _chat;
    private Node3D? _players;
    private readonly Dictionary<int, PaintPhase> _told = new();

    public static PaintManager CreateServer(ChatManager chat, Node3D players)
    {
        var m = new PaintManager { Name = NodeName, _server = true, _chat = chat, _players = players };
        if (EnabledByFlag) ArenaLayout.Prebuild();
        m._lobbies = new PaintLobbies { MinPlayers = Min, Barred = m.Barred, Counts = m.CountsOf, Stats = m.StatsOf, Bots = BotsFlag != "off" };
        if (Bots.BotProfile.ParseDifficulty(BotsFlag) is { } skill) m._lobbies.Skill = skill;
        if (EnabledByFlag && m._lobbies.Bots) m.PrepareBots("dorfplatz");
        if (PaintBotSim.Requested) m.AddChild(PaintBotSim.Create(players));
        chat.Invites?.Register(new InviteKind
        {
            Id = InviteId, Label = "Paint arena", Seconds = 120, TellAccepted = false,
            Accept = (peer, invite) => m.Join(peer, (int)invite.Key),
        });
        return m;
    }

    /// <summary>Server: an entrant of a lobby or a game, until it leaves.</summary>
    public bool InRound(long peer) => _lobbies.Has(peer);

    /// <summary>Server: in a countdown or a running match: no teleporting, no admin tools on it.</summary>
    public bool Playing(long peer) => _lobbies.GameOf(peer) is { Running: true } || _inside.ContainsKey(peer);   // in the arena until it is left: no /tp, /goto, /fly, no admin tools

    /// <summary>Why a peer may not open or join a game now: in another mode, or riding. Null when it may.</summary>
    private string? Barred(long peer)
    {
        if (!EnabledByFlag) return Off;
        if (Rounds.InRound(peer)) return "You are in another game.";
        var body = _players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer));
        if (body == null) return "Nowhere to join from yet.";
        if (body.Ride != RideKind.OnFoot || body.RidingAlong) return "Get off your ride first: the paint arena is played on foot.";
        return null;
    }

    private const string Off = "The paint arena match is off on this server (it is not finished: a test server starts it with --paintmatch).";

    private void ServerTick()
    {
        if (!EnabledByFlag) return;
        // the lobbies run the clock first and flag what changed (a phase the matches moved on their own would never be pushed to the clients)
        _lobbies.Tick(Now);
        MatchTick((float)GetProcessDeltaTime());
        LogPhases();
        if (_lobbies.TakeChanged()) Push();
        DismissInvites(Now);
    }

    private double _sweepAt;

    /// <summary>
    /// A paint invite is for someone who is in no paint game (#2408): once a peer is in a lobby or a match every invite it holds is dismissed (a card that stays up over the
    /// match is a bug of its own), and none is sent to a peer already in one. Once a second, so a join by any road is covered.
    /// </summary>
    private void DismissInvites(double now)
    {
        if (now < _sweepAt || _chat?.Invites is not { } invites) return;
        _sweepAt = now + 1.0;
        foreach (long peer in _chat.OnlinePeers)
            if (_lobbies.Has(peer)) invites.DismissAll(InviteId, peer);
    }

    /// <summary>The log line and the chat line of every phase a game enters (the checks read the order), and a game that closed.</summary>
    private void LogPhases()
    {
        foreach (var g in _lobbies.Games)
        {
            if (g.Bots) PrepareBots(g.Layout);   // bots switched on in a lobby of a server that starts without them
            if (!_told.TryGetValue(g.Id, out var was) || was != g.Phase)
            {
                _told[g.Id] = g.Phase;
                GD.Print($"[paint] game {g.Id}: {g.Phase} ({g.PresentCount} players, {g.Count(PaintTeam.A)} : {g.Count(PaintTeam.B)}, opener {g.Opener})");
                Tell(g, g.Phase switch
                {
                    PaintPhase.Countdown => $"Paint match #{g.Id}: starts in {PaintMatchState.CountdownSeconds:0} s.",
                    PaintPhase.Playing => $"Paint match #{g.Id}: go.",
                    PaintPhase.Reveal => $"Paint match #{g.Id}: the reveal.",
                    PaintPhase.Results => $"Paint match #{g.Id}: results.",
                    _ => "",
                });
            }
        }
        if (_told.Count == _lobbies.Games.Count) return;
        foreach (int id in _told.Keys.ToList())
            if (_lobbies.Games.All(g => g.Id != id))
            {
                _told.Remove(id);
                GD.Print($"[paint] game {id}: closed");
            }
    }
}
