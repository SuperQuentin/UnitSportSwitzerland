using System.Diagnostics;
using System.Text;
using Godot;
using UnitSport.Core;
using UnitSport.Net;
using UnitSport.Player;

namespace UnitSport.PaintArena;

/// <summary>
/// The server's half of the match's traffic (#2408 phase 2, steps 11 and 12): every message a client sends is judged here before <see cref="PaintMatch"/> sees it
/// (the sender is the transport's own id, never a field; a peer's budget is taken before anything is parsed; a refusal is counted and told in one line, never a flood),
/// and what the match gained is sent to its entrants: the numbered splats at 20 Hz, a checksum every 2 s on the same ordered channel, a snapshot to whoever joins or
/// asks, other players' shots, each player's own vitals at 10 Hz, and the hits, downs and ups as they happen.
/// </summary>
public partial class PaintManager
{
    private const double SplatEvery = 0.05, VitalsEvery = 0.1, CheckEvery = 2.0;
    private const int MaxSplatsPerBatch = 1024;
    private readonly PaintRefusals _refusals = new();
    private readonly StringBuilder _told2 = new();
    private readonly byte[] _scratch = new byte[2048];

    private static readonly string[] FireNames = Names<PaintFireVerdict>("fire:");
    private static readonly string[] ClaimNames = Names<PaintClaimVerdict>("claim:");
    private static readonly string[] NoteNames = Names<PaintNote>("note:");
    private static string[] Names<T>(string prefix) where T : struct, Enum => Enum.GetNames<T>().Select(n => prefix + n).ToArray();

    /// <summary>Server: how many refusals were counted since it started (a check reads it).</summary>
    public int Refused => _refusals.Total;

    private void Refuse(long peer, string what)
    {
        if (_refusals.Add(peer, what, Now)) GD.Print($"[paint] refused: peer {peer} {what}");
    }

    private bool Entrant(long peer, out Inside inside, out Live live)
    {
        live = null!;
        return _inside.TryGetValue(peer, out inside!) && _live.TryGetValue(inside.GameId, out live!);
    }

    // ==== what a client says ======================================================================================

    private void JudgeFire(long peer, byte[] data)
    {
        if (!Entrant(peer, out var inside, out var live)) return;
        double now = Now;
        if (!inside.Bucket.TryTake(now)) { Refuse(peer, "flood"); return; }
        if (data == null || !PaintWire.TryUnpack(data, out FireMsg m)) { Refuse(peer, "fire:Malformed"); return; }
        var verdict = live.Match.Fire(inside.Slot, m, now);
        if (verdict is not (PaintFireVerdict.Ok or PaintFireVerdict.Held)) Refuse(peer, FireNames[(int)verdict]);
    }

    private void JudgeClaim(long peer, byte[] data)
    {
        if (!Entrant(peer, out var inside, out var live)) return;
        double now = Now;
        if (!inside.Bucket.TryTake(now)) { Refuse(peer, "flood"); return; }
        if (data == null || !PaintWire.TryUnpack(data, out ClaimMsg c)) { Refuse(peer, "claim:Malformed"); return; }
        var verdict = live.Match.Claim(inside.Slot, c, now);
        if (verdict is not (PaintClaimVerdict.Ok or PaintClaimVerdict.Held)) Refuse(peer, ClaimNames[(int)verdict]);
    }

    private void JudgeResync(long peer, byte[] data)
    {
        if (!Entrant(peer, out var inside, out var live)) return;
        double now = Now;
        if (!inside.Bucket.TryTake(now)) { Refuse(peer, "flood"); return; }
        if (data == null || !PaintWire.TryUnpack(data, out ResyncMsg r) || r.Match != (byte)(inside.GameId & 0xFF)) { Refuse(peer, "resync:Malformed"); return; }
        if (now - inside.LastSnap < PaintClientSync.ResyncGap * 0.5) { Refuse(peer, "resync:Rate"); return; }
        inside.SnapDue = true;
    }

