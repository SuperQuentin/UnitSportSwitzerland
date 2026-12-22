using System;
using System.Collections.Generic;
using System.Text;

namespace UnitSport.PaintArena;

// Plain C#, no Godot: linked into the unit tests (docs/plans/paint-arena-phase2.md sections 2, 3 and 8). The pure halves of the paint arena's networking:
// the client's copy of the paint and when it asks to be repaired, a peer's message budget, the log of refusals that never floods, and the debug lag.

/// <summary>What <see cref="PaintClientSync"/> made of a batch of splats.</summary>
public enum PaintSyncVerdict { Ok, Foreign, Malformed, NotSynced, Gap }

/// <summary>What a <see cref="CheckMsg"/> says about the client's confirmed grid.</summary>
public enum PaintCheckVerdict { Same, Differs, Behind, Ahead, NotSynced }

/// <summary>
/// The client's side of the shared paint (#2408 phase 2, step 11): the <see cref="PaintShownGrid"/> the arena draws, the number of the next splat it
/// expects, and what to do when a batch skips one, a checksum differs or the match is not its own. Splats are numbered and arrive in order on one
/// reliable channel, so a gap or a different sum means the copy is wrong: it asks for a snapshot, at most once per <see cref="ResyncGap"/> seconds.
/// </summary>
public sealed class PaintClientSync
{
    /// <summary>The least time (s) between two requests for a snapshot.</summary>
    public const double ResyncGap = 2.0;

    public PaintShownGrid Grid { get; }
    /// <summary>The low byte of the game id: a batch of another match is dropped.</summary>
    public byte Match { get; }
    /// <summary>The number of the next splat expected (the count applied).</summary>
    public uint Next { get; private set; }
    /// <summary>A snapshot was loaded: splats may follow it.</summary>
    public bool Synced { get; private set; }

    public int Foreign, Gaps, Differs, Snapshots, Applied;
    public double LastRepairedAt = -1;

    private double _lastAsk = -99;
    private bool _wanted;

    public PaintClientSync(ArenaLayout layout, byte match)
    {
        Grid = new PaintShownGrid(layout);
        Match = match;
    }

    /// <summary>A snapshot from the server: replaces everything, predictions included.</summary>
    public bool OnSnapshot(ReadOnlySpan<byte> data, double now)
    {
        if (!Grid.LoadSnapshot(data, out uint number)) return false;
        Next = number;
        Synced = true;
        _wanted = false;
        Snapshots++;
        LastRepairedAt = now;
        return true;
    }

    /// <summary>A batch of splats (<see cref="PaintWire.PackSplats"/>): applied from the one the client lacks, dropped when it is not this match's or skips ahead.</summary>
    public PaintSyncVerdict OnSplats(ReadOnlySpan<byte> data)
    {
        if (!PaintWire.TrySplats(data, out byte match, out uint first, out int count)) return PaintSyncVerdict.Malformed;
        if (match != Match) { Foreign++; return PaintSyncVerdict.Foreign; }
        if (!Synced) { _wanted = true; return PaintSyncVerdict.NotSynced; }
        if (first > Next) { Gaps++; _wanted = true; return PaintSyncVerdict.Gap; }
        long end = (long)first + count;
        for (long n = Next; n < end; n++)
        {
            Grid.Confirm(PaintWire.SplatAt(data, (int)(n - first)).ToSplat());
            Applied++;
        }
        if (end > Next) Next = (uint)end;
        return PaintSyncVerdict.Ok;
    }

    /// <summary>The server's checksum at splat number <c>c.Splat</c>: compared when the client has applied exactly that many.</summary>
    public PaintCheckVerdict OnCheck(in CheckMsg c)
    {
        if (!Synced) return PaintCheckVerdict.NotSynced;
        if (c.Splat > Next) { Gaps++; _wanted = true; return PaintCheckVerdict.Behind; }
        if (c.Splat < Next) return PaintCheckVerdict.Ahead;
        if (Grid.Checksum() == c.Checksum) return PaintCheckVerdict.Same;
        Differs++;
        _wanted = true;
        return PaintCheckVerdict.Differs;
    }

