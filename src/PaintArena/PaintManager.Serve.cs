using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The server's half (#2408 step 9): <c>/paint …</c>, invites, and the state sent to every peer. There is no client-to-server RPC at
/// all: a request is a chat command from the sender's own peer id (the transport's, not a field of the message), so a client cannot
/// speak for another, and the lobby rules (<see cref="PaintLobbies"/>) judge it against that sender's own game.
/// </summary>
public partial class PaintManager
{
    /// <summary>Server: <c>/paint …</c> from <paramref name="sender"/>: the private reply, or null to drop it (over its rate).</summary>
    public string? Command(long sender, string args, bool admin = false)
    {
        if (!EnabledByFlag) return Off;
        if (sender == ChatManager.ConsolePeerId) return "'/paint' needs a player.";
        string[] words = args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool invite = words.Length > 0 && words[0].Equals("invite", StringComparison.OrdinalIgnoreCase);
        string? reply = invite
            ? (_lobbies.Allow(sender, Now) ? InviteFriend(sender, string.Join(' ', words[1..])) : null)
            : _lobbies.Command(sender, _chat?.NameOfPeer(sender) ?? sender.ToString(), Parties.Server?.Of(sender)?.Id ?? 0, args, Now, admin);
        if (reply == null) NoteDropped(sender);
        AfterCommand(sender);
        return reply;
    }

    private int _dropped;
    private double _droppedLoggedAt = double.MinValue;

    /// <summary>A request over its rate was dropped: counted, and logged once a second of real time.</summary>
    private void NoteDropped(long peer)
    {
        _dropped++;
        double now = RealClock.Now;
        if (now - _droppedLoggedAt < 1) return;
        _droppedLoggedAt = now;
        GD.Print($"[paint] dropped {_dropped} request(s) over the rate so far (last from peer {peer})");
    }

    /// <summary>Server: <paramref name="peer"/> joins game <paramref name="id"/> (0: the first open lobby); an accepted invite comes here.</summary>
    public string Join(long peer, int id)
    {
        string reply = EnabledByFlag ? _lobbies.Join(peer, _chat?.NameOfPeer(peer) ?? peer.ToString(), Parties.Server?.Of(peer)?.Id ?? 0, id, Now) : Off;
        AfterCommand(peer);
        return reply;
    }

    /// <summary>What a command that changed something sends on: the announcement, the invites of a new match, the state.</summary>
    private void AfterCommand(long sender)
    {
        if (_lobbies.Announcement is { } line)
        {
            _lobbies.Announcement = null;
            _chat?.Broadcast(line, ChatKind.System);
            if (_lobbies.GameOf(sender) is { } g && g.HumanCount == 1) InviteNear(g, sender);
        }
        if (_lobbies.TakeChanged()) Push();
        if (_lobbies.Has(sender)) _chat?.Invites?.DismissAll(InviteId, sender);   // whoever joined by any road no longer needs a card
    }

    private GlobalPos? PositionOf(long peer) => _players?.GetNodeOrNull<FootPlayer>(PlayerReplication.NodeName(peer)) is { } b ? b.Global : null;

    /// <summary>The opener's party and every player within 1.5 km of the opener are invited.</summary>
    private void InviteNear(PaintMatchState g, long from)
    {
        var invites = _chat?.Invites;
        if (invites == null || _chat == null) return;
        var asked = new HashSet<long>();
        if (Parties.Server?.Of(from) is { } party)
            foreach (long m in party.Members) if (m != from) asked.Add(m);
        if (PositionOf(from) is { } home)
            foreach (long peer in _chat.OnlinePeers)
                if (peer != from && PositionOf(peer) is { } p && p.HorizontalDistanceSquaredTo(home) <= 1500.0 * 1500.0) asked.Add(peer);
        foreach (long peer in asked)
            if (!Rounds.InRound(peer))
                invites.Send(InviteId, from, peer, $"{_chat.NameOfPeer(from)} invites you to the paint arena", $"Match #{g.Id} · {g.PresentCount} joined", out _, key: g.Id);
    }

    private string InviteFriend(long sender, string name)
    {
        if (_lobbies.GameOf(sender) is not { Phase: PaintPhase.Lobby } g) return "Open or join a lobby first.";
        if (_chat == null) return "No chat here.";
        long peer = _chat.PeerByName(name);
        if (peer <= 0) return $"No player matching '{name}'.";
        if (g.Find(peer) is { Present: true }) return $"{_chat.NameOfPeer(peer)} is already in.";
        if (_lobbies.Has(peer)) return $"{_chat.NameOfPeer(peer)} is in another paint game.";
        return _chat.Invites?.Send(InviteId, sender, peer, $"{_chat.NameOfPeer(sender)} invites you to the paint arena", $"Match #{g.Id} · {g.PresentCount} joined", out _, key: g.Id)
            ?? "Invites are not running.";
    }

    /// <summary>Server: a peer left (a disconnect): out of its lobby or game, its invites withdrawn.</summary>
    public void PeerLeft(long peer)
    {
        _lobbies.PeerLeft(peer, Now);
        Release(peer);
        _chat?.Invites?.WithdrawInvolving(InviteId, peer);
        if (_lobbies.TakeChanged()) Push();
    }

    private void Tell(PaintMatchState g, string line)
    {
        if (line.Length == 0) return;
        foreach (var m in g.Humans)
            if (Connected(m.Peer)) _chat?.Tell(m.Peer, line, ChatKind.System);
    }

    private bool Connected(long peer) => peer > 0 && Multiplayer.GetPeers().Contains((int)peer);

    /// <summary>Every game to every peer, on every change.</summary>
    private void Push()
    {
        if (!_server) return;
        string json = _lobbies.ListJson();
        foreach (long peer in Multiplayer.GetPeers())
            RpcId(peer, MethodName.SetGames, json, EnabledByFlag);
    }

    /// <summary>Server: a joining peer gets every game.</summary>
    public void SendTo(long peer) => RpcId(peer, MethodName.SetGames, _lobbies.ListJson(), EnabledByFlag);
}