    // ==== what the server says =====================================================================================

    /// <summary>One match's traffic for this frame, after its tick: the cost of it is the cost of the paint on the server.</summary>
    private void Traffic(Live live, int id, float dt, double now)
    {
        long t0 = Stopwatch.GetTimestamp(), b0 = PaintBytes;
        Told(live, id);
        live.SplatAcc += dt; live.VitalsAcc += dt; live.CheckAcc += dt;
        var match = live.Match;
        bool splats = live.SplatAcc >= SplatEvery, vitals = live.VitalsAcc >= VitalsEvery, check = live.CheckAcc >= CheckEvery;
        // the paint is final when the reveal starts: one last batch and a checksum at once, so every copy shows the same ground
        var phase = match.State.Phase;
        if (phase != live.Phase) { if (phase is PaintPhase.Reveal or PaintPhase.Results) { splats = true; check = true; } live.Phase = phase; }
        // the seats whose hidden bit the server does not back: told on change, and again with each checksum
        int cloak = match.ExposedMask(now);
        if (cloak != live.Cloak || check) { live.Cloak = cloak; ToGame(id, MEvents, new byte[] { 4, (byte)cloak }); }
        if (splats) live.SplatAcc = 0;
        if (vitals) live.VitalsAcc = 0;
        if (check) live.CheckAcc = 0;
        byte[]? snap = null;
        byte[]? sum = null;
        foreach (var (peer, inside) in _inside)
        {
            if (inside.GameId != id || !inside.Arrived) continue;
            if (!inside.SnapSent || inside.SnapDue)
            {
                snap ??= match.Snapshot();
                inside.SnapSent = true;
                inside.SnapDue = false;
                inside.LastSnap = now;
                inside.Sent = match.Log.Count;
                ToPeer(peer, MSnapshot, snap);
            }
            else if (splats && inside.Sent < match.Log.Count)
            {
                int count = Math.Min(MaxSplatsPerBatch, match.Log.Count - inside.Sent);
                var batch = new byte[PaintWire.SplatHeader + count * PaintWire.SplatSize];
                PaintWire.PackSplats((byte)(id & 0xFF), (uint)inside.Sent, match.LogFrom(inside.Sent)[..count], batch);
                inside.Sent += count;
                ToPeer(peer, MSplats, batch);
            }
            if (check && inside.Sent == match.Log.Count)
            {
                if (sum == null)
                {
                    sum = new byte[PaintWire.CheckSize];
                    PaintWire.Pack(new CheckMsg((uint)match.Log.Count, match.Grid.Checksum()), sum);
                }
                ToPeer(peer, MCheck, sum);
            }
            if (vitals && match.TryVitals(inside.Slot, out var v))
            {
                var bytes = new byte[PaintWire.VitalsSize];
                PaintWire.Pack(v, bytes);
                ToPeer(peer, MVitals, bytes);
            }
        }
        long ticks = Stopwatch.GetTimestamp() - t0;
        live.Bytes += PaintBytes - b0;
        live.CostTicks += ticks;
        live.Ticks++;
        double ms = ticks * 1000.0 / Stopwatch.Frequency;
        if (ms > live.PeakMs) live.PeakMs = ms;
    }