    /// <summary>True when the client should ask for a snapshot now (it needs one and the last ask was long enough ago); takes the ask.</summary>
    public bool TakeResync(double now)
    {
        if (!_wanted || now - _lastAsk < ResyncGap) return false;
        _lastAsk = now;
        return true;
    }

    /// <summary>The client has lost its place without a message to say so (it never got a snapshot): it wants one.</summary>
    public void WantSnapshot() => _wanted = true;
}

/// <summary>A refilling message budget of one peer: bursts up to <see cref="Depth"/>, then <see cref="PerSecond"/> a second. Everything over it is dropped, before any parsing.</summary>
public struct PaintMsgBucket
{
    public const float Depth = 40f, PerSecond = 30f;
    private float _tokens;
    private double _at;
    private bool _started;

    public bool TryTake(double now)
    {
        if (!_started) { _started = true; _tokens = Depth; _at = now; }
        _tokens = MathF.Min(Depth, _tokens + (float)Math.Max(0, now - _at) * PerSecond);
        _at = now;
        if (_tokens < 1f) return false;
        _tokens -= 1f;
        return true;
    }
}

/// <summary>
/// Refusals counted by (peer, what) and told as one line each every <see cref="Every"/> seconds, so a forged client's flood is one line, not thousands.
/// <see cref="Add"/> returns the line to print at once for the first of its kind in a window; <see cref="Drain"/> returns the summary lines.
/// </summary>
public sealed class PaintRefusals
{
    public const double Every = 5.0;
    private readonly Dictionary<(long Peer, string What), (int Count, int Told)> _n = new();
    private double _flushAt;
    public int Total { get; private set; }

    public bool Add(long peer, string what, double now)
    {
        Total++;
        _n.TryGetValue((peer, what), out var e);
        e.Count++;
        bool first = e.Told == 0;
        if (first) e.Told = 1;
        _n[(peer, what)] = e;
        if (_flushAt == 0) _flushAt = now + Every;
        return first;
    }

    /// <summary>The summary of what was refused more than once in the window (the first of each was told when it came), and a fresh window.</summary>
    public bool Drain(double now, StringBuilder into)
    {
        if (_n.Count == 0 || now < _flushAt) return false;
        bool any = false;
        foreach (var (key, e) in _n)
            if (e.Count > 1)
            {
                if (any) into.Append(", ");
                into.Append("peer ").Append(key.Peer).Append(' ').Append(key.What).Append(" x").Append(e.Count);
                any = true;
            }
        _n.Clear();
        _flushAt = 0;
        return any;
    }
}

/// <summary>The debug lag (<c>--paintlag ms[,jitter]</c>): a queue that holds what the manager sends and receives for the delay, in order (a reliable channel never reorders).</summary>
public sealed class PaintLag
{
    private readonly Queue<(double At, Action Do)> _q = new();
    private double _last;
    private uint _rng = 0x1234567u;

    /// <summary>Seconds each message is held, and the share it varies by (both ways).</summary>
    public double Delay { get; set; }
    public double Jitter { get; set; }
    public bool On => Delay > 0;
    public int Held => _q.Count;

    /// <summary>"80" or "80,20" (milliseconds): the delay and its jitter. Null for nothing or nonsense.</summary>
    public static PaintLag? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var parts = text.Split(',');
        if (!double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double ms) || !(ms > 0) || ms > 2000) return null;
        double jitter = 0;
        if (parts.Length > 1 && (!double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out jitter) || jitter < 0 || jitter > ms)) return null;
        return new PaintLag { Delay = ms / 1000.0, Jitter = jitter / 1000.0 };
    }

    public void Post(double now, Action what)
    {
        if (!On) { what(); return; }
        _rng = _rng * 1664525u + 1013904223u;
        double j = ((_rng >> 8) / (double)(1 << 24) * 2.0 - 1.0) * Jitter;
        double at = Math.Max(now + Delay + j, _last);
        _last = at;
        _q.Enqueue((at, what));
    }

    public void Pump(double now)
    {
        while (_q.Count > 0 && _q.Peek().At <= now) _q.Dequeue().Do();
    }
}
