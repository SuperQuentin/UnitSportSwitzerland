using System.Collections.Generic;
using System.Threading;

namespace UnitSport.Npc.Talk;

/// <summary>What the model sources did, for the log and the checks: asked, good, refused (and why), timed out, fallen back to written lines.</summary>
public sealed class TalkStats
{
    private int _asked, _ok, _timedOut, _unavailable, _fallback, _rejected, _turns;
    private readonly Dictionary<string, int> _why = [];
    private readonly object _gate = new();

    public int Asked => _asked;
    public int Ok => _ok;
    public int TimedOut => _timedOut;
    public int Unavailable => _unavailable;
    public int Rejected => _rejected;
    /// <summary>Turns written by the hand-written lines because no model gave one in time.</summary>
    public int Fallback => _fallback;
    public int Turns => _turns;

    public void Ask() => Interlocked.Increment(ref _asked);
    public void Good() => Interlocked.Increment(ref _ok);
    public void Timeout() => Interlocked.Increment(ref _timedOut);
    public void Unavail() => Interlocked.Increment(ref _unavailable);
    public void Fell() => Interlocked.Increment(ref _fallback);
    public void Turn() => Interlocked.Increment(ref _turns);

    public void Reject(string why)
    {
        Interlocked.Increment(ref _rejected);
        lock (_gate) _why[why] = _why.GetValueOrDefault(why) + 1;
    }

    public IReadOnlyDictionary<string, int> Reasons
    {
        get { lock (_gate) return new Dictionary<string, int>(_why); }
    }

    public override string ToString() =>
        $"turns {_turns}, model asks {_asked}: ok {_ok}, refused {_rejected}, timed out {_timedOut}, unavailable {_unavailable}; written instead {_fallback}";
}