    /// <summary>
    /// The events a match gained since the last frame, to whoever they concern: a put back to its player, a shot to the others (drawn only), a hit to the shooter and
    /// the victim, a down or an up to everyone in the match. Notes (a clamped charge, a pose refused) only to the log.
    /// </summary>
    private void Told(Live live, int id)
    {
        var events = live.Match.Events;
        if (events.Count == 0) return;
        int shots = 0;
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (live.Match.State.Slot(e.Slot) is not { } who) continue;
            switch (e.Kind)
            {
                case PaintEventKind.PutBack:
                    if (who.Present && Connected(who.Peer)) RpcId(who.Peer, MethodName.PutBack, e.Pos.X, e.Pos.Y, e.Pos.Z);
                    break;
                case PaintEventKind.Note:
                    Refuse(who.Peer, NoteNames[Math.Clamp(e.Value, 0, NoteNames.Length - 1)]);
                    break;
                case PaintEventKind.Refused:
                    Refuse(who.Peer, e.Other == 1 ? ClaimNames[Math.Clamp(e.Value, 0, ClaimNames.Length - 1)] : FireNames[Math.Clamp(e.Value, 0, FireNames.Length - 1)]);
                    break;
                case PaintEventKind.Shot:
                    shots++;
                    break;
                case PaintEventKind.HitTold:
                {
                    var bytes = Tagged(3, new HitTold((byte)e.Other, (byte)Math.Clamp(e.Value, 0, 255), e.Seq));
                    ToPeer(who.Peer, MEvents, bytes);
                    if (live.Match.State.Slot(e.Other) is { Present: true } victim) ToPeer(victim.Peer, MEvents, bytes);
                    break;
                }
                case PaintEventKind.Down:
                    ToGame(id, MEvents, Tagged(1, new DownMsg((byte)e.Slot, (byte)e.Other, (uint)Math.Max(0, e.Time * 1000.0))));
                    GD.Print($"[paint] match {id}: {who.Name} splatted by slot {e.Other}");
                    break;
                case PaintEventKind.Up:
                    ToGame(id, MEvents, Tagged(2, new UpMsg((byte)e.Slot, (byte)Math.Clamp(e.Value, 0, 255), (uint)Math.Max(0, e.Time * 1000.0))));
                    GD.Print($"[paint] match {id}: {who.Name} back at spawn {e.Value}, protected");
                    break;
            }
        }
        if (shots > 0)
        {
            // one unreliable batch of the shots, to each entrant but the shooter
            foreach (var (peer, inside) in _inside)
            {
                if (inside.GameId != id || !inside.Arrived) continue;
                int n = 0;
                var buf = _scratch.AsSpan();
                for (int i = 0; i < events.Count && n + PaintWire.ShotSize <= buf.Length; i++)
                {
                    if (events[i].Kind != PaintEventKind.Shot || events[i].Slot == inside.Slot) continue;
                    n += PaintWire.Pack(events[i].Shot, buf[n..]);
                }
                if (n > 0) ToPeer(peer, MShots, buf[..n].ToArray());
            }
        }
        live.Squad?.Told(events);
        events.Clear();
    }

    private byte[] Tagged(byte tag, in DownMsg m) { var b = new byte[1 + PaintWire.DownSize]; b[0] = tag; PaintWire.Pack(m, b.AsSpan(1)); return b; }
    private byte[] Tagged(byte tag, in UpMsg m) { var b = new byte[1 + PaintWire.UpSize]; b[0] = tag; PaintWire.Pack(m, b.AsSpan(1)); return b; }
    private byte[] Tagged(byte tag, in HitTold m) { var b = new byte[1 + PaintWire.HitSize]; b[0] = tag; PaintWire.Pack(m, b.AsSpan(1)); return b; }

    private void ToGame(int id, StringName method, byte[] data)
    {
        foreach (var (peer, inside) in _inside)
            if (inside.GameId == id && inside.Arrived) ToPeer(peer, method, data);
    }

    /// <summary>The cost of a match's paint on the server, said when its arena is freed (what the design asked to measure).</summary>
    private void ReportCost(int id, Live live)
    {
        double seconds = Math.Max(0.001, Now - live.OpenedAt);
        double ms = live.CostTicks * 1000.0 / Stopwatch.Frequency;
        GD.Print($"[paint] match {id}: server cost {ms:F1} ms of traffic in {seconds:F0} s ({ms / seconds / 10.0:F2} % of a core), {live.Ticks} frames, worst {live.PeakMs:F2} ms; "
            + $"sent {live.Bytes} B ({live.Bytes / seconds:F0} B/s in all), {live.Match.Log.Count} splats; bots' seats {live.BotTicks * 1000.0 / Stopwatch.Frequency:F1} ms");
    }
}
