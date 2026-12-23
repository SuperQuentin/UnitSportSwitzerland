using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace UnitSport.Npc.Talk;

/// <summary>
/// The server asking a player's PC to write a turn (#2345), and what it accepts back. Text from a client is untrusted: a reply counts only
/// from the peer that was asked, once, for the id, the NPC and the turn the ask was for, before it expires; anything else is a strike, and
/// a peer that strikes often, or whose chat is muted, is not asked again for a minute. The text itself is then checked by
/// <see cref="TalkValidator"/>. The same shape as the chat's flood gate: a token bucket with a quiet that doubles.
/// </summary>
public sealed class TalkAsks
{
    public const int MaxOpenPerPeer = 6, MaxReplyChars = 4000;
    public const double ReplyBurst = 8, RepliesPerSecond = 1.5, StrikeWindow = 10, QuietSeconds = 60;
    public const int Strikes = 5;

    private sealed class Open
    {
        public required long Peer; public required string NpcId; public required int TurnNo; public required double Expires;
        public required TaskCompletionSource<string?> Done;
    }

    private sealed class Gate
    {
        public double Tokens = ReplyBurst, Last;
        public int Struck;
        public double StruckAt, QuietUntil;
    }

    private readonly Dictionary<int, Open> _open = [];
    private readonly Dictionary<long, Gate> _gates = [];
    // asks that ended without the peer's reply: it may still send one, which is dropped but is no strike
    private readonly Queue<(int Id, long Peer)> _ended = new();
    private int _next;

    public int OpenCount => _open.Count;

    /// <summary>Whether this peer may be asked now: not in its quiet, not too many asks open.</summary>
    public bool MayAsk(long peer, double now)
    {
        if (_gates.TryGetValue(peer, out var g) && now < g.QuietUntil) return false;
        int n = 0;
        foreach (var o in _open.Values) if (o.Peer == peer) n++;
        return n < MaxOpenPerPeer;
    }

    /// <summary>A new ask: its id (sent to the peer) and the task of the text, null when it times out, is refused or is cancelled.</summary>
    public (int Id, Task<string?> Text) Ask(long peer, string npcId, int turnNo, double now, double ttl)
    {
        int id = ++_next;
        var open = new Open { Peer = peer, NpcId = npcId, TurnNo = turnNo, Expires = now + ttl, Done = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        _open[id] = open;
        return (id, open.Done.Task);
    }

    /// <summary>A reply arrived. True when it answered an open ask and its text was handed on; false with the reason otherwise (the text is dropped).</summary>
    public bool Reply(long peer, int id, string npcId, int turnNo, string? text, double now, out string why)
    {
        why = "";
        var gate = GateOf(peer, now);
        if (now < gate.QuietUntil) { why = "quiet"; return false; }
        gate.Tokens = Math.Min(ReplyBurst, gate.Tokens + (now - gate.Last) * RepliesPerSecond);
        gate.Last = now;
        if (gate.Tokens < 1) { why = "too fast"; return Strike(gate, now, false); }
        gate.Tokens -= 1;
        if (!_open.TryGetValue(id, out var open))
        {
            why = "no such ask";
            return !_ended.Contains((id, peer)) && Strike(gate, now, false);
        }
        if (open.Peer != peer) { why = "not asked of this peer"; return Strike(gate, now, false); }
        if (open.NpcId != npcId || open.TurnNo != turnNo) { why = "another conversation or turn"; return Strike(gate, now, false); }
        _open.Remove(id);
        if (now > open.Expires) { why = "late"; open.Done.TrySetResult(null); return false; }
        if (text == null || text.Length > MaxReplyChars) { why = "size"; open.Done.TrySetResult(null); return Strike(gate, now, false); }
        open.Done.TrySetResult(text);
        return true;
    }

    /// <summary>The peer's text did not pass the validator: a strike.</summary>
    public void Refused(long peer, double now) => Strike(GateOf(peer, now), now, false);

    /// <summary>Ends the asks that ran out, and cancels one by id (the answer came from elsewhere).</summary>
    public void Expire(double now)
    {
        List<int>? dead = null;
        foreach (var (id, o) in _open) if (now > o.Expires) (dead ??= []).Add(id);
        if (dead == null) return;
        foreach (int id in dead) Cancel(id);
    }

    public void Cancel(int id)
    {
        if (!_open.Remove(id, out var o)) return;
        o.Done.TrySetResult(null);
        _ended.Enqueue((id, o.Peer));
        if (_ended.Count > 64) _ended.Dequeue();
    }

    /// <summary>A peer left: its asks end, its gate goes.</summary>
    public void PeerGone(long peer)
    {
        foreach (var id in _open.Where(p => p.Value.Peer == peer).Select(p => p.Key).ToList()) Cancel(id);
        _gates.Remove(peer);
    }

    private Gate GateOf(long peer, double now)
    {
        if (!_gates.TryGetValue(peer, out var g)) _gates[peer] = g = new Gate { Last = now };
        return g;
    }

    private static bool Strike(Gate g, double now, bool ok)
    {
        if (now - g.StruckAt > StrikeWindow) g.Struck = 0;
        g.StruckAt = now;
        if (++g.Struck >= Strikes) g.QuietUntil = now + QuietSeconds;
        return ok;
    }
}
