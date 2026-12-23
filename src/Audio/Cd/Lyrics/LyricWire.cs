using System;

namespace UnitSport.Audio.Cd.Lyrics;

/// <summary>
/// A timeline as the four arrays that cross the wire (#2552): start, end, axis x 2 + positive, intensity. Nothing else:
/// no hash, no scorer, never a word. What comes in is checked. Pure.
/// </summary>
public static class LyricWire
{
    public const int MaxEvents = 512;

    public static (float[] T0, float[] T1, byte[] Kind, byte[] Level) Pack(LyricEvent[] events)
    {
        int n = Math.Min(events.Length, MaxEvents);
        var (t0, t1, kind, level) = (new float[n], new float[n], new byte[n], new byte[n]);
        for (int i = 0; i < n; i++)
        {
            var e = events[i];
            (t0[i], t1[i], kind[i], level[i]) = (e.T0, e.T1, (byte)(e.Axis * 2 + (e.Positive ? 1 : 0)), e.Intensity);
        }
        return (t0, t1, kind, level);
    }

    /// <summary>Null on unequal lengths, too many events, an unknown axis, or a time that is not 0 &lt;= t0 &lt;= t1.</summary>
    public static LyricTimeline? Unpack(float[] t0, float[] t1, byte[] kind, byte[] level)
    {
        int n = t0.Length;
        if (t1.Length != n || kind.Length != n || level.Length != n || n > MaxEvents) return null;
        var events = new LyricEvent[n];
        for (int i = 0; i < n; i++)
        {
            if (!float.IsFinite(t0[i]) || !float.IsFinite(t1[i]) || t0[i] < 0f || t1[i] < t0[i] || kind[i] / 2 >= LyricConfig.AxisNames.Length)
                return null;
            events[i] = new LyricEvent(t0[i], t1[i], (byte)(kind[i] / 2), (kind[i] & 1) != 0, level[i]);
        }
        Array.Sort(events, (a, b) => a.T0.CompareTo(b.T0));
        return new LyricTimeline { Events = events };
    }
}
